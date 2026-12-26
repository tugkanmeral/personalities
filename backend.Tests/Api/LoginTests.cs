using System.Diagnostics;
using System.Net;
using System.Text;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;
using Microsoft.Net.Http.Headers;
using MongoDB.Bson;
using MongoDB.Driver;
using Personalities.Api.Auth;
using Personalities.Api.Models;
using Personalities.Api.Repositories;
using Personalities.Api.Tests.Infrastructure;

namespace Personalities.Api.Tests.Api;

[Collection(ApiFixture.Name)]
public class LoginTests(ApiFixture api)
{
    [Fact]
    public async Task Login_ReturnsTheContractShape_AndMeReturnsTheSameUser()
    {
        var tenant = await api.CreateTenantAsync();
        var user = await api.CreateUserAsync(tenant.Id, Roles.Manager);
        var before = DateTime.UtcNow;

        var login = await api.LoginAsync(user);
        var me = await api.Client.MeAsync(login.AccessToken);
        ApiAssert.Ok(me);

        Assert.Equal(["accessToken", "expiresAtUtc", "user"], login.Json.EnumerateObject().Select(p => p.Name).Order());
        var dto = login.Json.GetProperty("user");
        Assert.Equal(["displayName", "email", "id", "permissions", "role", "tenantId", "tenantName"],
            dto.EnumerateObject().Select(p => p.Name).Order());
        Assert.Equal(user.Id, dto.GetProperty("id").GetString());
        Assert.Equal(user.Email, dto.GetProperty("email").GetString());
        Assert.Equal(user.User.DisplayName, dto.GetProperty("displayName").GetString());
        Assert.Equal("manager", dto.GetProperty("role").GetString());
        Assert.Equal(tenant.Id, dto.GetProperty("tenantId").GetString());
        Assert.Equal(tenant.Name, dto.GetProperty("tenantName").GetString());
        Assert.Equal(Permissions.Resolve("manager", null, null),
            dto.GetProperty("permissions").EnumerateArray().Select(p => p.GetString()!));
        Assert.Equal(dto.GetRawText(), me.Body);

        var stored = await api.GetUserAsync(user.Id);
        foreach (var body in new[] { login.Body, me.Body })
        {
            Assert.DoesNotContain(stored.PasswordHash, body);
            Assert.DoesNotContain(stored.SecurityStamp, body);
        }

        Assert.True(stored.LastLoginAtUtc >= before.AddSeconds(-1));
    }

    [Fact]
    public async Task God_HasANullTenant()
    {
        var dto = (await api.LoginGodAsync()).Json.GetProperty("user");
        Assert.Equal("god", dto.GetProperty("role").GetString());
        Assert.Equal(System.Text.Json.JsonValueKind.Null, dto.GetProperty("tenantId").ValueKind);
        Assert.Equal(System.Text.Json.JsonValueKind.Null, dto.GetProperty("tenantName").ValueKind);
        Assert.Equal(Permissions.All.Count, dto.GetProperty("permissions").GetArrayLength());
    }

    [Fact]
    public async Task Email_IgnoresCaseAndSpaces_ButThePasswordDoesNot()
    {
        var user = await api.CreateUserAsync((await api.CreateTenantAsync()).Id);
        ApiAssert.Ok(await api.Client.LoginAsync($"  {user.Email.ToUpperInvariant()} ", user.Password));
        ApiAssert.Error(await api.Client.LoginAsync(user.Email, user.Password + " "),
            HttpStatusCode.Unauthorized, "invalid_credentials");
    }

    [Fact]
    public async Task EveryFailure_LooksTheSame()
    {
        var tenant = await api.CreateTenantAsync();
        var active = await api.CreateUserAsync(tenant.Id);
        var inactive = await api.CreateUserAsync(tenant.Id, Roles.User, u => u.IsActive = false);
        var suspended = await api.CreateUserAsync((await api.CreateTenantAsync(status: TenantStatus.Suspended)).Id);
        var orphan = await api.CreateUserAsync("tenant-that-does-not-exist");

        var failures = new[]
        {
            await api.Client.LoginAsync(TestSecrets.NewEmail("unknown"), active.Password),
            await api.Client.LoginAsync(active.Email, TestSecrets.NewPassword()),
            await api.Client.LoginAsync(api.Secrets.GodEmail, TestSecrets.NewPassword()),
            await api.Client.LoginAsync(inactive.Email, inactive.Password),
            await api.Client.LoginAsync(suspended.Email, suspended.Password),
            await api.Client.LoginAsync(orphan.Email, orphan.Password)
        };

        Assert.All(failures, failure =>
        {
            ApiAssert.Error(failure, HttpStatusCode.Unauthorized, "invalid_credentials");
            Assert.Equal(failures[0].Body, failure.Body);
            Assert.Equal(Headers(failures[0]), Headers(failure));
            Assert.False(failure.Message.Headers.Contains(HeaderNames.SetCookie));
        });
        Assert.Equal(0, await api.Database.RefreshTokens.CountDocumentsAsync(
            t => t.UserId == inactive.Id || t.UserId == suspended.Id || t.UserId == orphan.Id));

        static string Headers(ApiResult r) => string.Join('|', r.Message.Headers.Select(h => h.Key).Order());
    }

    [Fact]
    public async Task UnknownEmail_StillPaysForAHashVerification()
    {
        var passwords = api.Factory.Get<PasswordService>();
        var users = api.Factory.Get<AuthRepository>();
        var hash = passwords.Hash(TestSecrets.NewPassword());

        var verification = await FastestAsync(() => Task.FromResult(passwords.Verify(hash, "wrong-password")));
        var lookup = await FastestAsync(() => users.FindByEmailAsync(TestSecrets.NewEmail("unknown"), default));
        var login = await FastestAsync(() =>
            api.Client.LoginAsync(TestSecrets.NewEmail("unknown"), "wrong-password"));

        // Only a lower bound: a busy machine makes the login slower, never faster
        Assert.True(login > lookup + verification * 0.5,
            $"login {login} ms, lookup {lookup} ms, verification {verification} ms");

        static async Task<double> FastestAsync<T>(Func<Task<T>> action)
        {
            var fastest = double.MaxValue;
            for (var i = 0; i < 5; i++)
            {
                var watch = Stopwatch.StartNew();
                await action();
                fastest = Math.Min(fastest, watch.Elapsed.TotalMilliseconds);
            }

            return fastest;
        }
    }

    [Fact]
    public async Task MissingFields_AreABadRequest()
    {
        foreach (var body in new object[]
                 {
                     new { }, new { email = "a@example.test" }, new { password = "0123456789" },
                     new { email = " ", password = "0123456789" }, new { email = "a@example.test", password = "" },
                     new { email = (string?)null, password = (string?)null }
                 })
        {
            ApiAssert.Error(await api.Client.SendAsync(HttpMethod.Post, "/api/auth/login", body),
                HttpStatusCode.BadRequest, "invalid_request");
        }

        ApiAssert.Error(await api.Client.SendAsync(HttpMethod.Post, "/api/auth/login"),
            HttpStatusCode.BadRequest, "invalid_request");
    }

    [Theory]
    [InlineData("{\"email\":")]
    [InlineData("{\"email\":1,\"password\":\"0123456789\"}")]
    public async Task UnreadableJson_FollowsTheErrorContract(string body)
    {
        var result = await api.Client.SendAsync(HttpMethod.Post, "/api/auth/login",
            new StringContent(body, Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.BadRequest, result.Status);
        Assert.True(result.Body.StartsWith('{'), $"Expected {{error, code?}}, got a body of {result.Body.Length} characters.");
        Assert.False(string.IsNullOrWhiteSpace(result.Json.GetProperty("error").GetString()));
    }

    [Theory]
    [InlineData("http://localhost", false)]
    [InlineData("https://localhost", true)]
    public async Task RefreshCookie_HasTheRightAttributes(string baseAddress, bool secure)
    {
        var client = api.Factory.CreateApiClient(baseAddress);
        var login = await api.LoginGodAsync(client);
        var refresh = await client.RefreshAsync(login.RefreshToken);
        ApiAssert.Ok(refresh);

        foreach (var result in new[] { login, refresh })
        {
            var cookie = result.RefreshSetCookie!;
            Assert.True(cookie.HttpOnly);
            Assert.Equal(SameSiteMode.Strict, cookie.SameSite);
            Assert.Equal("/api/auth", cookie.Path.ToString());
            Assert.Equal(secure, cookie.Secure);
            Assert.False(cookie.Domain.HasValue);
            Assert.InRange(cookie.Expires!.Value,
                DateTimeOffset.UtcNow.AddDays(14).AddMinutes(-2), DateTimeOffset.UtcNow.AddDays(14).AddSeconds(1));
        }

        // The deletion must carry the same attributes or browsers keep the cookie
        var logout = await client.LogoutAsync(refresh.RefreshToken);
        Assert.True(logout.DeletesRefreshCookie);
        Assert.Equal("/api/auth", logout.RefreshSetCookie!.Path.ToString());
        Assert.Equal(secure, logout.RefreshSetCookie.Secure);
    }

    [Fact]
    public async Task RefreshToken_IsRandom_AndStoredOnlyAsAHash()
    {
        var user = await api.CreateUserAsync((await api.CreateTenantAsync()).Id);
        var login = await api.LoginAsync(user);
        var raw = login.RefreshToken;

        Assert.True(Microsoft.IdentityModel.Tokens.Base64UrlEncoder.DecodeBytes(raw).Length >= 32);
        Assert.DoesNotContain(raw, login.Body);

        var stored = Assert.Single(await api.Database.Db
            .GetCollection<BsonDocument>(api.Database.Settings.RefreshTokensCollectionName)
            .Find(new BsonDocument("UserId", user.Id)).ToListAsync());
        Assert.DoesNotContain(raw, stored.ToJson());
        Assert.Equal(
            Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(raw))),
            stored["TokenHash"].AsString);
        Assert.Equal(user.User.TenantId, stored["TenantId"].AsString);
        Assert.NotEqual(raw, (await api.LoginAsync(user)).RefreshToken);
    }

    [Fact]
    public async Task WeakerStoredHash_IsUpgradedOnLogin()
    {
        var weakHasher = new PasswordHasher<AppUser>(
            Options.Create(new PasswordHasherOptions { IterationCount = 1_000 }));
        var user = await api.CreateUserAsync((await api.CreateTenantAsync()).Id);
        var weakHash = weakHasher.HashPassword(user.User, user.Password);
        await api.SetUserAsync(user.Id, Builders<AppUser>.Update.Set(x => x.PasswordHash, weakHash));

        var login = await api.LoginAsync(user);

        var stored = await api.GetUserAsync(user.Id);
        Assert.NotEqual(weakHash, stored.PasswordHash);
        Assert.Equal(PasswordVerificationResult.Success,
            api.Factory.Get<PasswordService>().Verify(stored.PasswordHash, user.Password));
        ApiAssert.Ok(await api.Client.MeAsync(login.AccessToken)); // the upgrade does not end the session
    }
}
