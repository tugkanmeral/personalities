using System.Text.Json;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Personalities.Api.Auth;
using Personalities.Api.Models;
using Personalities.Api.Services;
using Personalities.Api.Tests.Infrastructure;

namespace Personalities.Api.Tests.Tenancy;

/// <summary>Dashboard numbers per tenant, their cache, and chat titles of other users.</summary>
[Collection(TenancyFixture.Name)]
public class DashboardIsolationTests
{
    private const string Demographics = "/api/dashboard/demographics";
    private const string TokenUsage = "/api/dashboard/token-usage";

    private readonly TenancyFixture _app;

    public DashboardIsolationTests(TenancyFixture app)
    {
        _app = app;
        _app.Llm.Reset();
    }

    private static bool FromCache(JsonElement dashboard) => dashboard.GetProperty("cache").Flag("servedFromCache");

    private static TenantScope Scope(string tenantId) => new(tenantId, "test-user", false, true);

    [Fact]
    public async Task Writes_RefreshOnlyTheTenantsTheyConcern()
    {
        var package = await _app.AddPackageAsync();
        var (a, b) = (await _app.AddTenantAsync([package]), await _app.AddTenantAsync([package]));
        var inA = await _app.AddUserAsync(a, Roles.Manager);

        // Read as god, who shares the cache of the tenant's users and is told where the numbers come from
        async Task<(int Total, bool FromCache)> PersonasAsync(string tenant)
        {
            var dashboard = await _app.ReadAsync(_app.God.In(tenant), Demographics);
            return (dashboard.Number("totalPersonas"), FromCache(dashboard));
        }

        Assert.Equal((0, false), await PersonasAsync(a));
        Assert.Equal((0, false), await PersonasAsync(b));

        var own = await _app.AddPersonaAsync(inA);
        Assert.Equal((1, false), await PersonasAsync(a));
        Assert.Equal((0, true), await PersonasAsync(b));

        await _app.AddGlobalPersonaAsync(package);
        Assert.Equal((2, false), await PersonasAsync(a));
        Assert.Equal((1, false), await PersonasAsync(b));

        // Chats, arena rounds and their deletion
        async Task<(int Chats, int Arena, bool FromCache)> UsageAsync(string tenant)
        {
            var dashboard = await _app.ReadAsync(_app.God.In(tenant), TokenUsage);
            return (dashboard.Number("sessionCount"), dashboard.Number("arenaSessionCount"), FromCache(dashboard));
        }

        Assert.Equal((0, 0, false), await UsageAsync(a));
        Assert.Equal((0, 0, false), await UsageAsync(b));
        var chat = await _app.StartChatAsync(inA, [own]);
        Assert.Equal((1, 0, false), await UsageAsync(a));
        ApiAssert.Ok(await _app.PostAsync(inA, "/api/arena/ask", new { personaIds = new[] { own }, question = "?" }));
        Assert.Equal((1, 1, false), await UsageAsync(a));
        await _app.DeleteAsync(inA, $"/api/chat/sessions/{chat}");
        Assert.Equal((0, 1, false), await UsageAsync(a));

        // A refresh forced by one tenant is not a way to load the database for all
        ApiAssert.Ok(await _app.GetAsync(inA, TokenUsage + "?refresh=true"));
        Assert.Equal((0, 0, true), await UsageAsync(b));
    }

    [Fact]
    public async Task TokenUsage_CountsOnlyTheTenant_AndHidesTitlesOfOthers()
    {
        var package = await _app.AddPackageAsync();
        var persona = await _app.AddGlobalPersonaAsync(package);
        var (a, b) = (await _app.AddTenantAsync([package]), await _app.AddTenantAsync([package]));
        var (user, manager) = (await _app.AddUserAsync(a), await _app.AddUserAsync(a, Roles.Manager));

        async Task ChatAsync(Caller caller, string title, int messages)
        {
            var chat = await _app.StartChatAsync(caller, [persona], title);
            for (var i = 0; i < messages; i++)
            {
                ApiAssert.Ok(await _app.SayAsync(caller, chat, "Hello"));
            }
        }

        await ChatAsync(user, "TITLE-USER", messages: 1);
        await ChatAsync(manager, "TITLE-MANAGER", messages: 2);
        await ChatAsync(_app.God.In(a), "TITLE-GOD", messages: 1);
        await ChatAsync(_app.God.In(b), "TITLE-ELSEWHERE", messages: 3);
        foreach (var caller in new[] { manager, _app.God.In(b), _app.God.In(b) })
        {
            ApiAssert.Ok(await _app.PostAsync(caller, "/api/arena/ask", new { personaIds = new[] { persona }, question = "?" }));
        }

        // Asked twice in turn: whoever fills the cache must not decide what the next caller reads
        foreach (var caller in new[] { manager, _app.God.In(a), manager, _app.God.In(a) })
        {
            var usage = await _app.ReadAsync(caller, TokenUsage);
            Assert.Equal(3, usage.Number("sessionCount"));
            Assert.Equal(8, usage.Number("messageCount"));
            Assert.Equal(1, usage.Number("arenaSessionCount"));
            if (caller == manager)
            {
                Assert.Equal(3, usage.EnumerateObject().Count()); // no tokens and no chat titles
                continue;
            }

            Assert.Equal(4, usage.Number("assistantReplyCount"));
            Assert.Equal(4 * LlmStub.PromptTokens, usage.GetProperty("totals").Number("inputTokens"));
            Assert.Equal(4 * LlmStub.CompletionTokens, usage.GetProperty("totals").Number("outputTokens"));
            Assert.Equal(["1-on-1 chat", "1-on-1 chat", "TITLE-GOD"],
                usage.Items("sessions").Select(s => s.Text("title")).Order(StringComparer.Ordinal));
            Assert.DoesNotContain(user.UserId, usage.ToString());
        }

        // Without a tenant god sees the platform's usage, not the sum of all customers
        var platform = await _app.ReadAsync(_app.God, TokenUsage);
        Assert.DoesNotContain("TITLE-", platform.ToString());
        Assert.DoesNotContain(persona, platform.ToString());
    }

    [Fact]
    public async Task GodReadingATenantsDemographics_SharesTheTenantsView_NotThePlatforms()
    {
        var package = await _app.AddPackageAsync();
        await _app.AddGlobalPersonaAsync(package);
        var unlisted = await _app.AddPackageAsync(published: false);
        await _app.AddGlobalPersonaAsync(unlisted);
        var tenant = await _app.AddTenantAsync([package]);

        // God fills the platform's cache, the manager the tenant's
        Assert.Contains(unlisted, (await _app.GetAsync(_app.God, Demographics)).Body);
        var forManager = await _app.ReadAsync(await _app.AddUserAsync(tenant, Roles.Manager), Demographics);
        var asTenant = await _app.ReadAsync(_app.God.In(tenant), Demographics);

        Assert.Equal(1, asTenant.Number("totalPersonas"));
        Assert.Equal([package], asTenant.Items("availableLabels").Select(l => l.Text("label")));
        Assert.True(FromCache(asTenant));
        Assert.Equal(1, forManager.Number("totalPersonas"));

        // A manager of the system tenant does not share god's view of the platform
        var ofSystemTenant = await _app.Host.Get<DashboardService>().GetDemographicsAsync(Scope(SystemTenant.Id), null);
        Assert.False(ofSystemTenant.Cache.ServedFromCache);
        var platformManager = await _app.ReadAsync(await _app.AddUserAsync(SystemTenant.Id, Roles.Manager), Demographics);
        Assert.DoesNotContain("pack-", platformManager.ToString());
    }

    /// <summary>
    /// The write happens after the old numbers were read and before they are cached. In the same moment another
    /// tenant must be able to load its own numbers.
    /// </summary>
    [Fact]
    public async Task LoadThatRacesWithAWrite_IsNotServedAfterwards()
    {
        var (tenant, other) = (await _app.AddTenantAsync(), await _app.AddTenantAsync());
        var storage = new CommandRecorder(_app.Database, _app.Host.Get<PersonaCompilerService>());
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var dashboard = new DashboardService(
            storage.Personas, storage.Chats, cache, NullLogger<DashboardService>.Instance);

        storage.AfterNextRead(_app.Database.Settings.PersonasCollectionName, async () =>
        {
            await storage.Personas.SaveAsync(Scope(tenant), new PersonaInput { Name = "Added meanwhile" }, default);
            await dashboard.GetDemographicsAsync(Scope(other), null);
        });
        Assert.Equal(0, (await dashboard.GetDemographicsAsync(Scope(tenant), null)).TotalPersonas);
        var next = await dashboard.GetDemographicsAsync(Scope(tenant), null);
        Assert.Equal((1, false), (next.TotalPersonas, next.Cache.ServedFromCache));

        storage.AfterNextRead(_app.Database.Settings.ChatSessionsCollectionName, async () =>
        {
            await storage.Chats.InsertSessionAsync(Scope(tenant), new ChatSession(), default);
            await dashboard.GetTokenUsageAsync(Scope(other));
        });
        Assert.Equal(0, (await dashboard.GetTokenUsageAsync(Scope(tenant))).SessionCount);
        var usage = await dashboard.GetTokenUsageAsync(Scope(tenant));
        Assert.Equal((1, false), (usage.SessionCount, usage.Cache.ServedFromCache));
        Assert.True((await dashboard.GetTokenUsageAsync(Scope(tenant))).Cache.ServedFromCache);
    }
}
