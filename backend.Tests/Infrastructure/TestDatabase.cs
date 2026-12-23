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
        Db = new MongoClient(Settings.ConnectionString).GetDatabase(Settings.DatabaseName);
    }

    public IMongoCollection<AppUser> Users => Db.GetCollection<AppUser>(Settings.UsersCollectionName);
    public IMongoCollection<Tenant> Tenants => Db.GetCollection<Tenant>(Settings.TenantsCollectionName);

    public IMongoCollection<RefreshToken> RefreshTokens =>
        Db.GetCollection<RefreshToken>(Settings.RefreshTokensCollectionName);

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
