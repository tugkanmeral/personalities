using System.Net;
using Microsoft.Extensions.Logging;
using MongoDB.Driver;
using Personalities.Api.Auth;
using Personalities.Api.Models;
using Personalities.Api.Repositories;
using Personalities.Api.Tests.Infrastructure;

namespace Personalities.Api.Tests.Data;

/// <summary>Creation of the system tenant and the first god user. Uses its own database.</summary>
[Collection(ApiFixture.Name)]
public class BootstrapTests : IAsyncLifetime
{
    private readonly TestDatabase _database = new();
    private readonly TestSecrets _secrets = new();

    public Task InitializeAsync() => Task.CompletedTask;
    public async Task DisposeAsync() => await _database.DisposeAsync();

    private ApiFactory Factory(params (string Key, string? Value)[] overrides) =>
        new(_database.Settings.DatabaseName, _secrets, overrides.ToDictionary(o => o.Key, o => o.Value));

    private Task<List<AppUser>> UsersAsync() => _database.Users.Find(FilterDefinition<AppUser>.Empty).ToListAsync();

    [Fact]
    public async Task EmptyDatabase_GetsOneGodAndOneTenant_AndRestartsChangeNothing()
    {
        // Two instances starting together on an empty database
        await using (var first = Factory())
        await using (var second = Factory())
        {
            await Task.WhenAll(first.StartAsync(), second.StartAsync());
        }

        var god = Assert.Single(await UsersAsync());
        Assert.Equal(Roles.God, god.Role);
        Assert.Equal(_secrets.GodEmail, god.Email);
        Assert.Equal("Test God", god.DisplayName);
        Assert.Null(god.TenantId);
        Assert.True(god.IsActive);
        Assert.NotEqual(_secrets.GodPassword, god.PasswordHash);

        var tenant = Assert.Single(await _database.Tenants.Find(FilterDefinition<Tenant>.Empty).ToListAsync());
        Assert.Equal("platform", tenant.Id);
        Assert.Equal("platform", tenant.Slug);
        Assert.True(tenant.IsSystem);
        Assert.Equal(TenantStatus.Active, tenant.Status);

        // A restart with other bootstrap values neither resets the password nor adds a second god
        await using var restarted = await Factory(
            ("BootstrapGodSettings:Email", TestSecrets.NewEmail("other-god")),
            ("BootstrapGodSettings:Password", TestSecrets.NewPassword())).StartAsync();
        var after = Assert.Single(await UsersAsync());
        Assert.Equal(god.Id, after.Id);
        Assert.Equal(god.PasswordHash, after.PasswordHash);
        Assert.Equal(god.SecurityStamp, after.SecurityStamp);
        ApiAssert.Ok(await restarted.CreateApiClient().LoginAsync(_secrets.GodEmail, _secrets.GodPassword));
        Assert.DoesNotContain(_secrets.GodPassword, restarted.Logs.AllText);
    }

    [Fact]
    public async Task UnusableBootstrapSettings_CreateNoGod_ButTheAppRuns()
    {
        // Unset
        await using (var factory = await Factory(
                         ("BootstrapGodSettings:Email", ""), ("BootstrapGodSettings:Password", "")).StartAsync())
        {
            var warning = Assert.Single(BootstrapLogs(factory));
            Assert.Equal(LogLevel.Warning, warning.Level);
            Assert.Contains("BootstrapGodSettings:Email", warning.Text);
            Assert.Contains("BootstrapGodSettings:Password", warning.Text);
            Assert.Empty(await UsersAsync());

            var client = factory.CreateApiClient();
            ApiAssert.Ok(await client.GetAsync("/api/health"));
            ApiAssert.Error(await client.LoginAsync(_secrets.GodEmail, _secrets.GodPassword),
                HttpStatusCode.Unauthorized, "invalid_credentials");
            Assert.Equal(1, await _database.Tenants.CountDocumentsAsync(t => t.Id == SystemTenant.Id));
        }

        // Invalid
        const string shortPassword = "Sh0rt-pw9";
        foreach (var (email, password) in new[]
                 {
                     ("not-an-email", _secrets.GodPassword), (_secrets.GodEmail, shortPassword)
                 })
        {
            await using var factory = await Factory(
                ("BootstrapGodSettings:Email", email), ("BootstrapGodSettings:Password", password)).StartAsync();
            Assert.Equal(LogLevel.Error, Assert.Single(BootstrapLogs(factory)).Level);
            Assert.DoesNotContain(password, factory.Logs.AllText);
            Assert.Empty(await UsersAsync());
        }
    }

    [Fact]
    public async Task EmailOfAnExistingUser_IsNotPromoted()
    {
        await using (var setup = await Factory(
                         ("BootstrapGodSettings:Email", ""), ("BootstrapGodSettings:Password", "")).StartAsync())
        {
            var user = ApiFixture.NewUser(SystemTenant.Id, Roles.Manager);
            user.Email = user.EmailNormalized = _secrets.GodEmail;
            await _database.Users.InsertOneAsync(user);
        }

        var before = Assert.Single(await UsersAsync());
        await using var factory = await Factory(
            ("BootstrapGodSettings:Email", _secrets.GodEmail.ToUpperInvariant())).StartAsync();

        Assert.Equal(LogLevel.Error, Assert.Single(BootstrapLogs(factory)).Level);
        var after = Assert.Single(await UsersAsync());
        Assert.Equal(Roles.Manager, after.Role);
        Assert.Equal(before.PasswordHash, after.PasswordHash);
        ApiAssert.Error(await factory.CreateApiClient().LoginAsync(_secrets.GodEmail, _secrets.GodPassword),
            HttpStatusCode.Unauthorized, "invalid_credentials");
    }

    [Fact]
    public async Task EnvironmentVariables_AreUsed_WhenTheSettingsAreUnset()
    {
        await using var factory = await Factory(
            ("BootstrapGodSettings:Email", ""), ("BootstrapGodSettings:Password", ""),
            ("BOOTSTRAP_GOD_EMAIL", $" {_secrets.GodEmail.ToUpperInvariant()} "),
            ("BOOTSTRAP_GOD_PASSWORD", _secrets.GodPassword)).StartAsync();

        ApiAssert.Ok(await factory.CreateApiClient().LoginAsync(_secrets.GodEmail, _secrets.GodPassword));
    }

    private static IEnumerable<LogLine> BootstrapLogs(ApiFactory factory) => factory.Logs.Lines.Where(l =>
        l.Category == typeof(AuthDataInitializer).FullName && l.Level >= LogLevel.Warning);
}
