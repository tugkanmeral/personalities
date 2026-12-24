using Microsoft.Extensions.Options;
using MongoDB.Bson;
using MongoDB.Driver;
using Personalities.Api.Configuration;
using Personalities.Api.Models;

namespace Personalities.Api.Repositories;

/// <summary>The tenant's user lock could not be acquired in time.</summary>
public class TenantBusyException : Exception
{
    public TenantBusyException() : base("The tenant is locked by another change.")
    {
    }
}

public class TenantRepository
{
    private static readonly TimeSpan LockLease = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan LockWait = TimeSpan.FromSeconds(5);

    private readonly MongoContext _mongo;
    private readonly MongoDbSettings _settings;
    private readonly TimeProvider _time;

    public TenantRepository(MongoContext mongo, IOptions<MongoDbSettings> settings, TimeProvider time)
    {
        _mongo = mongo;
        _settings = settings.Value;
        _time = time;
    }

    // ================= TENANTS =================

    public async Task<Tenant?> GetAsync(string id, CancellationToken ct)
    {
        // Uses built-in _id_ unique index
        var tenants = await TenantsAsync(ct);
        return await tenants.Find(x => x.Id == id).FirstOrDefaultAsync(ct);
    }

    public async Task<List<Tenant>> ListAsync(CancellationToken ct)
    {
        // Uses ix_tenants_createdAtUtc_desc
        var tenants = await TenantsAsync(ct);
        return await tenants
            .Find(FilterDefinition<Tenant>.Empty)
            .SortByDescending(x => x.CreatedAtUtc)
            .ToListAsync(ct);
    }

    /// <summary>Returns false when the slug (or id) is already taken.</summary>
    public async Task<bool> TryInsertAsync(Tenant tenant, CancellationToken ct)
    {
        var tenants = await TenantsAsync(ct);
        try
        {
            await tenants.InsertOneAsync(tenant, cancellationToken: ct);
            return true;
        }
        catch (MongoWriteException ex) when (ex.IsDuplicateKey())
        {
            return false;
        }
    }

    /// <summary>Returns null if the tenant does not exist. The caller must invalidate the session cache.</summary>
    public async Task<Tenant?> UpdateAsync(
        string id, string name, string status, string plan, int maxUsers, int maxCustomPersonas, CancellationToken ct)
    {
        // Uses built-in _id_ unique index
        var tenants = await TenantsAsync(ct);
        return await tenants.FindOneAndUpdateAsync<Tenant>(
            x => x.Id == id,
            Builders<Tenant>.Update
                .Set(x => x.Name, name)
                .Set(x => x.Status, status)
                .Set(x => x.Plan, plan)
                .Set(x => x.MaxUsers, maxUsers)
                .Set(x => x.MaxCustomPersonas, maxCustomPersonas)
                .Set(x => x.UpdatedAtUtc, UtcNow),
            ReturnUpdated<Tenant>(),
            ct);
    }

    /// <summary>
    /// Replaces the allowed packages. A withdrawn package is also switched off, so allowing it again does not
    /// reopen it by itself.
    /// </summary>
    public async Task<Tenant?> SetAllowedPackagesAsync(string id, IReadOnlyList<string> keys, CancellationToken ct)
    {
        // A pipeline update computes both lists from the stored document in one atomic step
        var allowed = new BsonDocument("$literal", new BsonArray(keys));
        var stillEnabled = new BsonDocument("$filter", new BsonDocument
        {
            { "input", $"${nameof(Tenant.EnabledPackageKeys)}" },
            { "cond", new BsonDocument("$in", new BsonArray { "$$this", allowed }) }
        });
        var update = Builders<Tenant>.Update.Pipeline(new EmptyPipelineDefinition<Tenant>()
            .AppendStage<Tenant, Tenant, Tenant>(new BsonDocument("$set", new BsonDocument
            {
                { nameof(Tenant.AllowedPackageKeys), allowed },
                { nameof(Tenant.EnabledPackageKeys), stillEnabled },
                { nameof(Tenant.UpdatedAtUtc), UtcNow }
            })));

        // Uses built-in _id_ unique index
        var tenants = await TenantsAsync(ct);
        return await tenants.FindOneAndUpdateAsync<Tenant>(x => x.Id == id, update, ReturnUpdated<Tenant>(), ct);
    }

    /// <summary>Returns null if the package is not allowed for the tenant.</summary>
    public async Task<Tenant?> SetPackageEnabledAsync(string id, string key, bool enabled, CancellationToken ct)
    {
        var update = Builders<Tenant>.Update.Set(x => x.UpdatedAtUtc, UtcNow);
        update = enabled
            ? update.AddToSet(x => x.EnabledPackageKeys, key)
            : update.Pull(x => x.EnabledPackageKeys, key);

        // Uses built-in _id_ unique index
        var tenants = await TenantsAsync(ct);
        return await tenants.FindOneAndUpdateAsync<Tenant>(
            x => x.Id == id && x.AllowedPackageKeys.Contains(key), update, ReturnUpdated<Tenant>(), ct);
    }

    /// <summary>Only for a tenant that was just created and has no users or data yet.</summary>
    public async Task DeleteAsync(string id, CancellationToken ct)
    {
        // Uses built-in _id_ unique index
        var tenants = await TenantsAsync(ct);
        await tenants.DeleteOneAsync(x => x.Id == id, ct);
    }

    /// <summary>
    /// Serializes "count, then write" rules (MaxUsers, last manager, MaxCustomPersonas) per tenant with a short lease on the tenant
    /// document, because transactions are not available on a standalone MongoDB. Dispose to release.
    /// Returns null if the tenant does not exist; throws TenantBusyException if the lock stays taken.
    /// </summary>
    public async Task<IAsyncDisposable?> AcquireUserLockAsync(string tenantId, CancellationToken ct)
    {
        var tenants = await TenantsAsync(ct);
        var token = Guid.NewGuid().ToString("N");
        var deadline = _time.GetUtcNow() + LockWait;

        while (true)
        {
            var now = _time.GetUtcNow().UtcDateTime;
            var filter = Builders<Tenant>.Filter;

            // Uses built-in _id_ unique index
            var result = await tenants.UpdateOneAsync(
                filter.Eq(x => x.Id, tenantId) &
                (filter.Eq(x => x.UserLock, null) | filter.Lte(x => x.UserLock!.ExpiresAtUtc, now)),
                Builders<Tenant>.Update.Set(x => x.UserLock, new TenantUserLock
                {
                    Token = token,
                    ExpiresAtUtc = now + LockLease
                }),
                cancellationToken: ct);

            if (result.MatchedCount > 0)
            {
                return new UserLockLease(tenants, tenantId, token);
            }

            if (await GetAsync(tenantId, ct) == null)
            {
                return null;
            }

            if (_time.GetUtcNow() >= deadline)
            {
                throw new TenantBusyException();
            }

            await Task.Delay(Random.Shared.Next(25, 75), ct);
        }
    }

    // ================= PERSONA PACKAGES =================

    public async Task<PersonaPackage?> GetPackageAsync(string key, CancellationToken ct)
    {
        // Uses built-in _id_ unique index
        var packages = await PackagesAsync(ct);
        return await packages.Find(x => x.Id == key).FirstOrDefaultAsync(ct);
    }

    public async Task<List<PersonaPackage>> ListPackagesAsync(bool publishedOnly, CancellationToken ct)
    {
        // Uses ix_personaPackages_isPublished_updatedAtUtc_desc or ix_personaPackages_updatedAtUtc_desc
        var packages = await PackagesAsync(ct);
        var filter = publishedOnly
            ? Builders<PersonaPackage>.Filter.Eq(x => x.IsPublished, true)
            : FilterDefinition<PersonaPackage>.Empty;
        return await packages.Find(filter).SortByDescending(x => x.UpdatedAtUtc).ToListAsync(ct);
    }

    /// <summary>The published packages among the keys, by display name.</summary>
    public async Task<List<PersonaPackage>> ListPublishedAsync(IReadOnlyCollection<string> keys, CancellationToken ct)
    {
        // Uses built-in _id_ unique index
        var packages = await PackagesAsync(ct);
        var found = await packages.Find(x => keys.Contains(x.Id) && x.IsPublished).ToListAsync(ct);
        return found.OrderBy(x => x.DisplayName, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>How many of the distinct keys belong to a package, published or not.</summary>
    public async Task<long> CountExistingAsync(IReadOnlyCollection<string> keys, CancellationToken ct)
    {
        // Uses built-in _id_ unique index
        var packages = await PackagesAsync(ct);
        return await packages.CountDocumentsAsync(x => keys.Contains(x.Id), cancellationToken: ct);
    }

    /// <summary>Global personas per package key; keys without any are missing. Tenant personas never count.</summary>
    public async Task<Dictionary<string, int>> CountPersonasAsync(
        IReadOnlyCollection<string> keys, CancellationToken ct)
    {
        // Uses ix_personas_scope_labels_updatedAtUtc_desc
        var personas = (await _mongo.GetDatabaseAsync(ct))
            .GetCollection<PersonaCharacter>(_settings.PersonasCollectionName);
        var hasKey = new BsonDocument(nameof(PersonaCharacter.Labels), new BsonDocument("$in", new BsonArray(keys)));
        var counts = await personas.Aggregate()
            .Match(Builders<PersonaCharacter>.Filter.Eq(x => x.Scope, PersonaScope.Global) & hasKey)
            .Unwind(x => x.Labels)
            .Match(hasKey)
            .Group(new BsonDocument
            {
                { "_id", $"${nameof(PersonaCharacter.Labels)}" },
                { "Count", new BsonDocument("$sum", 1) }
            })
            .ToListAsync(ct);
        return counts.ToDictionary(x => x["_id"].AsString, x => x["Count"].ToInt32());
    }

    /// <summary>The given keys that belong to a published package.</summary>
    public async Task<List<string>> GetPublishedKeysAsync(IReadOnlyCollection<string> keys, CancellationToken ct)
    {
        if (keys.Count == 0)
        {
            return new List<string>();
        }

        // Uses built-in _id_ unique index
        var packages = await PackagesAsync(ct);
        return await packages.Find(x => keys.Contains(x.Id) && x.IsPublished).Project(x => x.Id).ToListAsync(ct);
    }

    /// <summary>Returns false when the package key already exists.</summary>
    public async Task<bool> TryInsertPackageAsync(PersonaPackage package, CancellationToken ct)
    {
        var packages = await PackagesAsync(ct);
        try
        {
            await packages.InsertOneAsync(package, cancellationToken: ct);
            return true;
        }
        catch (MongoWriteException ex) when (ex.IsDuplicateKey())
        {
            return false;
        }
    }

    /// <summary>Changes everything but the key. Returns null if the package does not exist.</summary>
    public Task<PersonaPackage?> UpdatePackageAsync(
        string key,
        string displayName,
        string description,
        string category,
        bool isDefaultIncluded,
        CancellationToken ct) =>
        UpdatePackageAsync(key, Builders<PersonaPackage>.Update
            .Set(x => x.DisplayName, displayName)
            .Set(x => x.Description, description)
            .Set(x => x.Category, category)
            .Set(x => x.IsDefaultIncluded, isDefaultIncluded), ct);

    public Task<PersonaPackage?> SetPublishedAsync(string key, bool published, CancellationToken ct) =>
        UpdatePackageAsync(key, Builders<PersonaPackage>.Update.Set(x => x.IsPublished, published), ct);

    private async Task<PersonaPackage?> UpdatePackageAsync(
        string key, UpdateDefinition<PersonaPackage> update, CancellationToken ct)
    {
        // Uses built-in _id_ unique index
        var packages = await PackagesAsync(ct);
        return await packages.FindOneAndUpdateAsync<PersonaPackage>(
            x => x.Id == key, update.Set(x => x.UpdatedAtUtc, UtcNow), ReturnUpdated<PersonaPackage>(), ct);
    }

    private DateTime UtcNow => _time.GetUtcNow().UtcDateTime;

    private static FindOneAndUpdateOptions<T> ReturnUpdated<T>() => new() { ReturnDocument = ReturnDocument.After };

    private async Task<IMongoCollection<Tenant>> TenantsAsync(CancellationToken ct) =>
        (await _mongo.GetDatabaseAsync(ct)).GetCollection<Tenant>(_settings.TenantsCollectionName);

    private async Task<IMongoCollection<PersonaPackage>> PackagesAsync(CancellationToken ct) =>
        (await _mongo.GetDatabaseAsync(ct)).GetCollection<PersonaPackage>(_settings.PersonaPackagesCollectionName);

    private sealed class UserLockLease(IMongoCollection<Tenant> tenants, string tenantId, string token) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            // Filtered by token so an expired lease never releases the next holder's lock
            await tenants.UpdateOneAsync(
                x => x.Id == tenantId && x.UserLock!.Token == token,
                Builders<Tenant>.Update.Unset(x => x.UserLock));
        }
    }
}
