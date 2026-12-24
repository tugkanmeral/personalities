using System.Net;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Personalities.Api.Auth;
using Personalities.Api.Services;
using Personalities.Api.Tests.Infrastructure;

namespace Personalities.Api.Tests.Endpoints;

/// <summary>Failures outside the handlers. dotnet run is always Development, so both environments must behave alike.</summary>
[Collection(EndpointsCollection.Name)]
public class ErrorBodyTests(TenancyFixture app)
{
    private const string Detail = "INTERNAL-DETAIL";

    private static StringContent Raw(string body, string type = "application/json") => new(body, Encoding.UTF8, type);

    [Theory]
    [InlineData("Production")]
    [InlineData("Development")]
    public async Task EveryFailure_HasTheContractBody_AndIsNeverCached(string environment)
    {
        // The catalog service breaks, as if its file were unreadable
        await using var host = await app.StartHostAsync(environment: environment, configureServices: services =>
            services.AddSingleton<FactorCatalogService>(_ => throw new InvalidOperationException(Detail)));
        var client = host.CreateApiClient();
        var manager = await app.AddUserAsync(await app.AddTenantAsync(), Roles.Manager);
        var user = await app.AddUserAsync(await app.AddTenantAsync());

        async Task<ApiResult> SendAsync(string? token, string method, string path, object? body = null)
        {
            var result = await client.SendAsync(new HttpMethod(method), path, body, token);
            Assert.Equal("no-store", result.Message.Headers.CacheControl?.ToString());
            return result;
        }

        foreach (var (method, path, body, status, code) in new (string, string, object?, int, string)[]
                 {
                     ("POST", "/api/users", Raw("{broken"), 400, "invalid_request"),
                     ("POST", "/api/users", Raw("null"), 400, "invalid_request"),
                     ("POST", "/api/users", Raw(""), 400, "invalid_request"),
                     ("POST", "/api/users", null, 400, "invalid_request"),
                     ("POST", "/api/users", Raw("[]"), 400, "invalid_request"),
                     ("POST", "/api/users", Raw("""{"email":5}"""), 400, "invalid_request"),
                     ("PUT", "/api/tenant/packages/x", Raw("""{"enabled":"yes"}"""), 400, "invalid_request"),
                     ("POST", "/api/arena/ask", Raw("""{"personaIds":"x"}"""), 400, "invalid_request"),
                     ("GET", "/api/chat/sessions/x?limit=abc", null, 400, "invalid_request"),
                     ("POST", "/api/users", Raw("a=b", "application/x-www-form-urlencoded"), 415, "unsupported_media_type"),
                     ("GET", "/api/no-such-route", null, 404, "not_found"),
                     ("GET", "/api/users/some-id/no-such-route", null, 404, "not_found"),
                     ("PATCH", "/api/users", null, 405, "method_not_allowed"),
                     ("GET", "/api/arena/ask", null, 405, "method_not_allowed"),
                     ("GET", "/api/factors/catalog", null, 500, "internal_error")
                 })
        {
            var result = await SendAsync(manager.Token, method, path, body);
            Assert.True((int)result.Status == status, $"{method} {path} answered {(int)result.Status}");
            ApiAssert.Error(result, (HttpStatusCode)status, code);
        }

        var failed = await SendAsync(manager.Token, "GET", "/api/factors/catalog");
        Assert.DoesNotContain(Detail, failed.Body);
        Assert.Contains(Detail, host.Logs.AllText);
        Assert.DoesNotContain(manager.Token, host.Logs.AllText);

        // The other answers are not cached either
        ApiAssert.Error(await SendAsync(null, "GET", "/api/no-such-route"), HttpStatusCode.Unauthorized, "unauthenticated");
        ApiAssert.Error(await SendAsync(user.Token, "GET", "/api/users"), HttpStatusCode.Forbidden, "forbidden");
        Assert.Equal(HttpStatusCode.OK, (await SendAsync(user.Token, "GET", "/api/personas")).Status);
        Assert.Equal(HttpStatusCode.OK, (await SendAsync(null, "GET", "/api/health")).Status);
        Assert.Equal(HttpStatusCode.NoContent, (await SendAsync(null, "POST", "/api/auth/logout")).Status);
        ApiAssert.Ok(await SendAsync(null, "POST", "/api/auth/login",
            new { email = app.Api.Secrets.GodEmail, password = app.Api.Secrets.GodPassword }));
    }
}
