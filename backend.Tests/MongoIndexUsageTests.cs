using MongoDB.Bson;
using MongoDB.Driver;
using Personalities.Api.Auth;
using Personalities.Api.Configuration;
using Personalities.Api.Models;
using Personalities.Api.Repositories;
using Personalities.Api.Services;
using Personalities.Api.Tests.Infrastructure;
using Xunit.Abstractions;

namespace Personalities.Api.Tests;

/// <summary>
/// Guardrail for the "MongoDB Index-First" rule in AGENTS.md and for tenant isolation. Calls the repositories,
/// records the commands they send, and runs <c>explain</c> on exactly those commands: each must walk the expected
/// index without a COLLSCAN or an in-memory SORT, and must filter by tenant. Add new repository methods to Calls.
/// </summary>
[Trait("Category", "MongoIndexes")]
[Collection(ApiFixture.Name)]
public class MongoIndexUsageTests : IClassFixture<MongoIndexUsageTests.SampleData>
{
    private const string PersonasTenantIndex = "ix_personas_tenantId_updatedAtUtc_desc";
    private const string PersonasTenantLabelsIndex = "ix_personas_tenantId_labels_updatedAtUtc_desc";
    private const string PersonasScopeIndex = "ix_personas_scope_updatedAtUtc_desc";
    private const string PersonasScopeLabelsIndex = "ix_personas_scope_labels_updatedAtUtc_desc";
    private const string MemoriesIndex = "ix_personaMemories_tenantId_personaId_createdAtUtc_desc";
    private const string ChatOwnerIndex = "ix_chatSessions_tenantId_ownerUserId_updatedAtUtc_desc";
    private const string ChatOwnerParticipantIndex =
        "ix_chatSessions_tenantId_ownerUserId_participantPersonaIds_updatedAtUtc_desc";
    private const string ChatTenantIndex = "ix_chatSessions_tenantId_updatedAtUtc_desc";
    private const string ArenaTenantIndex = "ix_arenaSessions_tenantId_createdAtUtc_desc";
    private const string ArenaOwnerIndex = "ix_arenaSessions_tenantId_ownerUserId_createdAtUtc_desc";
    private const string UsersCreatedIndex = "ix_users_tenantId_createdAtUtc_desc";
    private const string UsersRoleIndex = "ix_users_tenantId_role";
    private const string IdIndex = "_id_";

    private const string Tenant = "explain-tenant-1";
    private const string Owner = "explain-owner-1";
    private const string Persona = "explain-persona-1";
    private const string Label = "explain-label-1";

    private static readonly TenantScope InTenant = new(Tenant, Owner, IsPlatformView: false, CanWritePersonas: true);
    private static readonly TenantScope Platform = new(SystemTenant.Id, Owner, IsPlatformView: true, CanWritePersonas: true);

    private readonly ITestOutputHelper _output;
    private readonly IMongoDatabase _db;
    private readonly MongoDbSettings _settings;
    private readonly CommandRecorder _recorder;
    private readonly PersonaRepository _personas;
    private readonly PersonaMemoryRepository _memories;
    private readonly ChatRepository _chats;
    private readonly PersonaDataInitializer _initializer;

    public MongoIndexUsageTests(ApiFixture api, SampleData sample, ITestOutputHelper output)
    {
        _output = output;
        _settings = api.Database.Settings;
        _db = api.Database.Db;
        _recorder = sample.Recorder;
        _memories = _recorder.Memories;
        _chats = _recorder.Chats;
        _personas = _recorder.Personas;
        _initializer = api.Factory.Get<IEnumerable<IMongoInitializer>>().OfType<PersonaDataInitializer>().Single();
    }

    /// <summary>
    /// Several tenants, owners and personas: on an empty collection different plans tie and the choice is arbitrary.
    /// </summary>
    public sealed class SampleData(ApiFixture api) : IAsyncLifetime
    {
        public CommandRecorder Recorder { get; } = new(api.Database, api.Factory.Get<PersonaCompilerService>());

        public async Task InitializeAsync()
        {
            string[] packages = [Label, "explain-label-2"];
            await api.Database.Packages.InsertManyAsync(packages.Select(key => new PersonaPackage { Id = key, IsPublished = true }));
            await api.Database.Tenants.InsertOneAsync(new Tenant
            {
                Id = Tenant, Slug = Tenant, AllowedPackageKeys = [.. packages], EnabledPackageKeys = [.. packages],
                MaxCustomPersonas = 1000
            });

            var personas = new List<PersonaCharacter>();
            var memories = new List<PersonaMemory>();
            var chats = new List<ChatSession>();
            var arena = new List<ArenaAskResponse>();
            for (var i = 0; i < 180; i++)
            {
                var tenant = $"explain-tenant-{i % 3}";
                var owner = $"explain-owner-{i / 3 % 3}";
                var persona = $"explain-persona-{i / 9 % 4}";
                var labels = new List<string> { $"explain-label-{i / 9 % 5}", "explain-label-all" };
                var time = DateTime.UtcNow.AddMinutes(-i);
                personas.Add(new PersonaCharacter
                {
                    Id = $"explain-own-{i}", Name = "Explain", Scope = PersonaScope.Tenant, TenantId = tenant, Labels = labels, UpdatedAtUtc = time
                });
                if (i % 3 == 0)
                {
                    personas.Add(new PersonaCharacter
                    {
                        Name = "Explain", Scope = PersonaScope.Global, Labels = labels, UpdatedAtUtc = time
                    });
                }

                memories.Add(new PersonaMemory
                {
                    Id = $"explain-{i}", TenantId = tenant, OwnerUserId = owner, PersonaId = persona, CreatedAtUtc = time
                });
                chats.Add(new ChatSession
                {
                    Id = $"explain-chat-{i}", TenantId = tenant, OwnerUserId = owner, ParticipantPersonaIds = [persona], UpdatedAtUtc = time
                });
                arena.Add(new ArenaAskResponse { TenantId = tenant, OwnerUserId = owner, CreatedAtUtc = time });
            }

            var (db, settings) = (api.Database.Db, api.Database.Settings);
            await db.GetCollection<PersonaCharacter>(settings.PersonasCollectionName).InsertManyAsync(personas);
            await db.GetCollection<PersonaMemory>(settings.PersonaMemoriesCollectionName).InsertManyAsync(memories);
            await db.GetCollection<ChatSession>(settings.ChatSessionsCollectionName).InsertManyAsync(chats);
            await db.GetCollection<ArenaAskResponse>(settings.ArenaHistoryCollectionName).InsertManyAsync(arena);
        }

        /// <summary>Other tests share the database; the global personas would show up in their lists.</summary>
        public Task DisposeAsync() => api.Database.Db
            .GetCollection<PersonaCharacter>(api.Database.Settings.PersonasCollectionName)
            .DeleteManyAsync(x => x.Name.StartsWith("Explain"));
    }

    // ================= INDEX DEFINITIONS =================

    [Fact]
    public async Task Indexes_AreExactlyTheDeclaredOnes()
    {
        async Task AssertIndexes(string collection, params string[] expected) =>
            Assert.Equal(expected.Append(IdIndex).Order(), (await ListIndexNamesAsync(collection)).Order());

        // Exact, because a leftover single-tenant index could be chosen and scan entries of all tenants
        await AssertIndexes(_settings.PersonasCollectionName,
            PersonasTenantIndex, PersonasTenantLabelsIndex, PersonasScopeIndex, PersonasScopeLabelsIndex);
        await AssertIndexes(_settings.PersonaMemoriesCollectionName, MemoriesIndex);
        await AssertIndexes(_settings.ChatSessionsCollectionName,
            ChatOwnerIndex, ChatOwnerParticipantIndex, ChatTenantIndex);
        await AssertIndexes(_settings.ArenaHistoryCollectionName, ArenaTenantIndex, ArenaOwnerIndex);
    }

    // ================= QUERIES =================

    /// <summary>What the repositories are asked to do, and the indexes each collection may use for it.</summary>
    private Dictionary<string, (Func<Task> Call, string[] Indexes)> Calls => new()
    {
        ["personas: list"] = (() => _personas.ListVisibleAsync(InTenant, withMemories: true),
            [PersonasTenantIndex, PersonasScopeLabelsIndex, MemoriesIndex]),
        ["personas: list by label"] = (() => _personas.ListVisibleAsync(InTenant, withMemories: true, Label),
            [PersonasTenantLabelsIndex, PersonasScopeLabelsIndex, MemoriesIndex]),
        ["personas: platform list"] = (() => _personas.ListVisibleAsync(Platform, withMemories: true),
            [PersonasTenantIndex, PersonasScopeIndex, MemoriesIndex]),
        ["personas: platform list by label"] = (() => _personas.ListVisibleAsync(Platform, withMemories: true, Label),
            [PersonasTenantLabelsIndex, PersonasScopeLabelsIndex, MemoriesIndex]),
        ["personas: demographics"] = (() => _personas.GetDemographicRowsAsync(InTenant, default),
            [PersonasTenantIndex, PersonasScopeLabelsIndex]),
        ["personas: platform demographics"] = (() => _personas.GetDemographicRowsAsync(Platform, default),
            [PersonasTenantIndex, PersonasScopeIndex]),
        ["personas: count"] = (() => _personas.CountVisibleAsync(InTenant, default),
            [PersonasTenantIndex, PersonasTenantLabelsIndex, PersonasScopeLabelsIndex]),
        ["personas: platform count"] = (() => _personas.CountVisibleAsync(Platform, default),
            [PersonasTenantIndex, PersonasTenantLabelsIndex, PersonasScopeIndex, PersonasScopeLabelsIndex]),
        ["personas: by ids"] = (() => _personas.GetVisibleByIdsAsync(InTenant, ["explain-own-1", "explain-own-4"], false, default),
            []),
        ["personas: create within the limit"] = (
            () => _personas.SaveAsync(InTenant, new PersonaInput { Name = "Explain" }, default),
            [PersonasTenantIndex, PersonasTenantLabelsIndex, MemoriesIndex]),
        ["personas: update"] = (
            () => _personas.SaveAsync(InTenant, new PersonaInput { Id = "explain-own-1", Name = "Explain" }, default),
            [PersonasTenantIndex, MemoriesIndex]),
        ["personas: delete"] = (() => _personas.DeleteAsync(InTenant, "explain-own-4", default),
            [PersonasTenantIndex, MemoriesIndex]),
        ["memories: learn, repeat and trim"] = (async () =>
            {
                for (var i = 0; i < 21; i++)
                {
                    await _memories.AddAsync(InTenant, "explain-persona-new", new PersonaMemoryFact { Fact = $"Fact {i}" });
                }

                await _memories.AddAsync(InTenant, "explain-persona-new",
                    new PersonaMemoryFact { Fact = "Fact 20", IsConfidential = true });
            },
            [MemoriesIndex]),
        ["memories: delete"] = (() => _memories.DeleteAsync(InTenant, Persona, "explain-none", false, default), [MemoriesIndex]),
        ["memories: delete for a persona"] = (
            () => _memories.DeleteForPersonaAsync([Tenant, "explain-tenant-2"], "explain-persona-3", default), [MemoriesIndex]),
        ["chats: list"] = (() => _chats.ListSessionSummariesAsync(InTenant, null, default), [ChatOwnerIndex]),
        ["chats: list by persona"] = (() => _chats.ListSessionSummariesAsync(InTenant, Persona, default), [ChatOwnerParticipantIndex]),
        ["chats: recent others"] = (() => _chats.GetRecentOtherSessionsAsync(InTenant, Persona, "none", 3, default),
            [ChatOwnerParticipantIndex]),
        ["chats: load, page, save and delete"] = (async () =>
            {
                var session = await _chats.GetSessionAsync(InTenant, "explain-chat-4", default);
                await _chats.GetSessionPaginatedAsync(InTenant, session!.Id, 10, default);
                await _chats.GetMessagesPageAsync(InTenant, session.Id, 10, 5, "some-message", default);
                Assert.Equal(ChatSaveResult.Saved, await _chats.SaveSessionAsync(InTenant, session));
                session.Revision = 77;
                Assert.Equal(ChatSaveResult.Conflict, await _chats.SaveSessionAsync(InTenant, session));
                Assert.True(await _chats.DeleteSessionAsync(InTenant, session.Id, default));
            },
            // For _id plus tenant and owner the planner may prefer an owner index, which is just as bounded
            [ChatOwnerIndex, ChatOwnerParticipantIndex, ChatTenantIndex]),
        ["chats: token rows"] = (() => _chats.GetTokenRowsAsync(Tenant, default), [ChatTenantIndex]),
        ["arena: count"] = (() => _chats.CountArenaSessionsAsync(Tenant, default), [ArenaTenantIndex, ArenaOwnerIndex]),
        ["tenants: list"] = (() => _recorder.Tenants.ListAsync(default), ["ix_tenants_createdAtUtc_desc"]),
        ["users: list"] = (() => _recorder.Users.ListTenantUsersAsync(Tenant, default), [UsersCreatedIndex]),
        ["users: one of the tenant"] = (() => _recorder.Users.GetTenantUserAsync(Tenant, Owner, default),
            [UsersCreatedIndex, UsersRoleIndex]),
        ["users: active per tenant"] = (
            () => _recorder.Users.CountActiveUsersAsync([Tenant, "explain-tenant-2"], default), [UsersCreatedIndex, UsersRoleIndex]),
        ["packages: list"] = (() => _recorder.Tenants.ListPackagesAsync(publishedOnly: false, default),
            ["ix_personaPackages_updatedAtUtc_desc"]),
        ["packages: published among keys"] = (() => _recorder.Tenants.ListPublishedAsync([Label, "explain-label-2"], default),
            ["ix_personaPackages_isPublished_updatedAtUtc_desc"]),
        ["packages: existing keys"] = (() => _recorder.Tenants.CountExistingAsync([Label, "none"], default), []),
        ["packages: persona counts"] = (() => _recorder.Tenants.CountPersonasAsync([Label, "explain-label-2"], default),
            [PersonasScopeLabelsIndex])
    };

    public static TheoryData<string> CallNames =>
    [
        "personas: list", "personas: list by label", "personas: platform list", "personas: platform list by label",
        "personas: demographics", "personas: platform demographics", "personas: count", "personas: platform count",
        "personas: by ids", "personas: create within the limit", "personas: update", "personas: delete",
        "memories: learn, repeat and trim", "memories: delete", "memories: delete for a persona",
        "chats: list", "chats: list by persona", "chats: recent others", "chats: load, page, save and delete",
        "chats: token rows", "arena: count", "tenants: list", "users: list", "users: one of the tenant",
        "users: active per tenant", "packages: list", "packages: published among keys", "packages: existing keys",
        "packages: persona counts"
    ];

    [Theory]
    [MemberData(nameof(CallNames))]
    public async Task RepositoryCall_UsesItsIndexes_AndFiltersByTenant(string name)
    {
        var (call, indexes) = Calls[name];
        var commands = await RecordQueriesAsync(call);

        Assert.NotEmpty(commands);
        foreach (var (collection, filter, plan) in commands)
        {
            AssertIndexed(plan, indexes);
            AssertFiltersByTenant(collection, filter, ownerRequired: name != "chats: token rows");
        }
    }

    /// <summary>The seed check, the marker lookups and the search for documents that are not migrated yet.</summary>
    [Fact]
    public async Task Startup_ScansNoTenantCollection()
    {
        await _db.GetCollection<BsonDocument>(_settings.MigrationsCollectionName).DeleteManyAsync(new BsonDocument());

        var commands = await RecordQueriesAsync(() => _initializer.InitializeAsync(_recorder.Db, default));

        Assert.Contains(commands, c => c.Collection == _settings.PersonasCollectionName && c.Filter.Contains("Scope"));
        Assert.All(commands.Where(c => c.Collection != _settings.UsersCollectionName), c => AssertIndexed(c.Plan,
        [
            PersonasScopeIndex, PersonasScopeLabelsIndex, ChatOwnerIndex, ChatOwnerParticipantIndex, ChatTenantIndex,
            ArenaTenantIndex, ArenaOwnerIndex
        ]));
    }

    [Fact]
    public async Task UnindexedQuery_IsReportedAsCollectionScan()
    {
        // Guards the recorder and the plan walker against silently passing
        var command = Assert.Single(await RecordQueriesAsync(() => _recorder.Db
            .GetCollection<PersonaCharacter>(_settings.PersonasCollectionName).Find(x => x.Name == "Explain").ToListAsync()));

        Assert.Contains("COLLSCAN", command.Plan.Stages);
    }

    // ================= HELPERS =================

    private async Task<IEnumerable<string>> ListIndexNamesAsync(string collection) =>
        (await _db.GetCollection<BsonDocument>(collection).Indexes.List().ToListAsync()).Select(i => i["name"].AsString);

    /// <summary>Collection, filter and plan of every query, update and delete the action sends.</summary>
    private async Task<List<(string Collection, BsonDocument Filter, QueryPlan Plan)>> RecordQueriesAsync(Func<Task> action)
    {
        var queries = new List<(string, BsonDocument, QueryPlan)>();
        foreach (var command in await _recorder.RecordAsync(action))
        {
            var (name, collection) = (command.GetElement(0).Name, command[0].AsString);
            if (name == "insert")
            {
                continue;
            }

            foreach (var field in new[] { "lsid", "txnNumber", "$db", "$clusterTime", "$readPreference" })
            {
                command.Remove(field);
            }

            var filter = name switch
            {
                "aggregate" => command["pipeline"][0]["$match"],
                "update" => Assert.Single(command["updates"].AsBsonArray)["q"],
                "delete" => Assert.Single(command["deletes"].AsBsonArray)["q"],
                "distinct" => command["query"],
                _ => command.GetValue("filter", new BsonDocument())
            };
            var plan = await MongoExplain.RunAsync(_db, command);
            _output.WriteLine($"{name} {collection} {filter}");
            _output.WriteLine($"  {string.Join(" > ", plan.Stages)} [{string.Join(", ", plan.IndexNames)}]");
            queries.Add((collection, filter.AsBsonDocument, plan));
        }

        return queries;
    }

    private static void AssertIndexed(QueryPlan plan, string[] indexes)
    {
        Assert.NotEmpty(plan.Stages);
        Assert.DoesNotContain("COLLSCAN", plan.Stages);
        Assert.DoesNotContain("SORT", plan.Stages); // the index does not provide the order

        // The _id fast paths and a collection that does not exist yet (EOF) name no index
        Assert.True(plan.IndexNames.Count > 0 || plan.Stages.Any(s => s is "EOF" or "IDHACK" || s.StartsWith("EXPRESS")));
        Assert.All(plan.IndexNames, name => Assert.Contains(name, indexes.Append(IdIndex)));
    }

    private void AssertFiltersByTenant(string collection, BsonDocument filter, bool ownerRequired)
    {
        if (collection == _settings.PersonasCollectionName)
        {
            // By id the repository checks the loaded document
            Assert.True(filter.Contains("_id") || filter.Contains("TenantId") || filter.GetValue("Scope", "") == "global",
                $"Reads personas of all tenants: {filter}");
        }
        else if (collection == _settings.PersonaMemoriesCollectionName ||
                 collection == _settings.ArenaHistoryCollectionName ||
                 collection == _settings.UsersCollectionName)
        {
            Assert.Contains("TenantId", filter.Names);
        }
        else if (collection == _settings.ChatSessionsCollectionName)
        {
            Assert.Contains("TenantId", filter.Names);
            Assert.True(!ownerRequired || filter.Contains("OwnerUserId"), $"Reads chats of all users: {filter}");
        }
    }
}
