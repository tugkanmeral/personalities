using System.Net;
using MongoDB.Bson;
using MongoDB.Driver;
using Personalities.Api.Auth;
using Personalities.Api.Models;
using Personalities.Api.Tests.Infrastructure;

namespace Personalities.Api.Tests.Endpoints;

[Collection(EndpointsCollection.Name)]
public class TenantAdministrationTests(TenancyFixture app)
{
    private ApiClient Client => app.Api.Client;

    private static string NewSlug() => $"acme-{Guid.NewGuid():N}";

    private static object NewTenant(
        string slug, string? email = null, string? password = null, string[]? allowed = null, int maxUsers = 0) => new
    {
        name = "Acme", slug, plan = "pro", maxUsers, maxCustomPersonas = 3, allowedPackageKeys = allowed,
        manager = new
        {
            email = email ?? TestSecrets.NewEmail("boss"), displayName = "Boss", password = password ?? TestSecrets.NewPassword()
        }
    };

    private static object Settings(string status = "Active", int maxUsers = 0) =>
        new { name = "Acme", status, plan = "", maxUsers, maxCustomPersonas = 0 };

    private Task<ApiResult> CreateAsync(object body) => app.PostAsync(app.God, "/api/tenants", body);

    private Task<long> CountTenantsAsync(params string[] slugs) =>
        app.Database.Tenants.CountDocumentsAsync(x => slugs.Contains(x.Slug));

    // ================= CREATE =================

    [Fact]
    public async Task NewTenant_StartsWithNothingEnabled_UntilItsManagerOpensAPackage()
    {
        var (package, unpublished) = (await app.AddPackageAsync(), await app.AddPackageAsync(published: false));
        var persona = await app.AddGlobalPersonaAsync(package);
        var (slug, email, password) = (NewSlug(), TestSecrets.NewEmail("boss"), TestSecrets.NewPassword());

        var created = await CreateAsync(NewTenant(slug, email, password, [package, unpublished, package], maxUsers: 5));
        ApiAssert.Ok(created);
        var tenant = created.Json;
        Assert.Equal((slug, "Active", "pro", 5, 3, 1), (tenant.Text("slug"), tenant.Text("status"), tenant.Text("plan"),
            tenant.Number("maxUsers"), tenant.Number("maxCustomPersonas"), tenant.Number("userCount")));
        Assert.False(tenant.Flag("isSystem"));
        Assert.Equal([package, unpublished], tenant.Texts("allowedPackageKeys"));
        Assert.Empty(tenant.Items("enabledPackageKeys"));

        var login = await Client.LoginAsync(email, password);
        ApiAssert.Ok(login);
        Assert.Equal("manager", login.Json.GetProperty("user").Text("role"));
        var manager = new Caller(login.Json.GetProperty("user").Text("id"), login.AccessToken);
        Assert.Empty(await app.ListIdsAsync(manager, "/api/personas"));

        var offered = Assert.Single((await app.ReadAsync(manager, "/api/tenant/packages")).EnumerateArray());
        Assert.Equal((package, false), (offered.Text("key"), offered.Flag("isEnabled")));
        ApiAssert.Ok(await app.PutAsync(manager, $"/api/tenant/packages/{package}", new { enabled = true }));
        Assert.Equal([persona], await app.ListIdsAsync(manager, "/api/personas"));
    }

    [Fact]
    public async Task AllowedPackages_DefaultToTheIncludedOnes_AndAnEmptyListMeansNone()
    {
        var (included, other) = (await app.AddPackageAsync(), await app.AddPackageAsync());
        await app.Database.Packages.UpdateOneAsync(
            x => x.Id == included, Builders<PersonaPackage>.Update.Set(x => x.IsDefaultIncluded, true));

        var byDefault = (await CreateAsync(NewTenant(NewSlug()))).Json;
        Assert.Contains(included, byDefault.Texts("allowedPackageKeys"));
        Assert.DoesNotContain(other, byDefault.Texts("allowedPackageKeys"));
        Assert.Empty(byDefault.Items("enabledPackageKeys"));

        Assert.Empty((await CreateAsync(NewTenant(NewSlug(), allowed: []))).Json.Items("allowedPackageKeys"));
    }

    [Fact]
    public async Task RefusedCreation_LeavesNeitherATenantNorAUser()
    {
        var takenEmail = TestSecrets.NewEmail("taken");
        var takenSlug = NewSlug();
        ApiAssert.Ok(await CreateAsync(NewTenant(takenSlug, takenEmail)));
        var (slug, email) = (NewSlug(), TestSecrets.NewEmail("never"));

        // One after another: a creation holds its slug until it is rolled back
        foreach (var (body, status, code) in new (object, HttpStatusCode, string)[]
                 {
                     (NewTenant(slug, takenEmail), HttpStatusCode.Conflict, "email_in_use"),
                     (NewTenant(slug, takenEmail.ToUpperInvariant()), HttpStatusCode.Conflict, "email_in_use"),
                     (NewTenant(slug, email, "short"), HttpStatusCode.BadRequest, "invalid_password"),
                     (NewTenant(slug, "nobody"), HttpStatusCode.BadRequest, "validation_error"),
                     (NewTenant(slug, email, allowed: ["no-such-package"]), HttpStatusCode.BadRequest, "unknown_package"),
                     (NewTenant(slug, email, allowed: [null!]), HttpStatusCode.BadRequest, "unknown_package"),
                     (NewTenant(slug, email, maxUsers: -1), HttpStatusCode.BadRequest, "validation_error"),
                     (NewTenant(takenSlug, email), HttpStatusCode.Conflict, "slug_in_use"),
                     (NewTenant(SystemTenant.Id, email), HttpStatusCode.Conflict, "slug_in_use")
                 })
        {
            ApiAssert.Error(await CreateAsync(body), status, code);
        }

        foreach (var bad in new[] { "", " ", "Acme", "acme corp", "acme--corp", "-acme", "acme-", "acmé", "acme/x", new string('a', 65) })
        {
            ApiAssert.Error(await CreateAsync(NewTenant(bad, email)), HttpStatusCode.BadRequest, "validation_error");
        }

        Assert.Equal(1, await CountTenantsAsync(slug, takenSlug));
        Assert.Equal(0, await app.Database.Users.CountDocumentsAsync(x => x.EmailNormalized == email));
        ApiAssert.Ok(await CreateAsync(NewTenant(slug, email))); // slug and address are free again
    }

    [Fact]
    public async Task ParallelCreations_WithOneSlugOrOneEmail_HaveOneWinner_AndNoLeftovers()
    {
        var (slug, email) = (NewSlug(), TestSecrets.NewEmail("race"));
        var slugs = Enumerable.Range(0, 4).Select(_ => NewSlug()).ToArray();

        var bySlug = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => CreateAsync(NewTenant(slug))));
        var byEmail = await Task.WhenAll(slugs.Select(s => CreateAsync(NewTenant(s, email))));

        foreach (var (results, code) in new[] { (bySlug, "slug_in_use"), (byEmail, "email_in_use") })
        {
            Assert.Single(results, r => r.Status == HttpStatusCode.OK);
            Assert.All(results.Where(r => r.Status != HttpStatusCode.OK), r => ApiAssert.Error(r, HttpStatusCode.Conflict, code));
        }

        Assert.Equal(1, await CountTenantsAsync(slug));
        Assert.Equal(1, await CountTenantsAsync(slugs));
    }

    [Fact]
    public async Task ExtraFieldsInTheBody_HaveNoEffect()
    {
        var slug = NewSlug();
        var created = await CreateAsync(new
        {
            id = "platform", name = "Acme", slug, plan = "", maxUsers = 0, maxCustomPersonas = 0, status = "Suspended", isSystem = true,
            enabledPackageKeys = new[] { "starter-pack" }, allowedPackageKeys = new[] { "starter-pack" },
            manager = new
            {
                email = TestSecrets.NewEmail("x"), displayName = "X", password = TestSecrets.NewPassword(), role = "god",
                tenantId = "platform", extraPermissions = new[] { "tenants:manage" }
            }
        });
        ApiAssert.Ok(created);
        var id = created.Json.Text("id");
        Assert.NotEqual("platform", id);
        Assert.Equal(("Active", false), (created.Json.Text("status"), created.Json.Flag("isSystem")));
        Assert.Empty(created.Json.Items("enabledPackageKeys"));

        var manager = await app.Database.Users.Find(x => x.TenantId == id).SingleAsync();
        Assert.Equal(Roles.Manager, manager.Role);
        Assert.Empty(manager.ExtraPermissions);

        ApiAssert.Ok(await app.PutAsync(app.God, $"/api/tenants/{id}", new
        {
            name = "Acme", status = "Active", plan = "", maxUsers = 0, maxCustomPersonas = 0, slug = "stolen", isSystem = true,
            enabledPackageKeys = new[] { "starter-pack" }
        }));
        var stored = await app.Database.Tenants.Find(x => x.Id == id).SingleAsync();
        Assert.Equal((slug, false), (stored.Slug, stored.IsSystem));
        Assert.Empty(stored.EnabledPackageKeys);
    }

    // ================= CHANGE =================

    [Fact]
    public async Task Suspending_LocksEverybodyOutAtOnce_AndReactivatingLetsThemBack()
    {
        var (tenant, other) = (await app.AddTenantAsync(), await app.AddTenantAsync());
        var user = await app.Api.CreateUserAsync(tenant);
        var session = await app.Api.LoginAsync(user);
        var manager = await app.AddUserAsync(tenant, Roles.Manager);
        var bystander = await app.AddUserAsync(other);
        var persona = await app.AddPersonaAsync(manager);
        foreach (var token in new[] { session.AccessToken, manager.Token, bystander.Token })
        {
            ApiAssert.Ok(await Client.GetAsync("/api/personas", token)); // fills the session cache
        }

        var suspended = await app.PutAsync(app.God, $"/api/tenants/{tenant}", Settings("Suspended"));
        ApiAssert.Ok(suspended);
        Assert.Equal("Suspended", suspended.Json.Text("status"));

        foreach (var route in ApiRoutes.All.Where(r => r.Path is "/api/personas" or "/api/status" or "/api/users" or "/api/arena/ask"))
        {
            ApiAssert.Error(await route.CallAsync(Client, manager.Token), HttpStatusCode.Unauthorized, "unauthenticated");
            ApiAssert.Error(await route.CallAsync(Client, session.AccessToken), HttpStatusCode.Unauthorized, "unauthenticated");
        }

        ApiAssert.Error(await Client.RefreshAsync(session.RefreshToken), HttpStatusCode.Unauthorized, "invalid_refresh_token");
        ApiAssert.Error(await Client.LoginAsync(user.Email, user.Password), HttpStatusCode.Unauthorized, "invalid_credentials");
        ApiAssert.Ok(await app.GetAsync(bystander, "/api/personas"));

        // God still works in the tenant and can add a manager to it
        Assert.Contains(persona, await app.ListIdsAsync(app.God.In(tenant), "/api/personas"));
        ApiAssert.Ok(await app.PostAsync(app.God, $"/api/tenants/{tenant}/managers",
            new { email = TestSecrets.NewEmail("second"), displayName = "Second", password = TestSecrets.NewPassword() }));

        var active = await app.PutAsync(app.God, $"/api/tenants/{tenant}", Settings());
        Assert.Equal(("Active", 3), (active.Json.Text("status"), active.Json.Number("userCount")));
        ApiAssert.Ok(await app.GetAsync(manager, "/api/personas"));
        ApiAssert.Ok(await app.Api.LoginAsync(user));
        ApiAssert.Ok(await Client.RefreshAsync(session.RefreshToken));
    }

    [Fact]
    public async Task SystemTenant_CanBeEditedButNotSuspended()
    {
        const string path = $"/api/tenants/{SystemTenant.Id}";
        var before = (await app.ReadAsync(app.God, "/api/tenants")).EnumerateArray().Single(t => t.Flag("isSystem"));
        Assert.Equal(SystemTenant.Id, before.Text("id"));

        ApiAssert.Error(await app.PutAsync(app.God, path, Settings("Suspended")), HttpStatusCode.Conflict, "system_tenant");
        ApiAssert.Ok(await app.PutAsync(app.God, path, new
        {
            name = before.Text("name"), status = "Active", plan = before.Text("plan"),
            maxUsers = before.Number("maxUsers"), maxCustomPersonas = before.Number("maxCustomPersonas")
        }));
        ApiAssert.Ok(await app.GetAsync(app.God, "/api/personas"));
    }

    [Fact]
    public async Task Update_ValidatesItsInput_AndUnknownTenantsAreNotFound()
    {
        var tenant = await app.AddTenantAsync();
        var path = $"/api/tenants/{tenant}";
        var stored = await StoredAsync();
        var longText = new string('a', 101);

        foreach (var (body, field) in new (object, string)[]
                 {
                     (new { status = "Active", plan = "", maxUsers = 0, maxCustomPersonas = 0 }, "Name"),
                     (new { name = longText, status = "Active", plan = "", maxUsers = 0, maxCustomPersonas = 0 }, "Name"),
                     (new { name = "A", status = "Active", plan = longText, maxUsers = 0, maxCustomPersonas = 0 }, "Plan"),
                     (new { name = "A", status = "Active", maxUsers = 0, maxCustomPersonas = 0 }, "Plan"),
                     (new { name = "A", plan = "", maxUsers = 0, maxCustomPersonas = 0 }, "Status"),
                     (new { name = "A", status = "suspended", plan = "", maxUsers = 0, maxCustomPersonas = 0 }, "Status"),
                     (new { name = "A", status = "Active", plan = "", maxCustomPersonas = 0 }, "Max users"),
                     (new { name = "A", status = "Active", plan = "", maxUsers = 0, maxCustomPersonas = -1 }, "Max custom personas")
                 })
        {
            var result = await app.PutAsync(app.God, path, body);
            ApiAssert.Error(result, HttpStatusCode.BadRequest, "validation_error");
            Assert.StartsWith(field, result.Json.Text("error"));
        }

        ApiAssert.Error(await app.PutAsync(app.God, path + "/allowed-packages", new { }), HttpStatusCode.BadRequest, "validation_error");
        ApiAssert.Error(await app.PutAsync(app.God, path + "/allowed-packages", new { packageKeys = new[] { "starter-pack", "none" } }),
            HttpStatusCode.BadRequest, "unknown_package");
        Assert.Equal(stored, await StoredAsync());

        const string missing = "/api/tenants/no-such-tenant";
        foreach (var attempt in new[]
                 {
                     app.PutAsync(app.God, missing, Settings()),
                     app.PutAsync(app.God, missing + "/allowed-packages", new { packageKeys = Array.Empty<string>() }),
                     app.PostAsync(app.God, missing + "/managers",
                         new { email = TestSecrets.NewEmail("x"), displayName = "X", password = TestSecrets.NewPassword() })
                 })
        {
            ApiAssert.Error(await attempt, HttpStatusCode.NotFound, "tenant_not_found");
        }

        // The largest limit the UI allows, and one below the current usage
        ApiAssert.Ok(await app.PutAsync(app.God, path, Settings(maxUsers: 999_999_999)));
        await app.AddUserAsync(tenant);
        await app.AddUserAsync(tenant);
        ApiAssert.Ok(await app.PutAsync(app.God, path, Settings(maxUsers: 1)));
        ApiAssert.Error(await app.PostAsync(app.God, path + "/managers",
                new { email = TestSecrets.NewEmail("x"), displayName = "X", password = TestSecrets.NewPassword() }),
            HttpStatusCode.Conflict, "user_limit_reached");

        Task<BsonDocument> StoredAsync() => app.Database.Tenants.Find(x => x.Id == tenant).As<BsonDocument>().SingleAsync();
    }

    [Fact]
    public async Task List_ShowsEveryTenantWithItsActiveUsers_AndNoInternals()
    {
        var tenant = await app.AddTenantAsync();
        await app.AddUserAsync(tenant, Roles.Manager);
        var inactive = await app.AddUserAsync(tenant);
        await app.Api.SetUserAsync(inactive.UserId, Builders<AppUser>.Update.Set(x => x.IsActive, false));
        await app.SetTenantAsync(tenant, Builders<Tenant>.Update.Set(x => x.UserLock, new TenantUserLock { Token = "t" }));
        string[] fields =
        [
            "allowedPackageKeys", "createdAtUtc", "enabledPackageKeys", "id", "isSystem", "maxCustomPersonas", "maxUsers",
            "name", "plan", "slug", "status", "updatedAtUtc", "userCount"
        ];

        var list = (await app.ReadAsync(app.God.In(tenant), "/api/tenants")).EnumerateArray().ToList();
        var listed = Assert.Single(list, t => t.Text("id") == tenant);
        Assert.Equal(1, listed.Number("userCount"));
        Assert.Contains(list, t => t.Flag("isSystem"));
        Assert.All(list, t => Assert.Equal(fields, t.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal)));
    }
}
