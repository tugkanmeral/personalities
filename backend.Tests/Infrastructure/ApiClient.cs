using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Net.Http.Headers;
using Personalities.Api.Endpoints;

namespace Personalities.Api.Tests.Infrastructure;

public sealed record ApiResult(HttpStatusCode Status, string Body, HttpResponseMessage Message)
{
    public JsonElement Json => JsonDocument.Parse(Body).RootElement;
    public string? Code => Json.TryGetProperty("code", out var code) ? code.GetString() : null;
    public string AccessToken => Json.GetProperty("accessToken").GetString()!;

    /// <summary>The Set-Cookie header for the refresh cookie, or null if the response does not touch it.</summary>
    public SetCookieHeaderValue? RefreshSetCookie =>
        Message.Headers.TryGetValues(HeaderNames.SetCookie, out var values)
            ? SetCookieHeaderValue.ParseList(values.ToList())
                .SingleOrDefault(c => c.Name == AuthEndpoints.RefreshCookieName)
            : null;

    /// <summary>The value of the refresh cookie the response sets.</summary>
    public string RefreshToken => RefreshSetCookie?.Value.ToString()
        ?? throw new InvalidOperationException($"No refresh cookie in the {(int)Status} response.");

    public bool DeletesRefreshCookie =>
        RefreshSetCookie is { } cookie && cookie.Value.Length == 0 && cookie.Expires <= DateTimeOffset.UnixEpoch;
}

public sealed class ApiClient(HttpClient http)
{
    public async Task<ApiResult> SendAsync(
        HttpMethod method,
        string path,
        object? body = null,
        string? token = null,
        string? refreshToken = null,
        string? tenantHeader = null)
    {
        using var request = new HttpRequestMessage(method, path);
        if (body != null)
        {
            request.Content = body as HttpContent ?? JsonContent.Create(body);
        }

        if (token != null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        if (refreshToken != null)
        {
            request.Headers.Add("Cookie", $"{AuthEndpoints.RefreshCookieName}={refreshToken}");
        }

        if (tenantHeader != null)
        {
            request.Headers.TryAddWithoutValidation("X-Tenant-Id", tenantHeader);
        }

        var response = await http.SendAsync(request);
        return new ApiResult(response.StatusCode, await response.Content.ReadAsStringAsync(), response);
    }

    public Task<ApiResult> GetAsync(string path, string? token = null, string? tenantHeader = null) =>
        SendAsync(HttpMethod.Get, path, token: token, tenantHeader: tenantHeader);

    public Task<ApiResult> LoginAsync(string email, string password) =>
        SendAsync(HttpMethod.Post, "/api/auth/login", new { email, password });

    public Task<ApiResult> RefreshAsync(string? refreshToken) =>
        SendAsync(HttpMethod.Post, "/api/auth/refresh", refreshToken: refreshToken);

    public Task<ApiResult> LogoutAsync(string? refreshToken) =>
        SendAsync(HttpMethod.Post, "/api/auth/logout", refreshToken: refreshToken);

    public Task<ApiResult> MeAsync(string token, string? tenantHeader = null) =>
        GetAsync("/api/auth/me", token, tenantHeader);

    public Task<ApiResult> ChangePasswordAsync(string token, string? currentPassword, string? newPassword) =>
        SendAsync(HttpMethod.Post, "/api/auth/change-password", new { currentPassword, newPassword }, token);
}

public static class ApiAssert
{
    /// <summary>Asserts the status and the JSON error contract {error, code}.</summary>
    public static void Error(ApiResult result, HttpStatusCode status, string code)
    {
        Assert.Equal(status, result.Status);
        Assert.Equal("application/json", result.Message.Content.Headers.ContentType?.MediaType);
        Assert.Equal(code, result.Code);
        Assert.False(string.IsNullOrWhiteSpace(result.Json.GetProperty("error").GetString()));
        Assert.Equal(["code", "error"], result.Json.EnumerateObject().Select(p => p.Name).Order());
    }

    public static void Ok(ApiResult result) => Assert.True(
        result.Status == HttpStatusCode.OK, $"Expected 200, got {(int)result.Status} with code '{SafeCode(result)}'.");

    private static string? SafeCode(ApiResult result) =>
        result.Body.StartsWith('{') ? result.Code : "(no JSON)";
}
