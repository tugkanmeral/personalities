using System.Collections.Concurrent;
using System.Reflection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using MongoDB.Bson;
using MongoDB.Bson.Serialization;
using MongoDB.Driver;
using MongoDB.Driver.Core.Events;
using Personalities.Api.Repositories;
using Personalities.Api.Services;

namespace Personalities.Api.Tests.Infrastructure;

/// <summary>
/// Replaces the database handle of a running application, to simulate an outage or to watch its commands. Sets a
/// private field, because the product has no other use for such a switch.
/// </summary>
public static class MongoSwitch
{
    private static readonly FieldInfo Field =
        typeof(MongoContext).GetField("_database", BindingFlags.Instance | BindingFlags.NonPublic)
        ?? throw new InvalidOperationException("MongoContext._database was renamed; update MongoSwitch.");

    public static void Use(MongoContext context, IMongoDatabase database) => Field.SetValue(context, database);

    /// <summary>Returns the previous handle.</summary>
    public static IMongoDatabase Use(ApiFactory host, IMongoDatabase database)
    {
        var context = host.Get<MongoContext>();
        var previous = (IMongoDatabase?)Field.GetValue(context)
                       ?? throw new InvalidOperationException("Start the host first.");
        Use(context, database);
        return previous;
    }

    /// <summary>A database whose server does not answer; every command fails after the timeout.</summary>
    public static IMongoDatabase Unreachable(TimeSpan timeout)
    {
        var settings = MongoClientSettings.FromConnectionString(ApiFactory.UnreachableMongo);
        settings.ServerSelectionTimeout = timeout;
        return new MongoClient(settings).GetDatabase(TestDatabaseSettings.RequiredPrefix + "unreachable");
    }
}

/// <summary>
/// A second client on the test database that keeps the commands it sends and can run something in the moment
/// between a reply of the server and the code that waits for it. The repositories work on this client.
/// </summary>
public sealed class CommandRecorder
{
    private readonly ConcurrentQueue<BsonDocument> _commands = new();
    private Func<Task>? _afterRead;
    private string _collection = "";

    public IMongoDatabase Db { get; }
    public PersonaRepository Personas { get; }
    public PersonaMemoryRepository Memories { get; }
    public ChatRepository Chats { get; }
    public TenantRepository Tenants { get; }
    public AuthRepository Users { get; }

    public CommandRecorder(TestDatabase database, PersonaCompilerService compiler)
    {
        var settings = MongoClientSettings.FromConnectionString(database.Settings.ConnectionString);
        settings.ClusterConfigurator = cluster => cluster
            .Subscribe<CommandStartedEvent>(e =>
            {
                if (e.CommandName is "find" or "aggregate" or "update" or "delete" or "insert" or "distinct")
                {
                    // A copy, because the driver recycles the original
                    _commands.Enqueue(BsonSerializer.Deserialize<BsonDocument>(e.Command.ToBson()));
                }
            })
            .Subscribe<CommandSucceededEvent>(OnReply);
        Db = new MongoClient(settings).GetDatabase(database.Settings.DatabaseName);

        var options = Options.Create(database.Settings);
        var context = new MongoContext(options, [], TimeProvider.System, NullLogger<MongoContext>.Instance);
        MongoSwitch.Use(context, Db);
        Memories = new PersonaMemoryRepository(context, options);
        Chats = new ChatRepository(context, options);
        Tenants = new TenantRepository(context, options, TimeProvider.System);
        Users = new AuthRepository(context, Tenants, options, TimeProvider.System);
        Personas = new PersonaRepository(context, options, compiler, Tenants, Memories);
    }

    public async Task<IReadOnlyList<BsonDocument>> RecordAsync(Func<Task> action)
    {
        _commands.Clear();
        await action();
        return _commands.ToArray();
    }

    /// <summary>Runs the action once, after the next query on the collection got its data.</summary>
    public void AfterNextRead(string collection, Func<Task> action)
    {
        _collection = collection;
        _afterRead = action;
    }

    private void OnReply(CommandSucceededEvent e)
    {
        if (e.CommandName is "find" or "aggregate" &&
            e.Reply["cursor"]["ns"].AsString.EndsWith("." + _collection, StringComparison.Ordinal) &&
            Interlocked.Exchange(ref _afterRead, null) is { } action)
        {
            Task.Run(action).WaitAsync(TimeSpan.FromSeconds(20)).GetAwaiter().GetResult();
        }
    }
}
