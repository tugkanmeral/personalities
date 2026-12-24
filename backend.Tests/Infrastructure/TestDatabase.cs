using MongoDB.Bson;
using MongoDB.Driver;
using Personalities.Api.Configuration;
using Personalities.Api.Models;

namespace Personalities.Api.Tests.Infrastructure;

/// <summary>
/// A uniquely named throwaway database. Dispose every host that uses it first, then dispose this: a live host
/// could recreate collections.
/// </summary>
public sealed class TestDatabase : IAsyncDisposable
{
    public MongoDbSettings Settings { get; }
    public IMongoDatabase Db { get; }

    public TestDatabase()
    {
        // 18 characters of prefix + 20 = 38, the longest name Atlas accepts
        Settings = TestDatabaseSettings.ForDatabase(
            TestDatabaseSettings.RequiredPrefix + Guid.NewGuid().ToString("N")[..20]);
        var client = MongoClientSettings.FromConnectionString(Settings.ConnectionString);
        client.MaxConnectionIdleTime = TimeSpan.FromSeconds(10); // as in MongoContext: idle connections get dropped
        Db = new MongoClient(client).GetDatabase(Settings.DatabaseName);
    }

    public IMongoCollection<AppUser> Users => Db.GetCollection<AppUser>(Settings.UsersCollectionName);
    public IMongoCollection<Tenant> Tenants => Db.GetCollection<Tenant>(Settings.TenantsCollectionName);

    public IMongoCollection<RefreshToken> RefreshTokens =>
        Db.GetCollection<RefreshToken>(Settings.RefreshTokensCollectionName);

    public IMongoCollection<PersonaPackage> Packages =>
        Db.GetCollection<PersonaPackage>(Settings.PersonaPackagesCollectionName);

    // Raw documents, so a test sees what is really stored
    public IMongoCollection<BsonDocument> Personas => Raw(Settings.PersonasCollectionName);
    public IMongoCollection<BsonDocument> Memories => Raw(Settings.PersonaMemoriesCollectionName);
    public IMongoCollection<BsonDocument> Chats => Raw(Settings.ChatSessionsCollectionName);
    public IMongoCollection<BsonDocument> Arena => Raw(Settings.ArenaHistoryCollectionName);
    public IMongoCollection<BsonDocument> Markers => Raw(Settings.MigrationsCollectionName);

    private IMongoCollection<BsonDocument> Raw(string name) => Db.GetCollection<BsonDocument>(name);

    /// <summary>
    /// Drops every collection; the empty database then disappears. The Atlas user may not run dropDatabase.
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        TestDatabaseSettings.RequireTestDatabase(Db.DatabaseNamespace.DatabaseName);
        foreach (var name in await (await Db.ListCollectionNamesAsync()).ToListAsync())
        {
            await Db.DropCollectionAsync(name);
        }
    }

    public Task<List<BsonDocument>> IndexesAsync(string collection) =>
        Db.GetCollection<BsonDocument>(collection).Indexes.List().ToListAsync();
}
