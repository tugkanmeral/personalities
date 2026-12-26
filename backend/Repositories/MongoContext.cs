using Microsoft.Extensions.Options;
using MongoDB.Bson;
using MongoDB.Driver;
using Personalities.Api.Configuration;

namespace Personalities.Api.Repositories;

/// <summary>
/// Startup work (indexes, migrations, seeds) that must finish before the database is used. Implementations get
/// the database as an argument and must not inject MongoContext or a repository (DI cycle).
/// Must be idempotent: a failure makes the whole sequence run again on the next attempt.
/// </summary>
public interface IMongoInitializer
{
    int Order { get; }
    Task InitializeAsync(IMongoDatabase db, CancellationToken ct);
}

public class MongoUnavailableException : Exception
{
    public MongoUnavailableException() : base("MongoDB is unavailable.")
    {
    }
}

/// <summary>
/// Shared MongoDB connection. Connects and runs the initializers on first use; a failed attempt is retried
/// later instead of being remembered forever.
/// </summary>
public class MongoContext
{
    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(5);

    /// <summary>After a failure, callers fail immediately for this long instead of queueing up on timeouts.</summary>
    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(3);

    /// <summary>
    /// The network drops idle connections, and the driver does not retry multi-document updates and deletes on
    /// them. Measured against Atlas: up to 12 of 12 such commands failed after 25-50 s idle without this limit,
    /// none with it.
    /// </summary>
    private static readonly TimeSpan MaxConnectionIdleTime = TimeSpan.FromSeconds(10);

    private readonly MongoDbSettings _settings;
    private readonly IReadOnlyList<IMongoInitializer> _initializers;
    private readonly TimeProvider _time;
    private readonly ILogger<MongoContext> _logger;
    private readonly SemaphoreSlim _lock = new(1, 1);

    private MongoClient? _client;
    private DateTimeOffset _retryAt = DateTimeOffset.MinValue; // guarded by _lock
    private volatile IMongoDatabase? _database;

    public MongoContext(
        IOptions<MongoDbSettings> settings,
        IEnumerable<IMongoInitializer> initializers,
        TimeProvider time,
        ILogger<MongoContext> logger)
    {
        _settings = settings.Value;
        _initializers = initializers.OrderBy(i => i.Order).ToList();
        _time = time;
        _logger = logger;
    }

    public bool IsReady => _database != null;

    public async Task<IMongoDatabase> GetDatabaseAsync(CancellationToken ct = default)
    {
        if (_database is { } ready)
        {
            return ready;
        }

        await _lock.WaitAsync(ct);
        try
        {
            if (_database is { } alreadyReady)
            {
                return alreadyReady;
            }

            if (_time.GetUtcNow() < _retryAt)
            {
                throw new MongoUnavailableException();
            }

            try
            {
                var database = (_client ??= CreateClient()).GetDatabase(_settings.DatabaseName);
                try
                {
                    await InitializeAsync(database, ct);
                }
                catch (Exception ex) when (IsLostConnection(ex) && !ct.IsCancellationRequested)
                {
                    // The network may have dropped a pooled connection, and the driver does not retry ping or
                    // createIndexes. The initializers are idempotent, so start over once on a new connection.
                    _logger.LogInformation("Lost a MongoDB connection during initialization; retrying once.");
                    await InitializeAsync(database, ct);
                }

                _database = database;
                return database;
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                _retryAt = _time.GetUtcNow() + RetryDelay;

                // Configuration errors quote the connection string, so their message must not be logged.
                _logger.LogWarning("MongoDB is unavailable: {Reason}",
                    ex is MongoConfigurationException or FormatException or ArgumentException
                        ? $"invalid connection settings ({ex.GetType().Name})"
                        : $"{ex.GetType().Name}: {ex.Message}");
                throw new MongoUnavailableException();
            }
        }
        finally
        {
            _lock.Release();
        }
    }

    private async Task InitializeAsync(IMongoDatabase database, CancellationToken ct)
    {
        await database.RunCommandAsync((Command<BsonDocument>)"{ping:1}", cancellationToken: ct);

        foreach (var initializer in _initializers)
        {
            await initializer.InitializeAsync(database, ct);
        }
    }

    // An unreachable server is a TimeoutException instead, after the full server selection timeout.
    private static bool IsLostConnection(Exception ex) =>
        ex is MongoConnectionException and not MongoAuthenticationException or MongoConnectionPoolPausedException;

    private MongoClient CreateClient()
    {
        // Can perform DNS lookups for mongodb+srv and throw, so it must stay inside the guarded attempt.
        var clientSettings = MongoClientSettings.FromUrl(MongoUrl.Create(_settings.ConnectionString));
        clientSettings.ServerSelectionTimeout = ConnectTimeout;
        clientSettings.ConnectTimeout = ConnectTimeout;
        clientSettings.MaxConnectionIdleTime = MaxConnectionIdleTime;
        return new MongoClient(clientSettings);
    }
}

/// <summary>Connects in the background at startup, so indexes and the first god user do not wait for a request.</summary>
public class MongoWarmupService : BackgroundService
{
    private static readonly TimeSpan RetryInterval = TimeSpan.FromSeconds(10);

    private readonly MongoContext _mongo;

    public MongoWarmupService(MongoContext mongo)
    {
        _mongo = mongo;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await _mongo.GetDatabaseAsync(stoppingToken);
                return;
            }
            catch (Exception)
            {
                // Already logged by MongoContext. An escaped exception would stop the host.
            }

            await Task.Delay(RetryInterval, stoppingToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }
}
