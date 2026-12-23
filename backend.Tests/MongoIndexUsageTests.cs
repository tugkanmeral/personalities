using MongoDB.Bson;
using MongoDB.Driver;
using Personalities.Api.Configuration;
using Personalities.Api.Models;
using Personalities.Api.Tests.Infrastructure;
using Xunit.Abstractions;
using static Personalities.Api.Tests.Infrastructure.MongoExplain;

namespace Personalities.Api.Tests;

/// <summary>
/// Read-only guardrail for the "MongoDB Index-First" rule in AGENTS.md.
/// Runs <c>explain</c> (queryPlanner verbosity, nothing is executed or written) against a PersonalitiesTest_ database
/// for every query shape issued by PersonaRepository, and asserts the winning plan walks the expected index
/// instead of doing a COLLSCAN or an in-memory SORT.
/// Filters and sorts are rendered from the same typed builders the repository uses, so field names cannot drift.
/// When a repository query changes or a new one is added, mirror its shape here.
/// </summary>
[Trait("Category", "MongoIndexes")]
[Collection(ApiFixture.Name)]
public class MongoIndexUsageTests : IAsyncLifetime
{
    private const string PersonasUpdatedIndex = "ix_personas_updatedAtUtc_desc";
    private const string PersonasLabelsUpdatedIndex = "ix_personas_labels_updatedAtUtc_desc";
    private const string ChatUpdatedIndex = "ix_chatSessions_updatedAtUtc_desc";
    private const string ChatParticipantUpdatedIndex = "ix_chatSessions_participant_updatedAtUtc_desc";
    private const string IdIndex = "_id_";

    private readonly ITestOutputHelper _output;
    private readonly IMongoDatabase _db;
    private readonly MongoDbSettings _settings;
    private readonly ApiFixture _api;

    public MongoIndexUsageTests(ApiFixture api, ITestOutputHelper output)
    {
        _output = output;
        _api = api;
        _settings = api.Database.Settings;
        _db = api.Database.Db;
    }

    /// <summary>PersonaRepository creates its indexes on first use.</summary>
    public async Task InitializeAsync()
    {
        var god = await _api.LoginGodAsync();
        ApiAssert.Ok(await _api.Client.GetAsync("/api/personas", god.AccessToken));
    }

    public Task DisposeAsync() => Task.CompletedTask;

    // ================= INDEX DEFINITIONS =================

    [Fact]
    public async Task Indexes_DeclaredInEnsureIndexesAsync_ExistInDatabase()
    {
        var personaIndexes = await ListIndexNamesAsync(_settings.PersonasCollectionName);
        var chatIndexes = await ListIndexNamesAsync(_settings.ChatSessionsCollectionName);

        _output.WriteLine($"Personas indexes: {string.Join(", ", personaIndexes)}");
        _output.WriteLine($"ChatSessions indexes: {string.Join(", ", chatIndexes)}");

        const string hint = "Start the backend once so PersonaRepository.EnsureIndexesAsync creates it.";
        Assert.True(personaIndexes.Contains(PersonasUpdatedIndex), $"Missing {PersonasUpdatedIndex}. {hint}");
        Assert.True(personaIndexes.Contains(PersonasLabelsUpdatedIndex), $"Missing {PersonasLabelsUpdatedIndex}. {hint}");
        Assert.True(chatIndexes.Contains(ChatUpdatedIndex), $"Missing {ChatUpdatedIndex}. {hint}");
        Assert.True(chatIndexes.Contains(ChatParticipantUpdatedIndex), $"Missing {ChatParticipantUpdatedIndex}. {hint}");
    }

    // ================= PERSONAS =================

    [Fact]
    public async Task Personas_ListSortedByUpdatedAt_UsesUpdatedAtIndex()
    {
        // GetAllAsync, GetPersonaDemographicRowsAsync
        var plan = await ExplainFindAsync(
            _settings.PersonasCollectionName,
            Render(FilterDefinition<PersonaCharacter>.Empty),
            sort: Render(Builders<PersonaCharacter>.Sort.Descending(x => x.UpdatedAtUtc)));

        AssertIndexedWithoutSort(plan, PersonasUpdatedIndex);
    }

    [Fact]
    public async Task Personas_ByLabelSortedByUpdatedAt_UsesCompoundIndex()
    {
        // GetAllAsync(label)
        var plan = await ExplainFindAsync(
            _settings.PersonasCollectionName,
            Render(Builders<PersonaCharacter>.Filter.AnyEq(x => x.Labels, "explain-probe-label")),
            sort: Render(Builders<PersonaCharacter>.Sort.Descending(x => x.UpdatedAtUtc)));

        AssertIndexedWithoutSort(plan, PersonasLabelsUpdatedIndex);
    }

    [Fact]
    public async Task Personas_EmptinessCheck_UsesUpdatedAtIndex()
    {
        // EnsureStorageReadyAsync seed check: sort + limit 1 + _id projection
        var plan = await ExplainFindAsync(
            _settings.PersonasCollectionName,
            Render(FilterDefinition<PersonaCharacter>.Empty),
            sort: Render(Builders<PersonaCharacter>.Sort.Descending(x => x.UpdatedAtUtc)),
            limit: 1,
            projection: new BsonDocument("_id", 1));

        AssertIndexedWithoutSort(plan, PersonasUpdatedIndex);
    }

    [Fact]
    public async Task Personas_GetById_UsesIdIndex()
    {
        // GetByIdAsync, UpsertAsync, SavePersonaDirectAsync, DeleteAsync
        var plan = await ExplainFindAsync(
            _settings.PersonasCollectionName,
            Render(Builders<PersonaCharacter>.Filter.Eq(x => x.Id, "explain-probe-id")));

        AssertIdLookup(plan);
    }

    [Fact]
    public async Task Personas_GetByIds_UsesIdIndex()
    {
        // GetByIdsAsync
        var plan = await ExplainFindAsync(
            _settings.PersonasCollectionName,
            Render(Builders<PersonaCharacter>.Filter.In(x => x.Id, new[] { "explain-probe-a", "explain-probe-b" })));

        AssertIdLookup(plan);
    }

    // ================= CHAT SESSIONS =================

    [Fact]
    public async Task ChatSessions_ListSortedByUpdatedAt_UsesUpdatedAtIndex()
    {
        // GetChatSessionsAsync() without personaId
        var plan = await ExplainFindAsync(
            _settings.ChatSessionsCollectionName,
            Render(FilterDefinition<ChatSession>.Empty),
            sort: Render(Builders<ChatSession>.Sort.Descending(x => x.UpdatedAtUtc)));

        AssertIndexedWithoutSort(plan, ChatUpdatedIndex);
    }

    [Fact]
    public async Task ChatSessions_ByParticipantSortedByUpdatedAt_UsesCompoundIndex()
    {
        // GetChatSessionsAsync(personaId), GetRecentOtherChatSessionsAsync (with limit)
        var plan = await ExplainFindAsync(
            _settings.ChatSessionsCollectionName,
            Render(Builders<ChatSession>.Filter.AnyEq(x => x.ParticipantPersonaIds, "explain-probe-persona")),
            sort: Render(Builders<ChatSession>.Sort.Descending(x => x.UpdatedAtUtc)),
            limit: 7);

        AssertIndexedWithoutSort(plan, ChatParticipantUpdatedIndex);
    }

    [Fact]
    public async Task ChatSessions_SummaryAggregate_UsesUpdatedAtIndex()
    {
        // GetChatSessionsSummaryAsync() without personaId, GetChatSessionTokenRowsAsync
        var plan = await ExplainAggregateAsync(_settings.ChatSessionsCollectionName, new[]
        {
            new BsonDocument("$match", Render(FilterDefinition<ChatSession>.Empty)),
            new BsonDocument("$sort", Render(Builders<ChatSession>.Sort.Descending(x => x.UpdatedAtUtc))),
            new BsonDocument("$project", new BsonDocument("Messages", 0))
        });

        AssertIndexedWithoutSort(plan, ChatUpdatedIndex);
    }

    [Fact]
    public async Task ChatSessions_SummaryAggregateByParticipant_UsesCompoundIndex()
    {
        // GetChatSessionsSummaryAsync(personaId)
        var plan = await ExplainAggregateAsync(_settings.ChatSessionsCollectionName, new[]
        {
            new BsonDocument("$match", Render(Builders<ChatSession>.Filter.AnyEq(x => x.ParticipantPersonaIds, "explain-probe-persona"))),
            new BsonDocument("$sort", Render(Builders<ChatSession>.Sort.Descending(x => x.UpdatedAtUtc))),
            new BsonDocument("$project", new BsonDocument("Messages", 0))
        });

        AssertIndexedWithoutSort(plan, ChatParticipantUpdatedIndex);
    }

    [Fact]
    public async Task ChatSessions_GetById_UsesIdIndex()
    {
        // GetChatSessionByIdAsync, SaveChatSessionAsync, DeleteChatSessionAsync
        var plan = await ExplainFindAsync(
            _settings.ChatSessionsCollectionName,
            Render(Builders<ChatSession>.Filter.Eq(x => x.Id, "explain-probe-id")));

        AssertIdLookup(plan);
    }

    [Fact]
    public async Task ChatSessions_PaginatedAggregateById_UsesIdIndex()
    {
        // GetChatSessionPaginatedAsync, GetChatMessagesPageAsync
        var plan = await ExplainAggregateAsync(_settings.ChatSessionsCollectionName, new[]
        {
            new BsonDocument("$match", Render(Builders<ChatSession>.Filter.Eq(x => x.Id, "explain-probe-id"))),
            new BsonDocument("$addFields", new BsonDocument("Messages",
                new BsonDocument("$slice", new BsonArray { new BsonDocument("$ifNull", new BsonArray { "$Messages", new BsonArray() }), -10 })))
        });

        AssertIdLookup(plan);
    }

    // ================= SCHEMA MIGRATIONS =================

    [Fact]
    public async Task MemoryFactsBackfill_IsCollectionScan_SoItMustRunOnlyOnce()
    {
        // Documents why PersonaRepository wraps this query in RunOnceAsync, and proves this test class
        // detects a COLLSCAN (guards the plan walker against silently passing).
        var plan = await ExplainFindAsync(
            _settings.ChatSessionsCollectionName,
            Render(Builders<ChatSession>.Filter.Exists(x => x.MemoryFacts, false)));

        Assert.Contains("COLLSCAN", plan.Stages);
    }

    [Fact]
    public async Task SchemaMigrations_MarkerLookup_UsesIdIndex()
    {
        // PersonaRepository.RunOnceAsync marker check
        var plan = await ExplainFindAsync(
            _settings.MigrationsCollectionName,
            new BsonDocument("_id", "explain-probe-migration"),
            limit: 1);

        AssertIdLookup(plan);
    }

    // ================= HELPERS =================

    private async Task<HashSet<string>> ListIndexNamesAsync(string collection)
    {
        var indexes = await (await _db.GetCollection<BsonDocument>(collection).Indexes.ListAsync()).ToListAsync();
        return indexes.Select(i => i["name"].AsString).ToHashSet();
    }

    private Task<QueryPlan> ExplainFindAsync(
        string collection,
        BsonDocument filter,
        BsonDocument? sort = null,
        int? limit = null,
        BsonDocument? projection = null)
    {
        var find = new BsonDocument { { "find", collection }, { "filter", filter } };
        if (sort != null) find.Add("sort", sort);
        if (limit.HasValue) find.Add("limit", limit.Value);
        if (projection != null) find.Add("projection", projection);

        return ExplainAsync(find, $"find {collection} {filter.ToJson()} sort {sort?.ToJson() ?? "-"}");
    }

    private Task<QueryPlan> ExplainAggregateAsync(string collection, IEnumerable<BsonDocument> pipeline)
    {
        var stages = new BsonArray(pipeline);
        var aggregate = new BsonDocument
        {
            { "aggregate", collection },
            { "pipeline", stages },
            { "cursor", new BsonDocument() }
        };

        return ExplainAsync(aggregate, $"aggregate {collection} {stages.ToJson()}");
    }

    private async Task<QueryPlan> ExplainAsync(BsonDocument command, string description)
    {
        var plan = await MongoExplain.RunAsync(_db, command);

        _output.WriteLine(description);
        _output.WriteLine($"  stages: {string.Join(" > ", plan.Stages)}");
        _output.WriteLine($"  indexes: {(plan.IndexNames.Count == 0 ? "-" : string.Join(", ", plan.IndexNames))}");
        return plan;
    }

    private static void AssertIdLookup(QueryPlan plan)
    {
        Assert.True(plan.Stages.Count > 0, "Explain output contained no winning plan stages.");
        Assert.DoesNotContain("COLLSCAN", plan.Stages);

        // EOF: collection does not exist yet. IDHACK / EXPRESS_IXSCAN: dedicated _id fast paths (no indexName field).
        var usesIdFastPath = plan.Stages.Any(s => s is "EOF" or "IDHACK" or "EXPRESS_IXSCAN");
        Assert.True(usesIdFastPath || plan.IndexNames.Contains(IdIndex),
            $"Expected an _id lookup, got stages [{string.Join(", ", plan.Stages)}] indexes [{string.Join(", ", plan.IndexNames)}].");
    }
}
