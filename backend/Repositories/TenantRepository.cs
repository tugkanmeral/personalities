using Microsoft.Extensions.Options;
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
