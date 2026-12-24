using System.Net;
using Personalities.Api.Auth;
using Personalities.Api.Models;
using Personalities.Api.Repositories;
using Personalities.Api.Tests.Infrastructure;

namespace Personalities.Api.Tests.Endpoints;

/// <summary>Who may delete which fact. MemoryIsolationTests covers the borders between tenants and personas.</summary>
[Collection(EndpointsCollection.Name)]
public class MemoryDeleteTests(TenancyFixture app)
{
    public static TheoryData<string, string, int, string?> Matrix => new()
    {
        // caller, whose fact, status, code
        { "user", "own", 204, null },
        { "user", "colleague", 403, "memory_not_owned" },
        { "user", "nobody", 403, "memory_not_owned" },
        { "user", "missing", 404, "memory_not_found" },
        { "user", "other tenant", 404, "memory_not_found" },
        { "manager", "own", 204, null },
        { "manager", "colleague", 204, null },
        { "manager", "nobody", 204, null },
        { "manager", "missing", 404, "memory_not_found" },
        { "manager", "other tenant", 404, "memory_not_found" },
        { "user with memories:manage", "colleague", 204, null },
        { "user with memories:manage", "other tenant", 404, "memory_not_found" },
        { "manager without memories:manage", "own", 204, null },
        { "manager without memories:manage", "colleague", 403, "memory_not_owned" },
        { "user without personas:read", "own", 403, "forbidden" },
        { "god in the tenant", "colleague", 204, null },
        { "god in the platform", "colleague", 404, "memory_not_found" }
    };

    [Theory]
    [MemberData(nameof(Matrix))]
    public async Task Delete_FollowsOwnershipAndPermission(string who, string whose, int status, string? code)
    {
        var package = await app.AddPackageAsync();
        var persona = await app.AddGlobalPersonaAsync(package);
        var (tenant, other) = (await app.AddTenantAsync([package]), await app.AddTenantAsync([package]));
        var colleague = await app.AddUserAsync(tenant);
        var caller = who switch
        {
            "user" => await app.AddUserAsync(tenant),
            "manager" => await app.AddUserAsync(tenant, Roles.Manager),
            "user with memories:manage" => await app.AddUserAsync(tenant, extra: ["memories:manage"]),
            "manager without memories:manage" => await app.AddUserAsync(tenant, Roles.Manager, revoked: ["memories:manage"]),
            "user without personas:read" => await app.AddUserAsync(tenant, revoked: ["personas:read"]),
            "god in the tenant" => app.God.In(tenant),
            _ => app.God
        };
        var (inTenant, owner) = whose switch
        {
            "own" => (tenant, caller.UserId),
            "other tenant" => (other, caller.UserId), // even a fact that carries the caller's own id
            "nobody" => (tenant, ""),
            _ => (tenant, colleague.UserId)
        };
        var fact = (await app.Host.Get<PersonaMemoryRepository>().AddAsync(
            new TenantScope(inTenant, owner, false, false), persona, new PersonaMemoryFact { Fact = "Something private" }))!.Id;

        var result = await app.DeleteAsync(
            caller, $"/api/personas/{persona}/memories/{(whose == "missing" ? "no-such-fact" : fact)}");

        Assert.Equal(status, (int)result.Status);
        if (code != null)
        {
            ApiAssert.Error(result, (HttpStatusCode)status, code);
        }

        var left = await TenancyFixture.StoredAsync(app.Database.Memories, fact);
        Assert.Equal(status == 204, left == null);
    }

    /// <summary>Whoever cannot see the persona learns nothing about its memories, not even about their own.</summary>
    [Fact]
    public async Task MemoriesOfAClosedPackage_CannotBeReached_ButAreKept()
    {
        var package = await app.AddPackageAsync();
        var persona = await app.AddGlobalPersonaAsync(package);
        var tenant = await app.AddTenantAsync([package]);
        var (user, manager) = (await app.AddUserAsync(tenant), await app.AddUserAsync(tenant, Roles.Manager));
        var fact = (await app.Host.Get<PersonaMemoryRepository>().AddAsync(
            new TenantScope(tenant, user.UserId, false, false), persona, new PersonaMemoryFact { Fact = "Kept" }))!.Id;
        await app.ClosePackagesAsync(tenant);

        foreach (var caller in new[] { user, manager })
        {
            ApiAssert.Error(await app.DeleteAsync(caller, $"/api/personas/{persona}/memories/{fact}"),
                HttpStatusCode.NotFound, "persona_not_found");
        }

        Assert.NotNull(await TenancyFixture.StoredAsync(app.Database.Memories, fact));
    }
}
