using System.Net;
using System.Text.Json;
using Personalities.Api.Auth;
using Personalities.Api.Models;
using Personalities.Api.Tests.Infrastructure;

namespace Personalities.Api.Tests.Api;

/// <summary>Permission policies and the effective tenant, observed through ProbeEndpoints.</summary>
[Collection(ApiFixture.Name)]
public class AuthorizationAndTenantTests(ApiFixture api)
{
    private async Task<JsonElement> ContextAsync(string token, string? tenantHeader = null)
    {
        var result = await api.Client.GetAsync(ProbeEndpoints.Context, token, tenantHeader);
        ApiAssert.Ok(result);
        return result.Json;
    }

    private static void AssertTenant(JsonElement context, string effective, string? home, bool platform)
    {
        Assert.Equal(effective, context.GetProperty("effectiveTenantId").GetString());
        Assert.Equal(home, context.GetProperty("homeTenantId").GetString());
        Assert.Equal(platform, context.GetProperty("isPlatformContext").GetBoolean());
    }

    [Theory]
    [InlineData(Roles.God)]
    [InlineData(Roles.Manager)]
    [InlineData(Roles.User)]
    public async Task EachRole_ReachesExactlyItsPermissions(string role)
    {
        var token = role == Roles.God
            ? (await api.LoginGodAsync()).AccessToken
            : (await api.LoginAsync(await api.CreateUserAsync((await api.CreateTenantAsync()).Id, role))).AccessToken;
        var granted = Permissions.Resolve(role, null, null);

        foreach (var permission in Permissions.All)
        {
            var result = await api.Client.GetAsync(ProbeEndpoints.Requires(permission), token);
            if (granted.Contains(permission))
            {
                Assert.True(result.Status == HttpStatusCode.OK, $"{role} was refused {permission}");
                Assert.True(result.Json.GetProperty("has").GetBoolean());
            }
            else
            {
                Assert.True(result.Status == HttpStatusCode.Forbidden, $"{role} got {(int)result.Status} for {permission}");
                ApiAssert.Error(result, HttpStatusCode.Forbidden, "forbidden");
            }
        }
    }

    [Fact]
    public async Task ExtraAndRevokedPermissions_ApplyOverHttp_ButNeverGodOnlyOnes()
    {
        var user = await api.CreateUserAsync((await api.CreateTenantAsync()).Id, Roles.User, u =>
        {
            u.ExtraPermissions = [Permissions.DashboardRead, Permissions.TenantsImpersonate, Permissions.TenantsManage];
            u.RevokedPermissions = [Permissions.ChatUse];
        });
        var token = (await api.LoginAsync(user)).AccessToken;

        async Task<HttpStatusCode> StatusAsync(string permission) =>
            (await api.Client.GetAsync(ProbeEndpoints.Requires(permission), token)).Status;

        Assert.Equal(HttpStatusCode.OK, await StatusAsync(Permissions.DashboardRead));
        Assert.Equal(HttpStatusCode.Forbidden, await StatusAsync(Permissions.ChatUse));
        Assert.Equal(HttpStatusCode.Forbidden, await StatusAsync(Permissions.TenantsImpersonate));
        Assert.Equal(HttpStatusCode.Forbidden, await StatusAsync(Permissions.TenantsManage));
    }

    [Fact]
    public async Task God_WithoutHeader_IsInPlatformContext()
    {
        var token = (await api.LoginGodAsync()).AccessToken;
        foreach (var header in new[] { null, "", "   ", SystemTenant.Id })
        {
            var context = await ContextAsync(token, header);
            AssertTenant(context, SystemTenant.Id, home: null, platform: true);
            Assert.True(context.GetProperty("isGod").GetBoolean());
        }
    }

    [Theory]
    [InlineData(TenantStatus.Active)]
    [InlineData(TenantStatus.Suspended)]
    public async Task God_WithAnExistingTenant_WorksInThatTenant(string status)
    {
        var tenant = await api.CreateTenantAsync(status: status);
        var token = (await api.LoginGodAsync()).AccessToken;

        AssertTenant(await ContextAsync(token, tenant.Id), tenant.Id, home: null, platform: false);
        AssertTenant(await ContextAsync(token, $" {tenant.Id} "), tenant.Id, home: null, platform: false);
    }

    [Fact]
    public async Task God_WithAnUnknownTenant_Gets404_ExceptOnAuthAndAnonymousRoutes()
    {
        const string unknown = "no-such-tenant";
        var token = (await api.LoginGodAsync()).AccessToken;

        ApiAssert.Error(
            await api.Client.GetAsync(ProbeEndpoints.Context, token, unknown), HttpStatusCode.NotFound, "tenant_not_found");
        ApiAssert.Error(
            await api.Client.GetAsync("/api/personas", token, unknown), HttpStatusCode.NotFound, "tenant_not_found");
        ApiAssert.Ok(await api.Client.MeAsync(token, unknown));
        ApiAssert.Ok(await api.Client.GetAsync("/api/health", token, unknown));
    }

    [Theory]
    [InlineData(Roles.Manager)]
    [InlineData(Roles.User)]
    public async Task NonGod_IgnoresTheTenantHeader(string role)
    {
        var tenant = await api.CreateTenantAsync();
        var other = await api.CreateTenantAsync();
        var token = (await api.LoginAsync(await api.CreateUserAsync(tenant.Id, role))).AccessToken;

        foreach (var header in new[] { null, other.Id, SystemTenant.Id, "no-such-tenant" })
        {
            AssertTenant(await ContextAsync(token, header), tenant.Id, home: tenant.Id, platform: false);
        }
    }

    [Fact]
    public async Task ManagerOfTheSystemTenant_IsNotInPlatformContext()
    {
        var manager = await api.CreateUserAsync(SystemTenant.Id, Roles.Manager);
        var context = await ContextAsync((await api.LoginAsync(manager)).AccessToken);
        AssertTenant(context, SystemTenant.Id, home: SystemTenant.Id, platform: false);
        Assert.False(context.GetProperty("isGod").GetBoolean());
    }

    [Fact]
    public async Task MissingAuthentication_AndMissingPermission_WinOverAnUnknownTenant()
    {
        ApiAssert.Error(await api.Client.GetAsync(ProbeEndpoints.Context, tenantHeader: "no-such-tenant"),
            HttpStatusCode.Unauthorized, "unauthenticated");

        var user = await api.CreateUserAsync((await api.CreateTenantAsync()).Id);
        ApiAssert.Error(
            await api.Client.GetAsync(ProbeEndpoints.Requires(Permissions.UsersManage),
                (await api.LoginAsync(user)).AccessToken, "no-such-tenant"),
            HttpStatusCode.Forbidden, "forbidden");
    }

    [Fact]
    public async Task TenantBusy_IsAConflict()
    {
        var token = (await api.LoginGodAsync()).AccessToken;
        ApiAssert.Error(await api.Client.GetAsync(ProbeEndpoints.TenantBusy, token), HttpStatusCode.Conflict, "tenant_busy");
    }

    [Fact]
    public async Task God_CanStillUseTheExistingRoutes()
    {
        var token = (await api.LoginGodAsync()).AccessToken;

        var seeded = await api.Client.GetAsync("/api/personas", token);
        ApiAssert.Ok(seeded);
        Assert.NotEmpty(seeded.Json.EnumerateArray());

        var label = $"t-{Guid.NewGuid():N}";
        var created = await api.Client.SendAsync(HttpMethod.Post, "/api/personas",
            new { name = "Auth Test Persona", age = 33, labels = new[] { label } }, token);
        ApiAssert.Ok(created);
        var id = created.Json.GetProperty("id").GetString();
        Assert.False(string.IsNullOrWhiteSpace(created.Json.GetProperty("compiledSystemPromptMd").GetString()));

        var byLabel = await api.Client.GetAsync($"/api/personas?label={label}", token);
        Assert.Equal(id, Assert.Single(byLabel.Json.EnumerateArray()).GetProperty("id").GetString());
        ApiAssert.Ok(await api.Client.GetAsync($"/api/personas/{id}", token));
        ApiAssert.Ok(await api.Client.GetAsync("/api/factors/catalog", token));
        ApiAssert.Ok(await api.Client.GetAsync("/api/dashboard/demographics?refresh=true", token));
        ApiAssert.Ok(await api.Client.GetAsync("/api/dashboard/token-usage?refresh=true", token));
        ApiAssert.Ok(await api.Client.GetAsync("/api/chat/sessions", token));

        Assert.Equal(HttpStatusCode.NoContent,
            (await api.Client.SendAsync(HttpMethod.Delete, $"/api/personas/{id}", token: token)).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await api.Client.GetAsync($"/api/personas/{id}", token)).Status);
    }

    [Fact]
    public async Task TenantUsers_CanReadPersonas()
    {
        var user = await api.CreateUserAsync((await api.CreateTenantAsync()).Id);
        ApiAssert.Ok(await api.Client.GetAsync("/api/personas", (await api.LoginAsync(user)).AccessToken));
    }
}
