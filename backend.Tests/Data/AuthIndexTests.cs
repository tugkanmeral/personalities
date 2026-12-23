using MongoDB.Bson;
using MongoDB.Driver;
using Personalities.Api.Auth;
using Personalities.Api.Configuration;
using Personalities.Api.Models;
using Personalities.Api.Tests.Infrastructure;
using static Personalities.Api.Tests.Infrastructure.MongoExplain;

namespace Personalities.Api.Tests.Data;

/// <summary>
/// Index definitions, and explain plans for every query shape of AuthRepository, TenantRepository and
/// AuthDataInitializer. When one of those queries changes, mirror it here.
/// </summary>
[Trait("Category", "MongoIndexes")]
[Collection(ApiFixture.Name)]
public class AuthIndexTests(ApiFixture api)
{
    private MongoDbSettings Settings => api.Database.Settings;

    [Fact]
    public async Task Indexes_MatchTheSpec()
    {
        await AssertIndexesAsync(Settings.TenantsCollectionName,
            "{ Slug: 1 } unique",
            "{ Status: 1, CreatedAtUtc: -1 }",
            "{ CreatedAtUtc: -1 }");
        await AssertIndexesAsync(Settings.UsersCollectionName,
            "{ EmailNormalized: 1 } unique",
            "{ TenantId: 1, CreatedAtUtc: -1 }",
            "{ TenantId: 1, Role: 1 }",
            "{ Role: 1 }");
        await AssertIndexesAsync(Settings.RefreshTokensCollectionName,
            "{ TokenHash: 1 } unique",
            "{ UserId: 1, ExpiresAtUtc: -1 }",
            "{ TokenFamilyId: 1 }",
            "{ ExpiresAtUtc: 1 } ttl=0");
        await AssertIndexesAsync(Settings.PersonaPackagesCollectionName,
            "{ IsPublished: 1, UpdatedAtUtc: -1 }",
            "{ UpdatedAtUtc: -1 }");
    }

    private async Task AssertIndexesAsync(string collection, params string[] expected)
    {
        var actual = (await api.Database.IndexesAsync(collection))
            .Where(i => i["name"] != "_id_")
            .Select(i =>
                "{ " + string.Join(", ", i["key"].AsBsonDocument.Select(k => $"{k.Name}: {k.Value.ToInt32()}")) + " }" +
                (i.GetValue("unique", false).ToBoolean() ? " unique" : "") +
                (i.TryGetValue("expireAfterSeconds", out var ttl) ? $" ttl={ttl.ToInt32()}" : ""));
        Assert.Equal(expected.Order(StringComparer.Ordinal), actual.Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task UserQueries_UseIndexes()
    {
        var f = Builders<AppUser>.Filter;
        var users = Settings.UsersCollectionName;

        AssertIndexedWithoutSort(await FindAsync(users, Render(f.Eq(x => x.EmailNormalized, "a@example.test"))),
            "ix_users_emailNormalized");
        AssertIndexedWithoutSort(await FindAsync(users, Render(f.Eq(x => x.Role, Roles.God)), limit: 1),
            "ix_users_role");
        AssertIndexedWithoutSort(
            await CountAsync(users, Render(f.Where(x => x.TenantId == "t" && x.Role == Roles.Manager && x.IsActive))),
            "ix_users_tenantId_role");
        AssertIndexedWithoutSort(await CountAsync(users, Render(f.Where(x => x.TenantId == "t" && x.IsActive))),
            "ix_users_tenantId_role", "ix_users_tenantId_createdAtUtc_desc");
    }

    [Fact]
    public async Task RefreshTokenQueries_UseIndexes()
    {
        var f = Builders<RefreshToken>.Filter;
        var tokens = Settings.RefreshTokensCollectionName;

        AssertIndexedWithoutSort(await FindAsync(tokens, Render(f.Eq(x => x.TokenHash, "hash"))),
            "ix_refreshTokens_tokenHash");
        AssertIndexedWithoutSort(
            await UpdateManyAsync(tokens, Render(f.Where(x => x.TokenFamilyId == "f" && x.RevokedAtUtc == null))),
            "ix_refreshTokens_tokenFamilyId");
        AssertIndexedWithoutSort(
            await UpdateManyAsync(tokens, Render(f.Where(x => x.UserId == "u" && x.RevokedAtUtc == null))),
            "ix_refreshTokens_userId_expiresAtUtc_desc");
    }

    [Fact]
    public async Task TenantAndPackageLists_UseIndexesForSorting()
    {
        AssertIndexedWithoutSort(
            await FindAsync(Settings.TenantsCollectionName, [],
                Render(Builders<Tenant>.Sort.Descending(x => x.CreatedAtUtc))),
            "ix_tenants_createdAtUtc_desc");

        var byUpdated = Render(Builders<PersonaPackage>.Sort.Descending(x => x.UpdatedAtUtc));
        AssertIndexedWithoutSort(await FindAsync(Settings.PersonaPackagesCollectionName, [], byUpdated),
            "ix_personaPackages_updatedAtUtc_desc");
        AssertIndexedWithoutSort(
            await FindAsync(Settings.PersonaPackagesCollectionName,
                Render(Builders<PersonaPackage>.Filter.Eq(x => x.IsPublished, true)), byUpdated),
            "ix_personaPackages_isPublished_updatedAtUtc_desc");
    }

    private Task<QueryPlan> FindAsync(string collection, BsonDocument filter, BsonDocument? sort = null, int? limit = null)
    {
        var command = new BsonDocument { { "find", collection }, { "filter", filter } };
        if (sort != null) command.Add("sort", sort);
        if (limit != null) command.Add("limit", limit.Value);
        return RunAsync(api.Database.Db, command);
    }

    // The driver's CountDocumentsAsync sends an aggregate
    private Task<QueryPlan> CountAsync(string collection, BsonDocument filter) =>
        RunAsync(api.Database.Db, new BsonDocument
        {
            { "aggregate", collection },
            {
                "pipeline", new BsonArray
                {
                    new BsonDocument("$match", filter),
                    new BsonDocument("$group", new BsonDocument { { "_id", 1 }, { "n", new BsonDocument("$sum", 1) } })
                }
            },
            { "cursor", new BsonDocument() }
        });

    private Task<QueryPlan> UpdateManyAsync(string collection, BsonDocument filter) =>
        RunAsync(api.Database.Db, new BsonDocument
        {
            { "update", collection },
            {
                "updates", new BsonArray
                {
                    new BsonDocument
                    {
                        { "q", filter },
                        { "u", new BsonDocument("$set", new BsonDocument("RevokedAtUtc", DateTime.UtcNow)) },
                        { "multi", true }
                    }
                }
            }
        });
}
