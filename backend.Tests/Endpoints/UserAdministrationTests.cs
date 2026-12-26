using System.Net;
using System.Text.Json;
using MongoDB.Bson;
using MongoDB.Driver;
using Personalities.Api.Auth;
using Personalities.Api.Models;
using Personalities.Api.Tests.Infrastructure;

namespace Personalities.Api.Tests.Endpoints;

/// <summary>/api/users, seen by honest managers and by accounts that try to get more than they have.</summary>
[Collection(EndpointsCollection.Name)]
public class UserAdministrationTests(TenancyFixture app)
{
    private ApiClient Client => app.Api.Client;

    private static object NewUser(string? email = null, string role = "user", string? password = null) => new
    {
        email = email ?? TestSecrets.NewEmail("new"), displayName = "New", password = password ?? TestSecrets.NewPassword(), role
    };

    private static object Edit(string role = "user", bool isActive = true, string displayName = "Edited") =>
        new { displayName, role, isActive };

    private Task<ApiResult> ResetAsync(Caller caller, string userId, string? newPassword = null) => app.PostAsync(
        caller, $"/api/users/{userId}/reset-password", new { newPassword = newPassword ?? TestSecrets.NewPassword() });

    /// <summary>The three ways to touch an existing account.</summary>
    private (string Name, Func<Caller, string, Task<ApiResult>> Send)[] Changes =>
    [
        ("edit", (caller, id) => app.PutAsync(caller, $"/api/users/{id}", Edit())),
        ("reset", (caller, id) => ResetAsync(caller, id)),
        ("deactivate", (caller, id) => app.DeleteAsync(caller, $"/api/users/{id}"))
    ];

    private Task<BsonDocument> StoredUserAsync(string id) =>
        app.Database.Users.Find(x => x.Id == id).As<BsonDocument>().SingleAsync();

    private Task<long> CountUsersAsync(string tenantId) =>
        app.Database.Users.CountDocumentsAsync(x => x.TenantId == tenantId);

    // ================= LIFE OF AN ACCOUNT =================

    [Fact]
    public async Task Account_CanBeCreatedEditedResetDeactivatedAndReactivated()
    {
        var manager = await app.AddUserAsync(await app.AddTenantAsync(), Roles.Manager);
        var (email, first, second) = (TestSecrets.NewEmail("life"), TestSecrets.NewPassword(), TestSecrets.NewPassword());

        var created = await app.PostAsync(manager, "/api/users", NewUser($" {email} ", password: first));
        ApiAssert.Ok(created);
        Assert.Equal(email, created.Json.Text("email"));
        Assert.True(created.Json.Flag("isActive"));
        var path = $"/api/users/{created.Json.Text("id")}";

        async Task<ApiResult> AssertSignsInAsync(string password)
        {
            var login = await Client.LoginAsync(email, password);
            ApiAssert.Ok(login);
            ApiAssert.Ok(await Client.GetAsync("/api/personas", login.AccessToken));
            return login;
        }

        async Task AssertEndedAsync(ApiResult session)
        {
            ApiAssert.Error(await Client.GetAsync("/api/personas", session.AccessToken), HttpStatusCode.Unauthorized, "unauthenticated");
            ApiAssert.Error(await Client.RefreshAsync(session.RefreshToken), HttpStatusCode.Unauthorized, "invalid_refresh_token");
        }

        // A rename leaves the session alone, a new role ends it
        var session = await AssertSignsInAsync(first);
        var renamed = await app.PutAsync(manager, path, Edit(displayName: " Renamed "));
        ApiAssert.Ok(renamed);
        Assert.Equal("Renamed", renamed.Json.Text("displayName"));
        ApiAssert.Ok(await Client.GetAsync("/api/personas", session.AccessToken));
        ApiAssert.Ok(await app.PutAsync(manager, path, Edit("manager")));
        await AssertEndedAsync(session);

        session = await AssertSignsInAsync(first);
        ApiAssert.Ok(await Client.GetAsync("/api/users", session.AccessToken));
        ApiAssert.Ok(await app.PostAsync(manager, path + "/reset-password", new { newPassword = second }));
        await AssertEndedAsync(session);
        ApiAssert.Error(await Client.LoginAsync(email, first), HttpStatusCode.Unauthorized, "invalid_credentials");

        session = await AssertSignsInAsync(second);
        Assert.Equal(HttpStatusCode.NoContent, (await app.DeleteAsync(manager, path)).Status);
        await AssertEndedAsync(session);
        ApiAssert.Error(await Client.LoginAsync(email, second), HttpStatusCode.Unauthorized, "invalid_credentials");
        Assert.Equal(HttpStatusCode.NoContent, (await app.DeleteAsync(manager, path)).Status);
        var listed = Assert.Single((await app.ReadAsync(manager, "/api/users")).EnumerateArray(), u => u.Text("email") == email);
        Assert.False(listed.Flag("isActive"));

        // A reset must not switch the account on, and activation must not revive old sessions
        ApiAssert.Ok(await ResetAsync(manager, listed.Text("id"), first));
        ApiAssert.Error(await Client.LoginAsync(email, first), HttpStatusCode.Unauthorized, "invalid_credentials");
        ApiAssert.Ok(await app.PutAsync(manager, path, Edit()));
        await AssertEndedAsync(session);
        await AssertSignsInAsync(first);
    }

    [Fact]
    public async Task Responses_ContainOnlyTheContractFields()
    {
        var tenant = await app.AddTenantAsync();
        var manager = await app.AddUserAsync(tenant, Roles.Manager);
        string[] fields =
        [
            "createdAtUtc", "displayName", "email", "extraPermissions", "id", "isActive", "lastLoginAtUtc",
            "revokedPermissions", "role"
        ];

        var created = await app.PostAsync(manager, "/api/users", NewUser());
        var id = created.Json.Text("id");
        var added = await app.PostAsync(app.God, $"/api/tenants/{tenant}/managers", NewUser());
        Assert.Equal("manager", added.Json.Text("role"));
        var all = (await app.ReadAsync(manager, "/api/users")).EnumerateArray().ToList();
        Assert.Equal(3, all.Count);
        foreach (var user in all.Append(created.Json).Append(added.Json)
                     .Append((await app.PutAsync(manager, $"/api/users/{id}", Edit())).Json)
                     .Append((await ResetAsync(manager, id)).Json))
        {
            Assert.Equal(fields, user.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));
        }
    }

    // ================= BORDERS =================

    [Fact]
    public async Task UserOfAnotherTenant_IsIndistinguishableFromAMissingOne()
    {
        var (own, other) = (await app.AddTenantAsync(), await app.AddTenantAsync());
        var manager = await app.AddUserAsync(own, Roles.Manager);
        await app.AddUserAsync(own, Roles.Manager);
        var victims = new[] { (await app.AddUserAsync(other)).UserId, (await app.AddUserAsync(other, Roles.Manager)).UserId, app.God.UserId };
        var before = await Task.WhenAll(victims.Select(StoredUserAsync));

        foreach (var caller in new[] { manager, manager.In(other), app.God.In(own), app.God })
        {
            foreach (var (_, send) in Changes)
            {
                var missing = await send(caller, "no-such-user");
                ApiAssert.Error(missing, HttpStatusCode.NotFound, "user_not_found");
                foreach (var victim in victims)
                {
                    var result = await send(caller, victim);
                    Assert.Equal((missing.Status, missing.Body), (result.Status, result.Body));
                }
            }

            var listed = await app.ListIdsAsync(caller, "/api/users");
            Assert.Empty(listed.Intersect(victims));
        }

        // God inside the other tenant reaches its users, but still no god account
        Assert.Equal(victims[..2].Order(), (await app.ListIdsAsync(app.God.In(other), "/api/users")).Order());
        foreach (var (_, send) in Changes)
        {
            ApiAssert.Error(await send(app.God.In(other), app.God.UserId), HttpStatusCode.NotFound, "user_not_found");
        }

        Assert.Equal(before, await Task.WhenAll(victims.Select(StoredUserAsync)));
    }

    [Fact]
    public async Task ExtraFieldsInTheBody_HaveNoEffect()
    {
        var (own, other) = (await app.AddTenantAsync(), await app.AddTenantAsync());
        var manager = await app.AddUserAsync(own, Roles.Manager);
        const string chosenId = "chosen-by-the-client";

        var created = await app.PostAsync(manager.In(other), "/api/users", new
        {
            id = chosenId, tenantId = other, email = TestSecrets.NewEmail("x"), displayName = "X", password = TestSecrets.NewPassword(),
            role = "user", isGod = true, isActive = false, extraPermissions = new[] { "users:manage" },
            permissions = new[] { "tenants:manage" }, securityStamp = "known", passwordHash = "known"
        });
        ApiAssert.Ok(created);
        var id = created.Json.Text("id");
        Assert.NotEqual(chosenId, id);
        await AssertPlainAsync();

        ApiAssert.Ok(await app.PutAsync(manager, $"/api/users/{id}", new
        {
            displayName = "X", role = "user", isActive = true, id = app.God.UserId, tenantId = other,
            email = "changed@example.test", permissions = new[] { "users:manage" }, securityStamp = "known", passwordHash = "known"
        }));
        await AssertPlainAsync();
        Assert.Equal(0, await CountUsersAsync(other));

        async Task AssertPlainAsync()
        {
            var stored = await app.Api.GetUserAsync(id);
            Assert.Equal((own, "user", true), (stored.TenantId, stored.Role, stored.IsActive));
            Assert.Empty(stored.ExtraPermissions);
            Assert.Equal(created.Json.Text("email"), stored.Email);
            Assert.NotEqual("known", stored.SecurityStamp);
            Assert.NotEqual("known", stored.PasswordHash);
        }
    }

    // ================= PRIVILEGE ESCALATION =================

    /// <summary>A manager without personas:write must not get it back through somebody else's account.</summary>
    [Fact]
    public async Task ReducedManager_CannotCreateOrTakeOverAStrongerAccount()
    {
        var tenant = await app.AddTenantAsync();
        var weak = await app.AddUserAsync(tenant, Roles.Manager, revoked: ["personas:write"]);
        await app.AddUserAsync(tenant, Roles.Manager);
        var targets = new[]
        {
            await app.AddUserAsync(tenant, Roles.Manager),
            await app.AddUserAsync(tenant, Roles.User, extra: ["personas:write"]),
            await AddInactiveAsync(Roles.Manager)
        };
        var plain = await app.AddUserAsync(tenant);
        var ids = targets.Append(plain).Select(t => t.UserId).ToArray();
        var before = await Task.WhenAll(ids.Select(StoredUserAsync));
        var count = await CountUsersAsync(tenant);

        var attempts = new List<(string Name, Task<ApiResult> Result)>
        {
            ("create a manager", app.PostAsync(weak, "/api/users", NewUser(role: "manager"))),
            ("promote a user", app.PutAsync(weak, $"/api/users/{plain.UserId}", Edit("manager")))
        };
        foreach (var target in targets)
        {
            attempts.AddRange(Changes.Select(c => (c.Name, c.Send(weak, target.UserId))));
            attempts.Add(("rename", app.PutAsync(weak, $"/api/users/{target.UserId}", Edit("manager"))));
        }

        foreach (var (name, result) in attempts)
        {
            Assert.True((await result).Status == HttpStatusCode.Forbidden, $"{name}: {(await result).Status}");
            ApiAssert.Error(await result, HttpStatusCode.Forbidden, "insufficient_rights");
        }

        Assert.Equal(before, await Task.WhenAll(ids.Select(StoredUserAsync)));
        Assert.Equal(count, await CountUsersAsync(tenant));

        // Accounts with the same or fewer rights stay manageable
        var equal = await app.AddUserAsync(tenant, Roles.Manager, revoked: ["personas:write"]);
        ApiAssert.Ok(await ResetAsync(weak, equal.UserId));
        ApiAssert.Ok(await app.PostAsync(weak, "/api/users", NewUser()));
        ApiAssert.Ok(await app.PutAsync(weak, $"/api/users/{plain.UserId}", Edit()));
        ApiAssert.Ok(await ResetAsync(weak, plain.UserId));
        Assert.Equal(HttpStatusCode.NoContent, (await app.DeleteAsync(weak, $"/api/users/{plain.UserId}")).Status);

        async Task<Caller> AddInactiveAsync(string role)
        {
            var user = await app.AddUserAsync(tenant, role);
            await app.Api.SetUserAsync(user.UserId, Builders<AppUser>.Update.Set(x => x.IsActive, false));
            return user;
        }
    }

    /// <summary>users:manage as an extra permission does not turn a user into a manager.</summary>
    [Fact]
    public async Task UserWithUsersManage_ManagesOnlyPlainUsers()
    {
        var tenant = await app.AddTenantAsync();
        var helper = await app.AddUserAsync(tenant, extra: ["users:manage"]);
        var (manager, plain) = (await app.AddUserAsync(tenant, Roles.Manager), await app.AddUserAsync(tenant));
        await app.AddUserAsync(tenant, Roles.Manager);

        ApiAssert.Error(await app.PostAsync(helper, "/api/users", NewUser(role: "manager")), HttpStatusCode.Forbidden, "insufficient_rights");
        foreach (var (_, send) in Changes)
        {
            ApiAssert.Error(await send(helper, manager.UserId), HttpStatusCode.Forbidden, "insufficient_rights");
        }

        ApiAssert.Error(await app.PutAsync(helper, $"/api/users/{helper.UserId}", Edit("manager")), HttpStatusCode.Conflict, "self_change");
        ApiAssert.Ok(await app.PostAsync(helper, "/api/users", NewUser()));
        ApiAssert.Ok(await ResetAsync(helper, plain.UserId));

        // Somebody who lost chat:use cannot hand it out either
        var restricted = await app.AddUserAsync(tenant, Roles.Manager, revoked: ["chat:use"]);
        ApiAssert.Error(await app.PostAsync(restricted, "/api/users", NewUser()), HttpStatusCode.Forbidden, "insufficient_rights");
        ApiAssert.Error(await ResetAsync(restricted, plain.UserId), HttpStatusCode.Forbidden, "insufficient_rights");
    }

    [Fact]
    public async Task PermissionLists_AreForGodOnly_AndNeverContainGodPermissions()
    {
        var tenant = await app.AddTenantAsync();
        var manager = await app.AddUserAsync(tenant, Roles.Manager);
        var user = await app.AddUserAsync(tenant);
        var before = await StoredUserAsync(user.UserId);

        Task<ApiResult> PutAsync(Caller caller, string[]? extra, string[]? revoked, string? id = null) =>
            app.PutAsync(caller, $"/api/users/{id ?? user.UserId}", new
            {
                displayName = "Changed", role = "user", isActive = true, extraPermissions = extra, revokedPermissions = revoked
            });

        foreach (var (extra, revoked) in new (string[]?, string[]?)[] { ([], null), (null, []), (["dashboard:read"], []), (null, ["chat:use"]) })
        {
            ApiAssert.Error(await PutAsync(manager, extra, revoked), HttpStatusCode.Forbidden, "forbidden");
            ApiAssert.Error(await PutAsync(manager, extra, revoked, manager.UserId), HttpStatusCode.Forbidden, "forbidden");
        }

        foreach (var bad in new[]
                 {
                     "tenants:manage", "tenants:impersonate", "packages:publish", "system:llm-config", "personas:inspect", "no:such", "", "CHAT:USE", " chat:use", null
                 })
        {
            ApiAssert.Error(await PutAsync(app.God.In(tenant), ["dashboard:read", bad!], null), HttpStatusCode.BadRequest, "invalid_permission");
            ApiAssert.Error(await PutAsync(app.God.In(tenant), null, [bad!]), HttpStatusCode.BadRequest, "invalid_permission");
        }

        Assert.Equal(before, await StoredUserAsync(user.UserId));

        // Duplicates collapse; sending the same set again changes nothing and keeps the session
        Assert.Equal(["dashboard:read"],
            (await PutAsync(app.God.In(tenant), ["dashboard:read", "dashboard:read"], null)).Json.Texts("extraPermissions"));
        var stamp = (await StoredUserAsync(user.UserId))["SecurityStamp"];
        ApiAssert.Ok(await PutAsync(app.God.In(tenant), ["dashboard:read"], []));
        Assert.Equal(stamp, (await StoredUserAsync(user.UserId))["SecurityStamp"]);
    }

    // ================= CONFLICTS AND INPUT =================

    [Fact]
    public async Task Self_LastManager_Limit_AndTakenEmail_AreConflicts()
    {
        var (tenant, other) = (await app.AddTenantAsync(), await app.AddTenantAsync());
        var manager = await app.AddUserAsync(tenant, Roles.Manager);
        var self = $"/api/users/{manager.UserId}";
        var foreigner = (await app.Api.GetUserAsync((await app.AddUserAsync(other)).UserId)).Email;
        var colleague = (await app.Api.GetUserAsync((await app.AddUserAsync(tenant)).UserId)).Email;

        foreach (var attempt in new[]
                 {
                     app.PutAsync(manager, self, Edit("user")),
                     app.PutAsync(manager, self, Edit("manager", isActive: false)),
                     app.DeleteAsync(manager, self),
                     ResetAsync(manager, manager.UserId)
                 })
        {
            ApiAssert.Error(await attempt, HttpStatusCode.Conflict, "self_change");
        }

        ApiAssert.Ok(await app.PutAsync(manager, self, Edit("manager", displayName: "New name"))); // as the UI sends a rename

        foreach (var attempt in new[]
                 {
                     app.PutAsync(app.God.In(tenant), self, Edit("user")),
                     app.PutAsync(app.God.In(tenant), self, Edit("manager", isActive: false)),
                     app.DeleteAsync(app.God.In(tenant), self)
                 })
        {
            ApiAssert.Error(await attempt, HttpStatusCode.Conflict, "last_manager");
        }

        // The answer must not say in which tenant the address exists
        var inOwn = await app.PostAsync(manager, "/api/users", NewUser(colleague.ToUpperInvariant()));
        var elsewhere = await app.PostAsync(manager, "/api/users", NewUser(foreigner));
        ApiAssert.Error(inOwn, HttpStatusCode.Conflict, "email_in_use");
        Assert.Equal(inOwn.Body, elsewhere.Body);

        await app.SetTenantAsync(tenant, Builders<Tenant>.Update.Set(x => x.MaxUsers, 2));
        ApiAssert.Error(await app.PostAsync(manager, "/api/users", NewUser()), HttpStatusCode.Conflict, "user_limit_reached");
        Assert.Equal(2, await CountUsersAsync(tenant));
    }

    public static TheoryData<string, string> InvalidUsers => new()
    {
        { """{"displayName":"X","password":"long-enough-1","role":"user"}""", "validation_error" },
        { """{"email":"not-an-address","displayName":"X","password":"long-enough-1","role":"user"}""", "validation_error" },
        { """{"email":"x@example.test","displayName":" ","password":"long-enough-1","role":"user"}""", "validation_error" },
        { """{"email":"x@example.test","displayName":"X","password":"too-short","role":"user"}""", "invalid_password" },
        { """{"email":"x@example.test","displayName":"X","role":"user"}""", "invalid_password" },
        { """{"email":"x@example.test","displayName":"X","password":"long-enough-1"}""", "invalid_role" },
        { """{"email":"x@example.test","displayName":"X","password":"long-enough-1","role":"god"}""", "invalid_role" },
        { """{"email":"x@example.test","displayName":"X","password":"long-enough-1","role":"Manager"}""", "invalid_role" }
    };

    [Theory]
    [MemberData(nameof(InvalidUsers))]
    public async Task InvalidNewUser_IsRefused(string body, string code)
    {
        var tenant = await app.AddTenantAsync();
        var manager = await app.AddUserAsync(tenant, Roles.Manager);

        ApiAssert.Error(await app.PostAsync(manager, "/api/users", JsonDocument.Parse(body)), HttpStatusCode.BadRequest, code);
        Assert.Equal(1, await CountUsersAsync(tenant));
    }

    [Fact]
    public async Task IncompleteOrTooLongFields_AreNamedAndChangeNothing()
    {
        var tenant = await app.AddTenantAsync();
        var manager = await app.AddUserAsync(tenant, Roles.Manager);
        var user = await app.AddUserAsync(tenant);
        var before = await StoredUserAsync(user.UserId);
        var path = $"/api/users/{user.UserId}";
        var longText = new string('a', 300);

        foreach (var (attempt, field, code) in new[]
                 {
                     (app.PutAsync(manager, path, new { role = "user", isActive = true }), "Display name", "validation_error"),
                     (app.PutAsync(manager, path, new { displayName = "X", role = "user" }), "Active", "validation_error"),
                     (app.PutAsync(manager, path, new { displayName = "X", isActive = true }), "Role", "invalid_role"),
                     (app.PutAsync(manager, path, Edit("god")), "Role", "invalid_role"),
                     (app.PutAsync(manager, path, Edit(displayName: longText)), "Display name", "validation_error"),
                     (app.PostAsync(manager, "/api/users", NewUser($"{longText}@example.test")), "Email", "validation_error"),
                     (ResetAsync(manager, user.UserId, "short"), "Password", "invalid_password"),
                     (ResetAsync(manager, user.UserId, longText), "Password", "invalid_password"),
                     (app.PostAsync(manager, path + "/reset-password", new { }), "Password", "invalid_password")
                 })
        {
            var result = await attempt;
            ApiAssert.Error(result, HttpStatusCode.BadRequest, code);
            Assert.StartsWith(field, result.Json.Text("error"));
        }

        Assert.Equal(before, await StoredUserAsync(user.UserId));
    }

    // ================= AT THE SAME TIME =================

    [Fact]
    public async Task ParallelChanges_NeverBreakTheLimitOrRemoveTheLastManager()
    {
        var tenant = await app.AddTenantAsync();
        await app.SetTenantAsync(tenant, Builders<Tenant>.Update.Set(x => x.MaxUsers, 4));
        var managers = new[] { await app.AddUserAsync(tenant, Roles.Manager), await app.AddUserAsync(tenant, Roles.Manager) };

        var created = await Task.WhenAll(Enumerable.Range(0, 6)
            .Select(i => app.PostAsync(managers[i % 2], "/api/users", NewUser())));
        Assert.Equal(2, created.Count(r => r.Status == HttpStatusCode.OK));
        Assert.All(created.Where(r => r.Status != HttpStatusCode.OK),
            r => ApiAssert.Error(r, HttpStatusCode.Conflict, "user_limit_reached"));

        // Each removes the other: one succeeds, the other is stopped by the rule or is signed out already
        var removed = await Task.WhenAll(
            app.DeleteAsync(managers[0], $"/api/users/{managers[1].UserId}"),
            app.PutAsync(managers[1], $"/api/users/{managers[0].UserId}", Edit()));
        Assert.Single(removed, r => r.Status is HttpStatusCode.OK or HttpStatusCode.NoContent);
        Assert.Single(removed, r => r.CodeOrNull() is "last_manager" or "unauthenticated");
        Assert.Equal(1, await app.Database.Users.CountDocumentsAsync(
            x => x.TenantId == tenant && x.Role == Roles.Manager && x.IsActive));
    }

    [Fact]
    public async Task ParallelResets_LeaveExactlyOneWorkingPassword()
    {
        var tenant = await app.AddTenantAsync();
        var manager = await app.AddUserAsync(tenant, Roles.Manager);
        var user = await app.Api.CreateUserAsync(tenant);
        var passwords = Enumerable.Range(0, 4).Select(_ => TestSecrets.NewPassword()).ToArray();

        var results = await Task.WhenAll(passwords.Select(p => ResetAsync(manager, user.Id, p)));
        Assert.All(results.Where(r => r.Status != HttpStatusCode.OK), r => ApiAssert.Error(r, HttpStatusCode.Conflict, "conflict"));

        var logins = await Task.WhenAll(passwords.Select(p => Client.LoginAsync(user.Email, p)));
        var working = Assert.Single(Enumerable.Range(0, 4), i => logins[i].Status == HttpStatusCode.OK);
        Assert.Equal(HttpStatusCode.OK, results[working].Status);
    }
}

file static class Results
{
    /// <summary>The error code, or null for answers without a body.</summary>
    public static string? CodeOrNull(this ApiResult result) => result.Body.StartsWith('{') ? result.Code : null;
}
