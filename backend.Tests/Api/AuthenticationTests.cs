using System.Net;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Routing;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Personalities.Api.Auth;
using Personalities.Api.Models;
using Personalities.Api.Tests.Infrastructure;

namespace Personalities.Api.Tests.Api;

/// <summary>Deny by default, and which access tokens are accepted.</summary>
[Collection(ApiFixture.Name)]
public class AuthenticationTests(ApiFixture api)
{
    private static readonly string[] AnonymousRoutes =
        ["GET /api/health", "POST /api/auth/login", "POST /api/auth/logout", "POST /api/auth/refresh"];

    private IEnumerable<(string Method, string Path, bool Anonymous)> ProductRoutes() =>
        from endpoint in api.Factory.Get<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
        let path = "/" + endpoint.RoutePattern.RawText!.TrimStart('/')
        where !path.StartsWith(ProbeEndpoints.Prefix)
        from method in endpoint.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? ["GET"]
        select (method, path, endpoint.Metadata.GetMetadata<IAllowAnonymous>() != null);

    [Fact]
    public void OnlyTheListedRoutes_AreAnonymous() => Assert.Equal(
        AnonymousRoutes,
        ProductRoutes().Where(r => r.Anonymous).Select(r => $"{r.Method} {r.Path}").Order(StringComparer.Ordinal));

    [Fact]
    public async Task EveryOtherRoute_Returns401Json_WithoutAToken()
    {
        var routes = ProductRoutes().Where(r => !r.Anonymous).ToList();
        Assert.Contains(routes, r => r is { Method: "GET", Path: "/api/personas" });
        Assert.Contains(routes, r => r is { Method: "POST", Path: "/api/auth/change-password" });
        Assert.Contains(routes, r => r is { Method: "GET", Path: "/api/auth/me" });

        foreach (var (method, path, _) in routes)
        {
            var url = System.Text.RegularExpressions.Regex.Replace(path, @"\{[^}]+\}", "x");
            var result = await api.Client.SendAsync(new HttpMethod(method), url, method == "POST" ? new { } : null);
            Assert.True(result.Status == HttpStatusCode.Unauthorized, $"{method} {path} returned {(int)result.Status}");
            ApiAssert.Error(result, HttpStatusCode.Unauthorized, "unauthenticated");
            Assert.Equal("Bearer", result.Message.Headers.WwwAuthenticate.ToString());
        }
    }

    [Theory]
    [InlineData("GET", "/")]
    [InlineData("GET", "/api/does-not-exist")]
    [InlineData("DELETE", "/api/health")]
    [InlineData("GET", "/openapi/v1.json")]
    public async Task UnknownUrls_Return401_WithoutAToken(string method, string path) =>
        ApiAssert.Error(
            await api.Client.SendAsync(new HttpMethod(method), path), HttpStatusCode.Unauthorized, "unauthenticated");

    [Fact]
    public async Task OpenApi_InDevelopment_StillNeedsAToken()
    {
        await using var factory = await api.CreateFactory(environment: "Development").StartAsync();
        var client = factory.CreateApiClient();

        ApiAssert.Error(await client.GetAsync("/openapi/v1.json"), HttpStatusCode.Unauthorized, "unauthenticated");
        ApiAssert.Ok(await client.GetAsync("/openapi/v1.json", (await api.LoginGodAsync(client)).AccessToken));
    }

    [Fact]
    public async Task Health_IsPublic()
    {
        var result = await api.Client.GetAsync("/api/health");
        ApiAssert.Ok(result);
        Assert.Equal("{\"status\":\"ok\"}", result.Body);
    }

    [Fact]
    public async Task IssuedToken_HasTheContractClaims_ForATenantUser()
    {
        var tenant = await api.CreateTenantAsync();
        var user = await api.CreateUserAsync(tenant.Id, Roles.Manager, u =>
        {
            u.ExtraPermissions = [Permissions.TenantsManage];
            u.RevokedPermissions = [Permissions.PackagesToggle];
        });

        var before = DateTime.UtcNow;
        var login = await api.LoginAsync(user);
        var token = new JsonWebToken(login.AccessToken);
        string Claim(string name) => Assert.Single(token.Claims, c => c.Type == name).Value;

        Assert.Equal("HS256", token.Alg);
        Assert.Equal(TestSecrets.Issuer, token.Issuer);
        Assert.Equal([TestSecrets.Audience], token.Audiences);
        Assert.Equal(user.Id, Claim("sub"));
        Assert.Equal(user.Email, Claim("email"));
        Assert.Equal(user.User.DisplayName, Claim("name"));
        Assert.Equal("manager", Claim("role"));
        Assert.Equal(tenant.Id, Claim("tenant_id"));
        Assert.Equal((await api.GetUserAsync(user.Id)).SecurityStamp, Claim("ver"));
        Assert.NotEmpty(Claim("jti"));
        Assert.Equal(
            Permissions.Resolve("manager", null, [Permissions.PackagesToggle]),
            token.Claims.Where(c => c.Type == "perm").Select(c => c.Value));

        Assert.InRange(token.ValidTo, before.AddMinutes(20).AddSeconds(-2), DateTime.UtcNow.AddMinutes(20));
        Assert.Equal(token.ValidTo, login.Json.GetProperty("expiresAtUtc").GetDateTime().ToUniversalTime());
    }

    [Fact]
    public async Task IssuedToken_ForGod_HasNoTenant_AndEachTokenHasItsOwnId()
    {
        var first = new JsonWebToken((await api.LoginGodAsync()).AccessToken);
        var second = new JsonWebToken((await api.LoginGodAsync()).AccessToken);

        Assert.DoesNotContain(first.Claims, c => c.Type == "tenant_id");
        Assert.Equal("god", first.GetClaim("role").Value);
        Assert.Equal(Permissions.All.Count, first.Claims.Count(c => c.Type == "perm"));
        Assert.NotEqual(first.Id, second.Id);
    }

    [Fact]
    public async Task ForgedTokens_AreRejected()
    {
        var tenant = await api.CreateTenantAsync();
        var otherTenant = await api.CreateTenantAsync();
        var user = (await api.CreateUserAsync(tenant.Id)).User;
        var god = (await api.GetUserAsync(
            new JsonWebToken((await api.LoginGodAsync()).AccessToken).Subject));

        TokenForge Forge(AppUser of, Action<TokenForge>? change = null)
        {
            var forge = new TokenForge(api.Secrets, of);
            change?.Invoke(forge);
            return forge;
        }

        // Controls: the unmodified tokens work, so each rejection below has only one possible cause
        ApiAssert.Ok(await api.Client.MeAsync(Forge(user).Sign()));
        ApiAssert.Ok(await api.Client.MeAsync(Forge(god).Sign()));

        var valid = Forge(user).Sign();
        var forged = new Dictionary<string, string>
        {
            ["wrong key"] = Forge(user, f => f.SigningKey = new TestSecrets().SigningKey).Sign(),
            ["wrong issuer"] = Forge(user, f => f.Issuer = "someone-else").Sign(),
            ["wrong audience"] = Forge(user, f => f.Audience = "someone-else").Sign(),
            ["expired"] = Forge(user, f => f.Expires = DateTime.UtcNow.AddSeconds(-60)).Sign(),
            ["not yet valid"] = Forge(user, f => f.NotBefore = DateTime.UtcNow.AddMinutes(5)).Sign(),
            ["no expiry"] = Forge(user, f => f.OmitExpiry = true).Sign(),
            ["alg none"] = Forge(user).Unsigned("none"),
            ["alg None"] = Forge(user).Unsigned("None"),
            ["alg NONE"] = Forge(user).Unsigned("NONE"),
            ["alg HS256 without signature"] = Forge(user).Unsigned("HS256"),
            ["HS512 with the right key"] = Forge(user, f => f.Algorithm = SecurityAlgorithms.HmacSha512).Sign(),
            ["HS384 with the right key"] = Forge(user, f => f.Algorithm = SecurityAlgorithms.HmacSha384).Sign(),
            ["payload changed to god"] = TokenForge.Tamper(valid, AppClaims.Role, Roles.God),
            ["missing ver"] = Forge(user, f => f.Claims.Remove(AppClaims.SecurityStamp)).Sign(),
            ["empty ver"] = Forge(user, f => f.Claims[AppClaims.SecurityStamp] = "").Sign(),
            ["wrong ver"] = Forge(user, f => f.Claims[AppClaims.SecurityStamp] = Guid.NewGuid().ToString("N")).Sign(),
            ["ver of another user"] = Forge(user, f => f.Claims[AppClaims.SecurityStamp] = god.SecurityStamp).Sign(),
            ["missing sub"] = Forge(user, f => f.Claims.Remove(AppClaims.Subject)).Sign(),
            ["unknown sub"] = Forge(user, f => f.Claims[AppClaims.Subject] = Guid.NewGuid().ToString("N")).Sign(),
            ["non-god without tenant_id"] = Forge(user, f => f.Claims.Remove(AppClaims.TenantId)).Sign(),
            ["non-god with an empty tenant_id"] = Forge(user, f => f.Claims[AppClaims.TenantId] = "").Sign(),
            ["non-god with another tenant_id"] =
                Forge(user, f => f.Claims[AppClaims.TenantId] = otherTenant.Id).Sign(),
            ["god with a tenant_id"] = Forge(god, f => f.Claims[AppClaims.TenantId] = tenant.Id).Sign(),
            ["not a token"] = "abc.def.ghi"
        };

        var accepted = new List<string>();
        foreach (var (name, token) in forged)
        {
            var result = await api.Client.MeAsync(token);
            if (result.Status == HttpStatusCode.Unauthorized)
            {
                ApiAssert.Error(result, HttpStatusCode.Unauthorized, "unauthenticated");
            }
            else
            {
                accepted.Add($"{name}: {(int)result.Status}");
            }
        }

        Assert.Empty(accepted);
        ApiAssert.Ok(await api.Client.MeAsync(valid)); // the rejections did not disturb the real session
    }

    [Fact]
    public async Task AnInvalidToken_DoesNotBlockAnonymousEndpoints()
    {
        ApiAssert.Ok(await api.Client.GetAsync("/api/health", "abc.def.ghi"));
        ApiAssert.Ok(await api.Client.SendAsync(HttpMethod.Post, "/api/auth/login",
            new { email = api.Secrets.GodEmail, password = api.Secrets.GodPassword }, token: "abc.def.ghi"));
    }
}
