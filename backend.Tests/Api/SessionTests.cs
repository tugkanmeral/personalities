using System.Diagnostics;
using System.Net;
using MongoDB.Driver;
using Personalities.Api.Auth;
using Personalities.Api.Models;
using Personalities.Api.Repositories;
using Personalities.Api.Tests.Infrastructure;

namespace Personalities.Api.Tests.Api;

/// <summary>Refresh rotation, logout, password change and revocation of live sessions.</summary>
[Collection(ApiFixture.Name)]
public class SessionTests(ApiFixture api)
{
    private async Task<TestUser> NewUserAsync(string role = Roles.User) =>
        await api.CreateUserAsync((await api.CreateTenantAsync()).Id, role);

    private static void AssertRefreshRejected(ApiResult result)
    {
        ApiAssert.Error(result, HttpStatusCode.Unauthorized, "invalid_refresh_token");
        Assert.True(result.DeletesRefreshCookie);
    }

    // ================= REFRESH =================

    [Fact]
    public async Task Refresh_RotatesTheToken()
    {
        var user = await NewUserAsync();
        var login = await api.LoginAsync(user);

        var refresh = await api.Client.RefreshAsync(login.RefreshToken);

        ApiAssert.Ok(refresh);
        Assert.NotEqual(login.RefreshToken, refresh.RefreshToken);
        Assert.NotEqual(login.AccessToken, refresh.AccessToken);
        Assert.Equal(login.Json.GetProperty("user").GetRawText(), refresh.Json.GetProperty("user").GetRawText());
        ApiAssert.Ok(await api.Client.MeAsync(refresh.AccessToken));

        var parent = await api.GetRefreshTokenAsync(login.RefreshToken);
        var child = await api.GetRefreshTokenAsync(refresh.RefreshToken);
        Assert.NotNull(parent.RevokedAtUtc);
        Assert.Equal(child.Id, parent.ReplacedByTokenId);
        Assert.Null(child.RevokedAtUtc);
        Assert.Equal(parent.TokenFamilyId, child.TokenFamilyId);
        Assert.Equal(parent.SecurityStamp, child.SecurityStamp);
        Assert.Equal(user.Id, child.UserId);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task ParallelRefreshes_HaveExactlyOneWinner(int round)
    {
        _ = round; // repeated because a race may pass by luck
        var login = await api.LoginAsync(await NewUserAsync());

        var results = await Task.WhenAll(
            Enumerable.Range(0, 10).Select(_ => api.Client.RefreshAsync(login.RefreshToken)));

        var winner = Assert.Single(results, r => r.Status == HttpStatusCode.OK);
        Assert.All(results.Where(r => r != winner), loser =>
        {
            ApiAssert.Error(loser, HttpStatusCode.Conflict, "refresh_conflict");
            Assert.Null(loser.RefreshSetCookie);
        });

        var parent = await api.GetRefreshTokenAsync(login.RefreshToken);
        var family = await api.GetFamilyAsync(parent.TokenFamilyId);
        Assert.Equal(2, family.Count); // the losers' children are gone
        Assert.Equal(parent.ReplacedByTokenId, Assert.Single(family, t => t.RevokedAtUtc == null).Id);
        ApiAssert.Ok(await api.Client.RefreshAsync(winner.RefreshToken));
    }

    [Fact]
    public async Task RotatedToken_WithinTheGraceWindow_IsAConflict_AndTheSessionSurvives()
    {
        var login = await api.LoginAsync(await NewUserAsync());
        var refresh = await api.Client.RefreshAsync(login.RefreshToken);

        var reuse = await api.Client.RefreshAsync(login.RefreshToken);

        ApiAssert.Error(reuse, HttpStatusCode.Conflict, "refresh_conflict");
        Assert.Null(reuse.RefreshSetCookie);
        ApiAssert.Ok(await api.Client.RefreshAsync(refresh.RefreshToken));
    }

    [Fact]
    public async Task RotatedToken_AfterTheGraceWindow_RevokesTheFamily()
    {
        var user = await NewUserAsync();
        var login = await api.LoginAsync(user);
        var otherDevice = await api.LoginAsync(user);
        var refresh = await api.Client.RefreshAsync(login.RefreshToken);
        await api.SetRefreshTokenAsync(login.RefreshToken,
            Builders<RefreshToken>.Update.Set(x => x.RevokedAtUtc, DateTime.UtcNow.AddSeconds(-11)));

        AssertRefreshRejected(await api.Client.RefreshAsync(login.RefreshToken));

        var family = await api.GetFamilyAsync((await api.GetRefreshTokenAsync(login.RefreshToken)).TokenFamilyId);
        Assert.All(family, t => Assert.NotNull(t.RevokedAtUtc));
        AssertRefreshRejected(await api.Client.RefreshAsync(refresh.RefreshToken));
        ApiAssert.Ok(await api.Client.RefreshAsync(otherDevice.RefreshToken));
    }

    [Fact]
    public async Task ZeroGrace_TreatsAnyReuseAsTheft()
    {
        await using var factory = await api.CreateFactory(new Dictionary<string, string?>
        {
            ["JwtSettings:RefreshReuseGraceSeconds"] = "0"
        }).StartAsync();
        var client = factory.CreateApiClient();
        var login = await api.LoginAsync(await NewUserAsync(), client);
        var refresh = await client.RefreshAsync(login.RefreshToken);
        ApiAssert.Ok(refresh);

        AssertRefreshRejected(await client.RefreshAsync(login.RefreshToken));

        var family = await api.GetFamilyAsync((await api.GetRefreshTokenAsync(login.RefreshToken)).TokenFamilyId);
        Assert.Equal(2, family.Count);
        Assert.All(family, t => Assert.NotNull(t.RevokedAtUtc));
        AssertRefreshRejected(await client.RefreshAsync(refresh.RefreshToken));
    }

    [Fact]
    public async Task MissingGarbageOrExpiredToken_IsRejected()
    {
        AssertRefreshRejected(await api.Client.RefreshAsync(null));
        AssertRefreshRejected(await api.Client.RefreshAsync("garbage"));

        var login = await api.LoginAsync(await NewUserAsync());
        await api.SetRefreshTokenAsync(login.RefreshToken,
            Builders<RefreshToken>.Update.Set(x => x.ExpiresAtUtc, DateTime.UtcNow.AddSeconds(-1)));
        AssertRefreshRejected(await api.Client.RefreshAsync(login.RefreshToken));
    }

    [Fact]
    public async Task TokenWithAnOutdatedStamp_IsRejected_EvenIfNotRevoked()
    {
        var user = await NewUserAsync();
        var login = await api.LoginAsync(user);
        await api.SetUserAsync(user.Id, Builders<AppUser>.Update.Set(x => x.SecurityStamp, Guid.NewGuid().ToString("N")));

        AssertRefreshRejected(await api.Client.RefreshAsync(login.RefreshToken));

        var token = await api.GetRefreshTokenAsync(login.RefreshToken);
        Assert.Null(token.RevokedAtUtc); // rejected because of the stamp alone
        Assert.Single(await api.GetFamilyAsync(token.TokenFamilyId));
    }

    [Fact]
    public async Task InactiveUserOrSuspendedTenant_CannotRefresh()
    {
        var inactive = await NewUserAsync();
        var suspended = await NewUserAsync();
        var inactiveLogin = await api.LoginAsync(inactive);
        var suspendedLogin = await api.LoginAsync(suspended);
        await api.SetUserAsync(inactive.Id, Builders<AppUser>.Update.Set(x => x.IsActive, false));
        await api.SetTenantStatusAsync(suspended.User.TenantId!, TenantStatus.Suspended);

        AssertRefreshRejected(await api.Client.RefreshAsync(inactiveLogin.RefreshToken));
        AssertRefreshRejected(await api.Client.RefreshAsync(suspendedLogin.RefreshToken));
    }

    // ================= LOGOUT =================

    [Fact]
    public async Task Logout_EndsOnlyThisLogin()
    {
        var user = await NewUserAsync();
        var first = await api.LoginAsync(user);
        var rotated = await api.Client.RefreshAsync(first.RefreshToken);
        var second = await api.LoginAsync(user);

        var logout = await api.Client.LogoutAsync(rotated.RefreshToken);

        Assert.Equal(HttpStatusCode.NoContent, logout.Status);
        Assert.True(logout.DeletesRefreshCookie);
        var family = await api.GetFamilyAsync((await api.GetRefreshTokenAsync(rotated.RefreshToken)).TokenFamilyId);
        Assert.All(family, t => Assert.NotNull(t.RevokedAtUtc));

        // Still inside the grace window, but logout is not a rotation
        AssertRefreshRejected(await api.Client.RefreshAsync(rotated.RefreshToken));
        ApiAssert.Ok(await api.Client.RefreshAsync(second.RefreshToken));
    }

    [Fact]
    public async Task Logout_WithoutAKnownCookie_IsStillFine()
    {
        foreach (var cookie in new[] { null, "garbage" })
        {
            var logout = await api.Client.LogoutAsync(cookie);
            Assert.Equal(HttpStatusCode.NoContent, logout.Status);
            Assert.True(logout.DeletesRefreshCookie);
        }
    }

    // ================= CHANGE PASSWORD =================

    [Fact]
    public async Task ChangePassword_RejectsBadInput_AndChangesNothing()
    {
        var user = await NewUserAsync();
        var login = await api.LoginAsync(user);
        var before = await api.GetUserAsync(user.Id);
        var token = login.AccessToken;
        var good = TestSecrets.NewPassword();

        ApiAssert.Error(await api.Client.ChangePasswordAsync(token, "wrong-password", good),
            HttpStatusCode.BadRequest, "invalid_current_password");
        ApiAssert.Error(await api.Client.ChangePasswordAsync(token, null, good),
            HttpStatusCode.BadRequest, "invalid_current_password");
        foreach (var bad in new[] { null, "", "123456789", new string('a', 129), user.Password })
        {
            ApiAssert.Error(await api.Client.ChangePasswordAsync(token, user.Password, bad),
                HttpStatusCode.BadRequest, "invalid_password");
        }

        var after = await api.GetUserAsync(user.Id);
        Assert.Equal(before.PasswordHash, after.PasswordHash);
        Assert.Equal(before.SecurityStamp, after.SecurityStamp);
        ApiAssert.Ok(await api.Client.MeAsync(token));
        ApiAssert.Ok(await api.Client.RefreshAsync(login.RefreshToken));
    }

    [Fact]
    public async Task ChangePassword_StartsANewSession_AndEndsAllOthers()
    {
        var user = await NewUserAsync();
        var current = await api.LoginAsync(user);
        var otherDevice = await api.LoginAsync(user);
        ApiAssert.Ok(await api.Client.MeAsync(otherDevice.AccessToken)); // the session is cached now
        var newPassword = TestSecrets.NewPassword();
        var before = await api.GetUserAsync(user.Id);

        var changed = await api.Client.ChangePasswordAsync(current.AccessToken, user.Password, newPassword);

        ApiAssert.Ok(changed);
        Assert.Equal(["accessToken", "expiresAtUtc", "user"], changed.Json.EnumerateObject().Select(p => p.Name).Order());
        foreach (var old in new[] { current, otherDevice })
        {
            ApiAssert.Error(await api.Client.MeAsync(old.AccessToken), HttpStatusCode.Unauthorized, "unauthenticated");
            AssertRefreshRejected(await api.Client.RefreshAsync(old.RefreshToken));
        }

        ApiAssert.Ok(await api.Client.MeAsync(changed.AccessToken));
        ApiAssert.Ok(await api.Client.RefreshAsync(changed.RefreshToken));
        ApiAssert.Error(await api.Client.LoginAsync(user.Email, user.Password),
            HttpStatusCode.Unauthorized, "invalid_credentials");
        ApiAssert.Ok(await api.Client.LoginAsync(user.Email, newPassword));
        Assert.NotEqual(before.SecurityStamp, (await api.GetUserAsync(user.Id)).SecurityStamp);
    }

    [Fact]
    public async Task ParallelPasswordChanges_HaveExactlyOneWinner()
    {
        var user = await NewUserAsync();
        var login = await api.LoginAsync(user);
        var passwords = new[] { TestSecrets.NewPassword(), TestSecrets.NewPassword() };

        var results = await Task.WhenAll(
            passwords.Select(p => api.Client.ChangePasswordAsync(login.AccessToken, user.Password, p)));

        var winner = Array.FindIndex(results, r => r.Status == HttpStatusCode.OK);
        Assert.NotEqual(-1, winner);

        // Depending on how far the loser got: lost the write, saw the new password, or its token was already dead
        Assert.Contains(results[1 - winner].Code, new[] { "conflict", "invalid_current_password", "unauthenticated" });
        ApiAssert.Ok(await api.Client.LoginAsync(user.Email, passwords[winner]));
        ApiAssert.Error(await api.Client.LoginAsync(user.Email, passwords[1 - winner]),
            HttpStatusCode.Unauthorized, "invalid_credentials");
    }

    [Fact]
    public async Task TryChangePassword_WithTheSameStamp_SucceedsOnce()
    {
        var user = (await NewUserAsync()).User;
        var repository = api.Factory.Get<AuthRepository>();

        var results = await Task.WhenAll(Enumerable.Range(0, 8).Select(i =>
            repository.TryChangePasswordAsync(user.Id, user.SecurityStamp, $"hash-{i}", default)));

        var winner = Assert.Single(results, r => r != null)!;
        var stored = await api.GetUserAsync(user.Id);
        Assert.Equal(winner.PasswordHash, stored.PasswordHash);
        Assert.Equal(winner.SecurityStamp, stored.SecurityStamp);
        Assert.NotEqual(user.SecurityStamp, stored.SecurityStamp);
    }

    // ================= LIVE SESSIONS =================

    [Fact]
    public async Task Invalidate_MakesDatabaseChangesEffectiveAtOnce()
    {
        var sessions = api.Factory.Get<SessionValidator>();
        var user = await NewUserAsync();
        var token = (await api.LoginAsync(user)).AccessToken;
        ApiAssert.Ok(await api.Client.MeAsync(token)); // cached

        await api.SetTenantStatusAsync(user.User.TenantId!, TenantStatus.Suspended);
        sessions.InvalidateTenant(user.User.TenantId!);
        ApiAssert.Error(await api.Client.MeAsync(token), HttpStatusCode.Unauthorized, "unauthenticated");

        await api.SetTenantStatusAsync(user.User.TenantId!, TenantStatus.Active);
        sessions.InvalidateTenant(user.User.TenantId!);
        ApiAssert.Ok(await api.Client.MeAsync(token));

        await api.SetUserAsync(user.Id, Builders<AppUser>.Update.Set(x => x.IsActive, false));
        sessions.InvalidateUser(user.Id);
        ApiAssert.Error(await api.Client.MeAsync(token), HttpStatusCode.Unauthorized, "unauthenticated");
    }

    [Fact]
    public async Task ChangesMadeElsewhere_TakeEffectWithin30Seconds()
    {
        var deactivated = await NewUserAsync();
        var suspended = await NewUserAsync();
        var tokens = new[]
        {
            (await api.LoginAsync(deactivated)).AccessToken,
            (await api.LoginAsync(suspended)).AccessToken
        };
        foreach (var token in tokens)
        {
            ApiAssert.Ok(await api.Client.MeAsync(token));
        }

        await api.SetUserAsync(deactivated.Id, Builders<AppUser>.Update.Set(x => x.IsActive, false));
        await api.SetTenantStatusAsync(suspended.User.TenantId!, TenantStatus.Suspended);
        var watch = Stopwatch.StartNew();

        foreach (var token in tokens)
        {
            while ((await api.Client.MeAsync(token)).Status == HttpStatusCode.OK)
            {
                Assert.True(watch.Elapsed < TimeSpan.FromSeconds(30), "The change was not noticed within 30 seconds.");
                await Task.Delay(500);
            }
        }
    }
}
