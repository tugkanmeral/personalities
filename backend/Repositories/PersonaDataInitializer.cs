using System.Globalization;
using Microsoft.Extensions.Options;
using MongoDB.Bson;
using MongoDB.Bson.Serialization;
using MongoDB.Driver;
using Personalities.Api.Auth;
using Personalities.Api.Configuration;
using Personalities.Api.Models;
using Personalities.Api.Services;

namespace Personalities.Api.Repositories;

/// <summary>
/// Indexes, the one-time move of single-tenant data into the multi-tenant model, and the initial personas. Runs
/// after AuthDataInitializer, which creates the system tenant and god. Every step only touches documents that
/// are not migrated yet and uses fixed ids, so it can be interrupted at any point or run on two hosts at once.
/// </summary>
public class PersonaDataInitializer : IMongoInitializer
{
    /// <summary>Package of the seed personas; migrated personas without a label join it too.</summary>
    private const string StarterPackKey = "starter-pack";

    private readonly MongoDbSettings _settings;
    private readonly PersonaCompilerService _compiler;
    private readonly string _contentRootPath;
    private readonly ILogger<PersonaDataInitializer> _logger;

    public PersonaDataInitializer(
        IOptions<MongoDbSettings> settings,
        PersonaCompilerService compiler,
        IWebHostEnvironment env,
        ILogger<PersonaDataInitializer> logger)
    {
        _settings = settings.Value;
        _compiler = compiler;
        _contentRootPath = env.ContentRootPath;
        _logger = logger;
    }

    public int Order => 20;

    public async Task InitializeAsync(IMongoDatabase db, CancellationToken ct)
    {
        var needsSeeds = await DecideSeedingAsync(db, ct); // before anything below changes the personas
        await EnsureIndexesAsync(db, ct);
        await RunOnceAsync(db, "2026-12-multitenant-v1", () => MigratePersonasAsync(db, ct), ct);
        await RunOnceAsync(db, "2026-12-multitenant-v1-sessions", () => MigrateSessionsAsync(db, ct), ct);
        if (needsSeeds)
        {
            await RunOnceAsync(db, "2026-12-seed-personas-v1", () => SeedPersonasAsync(db, ct), ct);
        }

        await RunOnceAsync(db, "2026-12-drop-legacy-indexes", () => DropLegacyIndexesAsync(db, ct), ct);
    }

    /// <summary>
    /// Runs a one-time step and records it by key in the migrations collection, so expensive unindexable
    /// maintenance queries never repeat on later startups. A step returning false is tried again next time.
    /// </summary>
    private async Task RunOnceAsync(IMongoDatabase db, string id, Func<Task<bool>> step, CancellationToken ct)
    {
        // Uses built-in _id_ unique index
        var markers = db.GetCollection<BsonDocument>(_settings.MigrationsCollectionName);
        if (await markers.Find(new BsonDocument("_id", id)).Limit(1).AnyAsync(ct) || !await step())
        {
            return;
        }

        try
        {
            await markers.InsertOneAsync(
                new BsonDocument { { "_id", id }, { "AppliedAtUtc", DateTime.UtcNow } }, cancellationToken: ct);
            _logger.LogInformation("Applied one-time MongoDB migration '{MigrationId}'.", id);
        }
        catch (MongoWriteException ex) when (ex.IsDuplicateKey())
        {
            // Another instance finished the same step at the same moment
        }
    }

    // ================= INDEXES =================

    /// <summary>ESR (Equality, Sort, Range); every one starts with the tenant or the scope.</summary>
    private async Task EnsureIndexesAsync(IMongoDatabase db, CancellationToken ct)
    {
        var personaKeys = Builders<PersonaCharacter>.IndexKeys;
        await db.GetCollection<PersonaCharacter>(_settings.PersonasCollectionName).Indexes.CreateManyAsync(new[]
        {
            new CreateIndexModel<PersonaCharacter>(
                personaKeys.Ascending(x => x.TenantId).Descending(x => x.UpdatedAtUtc),
                new CreateIndexOptions { Name = "ix_personas_tenantId_updatedAtUtc_desc" }),
            new CreateIndexModel<PersonaCharacter>(
                personaKeys.Ascending(x => x.TenantId).Ascending(x => x.Labels).Descending(x => x.UpdatedAtUtc),
                new CreateIndexOptions { Name = "ix_personas_tenantId_labels_updatedAtUtc_desc" }),
            new CreateIndexModel<PersonaCharacter>(
                personaKeys.Ascending(x => x.Scope).Descending(x => x.UpdatedAtUtc),
                new CreateIndexOptions { Name = "ix_personas_scope_updatedAtUtc_desc" }),
            new CreateIndexModel<PersonaCharacter>(
                personaKeys.Ascending(x => x.Scope).Ascending(x => x.Labels).Descending(x => x.UpdatedAtUtc),
                new CreateIndexOptions { Name = "ix_personas_scope_labels_updatedAtUtc_desc" })
        }, ct);

        var memoryKeys = Builders<PersonaMemory>.IndexKeys;
        await db.GetCollection<PersonaMemory>(_settings.PersonaMemoriesCollectionName).Indexes.CreateOneAsync(
            new CreateIndexModel<PersonaMemory>(
                memoryKeys.Ascending(x => x.TenantId).Ascending(x => x.PersonaId).Descending(x => x.CreatedAtUtc),
                new CreateIndexOptions { Name = "ix_personaMemories_tenantId_personaId_createdAtUtc_desc" }),
            cancellationToken: ct);

        var chatKeys = Builders<ChatSession>.IndexKeys;
        await db.GetCollection<ChatSession>(_settings.ChatSessionsCollectionName).Indexes.CreateManyAsync(new[]
        {
            new CreateIndexModel<ChatSession>(
                chatKeys.Ascending(x => x.TenantId).Ascending(x => x.OwnerUserId).Descending(x => x.UpdatedAtUtc),
                new CreateIndexOptions { Name = "ix_chatSessions_tenantId_ownerUserId_updatedAtUtc_desc" }),
            new CreateIndexModel<ChatSession>(
                chatKeys
                    .Ascending(x => x.TenantId)
                    .Ascending(x => x.OwnerUserId)
                    .Ascending(x => x.ParticipantPersonaIds)
                    .Descending(x => x.UpdatedAtUtc),
                new CreateIndexOptions
                {
                    Name = "ix_chatSessions_tenantId_ownerUserId_participantPersonaIds_updatedAtUtc_desc"
                }),
            new CreateIndexModel<ChatSession>(
                chatKeys.Ascending(x => x.TenantId).Descending(x => x.UpdatedAtUtc),
                new CreateIndexOptions { Name = "ix_chatSessions_tenantId_updatedAtUtc_desc" })
        }, ct);

        var arenaKeys = Builders<ArenaAskResponse>.IndexKeys;
        await db.GetCollection<ArenaAskResponse>(_settings.ArenaHistoryCollectionName).Indexes.CreateManyAsync(new[]
        {
            new CreateIndexModel<ArenaAskResponse>(
                arenaKeys.Ascending(x => x.TenantId).Descending(x => x.CreatedAtUtc),
                new CreateIndexOptions { Name = "ix_arenaSessions_tenantId_createdAtUtc_desc" }),
            new CreateIndexModel<ArenaAskResponse>(
                arenaKeys.Ascending(x => x.TenantId).Ascending(x => x.OwnerUserId).Descending(x => x.CreatedAtUtc),
                new CreateIndexOptions { Name = "ix_arenaSessions_tenantId_ownerUserId_createdAtUtc_desc" })
        }, ct);
    }

    /// <summary>The single-tenant indexes would let the planner scan entries of all tenants.</summary>
    private async Task<bool> DropLegacyIndexesAsync(IMongoDatabase db, CancellationToken ct)
    {
        foreach (var (collectionName, legacyNames) in new[]
                 {
                     (_settings.PersonasCollectionName,
                         new[] { "ix_personas_updatedAtUtc_desc", "ix_personas_labels_updatedAtUtc_desc" }),
                     (_settings.ChatSessionsCollectionName,
                         new[] { "ix_chatSessions_updatedAtUtc_desc", "ix_chatSessions_participant_updatedAtUtc_desc" }),
                     (_settings.ArenaHistoryCollectionName,
                         new[] { "ix_arenaSessions_createdAtUtc_desc" })
                 })
        {
            var indexes = db.GetCollection<BsonDocument>(collectionName).Indexes;
            var existing = (await (await indexes.ListAsync(ct)).ToListAsync(ct)).Select(i => i["name"].AsString);
            foreach (var name in existing.Intersect(legacyNames).ToList())
            {
                try
                {
                    await indexes.DropOneAsync(name, ct);
                }
                catch (MongoCommandException ex) when (ex.CodeName == "IndexNotFound")
                {
                    // Another instance dropped it at the same moment
                }
            }
        }

        return true;
    }

    // ================= MIGRATION: PERSONAS, MEMORIES, PACKAGES =================

    /// <summary>
    /// Existing personas become global, their embedded memories move to the platform tenant's vault, and every
    /// label becomes a published package. Works on raw documents because the model no longer has these fields.
    /// </summary>
    private async Task<bool> MigratePersonasAsync(IMongoDatabase db, CancellationToken ct)
    {
        var personas = db.GetCollection<BsonDocument>(_settings.PersonasCollectionName);
        var memories = db.GetCollection<PersonaMemory>(_settings.PersonaMemoriesCollectionName);
        var notMigrated = Builders<BsonDocument>.Filter.Exists("Scope", false);

        // Uses ix_personas_scope_updatedAtUtc_desc (a missing field is indexed as null)
        using var cursor = await personas.Find(notMigrated).ToCursorAsync(ct);
        while (await cursor.MoveNextAsync(ct))
        {
            foreach (var document in cursor.Current)
            {
                List<string> labels;
                List<PersonaMemory> facts;
                try
                {
                    // Also proves that the document is readable: a broken one must not become visible
                    var persona = BsonSerializer.Deserialize<PersonaCharacter>(document);
                    labels = PersonaLabels.Normalize(persona.Labels);
                    facts = ReadEmbeddedFacts(persona, document);
                }
                catch (Exception ex)
                {
                    _logger.LogError("Persona {PersonaId} is malformed and stays hidden ({ExceptionType}).",
                        document["_id"], ex.GetType().Name);
                    continue;
                }

                // Memories first: once the persona has a scope, it is not looked at again
                foreach (var fact in facts)
                {
                    await InsertIfAbsentAsync(memories, fact, ct);
                }

                // Uses built-in _id_ unique index
                await personas.UpdateOneAsync(
                    Builders<BsonDocument>.Filter.Eq("_id", document["_id"]) & notMigrated,
                    Builders<BsonDocument>.Update
                        .Set("Scope", PersonaScope.Global)
                        .Set("TenantId", BsonNull.Value)
                        .Set("CreatedByUserId", BsonNull.Value)
                        .Set("SourceTemplatePersonaId", BsonNull.Value)
                        .Set("Labels", labels.Count > 0 ? labels : new List<string> { StarterPackKey })
                        .Unset("MemoryFacts"),
                    cancellationToken: ct);
            }
        }

        // Read back from the database, so labels migrated by an interrupted earlier run are included.
        // Uses ix_personas_scope_labels_updatedAtUtc_desc
        var known = SeedPackages.LoadFromFile(_contentRootPath).ToDictionary(p => p.Id);
        var keys = await db.GetCollection<PersonaCharacter>(_settings.PersonasCollectionName)
            .DistinctManyAsync(x => x.Labels, x => x.Scope == PersonaScope.Global, cancellationToken: ct);
        foreach (var key in await keys.ToListAsync(ct))
        {
            await InsertIfAbsentAsync(
                db.GetCollection<PersonaPackage>(_settings.PersonaPackagesCollectionName),
                known.GetValueOrDefault(key) ?? new PersonaPackage
                {
                    Id = key,
                    DisplayName = CultureInfo.InvariantCulture.TextInfo.ToTitleCase(key.Replace('-', ' ')),
                    IsPublished = true
                },
                ct);
        }

        return true;
    }

    private List<PersonaMemory> ReadEmbeddedFacts(PersonaCharacter persona, BsonDocument document)
    {
        var facts = new List<PersonaMemory>();
        if (!document.TryGetValue("MemoryFacts", out var embedded) || embedded is not BsonArray items)
        {
            return facts;
        }

        foreach (var item in items)
        {
            try
            {
                var fact = BsonSerializer.Deserialize<PersonaMemoryFact>(item.AsBsonDocument);
                if (string.IsNullOrWhiteSpace(fact.Fact))
                {
                    continue;
                }

                facts.Add(new PersonaMemory
                {
                    Id = PersonaMemoryRepository.FactId(SystemTenant.Id, persona.Id, fact.Fact),
                    TenantId = SystemTenant.Id,
                    OwnerUserId = null, // unknown, so only memories:manage can delete it
                    PersonaId = persona.Id,
                    PersonaName = persona.Name,
                    Fact = fact.Fact.Trim(),
                    IsConfidential = fact.IsConfidential,
                    SourceMode = fact.SourceMode,
                    SourceContextLabel = fact.SourceContextLabel,
                    SourceSessionId = fact.SourceSessionId,
                    CreatedAtUtc = fact.CreatedAtUtc
                });
            }
            catch (Exception ex)
            {
                _logger.LogWarning("Skipped a malformed memory of persona {PersonaId} ({ExceptionType}).",
                    persona.Id, ex.GetType().Name);
            }
        }

        // Of two equal facts the first one is stored; it must be the confidential one
        return facts.OrderByDescending(f => f.IsConfidential).ToList();
    }

    // ================= MIGRATION: CHAT AND ARENA SESSIONS =================

    /// <summary>
    /// Existing sessions go to god in the platform tenant. Without a god user nobody could own them, so the step
    /// stays open; until then they are visible to nobody.
    /// </summary>
    private async Task<bool> MigrateSessionsAsync(IMongoDatabase db, CancellationToken ct)
    {
        // Uses ix_users_role
        var god = await db.GetCollection<AppUser>(_settings.UsersCollectionName)
            .Find(x => x.Role == Roles.God)
            .SortBy(x => x.CreatedAtUtc)
            .FirstOrDefaultAsync(ct);
        if (god == null)
        {
            _logger.LogWarning(
                "Existing chat and arena sessions are not migrated yet because no god user exists to own them. " +
                "Create one through BootstrapGodSettings and restart.");
            return false;
        }

        // Use the indexes starting with TenantId (a missing field is indexed as null)
        var notMigrated = Builders<BsonDocument>.Filter.Exists("TenantId", false);
        var ownedByGod = Builders<BsonDocument>.Update
            .Set("TenantId", SystemTenant.Id)
            .Set("OwnerUserId", god.Id);
        await db.GetCollection<BsonDocument>(_settings.ChatSessionsCollectionName)
            .UpdateManyAsync(notMigrated, ownedByGod.Set("Revision", 0L), cancellationToken: ct);
        await db.GetCollection<BsonDocument>(_settings.ArenaHistoryCollectionName)
            .UpdateManyAsync(notMigrated, ownedByGod, cancellationToken: ct);
        return true;
    }

    // ================= SEEDS =================

    /// <summary>
    /// Only a database without any persona gets the seeds. The first answer is recorded and stays: an interrupted
    /// seeding is completed later, and a seed deleted before the upgrade is not brought back.
    /// </summary>
    private async Task<bool> DecideSeedingAsync(IMongoDatabase db, CancellationToken ct)
    {
        // Both queries use the built-in _id_ unique index
        var markers = db.GetCollection<BsonDocument>(_settings.MigrationsCollectionName);
        var byId = new BsonDocument("_id", "2026-12-seed-decision");
        var decision = await markers.Find(byId).FirstOrDefaultAsync(ct);
        if (decision == null)
        {
            var hasPersonas = await db.GetCollection<BsonDocument>(_settings.PersonasCollectionName)
                .Find(new BsonDocument()).Sort(new BsonDocument("_id", 1)).Limit(1).AnyAsync(ct);
            await InsertIfAbsentAsync(
                markers, new BsonDocument(byId) { { "NeedsSeeds", !hasPersonas }, { "AppliedAtUtc", DateTime.UtcNow } }, ct);

            // Another instance may have been first; its answer counts
            decision = await markers.Find(byId).FirstAsync(ct);
        }

        return decision["NeedsSeeds"].AsBoolean;
    }

    /// <summary>Runs once, so personas deleted later stay deleted.</summary>
    private async Task<bool> SeedPersonasAsync(IMongoDatabase db, CancellationToken ct)
    {
        var personas = db.GetCollection<PersonaCharacter>(_settings.PersonasCollectionName);
        var seeds = SeedPersonas.LoadFromFile(_contentRootPath, _compiler);

        foreach (var package in SeedPackages.LoadFromFile(_contentRootPath))
        {
            await InsertIfAbsentAsync(
                db.GetCollection<PersonaPackage>(_settings.PersonaPackagesCollectionName), package, ct);
        }

        foreach (var seed in seeds)
        {
            seed.Scope = PersonaScope.Global;
            seed.Labels = PersonaLabels.Normalize(seed.Labels);
            await InsertIfAbsentAsync(personas, seed, ct);
        }

        _logger.LogInformation("Seeded {Count} initial personas.", seeds.Count);
        return true;
    }

    private static async Task InsertIfAbsentAsync<T>(IMongoCollection<T> collection, T document, CancellationToken ct)
    {
        try
        {
            await collection.InsertOneAsync(document, cancellationToken: ct);
        }
        catch (MongoWriteException ex) when (ex.IsDuplicateKey())
        {
            // Inserted by an earlier, interrupted run or by another instance
        }
    }
}
