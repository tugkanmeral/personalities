using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using MongoDB.Driver;
using Personalities.Api.Auth;
using Personalities.Api.Configuration;
using Personalities.Api.Models;

namespace Personalities.Api.Repositories;

public enum MemoryDeleteResult
{
    Ok,
    NotFound,
    Forbidden
}

/// <summary>
/// What personas remember, one vault per tenant and persona. Facts never cross tenants, also not for a global
/// persona that several tenants use.
/// </summary>
public class PersonaMemoryRepository
{
    private const int MaxFactsPerPersona = 20;

    private readonly MongoContext _mongo;
    private readonly MongoDbSettings _settings;

    public PersonaMemoryRepository(MongoContext mongo, IOptions<MongoDbSettings> settings)
    {
        _mongo = mongo;
        _settings = settings.Value;
    }

    /// <summary>The same fact always gets the same id, so storing it twice at once cannot create a duplicate.</summary>
    public static string FactId(string tenantId, string personaId, string fact)
    {
        var bytes = Encoding.UTF8.GetBytes($"{tenantId}\n{personaId}\n{fact.Trim().ToUpperInvariant()}");
        return Convert.ToHexStringLower(SHA256.HashData(bytes))[..32];
    }

    /// <summary>The tenant's facts per persona id, oldest first.</summary>
    public async Task<ILookup<string, PersonaMemoryFact>> GetForPersonasAsync(
        TenantScope scope, IReadOnlyCollection<string> personaIds, CancellationToken ct)
    {
        var facts = new List<PersonaMemory>();
        if (personaIds.Count > 0)
        {
            // Uses ix_personaMemories_tenantId_personaId_createdAtUtc_desc
            var memories = await MemoriesAsync(ct);
            facts = await memories
                .Find(x => x.TenantId == scope.TenantId && personaIds.Contains(x.PersonaId))
                .ToListAsync(ct);
        }

        return facts
            .OrderBy(x => x.CreatedAtUtc)
            .ThenBy(x => x.Id, StringComparer.Ordinal)
            .ToLookup(x => x.PersonaId, x => x.ToFact(scope.UserId));
    }

    /// <summary>
    /// Stores a fact for the caller's tenant and returns it, or the already stored equivalent (ignoring case).
    /// Tenant and owner come from the scope, never from the candidate. Not cancellable: the LLM reply is paid for.
    /// </summary>
    public async Task<PersonaMemoryFact?> AddAsync(TenantScope scope, string personaId, PersonaMemoryFact candidate)
    {
        if (string.IsNullOrWhiteSpace(candidate.Fact))
        {
            return null;
        }

        var memory = new PersonaMemory
        {
            Id = FactId(scope.TenantId, personaId, candidate.Fact),
            TenantId = scope.TenantId,
            OwnerUserId = scope.UserId,
            PersonaId = personaId,
            PersonaName = candidate.PersonaName,
            Fact = candidate.Fact.Trim(),
            IsConfidential = candidate.IsConfidential,
            SourceMode = candidate.SourceMode,
            SourceContextLabel = candidate.SourceContextLabel,
            SourceSessionId = candidate.SourceSessionId,
            CreatedAtUtc = candidate.CreatedAtUtc
        };

        var memories = await MemoriesAsync(CancellationToken.None);
        try
        {
            await memories.InsertOneAsync(memory);
        }
        catch (MongoWriteException ex) when (ex.IsDuplicateKey())
        {
            // Uses built-in _id_ unique index
            if (memory.IsConfidential)
            {
                await memories.UpdateOneAsync(
                    x => x.Id == memory.Id && x.TenantId == scope.TenantId && !x.IsConfidential,
                    Builders<PersonaMemory>.Update.Set(x => x.IsConfidential, true));
            }

            var stored = await memories
                .Find(x => x.Id == memory.Id && x.TenantId == scope.TenantId)
                .FirstOrDefaultAsync();
            return stored?.ToFact(scope.UserId);
        }

        await TrimAsync(memories, scope.TenantId, personaId);
        return memory.ToFact(scope.UserId);
    }

    /// <summary>
    /// Bounds the vault so prompts stay small: general facts go before confidential ones, then the oldest.
    /// The order is total, so parallel calls pick the same victims and never delete too many.
    /// </summary>
    private static async Task TrimAsync(IMongoCollection<PersonaMemory> memories, string tenantId, string personaId)
    {
        // Uses ix_personaMemories_tenantId_personaId_createdAtUtc_desc
        var stored = await memories.Find(x => x.TenantId == tenantId && x.PersonaId == personaId).ToListAsync();
        if (stored.Count <= MaxFactsPerPersona)
        {
            return;
        }

        var victims = stored
            .OrderBy(x => x.IsConfidential)
            .ThenBy(x => x.CreatedAtUtc)
            .ThenBy(x => x.Id, StringComparer.Ordinal)
            .Take(stored.Count - MaxFactsPerPersona)
            .Select(x => x.Id)
            .ToList();

        // Uses built-in _id_ unique index
        await memories.DeleteManyAsync(x => victims.Contains(x.Id) && x.TenantId == tenantId);
    }

    /// <summary>Without canManageAll only the caller's own facts can be deleted.</summary>
    public async Task<MemoryDeleteResult> DeleteAsync(
        TenantScope scope, string personaId, string factId, bool canManageAll, CancellationToken ct)
    {
        // Uses built-in _id_ unique index
        var memories = await MemoriesAsync(ct);
        var filter = Builders<PersonaMemory>.Filter;
        var inTenant = filter.Eq(x => x.Id, factId) &
                       filter.Eq(x => x.TenantId, scope.TenantId) &
                       filter.Eq(x => x.PersonaId, personaId);

        var deletable = canManageAll ? inTenant : inTenant & filter.Eq(x => x.OwnerUserId, scope.UserId);
        if ((await memories.DeleteOneAsync(deletable, ct)).DeletedCount > 0)
        {
            return MemoryDeleteResult.Ok;
        }

        return !canManageAll && await memories.Find(inTenant).AnyAsync(ct)
            ? MemoryDeleteResult.Forbidden
            : MemoryDeleteResult.NotFound;
    }

    /// <summary>Removes the vaults of a deleted persona. Tenant ids are required to keep the query on the index.</summary>
    public async Task DeleteForPersonaAsync(
        IReadOnlyCollection<string> tenantIds, string personaId, CancellationToken ct)
    {
        // Uses ix_personaMemories_tenantId_personaId_createdAtUtc_desc
        var memories = await MemoriesAsync(ct);
        await memories.DeleteManyAsync(x => tenantIds.Contains(x.TenantId) && x.PersonaId == personaId, ct);
    }

    private async Task<IMongoCollection<PersonaMemory>> MemoriesAsync(CancellationToken ct) =>
        (await _mongo.GetDatabaseAsync(ct)).GetCollection<PersonaMemory>(_settings.PersonaMemoriesCollectionName);
}
