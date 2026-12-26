using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using MongoDB.Bson;
using MongoDB.Driver;
using MongoDB.Driver.Core.Clusters;
using MongoDB.Driver.Core.Connections;
using MongoDB.Driver.Core.Servers;
using Personalities.Api.Auth;
using Personalities.Api.Repositories;

namespace Personalities.Api.Tests.Infrastructure;

/// <summary>
/// Test-only endpoints behind the application's real pipeline. They expose the request's user context and one
/// route per permission, so authorization can be tested independently of the product's own endpoints.
/// </summary>
public sealed class ProbeEndpoints : IStartupFilter
{
    public const string Prefix = "/_test";
    public const string Context = Prefix + "/context";
    public const string TenantBusy = Prefix + "/tenant-busy";

    /// <summary>Runs a real driver command against a dead server, like an outage after a successful start.</summary>
    public const string DriverTimeout = Prefix + "/driver-timeout";

    /// <summary>The error of a write that reaches a replica set member during a primary election.</summary>
    public const string NotPrimary = Prefix + "/not-primary";

    public static string Requires(string permission) => $"{Prefix}/requires/{permission.Replace(':', '-')}";

    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
    {
        next(app);
        app.UseEndpoints(Map);
    };

    private static void Map(IEndpointRouteBuilder routes)
    {
        routes.MapGet(Context, (ICurrentUserContext user) => Results.Ok(new
        {
            user.IsAuthenticated,
            user.UserId,
            user.Role,
            user.IsGod,
            user.HomeTenantId,
            user.EffectiveTenantId,
            user.IsPlatformContext
        }));
        routes.MapGet(TenantBusy, IResult () => throw new TenantBusyException());
        routes.MapGet(DriverTimeout, async () =>
        {
            var settings = MongoClientSettings.FromConnectionString(ApiFactory.UnreachableMongo);
            settings.ServerSelectionTimeout = TimeSpan.FromMilliseconds(300);
            await new MongoClient(settings).GetDatabase("unreachable")
                .GetCollection<BsonDocument>("none").Find(new BsonDocument()).ToListAsync();
            return Results.Ok();
        });
        routes.MapGet(NotPrimary, IResult () => throw new MongoNotPrimaryException(
            new ConnectionId(new ServerId(new ClusterId(1), new DnsEndPoint("localhost", 1))),
            new BsonDocument("update", "Users"),
            new BsonDocument { { "ok", 0 }, { "code", 10107 } }));
        foreach (var permission in Permissions.All)
        {
            routes.MapGet(Requires(permission), (ICurrentUserContext user) => Results.Ok(new
            {
                has = user.Has(permission)
            })).RequirePermission(permission);
        }
    }
}
