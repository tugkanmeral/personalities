using Microsoft.Extensions.Options;
using MongoDB.Driver;
using Personalities.Api.Auth;
using Personalities.Api.Configuration;
using Personalities.Api.Models;
using Personalities.Api.Services;

namespace Personalities.Api.Repositories;

public enum PersonaWriteStatus
{
    Ok,
    NotFound,
    ReadOnly,
    LimitReached
}

/// <summary>Persona is set when a create, update or clone succeeded.</summary>
public sealed record PersonaWriteResult(PersonaWriteStatus Status, PersonaCharacter? Persona = null);

/// <summary>
/// Global and tenant personas. A persona leaves this class only through PresentAsync, which enforces visibility
/// and removes what the caller's tenant must not see.
/// </summary>
public class PersonaRepository
{
    private readonly MongoContext _mongo;
    private readonly MongoDbSettings _settings;
    private readonly PersonaCompilerService _compiler;
    private readonly TenantRepository _tenants;
    private readonly PersonaMemoryRepository _memories;

    public PersonaRepository(
        MongoContext mongo,
        IOptions<MongoDbSettings> settings,
        PersonaCompilerService compiler,
        TenantRepository tenants,
        PersonaMemoryRepository memories)
    {
        _mongo = mongo;
        _settings = settings.Value;
        _compiler = compiler;
        _tenants = tenants;
        _memories = memories;
    }

    /// <summary>
    /// Raised after any persona create/update/delete so read-model caches can invalidate. The argument is the
    /// tenant id, or null when a global persona changed.
    /// </summary>
    public event Action<string?>? PersonasChanged;

    // ================= READS =================

    /// <summary>All personas the caller can see, most recently updated first, with the tenant's memories.</summary>
    public async Task<List<PersonaCharacter>> ListVisibleAsync(
        TenantScope scope, string? label = null, CancellationToken ct = default)
    {
        var view = await GetViewAsync(scope, ct);
        var personas = await QueryVisibleAsync(view, label, projection: null, ct);
        return await PresentAsync(view, personas, withMemories: true, ct);
    }

    /// <summary>Null when the persona does not exist or is not visible; callers must not distinguish the two.</summary>
    public async Task<PersonaCharacter?> GetVisibleAsync(TenantScope scope, string id, CancellationToken ct) =>
        (await GetVisibleByIdsAsync(scope, new[] { id }, withMemories: true, ct)).FirstOrDefault();

    /// <summary>The visible personas among the ids, distinct and in request order. Others are left out.</summary>
    public async Task<List<PersonaCharacter>> GetVisibleByIdsAsync(
        TenantScope scope, IReadOnlyCollection<string> ids, bool withMemories, CancellationToken ct)
    {
        // Uses built-in _id_ unique index
        var personas = await PersonasAsync(ct);
        var found = await personas.Find(x => ids.Contains(x.Id)).ToListAsync(ct);
        var visible = await PresentAsync(await GetViewAsync(scope, ct), found, withMemories, ct);

        var byId = visible.ToDictionary(x => x.Id);
        return ids.Distinct().Where(byId.ContainsKey).Select(id => byId[id]).ToList();
    }

    public async Task<long> CountVisibleAsync(TenantScope scope, CancellationToken ct)
    {
        var view = await GetViewAsync(scope, ct);
        var personas = await PersonasAsync(ct);
        var counts = await Task.WhenAll(VisibleFilters(view, labelKey: null)
            .Select(query => personas.CountDocumentsAsync(query.Filter, cancellationToken: ct)));
        return counts.Sum();
    }

    /// <summary>
    /// Reads a minimal demographic projection of every visible persona (Name, Emoji, Labels, Age, Gender); never
    /// transfers prompts or psychology payloads. Intended to be called through DashboardService, which caches it.
    /// </summary>
    public async Task<List<PersonaDemographicRow>> GetDemographicRowsAsync(TenantScope scope, CancellationToken ct)
    {
        var projection = Builders<PersonaCharacter>.Projection
            .Include(x => x.Scope)
            .Include(x => x.TenantId)
            .Include(x => x.Name)
            .Include(x => x.AvatarEmoji)
            .Include(x => x.Labels)
            .Include(x => x.Demographics.Age)
            .Include(x => x.Demographics.Gender)
            .Include(x => x.UpdatedAtUtc);

        var view = await GetViewAsync(scope, ct);
        var personas = await QueryVisibleAsync(view, label: null, projection, ct);
        return (await PresentAsync(view, personas, withMemories: false, ct)).Select(ToDemographicRow).ToList();
    }

    private static PersonaDemographicRow ToDemographicRow(PersonaCharacter p) => new()
    {
        Id = p.Id,
        Name = p.Name,
        AvatarEmoji = p.AvatarEmoji,
        Labels = p.Labels,
        Age = p.Demographics?.Age ?? 0,
        Gender = string.IsNullOrWhiteSpace(p.Demographics?.Gender) ? "Unspecified" : p.Demographics.Gender.Trim()
    };

    // ================= WRITES =================

    /// <summary>
    /// Creates a persona (empty id) or updates a visible, writable one. An unknown id is NotFound rather than
    /// created: answering differently for a taken id would reveal personas of other tenants.
    /// </summary>
    public async Task<PersonaWriteResult> SaveAsync(TenantScope scope, PersonaInput input, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(input.Id))
        {
            return scope.CanWritePersonas
                ? await CreateAsync(scope, input, sourcePersonaId: null, ct)
                : new PersonaWriteResult(PersonaWriteStatus.ReadOnly);
        }

        var view = await GetViewAsync(scope, ct);
        var (status, persona) = await FindWritableAsync(view, input.Id, ct);
        if (persona == null)
        {
            return new PersonaWriteResult(status);
        }

        input.ApplyTo(persona);
        _compiler.CompilePersona(persona);

        var personas = await PersonasAsync(ct);
        try
        {
            // No upsert: a persona deleted meanwhile must not come back
            var result = await personas.ReplaceOneAsync(Stored(persona), persona, cancellationToken: ct);
            return result.MatchedCount > 0
                ? await PresentWrittenAsync(view, persona, ct)
                : new PersonaWriteResult(PersonaWriteStatus.NotFound);
        }
        finally
        {
            PersonasChanged?.Invoke(persona.TenantId);
        }
    }

    /// <summary>
    /// Copies a visible persona into the caller's tenant (into the global set in platform view). Labels are not
    /// copied, so no package key travels along, and neither are memories.
    /// </summary>
    public async Task<PersonaWriteResult> CloneAsync(TenantScope scope, string id, CancellationToken ct)
    {
        var source = (await GetVisibleByIdsAsync(scope, new[] { id }, withMemories: false, ct)).FirstOrDefault();
        return source == null
            ? new PersonaWriteResult(PersonaWriteStatus.NotFound)
            : await CreateAsync(scope, PersonaInput.CopyOf(source), source.Id, ct);
    }

    public async Task<PersonaWriteResult> DeleteAsync(TenantScope scope, string id, CancellationToken ct)
    {
        var (status, persona) = await FindWritableAsync(await GetViewAsync(scope, ct), id, ct);
        if (persona == null)
        {
            return new PersonaWriteResult(status);
        }

        var personas = await PersonasAsync(ct);
        try
        {
            var result = await personas.DeleteOneAsync(Stored(persona), ct);
            if (result.DeletedCount == 0)
            {
                return new PersonaWriteResult(PersonaWriteStatus.NotFound);
            }
        }
        finally
        {
            PersonasChanged?.Invoke(persona.TenantId);
        }

        // Every tenant may have memories of a global persona
        var tenantIds = persona.TenantId != null
            ? new List<string> { persona.TenantId }
            : (await _tenants.ListAsync(ct)).Select(t => t.Id).ToList();
        await _memories.DeleteForPersonaAsync(tenantIds, persona.Id, ct);
        return new PersonaWriteResult(PersonaWriteStatus.Ok);
    }

    private async Task<PersonaWriteResult> CreateAsync(
        TenantScope scope, PersonaInput input, string? sourcePersonaId, CancellationToken ct)
    {
        var persona = new PersonaCharacter
        {
            Scope = scope.IsPlatformView ? PersonaScope.Global : PersonaScope.Tenant,
            TenantId = scope.IsPlatformView ? null : scope.TenantId,
            CreatedByUserId = scope.UserId,
            SourceTemplatePersonaId = sourcePersonaId
        };
        input.ApplyTo(persona);
        _compiler.CompilePersona(persona);

        var status = await InsertWithinLimitAsync(persona, ct);
        return status == PersonaWriteStatus.Ok
            ? await PresentWrittenAsync(await GetViewAsync(scope, ct), persona, ct)
            : new PersonaWriteResult(status);
    }

    private async Task<PersonaWriteStatus> InsertWithinLimitAsync(PersonaCharacter persona, CancellationToken ct)
    {
        var personas = await PersonasAsync(ct);
        var limit = 0;
        if (persona.TenantId != null)
        {
            if (await _tenants.GetAsync(persona.TenantId, ct) is not { } tenant)
            {
                return PersonaWriteStatus.NotFound;
            }

            limit = tenant.MaxCustomPersonas;
        }

        // Counting and inserting must not interleave with another create in the same tenant
        await using var tenantLock = limit > 0 ? await _tenants.AcquireUserLockAsync(persona.TenantId!, ct) : null;
        if (limit > 0)
        {
            // Uses ix_personas_tenantId_updatedAtUtc_desc
            var count = await personas.CountDocumentsAsync(x => x.TenantId == persona.TenantId, cancellationToken: ct);
            if (count >= limit)
            {
                return PersonaWriteStatus.LimitReached;
            }
        }

        try
        {
            await personas.InsertOneAsync(persona, cancellationToken: ct);
            return PersonaWriteStatus.Ok;
        }
        finally
        {
            PersonasChanged?.Invoke(persona.TenantId);
        }
    }

    /// <summary>The stored document, or NotFound (missing or not visible) / ReadOnly.</summary>
    private async Task<(PersonaWriteStatus Status, PersonaCharacter? Persona)> FindWritableAsync(
        PersonaView view, string id, CancellationToken ct)
    {
        // Uses built-in _id_ unique index
        var personas = await PersonasAsync(ct);
        var persona = await personas.Find(x => x.Id == id).FirstOrDefaultAsync(ct);
        if (persona == null || !view.CanSee(persona))
        {
            return (PersonaWriteStatus.NotFound, null);
        }

        return view.CanWrite(persona) ? (PersonaWriteStatus.Ok, persona) : (PersonaWriteStatus.ReadOnly, null);
    }

    /// <summary>Matches the document only while it still belongs to the same owner. Uses built-in _id_ unique index.</summary>
    private static FilterDefinition<PersonaCharacter> Stored(PersonaCharacter persona) =>
        Builders<PersonaCharacter>.Filter.Where(x =>
            x.Id == persona.Id && x.Scope == persona.Scope && x.TenantId == persona.TenantId);

    private async Task<PersonaWriteResult> PresentWrittenAsync(
        PersonaView view, PersonaCharacter persona, CancellationToken ct) =>
        new(PersonaWriteStatus.Ok, (await PresentAsync(view, new[] { persona }, withMemories: true, ct)).Single());

    // ================= VISIBILITY =================

    /// <summary>What a caller may see: the scope plus the package keys that are active for its tenant right now.</summary>
    private sealed record PersonaView(TenantScope Scope, IReadOnlyCollection<string> ActivePackageKeys)
    {
        public bool CanSee(PersonaCharacter p) => p.Scope switch
        {
            PersonaScope.Tenant => p.TenantId == Scope.TenantId,
            PersonaScope.Global => Scope.IsPlatformView ||
                                   p.Labels?.Any(l => ActivePackageKeys.Contains(l)) == true,
            _ => false
        };

        public bool CanWrite(PersonaCharacter p) => Scope.CanWritePersonas && p.Scope switch
        {
            PersonaScope.Tenant => p.TenantId == Scope.TenantId,
            PersonaScope.Global => Scope.IsPlatformView,
            _ => false
        };
    }

    /// <summary>Read on every call and never cached, so closing a package takes effect at once everywhere.</summary>
    private async Task<PersonaView> GetViewAsync(TenantScope scope, CancellationToken ct)
    {
        if (scope.IsPlatformView)
        {
            return new PersonaView(scope, Array.Empty<string>());
        }

        var tenant = await _tenants.GetAsync(scope.TenantId, ct);
        var keys = tenant == null
            ? new List<string>()
            : tenant.AllowedPackageKeys.Intersect(tenant.EnabledPackageKeys).ToList();
        return new PersonaView(scope, await _tenants.GetPublishedKeysAsync(keys, ct));
    }

    /// <summary>
    /// One indexed query for the tenant's own personas and one for the global ones; a single $or could not be
    /// sorted by an index. ServerSort is false where several labels match and only the merge can sort.
    /// </summary>
    private static List<(FilterDefinition<PersonaCharacter> Filter, bool ServerSort)> VisibleFilters(
        PersonaView view, string? labelKey)
    {
        var filter = Builders<PersonaCharacter>.Filter;
        var own = filter.Eq(x => x.TenantId, view.Scope.TenantId);
        var global = filter.Eq(x => x.Scope, PersonaScope.Global);
        var queries = new List<(FilterDefinition<PersonaCharacter>, bool)>();

        if (labelKey != null)
        {
            var hasLabel = filter.AnyEq(x => x.Labels, labelKey);
            queries.Add((own & hasLabel, true)); // ix_personas_tenantId_labels_updatedAtUtc_desc
            if (view.Scope.IsPlatformView || view.ActivePackageKeys.Contains(labelKey))
            {
                queries.Add((global & hasLabel, true)); // ix_personas_scope_labels_updatedAtUtc_desc
            }

            return queries;
        }

        queries.Add((own, true)); // ix_personas_tenantId_updatedAtUtc_desc
        if (view.Scope.IsPlatformView)
        {
            queries.Add((global, true)); // ix_personas_scope_updatedAtUtc_desc
        }
        else if (view.ActivePackageKeys.Count > 0)
        {
            // ix_personas_scope_labels_updatedAtUtc_desc
            queries.Add((global & filter.AnyIn(x => x.Labels, view.ActivePackageKeys), false));
        }

        return queries;
    }

    private async Task<List<PersonaCharacter>> QueryVisibleAsync(
        PersonaView view, string? label, ProjectionDefinition<PersonaCharacter>? projection, CancellationToken ct)
    {
        var labelKey = PersonaLabels.ToKey(label);
        if (labelKey == null && !string.IsNullOrWhiteSpace(label))
        {
            return new List<PersonaCharacter>(); // no stored label can match
        }

        var personas = await PersonasAsync(ct);
        var results = await Task.WhenAll(VisibleFilters(view, labelKey).Select(query =>
        {
            var find = personas.Find(query.Filter);
            if (query.ServerSort)
            {
                find = find.SortByDescending(x => x.UpdatedAtUtc);
            }

            return (projection == null ? find : find.Project<PersonaCharacter>(projection)).ToListAsync(ct);
        }));

        return results
            .SelectMany(x => x)
            .DistinctBy(x => x.Id)
            .OrderByDescending(x => x.UpdatedAtUtc)
            .ToList();
    }

    /// <summary>
    /// Drops what the caller cannot see and fills the per-caller fields. Works on freshly loaded objects only;
    /// personas are never cached or shared between requests.
    /// </summary>
    private async Task<List<PersonaCharacter>> PresentAsync(
        PersonaView view, IEnumerable<PersonaCharacter> personas, bool withMemories, CancellationToken ct)
    {
        var visible = personas.Where(view.CanSee).ToList();
        var facts = withMemories
            ? await _memories.GetForPersonasAsync(view.Scope, visible.Select(p => p.Id).ToList(), ct)
            : null;

        foreach (var persona in visible)
        {
            persona.Labels ??= new List<string>();
            if (persona.Scope == PersonaScope.Global && !view.Scope.IsPlatformView)
            {
                // Other labels would reveal unpublished packages or packages sold to other customers
                persona.Labels = persona.Labels.Where(l => view.ActivePackageKeys.Contains(l)).ToList();
            }

            persona.IsReadOnly = !view.CanWrite(persona);
            persona.MemoryFacts = facts?[persona.Id].ToList() ?? new List<PersonaMemoryFact>();
        }

        return visible;
    }

    private async Task<IMongoCollection<PersonaCharacter>> PersonasAsync(CancellationToken ct) =>
        (await _mongo.GetDatabaseAsync(ct)).GetCollection<PersonaCharacter>(_settings.PersonasCollectionName);
}
