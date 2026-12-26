using MongoDB.Bson;
using MongoDB.Bson.Serialization;
using MongoDB.Driver;

namespace Personalities.Api.Tests.Infrastructure;

public sealed class QueryPlan
{
    public List<string> Stages { get; } = new();
    public List<string> IndexNames { get; } = new();
}

/// <summary>Runs explain (queryPlanner verbosity, nothing is executed) and reads the winning plan.</summary>
public static class MongoExplain
{
    public static BsonDocument Render<T>(FilterDefinition<T> filter) =>
        filter.Render(new RenderArgs<T>(BsonSerializer.SerializerRegistry.GetSerializer<T>(), BsonSerializer.SerializerRegistry));

    public static BsonDocument Render<T>(SortDefinition<T> sort) =>
        sort.Render(new RenderArgs<T>(BsonSerializer.SerializerRegistry.GetSerializer<T>(), BsonSerializer.SerializerRegistry));

    public static async Task<QueryPlan> RunAsync(IMongoDatabase db, BsonDocument command)
    {
        var explain = await db.RunCommandAsync<BsonDocument>(new BsonDocument
        {
            { "explain", command },
            { "verbosity", "queryPlanner" }
        });

        var plan = new QueryPlan();
        CollectWinningPlans(explain, plan, insideWinningPlan: false);
        return plan;
    }

    public static void AssertIndexedWithoutSort(QueryPlan plan, params string[] acceptedIndexes)
    {
        Assert.True(plan.Stages.Count > 0, "Explain output contained no winning plan stages.");
        Assert.DoesNotContain("COLLSCAN", plan.Stages);
        Assert.DoesNotContain("SORT", plan.Stages); // in-memory sort means the index does not provide the order
        Assert.NotEmpty(plan.IndexNames);
        Assert.All(plan.IndexNames, name => Assert.Contains(name, acceptedIndexes));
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
}
