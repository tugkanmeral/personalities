using System.Net;
using Personalities.Api.Tests.Infrastructure;

namespace Personalities.Api.Tests.Api;

[Collection(ApiFixture.Name)]
public class RateLimitTests(ApiFixture api)
{
    [Fact]
    public async Task LoginAndRefresh_HaveSeparateLimits()
    {
        await using var factory = await api.CreateFactory(new Dictionary<string, string?>
        {
            ["AuthRateLimitSettings:LoginPermitPerMinute"] = "3",
            ["AuthRateLimitSettings:RefreshPermitPerMinute"] = "2"
        }).StartAsync();
        var client = factory.CreateApiClient();

        var login = await api.LoginGodAsync(client);
        for (var i = 0; i < 2; i++)
        {
            ApiAssert.Error(await client.LoginAsync(api.Secrets.GodEmail, "wrong-password"),
                HttpStatusCode.Unauthorized, "invalid_credentials");
        }

        // Correct credentials do not get through either, and change-password shares the bucket
        AssertLimited(await client.LoginAsync(api.Secrets.GodEmail, api.Secrets.GodPassword));
        AssertLimited(await client.ChangePasswordAsync(login.AccessToken, "wrong-password", TestSecrets.NewPassword()));

        var refresh = await client.RefreshAsync(login.RefreshToken);
        ApiAssert.Ok(refresh);
        refresh = await client.RefreshAsync(refresh.RefreshToken);
        ApiAssert.Ok(refresh);
        var limited = await client.RefreshAsync(refresh.RefreshToken);
        AssertLimited(limited);
        Assert.Null(limited.RefreshSetCookie); // being limited must not sign the user out

        ApiAssert.Ok(await client.MeAsync(refresh.AccessToken));
        Assert.Equal(HttpStatusCode.NoContent, (await client.LogoutAsync(refresh.RefreshToken)).Status);
    }

    private static void AssertLimited(ApiResult result)
    {
        ApiAssert.Error(result, HttpStatusCode.TooManyRequests, "rate_limited");
        Assert.InRange(result.Message.Headers.RetryAfter!.Delta!.Value.TotalSeconds, 1, 60);
    }
}
