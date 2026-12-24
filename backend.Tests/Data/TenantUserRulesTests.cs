using System.Net;
using MongoDB.Driver;
using Personalities.Api.Auth;
using Personalities.Api.Models;
using Personalities.Api.Repositories;
using Personalities.Api.Tests.Infrastructure;

namespace Personalities.Api.Tests.Data;

/// <summary>User limits, the last-manager rule and unique emails, including under concurrency.</summary>
[Collection(ApiFixture.Name)]
public class TenantUserRulesTests(ApiFixture api)
{
    private AuthRepository Users => api.Factory.Get<AuthRepository>();
    private TenantRepository Tenants => api.Factory.Get<TenantRepository>();

    private Task<UpdateUserResult> UpdateAsync(AppUser user, string actorId, string role, bool isActive) =>
        UpdateAsync(user.TenantId!, user.Id, actorId, user.DisplayName, role, isActive);

    /// <summary>The actor has every right, so only the rules under test can refuse.</summary>
    private async Task<UpdateUserResult> UpdateAsync(
        string tenantId, string userId, string actorId, string displayName, string role, bool isActive) =>
        (await Users.UpdateTenantUserAsync(tenantId, userId, new UserActor(actorId, Permissions.All),
            new TenantUserChange(displayName, role, isActive), default)).Result;

    private Task<long> CountActiveAsync(string tenantId) =>
        api.Database.Users.CountDocumentsAsync(u => u.TenantId == tenantId && u.IsActive);

    private async Task<AppUser> AddAsync(string tenantId, string role = Roles.User, bool isActive = true)
    {
        var user = ApiFixture.NewUser(tenantId, role);
        user.IsActive = isActive;
        await api.Database.Users.InsertOneAsync(user);
        return user;
    }

    // ================= CREATE =================

    [Fact]
    public async Task SameEmailInParallel_IsCreatedOnce()
    {
        // Different tenants, so only the unique index can decide
        var tenants = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => api.CreateTenantAsync()));
        var email = TestSecrets.NewEmail("same");

        var results = await Task.WhenAll(tenants.Select((tenant, i) =>
        {
            var user = ApiFixture.NewUser(tenant.Id);
            user.Email = i % 2 == 0 ? email : $" {email.ToUpperInvariant()} ";
            return Users.CreateTenantUserAsync(user, default);
        }));

        Assert.Single(results, r => r == CreateUserResult.Ok);
        Assert.Equal(5, results.Count(r => r == CreateUserResult.EmailInUse));
        Assert.Equal(1, await api.Database.Users.CountDocumentsAsync(u => u.EmailNormalized == email));
    }

    [Fact]
    public async Task ParallelCreates_NeverExceedMaxUsers()
    {
        var tenant = await api.CreateTenantAsync(maxUsers: 3);

        var results = await Task.WhenAll(Enumerable.Range(0, 10).Select(async _ =>
        {
            try
            {
                return await Users.CreateTenantUserAsync(ApiFixture.NewUser(tenant.Id), default);
            }
            catch (TenantBusyException)
            {
                // On a slow connection the last ones may wait longer than the lock allows; nothing is written
                return CreateUserResult.UserLimitReached;
            }
        }));

        Assert.Equal(3, results.Count(r => r == CreateUserResult.Ok));
        Assert.Equal(7, results.Count(r => r == CreateUserResult.UserLimitReached));
        Assert.Equal(3, await CountActiveAsync(tenant.Id));
        Assert.Null((await Tenants.GetAsync(tenant.Id, default))!.UserLock);
    }

    [Fact]
    public async Task InactiveUsers_DoNotCount_UntilTheyAreReactivated()
    {
        var tenant = await api.CreateTenantAsync(maxUsers: 1);
        var inactive = await AddAsync(tenant.Id, isActive: false);
        var active = ApiFixture.NewUser(tenant.Id);
        Assert.Equal(CreateUserResult.Ok, await Users.CreateTenantUserAsync(active, default));

        Assert.Equal(UpdateUserResult.UserLimitReached, await UpdateAsync(inactive, "actor", Roles.User, true));
        Assert.False((await api.GetUserAsync(inactive.Id)).IsActive);

        Assert.Equal(UpdateUserResult.Ok, await UpdateAsync(active, "actor", Roles.User, false));
        Assert.Equal(UpdateUserResult.Ok, await UpdateAsync(inactive, "actor", Roles.User, true));
        Assert.Equal(1, await CountActiveAsync(tenant.Id));
    }

    [Fact]
    public async Task ZeroMaxUsers_IsUnlimited()
    {
        var tenant = await api.CreateTenantAsync(maxUsers: 0);
        for (var i = 0; i < 4; i++)
        {
            Assert.Equal(CreateUserResult.Ok, await Users.CreateTenantUserAsync(ApiFixture.NewUser(tenant.Id), default));
        }
    }

    [Fact]
    public async Task Create_RefusesUnknownTenants_AndGodUsers()
    {
        Assert.Equal(CreateUserResult.TenantNotFound,
            await Users.CreateTenantUserAsync(ApiFixture.NewUser("no-such-tenant"), default));

        var tenant = await api.CreateTenantAsync();
        await Assert.ThrowsAsync<ArgumentException>(() =>
            Users.CreateTenantUserAsync(ApiFixture.NewUser(tenant.Id, Roles.God), default));
        var user = await AddAsync(tenant.Id);
        await Assert.ThrowsAsync<ArgumentException>(() => UpdateAsync(user, "actor", Roles.God, true));
        Assert.Equal(Roles.User, (await api.GetUserAsync(user.Id)).Role);
    }

    // ================= UPDATE =================

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ManagersRemovingEachOther_LeaveOneActiveManager(bool demote)
    {
        for (var round = 0; round < 3; round++)
        {
            var tenant = await api.CreateTenantAsync();
            var a = await AddAsync(tenant.Id, Roles.Manager);
            var b = await AddAsync(tenant.Id, Roles.Manager);
            var role = demote ? Roles.User : Roles.Manager;

            var results = await Task.WhenAll(
                UpdateAsync(a, b.Id, role, isActive: demote),
                UpdateAsync(b, a.Id, role, isActive: demote));

            Assert.Equal([UpdateUserResult.Ok, UpdateUserResult.LastManager], results.Order());
            Assert.Equal(1, await api.Database.Users.CountDocumentsAsync(
                u => u.TenantId == tenant.Id && u.Role == Roles.Manager && u.IsActive));
        }
    }

    [Fact]
    public async Task InactiveManagers_DoNotCountAsTheRemainingManager()
    {
        var tenant = await api.CreateTenantAsync();
        var manager = await AddAsync(tenant.Id, Roles.Manager);
        var inactive = await AddAsync(tenant.Id, Roles.Manager, isActive: false);

        Assert.Equal(UpdateUserResult.LastManager, await UpdateAsync(manager, "actor", Roles.Manager, false));
        Assert.Equal(UpdateUserResult.LastManager, await UpdateAsync(manager, "actor", Roles.User, true));
        Assert.Equal(UpdateUserResult.Ok, await UpdateAsync(inactive, "actor", Roles.User, false));
    }

    [Fact]
    public async Task ChangingOwnAccess_IsRefused_ButOwnNameIsAllowed()
    {
        var tenant = await api.CreateTenantAsync();
        var self = await AddAsync(tenant.Id, Roles.Manager);
        await AddAsync(tenant.Id, Roles.Manager);

        Assert.Equal(UpdateUserResult.SelfChange, await UpdateAsync(self, self.Id, Roles.Manager, false));
        Assert.Equal(UpdateUserResult.SelfChange, await UpdateAsync(self, self.Id, Roles.User, true));
        Assert.Equal(UpdateUserResult.Ok, await UpdateAsync(
            tenant.Id, self.Id, self.Id, "Renamed", Roles.Manager, true));

        var stored = await api.GetUserAsync(self.Id);
        Assert.Equal("Renamed", stored.DisplayName);
        Assert.Equal(Roles.Manager, stored.Role);
        Assert.True(stored.IsActive);
        Assert.Equal(self.SecurityStamp, stored.SecurityStamp);
    }

    [Fact]
    public async Task UsersOfAnotherTenant_AreNotFound()
    {
        var tenant = await api.CreateTenantAsync();
        var user = await AddAsync((await api.CreateTenantAsync()).Id);

        Assert.Equal(UpdateUserResult.NotFound, await UpdateAsync(
            tenant.Id, user.Id, "actor", "Hijacked", Roles.User, false));
        Assert.Equal(UpdateUserResult.NotFound, await UpdateAsync(
            "no-such-tenant", user.Id, "actor", "Hijacked", Roles.User, false));

        var stored = await api.GetUserAsync(user.Id);
        Assert.Equal(user.DisplayName, stored.DisplayName);
        Assert.True(stored.IsActive);
    }

    [Theory]
    [InlineData(Roles.Manager, true)] // role change
    [InlineData(Roles.User, false)] // deactivation
    public async Task AccessChange_EndsTheUsersSessions(string role, bool isActive)
    {
        var user = await api.CreateUserAsync((await api.CreateTenantAsync()).Id);
        var login = await api.LoginAsync(user);
        ApiAssert.Ok(await api.Client.MeAsync(login.AccessToken));

        Assert.Equal(UpdateUserResult.Ok, await UpdateAsync(user.User, "actor", role, isActive));

        Assert.NotEqual(user.User.SecurityStamp, (await api.GetUserAsync(user.Id)).SecurityStamp);
        Assert.NotNull((await api.GetRefreshTokenAsync(login.RefreshToken)).RevokedAtUtc);

        api.Factory.Get<SessionValidator>().InvalidateUser(user.Id); // the caller's duty, by design
        ApiAssert.Error(await api.Client.MeAsync(login.AccessToken), HttpStatusCode.Unauthorized, "unauthenticated");
        ApiAssert.Error(await api.Client.RefreshAsync(login.RefreshToken),
            HttpStatusCode.Unauthorized, "invalid_refresh_token");
    }

    // ================= LOCK =================

    [Fact]
    public async Task ExpiredLock_DoesNotBlock_AndAStaleLeaseDoesNotReleaseTheNextHolder()
    {
        var tenant = await api.CreateTenantAsync();
        await api.Database.Tenants.UpdateOneAsync(t => t.Id == tenant.Id, Builders<Tenant>.Update.Set(
            t => t.UserLock, new TenantUserLock { Token = "crashed", ExpiresAtUtc = DateTime.UtcNow.AddSeconds(-1) }));
        Assert.Equal(CreateUserResult.Ok, await Users.CreateTenantUserAsync(ApiFixture.NewUser(tenant.Id), default));

        var stale = await Tenants.AcquireUserLockAsync(tenant.Id, default);
        await api.Database.Tenants.UpdateOneAsync(t => t.Id == tenant.Id, Builders<Tenant>.Update.Set(
            t => t.UserLock!.ExpiresAtUtc, DateTime.UtcNow.AddSeconds(-1)));
        await using var next = await Tenants.AcquireUserLockAsync(tenant.Id, default);
        await stale!.DisposeAsync();

        Assert.NotNull((await Tenants.GetAsync(tenant.Id, default))!.UserLock);
    }

    [Fact]
    public async Task HeldLock_GivesTenantBusy_AndWritesNothing()
    {
        var tenant = await api.CreateTenantAsync();
        await using var held = await Tenants.AcquireUserLockAsync(tenant.Id, default);

        await Assert.ThrowsAsync<TenantBusyException>(() =>
            Users.CreateTenantUserAsync(ApiFixture.NewUser(tenant.Id), default));

        Assert.Equal(0, await CountActiveAsync(tenant.Id));
    }

    // ================= TENANTS AND PACKAGES =================

    [Fact]
    public async Task TakenSlugOrPackageKey_IsInsertedOnce()
    {
        var slug = $"slug-{Guid.NewGuid():N}";
        var tenants = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ =>
            Tenants.TryInsertAsync(new Tenant { Name = "Same slug", Slug = slug }, default)));
        Assert.Single(tenants, inserted => inserted);
        Assert.Equal(1, await api.Database.Tenants.CountDocumentsAsync(t => t.Slug == slug));

        var packages = await Task.WhenAll(Enumerable.Range(0, 5).Select(i =>
            Tenants.TryInsertPackageAsync(new PersonaPackage { Id = slug, DisplayName = $"Package {i}" }, default)));
        Assert.Single(packages, inserted => inserted);
        Assert.NotNull(await Tenants.GetPackageAsync(slug, default));
    }
}
