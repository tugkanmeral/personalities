using Microsoft.Extensions.Configuration;
using MongoDB.Bson;
using MongoDB.Bson.Serialization;
using MongoDB.Driver;
using Personalities.Api.Configuration;
using Personalities.Api.Models;
using Xunit.Abstractions;

namespace Personalities.Api.Tests;

/// <summary>
/// Read-only guardrail for the "MongoDB Index-First" rule in AGENTS.md.
/// Runs <c>explain</c> (queryPlanner verbosity, nothing is executed or written) against the configured database
/// for every query shape issued by PersonaRepository, and asserts the winning plan walks the expected index
/// instead of doing a COLLSCAN or an in-memory SORT.
/// Filters and sorts are rendered from the same typed builders the repository uses, so field names cannot drift.
/// When a repository query changes or a new one is added, mirror its shape here.
/// </summary>
[Trait("Category", "MongoIndexes")]
public class MongoIndexUsageTests
{
    private const string PersonasUpdatedIndex = "ix_personas_updatedAtUtc_desc";
    private const string PersonasLabelsUpdatedIndex = "ix_personas_labels_updatedAtUtc_desc";
    private const string ChatUpdatedIndex = "ix_chatSessions_updatedAtUtc_desc";
    private const string ChatParticipantUpdatedIndex = "ix_chatSessions_participant_updatedAtUtc_desc";
    private const string IdIndex = "_id_";

    private readonly ITestOutputHelper _output;
    private readonly IMongoDatabase _db;
    private readonly MongoDbSettings _settings;

    public MongoIndexUsageTests(ITestOutputHelper output)
    {
        _output = output;

        var repoRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", ".."));
        var config = new ConfigurationBuilder()
            .AddJsonFile(Path.Combine(repoRoot, "backend", "appsettings.json"), optional: false)
            .Build();

        _settings = new MongoDbSettings();
        config.GetSection("MongoDbSettings").Bind(_settings);
        _db = new MongoClient(_settings.ConnectionString).GetDatabase(_settings.DatabaseName);
    }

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

    private static BsonDocument Render<T>(FilterDefinition<T> filter) =>
        filter.Render(new RenderArgs<T>(BsonSerializer.SerializerRegistry.GetSerializer<T>(), BsonSerializer.SerializerRegistry));

    private static BsonDocument Render<T>(SortDefinition<T> sort) =>
        sort.Render(new RenderArgs<T>(BsonSerializer.SerializerRegistry.GetSerializer<T>(), BsonSerializer.SerializerRegistry));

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
        var explain = await _db.RunCommandAsync<BsonDocument>(new BsonDocument
        {
            { "explain", command },
            { "verbosity", "queryPlanner" }
        });

        var plan = new QueryPlan();
        CollectWinningPlans(explain, plan, insideWinningPlan: false);

        _output.WriteLine(description);
        _output.WriteLine($"  stages: {string.Join(" > ", plan.Stages)}");
        _output.WriteLine($"  indexes: {(plan.IndexNames.Count == 0 ? "-" : string.Join(", ", plan.IndexNames))}");
        return plan;
    }

    /// <summary>
    /// Walks an explain document (classic or SBE, find or aggregate; sharded or not) and collects every
    /// plan stage and index name found under a "winningPlan", ignoring "rejectedPlans".
    /// </summary>
    private static void CollectWinningPlans(BsonValue node, QueryPlan plan, bool insideWinningPlan)
    {
        if (node is BsonArray array)
        {
            foreach (var item in array)
            {
                CollectWinningPlans(item, plan, insideWinningPlan);
            }
            return;
        }

        if (node is not BsonDocument doc)
        {
            return;
        }

        if (insideWinningPlan)
        {
            if (doc.TryGetValue("stage", out var stage) && stage.IsString) plan.Stages.Add(stage.AsString);
            if (doc.TryGetValue("indexName", out var index) && index.IsString) plan.IndexNames.Add(index.AsString);
        }

        foreach (var element in doc)
        {
            if (element.Name is "rejectedPlans" or "slotBasedPlan")
            {
                continue;
            }

            CollectWinningPlans(element.Value, plan, insideWinningPlan || element.Name == "winningPlan");
        }
    }

    private static void AssertIndexedWithoutSort(QueryPlan plan, string expectedIndex)
    {
        Assert.True(plan.Stages.Count > 0, "Explain output contained no winning plan stages.");
        Assert.DoesNotContain("COLLSCAN", plan.Stages);
        Assert.DoesNotContain("SORT", plan.Stages); // in-memory sort means the index does not provide the order
        Assert.Contains(expectedIndex, plan.IndexNames);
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

    private sealed class QueryPlan
    {
        public List<string> Stages { get; } = new();
        public List<string> IndexNames { get; } = new();
    }
}
