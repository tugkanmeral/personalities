using System.Net;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Routing;
using Personalities.Api.Auth;
using Personalities.Api.Tests.Infrastructure;

namespace Personalities.Api.Tests.Endpoints;

[Collection(EndpointsCollection.Name)]
public class RoutePolicyTests(TenancyFixture app)
{
    private static readonly string[] Grantable =
    [
        "packages:toggle", "users:manage", "personas:read", "personas:write", "personas:clone",
        "chat:use", "arena:use", "dashboard:read", "memories:manage"
    ];

    [Fact]
    public void EveryRoute_NamesExactlyThePermissionOfTheSpecification()
    {
        var actual = new List<string>();
        foreach (var endpoint in app.Host.Get<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>())
        {
            var path = "/" + endpoint.RoutePattern.RawText!.TrimStart('/');
            if (path.StartsWith(ProbeEndpoints.Prefix))
            {
                continue;
            }

            var policies = endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>()
                .Select(a => a.Policy).Where(p => p != null);
            var methods = endpoint.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? ["ANY"];
            actual.AddRange(methods.Select(method => $"{method} {path} {string.Join("+", policies)}".TrimEnd()));
        }

        var expected = ApiRoutes.All.Where(r => r.Permission != null).Select(r => $"{r} {r.Permission}")
            .Concat(ApiRoutes.WithoutPermission);
        Assert.Equal(expected.Order(StringComparer.Ordinal), actual.Order(StringComparer.Ordinal));
    }

    [Theory]
    [InlineData(null)]
    [InlineData(Roles.User)]
    [InlineData(Roles.Manager)]
    [InlineData(Roles.God)]
    public async Task EachRole_ReachesExactlyItsRoutes(string? role)
    {
        var token = role switch
        {
            null => null,
            Roles.God => app.God.Token,
            _ => (await app.AddUserAsync(await app.AddTenantAsync(), role)).Token
        };

        await AssertRoutesAsync(token, route => role != null && route.Roles.Contains(role));
    }

    public static TheoryData<string> GrantablePermissions => [.. Grantable];

    /// <summary>Finds a route that asks for the wrong permission, which the roles alone cannot show.</summary>
    [Theory]
    [MemberData(nameof(GrantablePermissions))]
    public async Task ASinglePermission_OpensOnlyItsRoutes(string permission)
    {
        var caller = await app.AddUserAsync(await app.AddTenantAsync(), Roles.User,
            extra: [permission], revoked: [.. Grantable.Where(p => p != permission)]);

        await AssertRoutesAsync(caller.Token, route => route.Permission == null || route.Permission == permission);
    }

    private async Task AssertRoutesAsync(string? token, Func<ApiRoute, bool> isOpen)
    {
        foreach (var route in ApiRoutes.All)
        {
            var result = await route.CallAsync(app.Api.Client, token);
            if (token == null)
            {
                ApiAssert.Error(result, HttpStatusCode.Unauthorized, "unauthenticated");
            }
            else if (!isOpen(route))
            {
                Assert.True(result.Status == HttpStatusCode.Forbidden, $"{route} answered {(int)result.Status}");
                ApiAssert.Error(result, HttpStatusCode.Forbidden, "forbidden");
            }
            else
            {
                Assert.True(
                    result.Status is HttpStatusCode.OK or HttpStatusCode.BadRequest or HttpStatusCode.NotFound,
                    $"{route} answered {(int)result.Status}: {result.Body}");
            }
        }
    }

    [Fact]
    public async Task GodChangingPermissions_TakesEffectOnTheNextRequest()
    {
        var tenant = await app.AddTenantAsync();
        var user = await app.Api.CreateUserAsync(tenant);
        var client = app.Api.Client;

        Task<ApiResult> ChangeAsync(object change) => app.PutAsync(app.God.In(tenant), $"/api/users/{user.Id}", change);
        async Task<HttpStatusCode> StatusAsync(string token, string path) => (await client.GetAsync(path, token)).Status;

        var before = await app.Api.LoginAsync(user);
        Assert.Equal(HttpStatusCode.Forbidden, await StatusAsync(before.AccessToken, "/api/dashboard/demographics"));
        Assert.Equal(HttpStatusCode.OK, await StatusAsync(before.AccessToken, "/api/chat/sessions"));

        var changed = await ChangeAsync(new
        {
            displayName = "Changed", role = "user", isActive = true,
            extraPermissions = new[] { "dashboard:read" }, revokedPermissions = new[] { "chat:use" }
        });
        ApiAssert.Ok(changed);
        Assert.Equal(["dashboard:read"], changed.Json.Texts("extraPermissions"));
        Assert.Equal(["chat:use"], changed.Json.Texts("revokedPermissions"));

        // Neither the old access token nor the old refresh token keeps the old rights alive
        Assert.Equal(HttpStatusCode.Unauthorized, await StatusAsync(before.AccessToken, "/api/chat/sessions"));
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.RefreshAsync(before.RefreshToken)).Status);

        var after = await app.Api.LoginAsync(user);
        Assert.Equal(["arena:use", "dashboard:read", "personas:read"], after.Json.GetProperty("user").Texts("permissions"));
        Assert.Equal(HttpStatusCode.OK, await StatusAsync(after.AccessToken, "/api/dashboard/demographics"));
        Assert.Equal(HttpStatusCode.Forbidden, await StatusAsync(after.AccessToken, "/api/chat/sessions"));

        // A rename without the lists keeps the permissions and the session
        ApiAssert.Ok(await ChangeAsync(new { displayName = "Renamed", role = "user", isActive = true }));
        Assert.Equal(HttpStatusCode.OK, await StatusAsync(after.AccessToken, "/api/dashboard/demographics"));

        // Empty lists take them back
        ApiAssert.Ok(await ChangeAsync(new
        {
            displayName = "Renamed", role = "user", isActive = true,
            extraPermissions = Array.Empty<string>(), revokedPermissions = Array.Empty<string>()
        }));
        Assert.Equal(HttpStatusCode.Unauthorized, await StatusAsync(after.AccessToken, "/api/dashboard/demographics"));
        var reset = (await app.Api.LoginAsync(user)).AccessToken;
        Assert.Equal(HttpStatusCode.Forbidden, await StatusAsync(reset, "/api/dashboard/demographics"));
        Assert.Equal(HttpStatusCode.OK, await StatusAsync(reset, "/api/chat/sessions"));
    }
}
