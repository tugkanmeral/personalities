using System.Net;
using System.Text.Json;
using MongoDB.Bson;
using MongoDB.Driver;
using Personalities.Api.Auth;
using Personalities.Api.Models;
using Personalities.Api.Tests.Infrastructure;

namespace Personalities.Api.Tests.Endpoints;

/// <summary>Who opens a package, who can close it, and what closing does to the users at work.</summary>
[Collection(EndpointsCollection.Name)]
public class PackageTests(TenancyFixture app)
{
    private Task<ApiResult> ToggleAsync(Caller caller, string key, bool enabled) =>
        app.PutAsync(caller, $"/api/tenant/packages/{key}", new { enabled });

    private Task<ApiResult> AllowAsync(string tenant, params string[] keys) =>
        app.PutAsync(app.God, $"/api/tenants/{tenant}/allowed-packages", new { packageKeys = keys });

    private Task<ApiResult> PublishAsync(string key, bool published) =>
        app.PutAsync(app.God, $"/api/packages/{key}/publish", new { published });

    private Task<Tenant> StoredTenantAsync(string id) => app.Database.Tenants.Find(x => x.Id == id).SingleAsync();

    // ================= CLOSING A PACKAGE =================

    [Theory]
    [InlineData("toggle")]
    [InlineData("withdraw")]
    [InlineData("unpublish")]
    public async Task ClosingAPackage_HidesItsPersonasAtOnce_AndReopeningBringsTheChatsBack(string how)
    {
        app.Llm.Reset();
        var (package, kept) = (await app.AddPackageAsync(), await app.AddPackageAsync());
        var (tenant, other) = (await app.AddTenantAsync([package, kept]), await app.AddTenantAsync([package]));
        var persona = await app.AddGlobalPersonaAsync(package);
        var (inBoth, inKept) = (await app.AddGlobalPersonaAsync(package, kept), await app.AddGlobalPersonaAsync(kept));
        var manager = await app.AddUserAsync(tenant, Roles.Manager);
        var (user, neighbour) = (await app.AddUserAsync(tenant), await app.AddUserAsync(other, Roles.Manager));

        var chat = await app.StartChatAsync(user, [persona]);
        var group = await app.StartChatAsync(user, [inKept, persona]);
        var unaffected = await app.StartChatAsync(user, [inBoth]);
        ApiAssert.Ok(await app.SayAsync(user, chat, "Before"));
        Assert.Equal(3, await DashboardCountAsync(manager)); // fills the caches
        Assert.Equal(2, await DashboardCountAsync(neighbour));

        ApiAssert.Ok(await (how switch
        {
            "toggle" => ToggleAsync(manager, package, false),
            "withdraw" => AllowAsync(tenant, kept),
            _ => PublishAsync(package, false)
        }));

        var calls = app.Llm.Calls.Count;
        foreach (var caller in new[] { user, manager, app.God.In(tenant) })
        {
            Assert.Equal(new[] { inBoth, inKept }.Order(), (await app.ListIdsAsync(caller, "/api/personas")).Order());
            ApiAssert.Error(await app.GetAsync(caller, $"/api/personas/{persona}"), HttpStatusCode.NotFound, "persona_not_found");
        }

        Assert.Equal(2, await DashboardCountAsync(manager));
        Assert.Equal(2, (await app.ReadAsync(user, "/api/status")).Number("personaCount"));
        ApiAssert.Error(await app.PostAsync(manager, $"/api/personas/{persona}/clone"), HttpStatusCode.NotFound, "persona_not_found");
        ApiAssert.Error(await app.PostAsync(user, "/api/arena/ask", new { personaIds = new[] { inKept, persona }, question = "?" }),
            HttpStatusCode.NotFound, "persona_not_found");
        foreach (var closed in new[] { chat, group })
        {
            ApiAssert.Error(await app.SayAsync(user, closed, "Now"), HttpStatusCode.Conflict, "persona_unavailable");
            ApiAssert.Error(await app.SayAsync(user, closed, "Only the other", [inKept]), HttpStatusCode.Conflict, "persona_unavailable");
            ApiAssert.Error(await app.PostAsync(user, $"/api/chat/sessions/{closed}/compact"), HttpStatusCode.Conflict, "persona_unavailable");
            ApiAssert.Ok(await app.GetAsync(user, $"/api/chat/sessions/{closed}"));
            ApiAssert.Ok(await app.GetAsync(user, $"/api/chat/sessions/{closed}/messages"));
        }

        Assert.Equal(calls, app.Llm.Calls.Count); // nothing was paid for
        ApiAssert.Ok(await app.SayAsync(user, unaffected, "Still here"));

        // Only unpublishing concerns other tenants
        Assert.Equal(how == "unpublish" ? 0 : 2, await DashboardCountAsync(neighbour));
        Assert.Equal(how == "unpublish" ? 0 : 2, (await app.ListIdsAsync(neighbour, "/api/personas")).Length);

        switch (how)
        {
            case "toggle":
                Assert.True((await ToggleAsync(manager, package, true)).Json.Flag("isEnabled"));
                break;
            case "withdraw":
                // Allowing it again does not reopen it: that is the manager's decision
                Assert.Equal([kept], (await AllowAsync(tenant, package, kept)).Json.Texts("enabledPackageKeys"));
                ApiAssert.Error(await app.SayAsync(user, chat, "Now"), HttpStatusCode.Conflict, "persona_unavailable");
                Assert.False((await OfferedAsync(manager, package)).Flag("isEnabled"));
                ApiAssert.Ok(await ToggleAsync(manager, package, true));
                break;
            default:
                ApiAssert.Ok(await PublishAsync(package, true));
                break;
        }

        Assert.Equal(3, (await app.ListIdsAsync(user, "/api/personas")).Length);
        Assert.Equal(3, await DashboardCountAsync(manager));
        ApiAssert.Ok(await app.SayAsync(user, chat, "After"));
        ApiAssert.Ok(await app.SayAsync(user, group, "After"));
    }

    private async Task<int> DashboardCountAsync(Caller caller) =>
        (await app.ReadAsync(caller, "/api/dashboard/demographics")).Number("totalPersonas");

    private async Task<JsonElement> OfferedAsync(Caller manager, string key) =>
        (await app.ReadAsync(manager, "/api/tenant/packages")).EnumerateArray().Single(p => p.Text("key") == key);

    // ================= THE MANAGER'S SWITCHES =================

    [Fact]
    public async Task PackagesTheManagerCannotSwitch_AreIndistinguishable()
    {
        var (allowed, notAllowed, unpublished) =
            (await app.AddPackageAsync(), await app.AddPackageAsync(), await app.AddPackageAsync(published: false));
        var tenant = await app.AddTenantAsync([allowed, unpublished]);
        await app.ClosePackagesAsync(tenant);
        var other = await app.AddTenantAsync([notAllowed]);
        var manager = await app.AddUserAsync(tenant, Roles.Manager);

        foreach (var enabled in new[] { true, false })
        {
            var unknown = await ToggleAsync(manager, "no-such-package", enabled);
            ApiAssert.Error(unknown, HttpStatusCode.NotFound, "package_not_found");
            foreach (var (caller, key) in new[] { (manager, notAllowed), (manager.In(other), notAllowed), (manager, unpublished), (app.God.In(tenant), notAllowed) })
            {
                var result = await ToggleAsync(caller, key, enabled);
                Assert.Equal((unknown.Status, unknown.Body), (result.Status, result.Body));
            }
        }

        foreach (var body in new object[] { new { }, new { enabled = (bool?)null } })
        {
            var known = await app.PutAsync(manager, $"/api/tenant/packages/{allowed}", body);
            ApiAssert.Error(known, HttpStatusCode.BadRequest, "validation_error");
            Assert.Equal(known.Body, (await app.PutAsync(manager, $"/api/tenant/packages/{notAllowed}", body)).Body);
        }

        Assert.Empty((await StoredTenantAsync(tenant)).EnabledPackageKeys);
        Assert.Equal([notAllowed], (await StoredTenantAsync(other)).EnabledPackageKeys);
        Assert.Equal([allowed], (await app.ReadAsync(manager.In(other), "/api/tenant/packages")).EnumerateArray().Select(p => p.Text("key")));
    }

    [Fact]
    public async Task ParallelSwitchesAndWithdrawals_KeepBothListsConsistent()
    {
        var keys = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => app.AddPackageAsync()));
        var tenant = await app.AddTenantAsync(keys);
        await app.ClosePackagesAsync(tenant);
        var manager = await app.AddUserAsync(tenant, Roles.Manager);

        var enabled = await Task.WhenAll(keys.Select(k => ToggleAsync(manager, k, true)));
        Assert.All(enabled, ApiAssert.Ok);
        Assert.Equal(keys.Order(), (await StoredTenantAsync(tenant)).EnabledPackageKeys.Order());

        await Task.WhenAll(keys.Select(k => ToggleAsync(manager, k, false)).Append(AllowAsync(tenant, keys[..2]))
            .Concat(keys.Select(k => ToggleAsync(manager, k, true))));
        var stored = await StoredTenantAsync(tenant);
        Assert.Equal(keys[..2], stored.AllowedPackageKeys);
        Assert.Empty(stored.EnabledPackageKeys.Except(stored.AllowedPackageKeys));
        Assert.Equal(stored.EnabledPackageKeys.Count, stored.EnabledPackageKeys.Distinct().Count());
    }

    // ================= THE CATALOG =================

    [Fact]
    public async Task God_MaintainsTheCatalog()
    {
        var key = $"pack-{Guid.NewGuid():N}";
        var path = $"/api/packages/{key}";
        object Details(string name) => new { key, displayName = name, description = "", category = "", isDefaultIncluded = false };

        var created = await app.PostAsync(app.God, "/api/packages", Details(" First "));
        ApiAssert.Ok(created);
        Assert.Equal((key, "First", false, 0), (created.Json.Text("key"), created.Json.Text("displayName"),
            created.Json.Flag("isPublished"), created.Json.Number("personaCount")));
        ApiAssert.Error(await app.PostAsync(app.God, "/api/packages", Details("Second")), HttpStatusCode.Conflict, "package_exists");

        // A new key in the body of an edit is ignored: personas and tenants refer to it
        var edited = await app.PutAsync(app.God, path,
            new { key = "renamed", displayName = "Edited", description = "D", category = "C", isDefaultIncluded = true, isPublished = true });
        Assert.Equal((key, "Edited", "D", "C", true, false), (edited.Json.Text("key"), edited.Json.Text("displayName"),
            edited.Json.Text("description"), edited.Json.Text("category"), edited.Json.Flag("isDefaultIncluded"), edited.Json.Flag("isPublished")));

        Assert.True((await PublishAsync(key, true)).Json.Flag("isPublished"));
        ApiAssert.Error(await app.PutAsync(app.God, path + "/publish", new { }), HttpStatusCode.BadRequest, "validation_error");
        Assert.True((await StoredPackageAsync(key))!["IsPublished"].AsBoolean);

        ApiAssert.Error(await PublishAsync("no-such-package", true), HttpStatusCode.NotFound, "package_not_found");
        ApiAssert.Error(await app.PutAsync(app.God, "/api/packages/no-such-package", Details("X")), HttpStatusCode.NotFound, "package_not_found");
        Assert.Null(await StoredPackageAsync("no-such-package"));

        foreach (var (body, field) in new (object, string)[]
                 {
                     (new { displayName = "X", description = "", category = "", isDefaultIncluded = false }, "Key"),
                     (new { key = "Not Kebab", displayName = "X", description = "", category = "", isDefaultIncluded = false }, "Key"),
                     (new { key = "a--b", displayName = "X", description = "", category = "", isDefaultIncluded = false }, "Key"),
                     (new { key = new string('a', 65), displayName = "X", description = "", category = "", isDefaultIncluded = false }, "Key"),
                     (new { key = "ok", displayName = "", description = "", category = "", isDefaultIncluded = false }, "Display name"),
                     (new { key = "ok", displayName = "X", category = "", isDefaultIncluded = false }, "Description"),
                     (new { key = "ok", displayName = "X", description = new string('a', 1001), category = "", isDefaultIncluded = false }, "Description"),
                     (new { key = "ok", displayName = "X", description = "", category = new string('a', 101), isDefaultIncluded = false }, "Category"),
                     (new { key = "ok", displayName = "X", description = "", category = "" }, "Default included")
                 })
        {
            var result = await app.PostAsync(app.God, "/api/packages", body);
            ApiAssert.Error(result, HttpStatusCode.BadRequest, "validation_error");
            Assert.StartsWith(field, result.Json.Text("error"));
        }

        Task<BsonDocument?> StoredPackageAsync(string id) =>
            app.Database.Packages.Find(x => x.Id == id).As<BsonDocument?>().FirstOrDefaultAsync();
    }

    [Fact]
    public async Task PersonaCount_IgnoresPersonasOfTenants()
    {
        var (package, empty) = (await app.AddPackageAsync(), await app.AddPackageAsync());
        var tenant = await app.AddTenantAsync([package, empty]);
        var manager = await app.AddUserAsync(tenant, Roles.Manager);
        await app.AddGlobalPersonaAsync(package, "something-else");
        await app.AddGlobalPersonaAsync(package);
        await app.AddPersonaAsync(manager, "Own", package, empty);
        await app.AddPersonaAsync(app.God.In(tenant), "Own too", package);

        foreach (var (caller, path) in new[] { (app.God, "/api/packages"), (manager, "/api/tenant/packages") })
        {
            var counts = (await app.ReadAsync(caller, path)).EnumerateArray().ToDictionary(p => p.Text("key"), p => p.Number("personaCount"));
            Assert.Equal((2, 0), (counts[package], counts[empty]));
        }

        Assert.Equal(2, (await PublishAsync(package, true)).Json.Number("personaCount"));
        Assert.Equal(2, (await ToggleAsync(manager, package, true)).Json.Number("personaCount"));
    }
}
