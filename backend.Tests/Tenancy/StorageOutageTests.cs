using System.Net;
using Personalities.Api.Auth;
using Personalities.Api.Tests.Infrastructure;

namespace Personalities.Api.Tests.Tenancy;

/// <summary>Data routes while MongoDB is unreachable. Each test disturbs a host of its own.</summary>
[Collection(TenancyFixture.Name)]
public class StorageOutageTests
{
    private readonly TenancyFixture _app;

    public StorageOutageTests(TenancyFixture app)
    {
        _app = app;
        _app.Llm.Reset();
    }

    private static void AssertNoInternals(string body)
    {
        foreach (var detail in new[] { "127.0.0.1", "Exception", "Mongo", "ServerSelector", "selecting a server", "   at " })
        {
            Assert.DoesNotContain(detail, body);
        }
    }

    private static void AssertUnavailable(ApiResult result)
    {
        ApiAssert.Error(result, HttpStatusCode.ServiceUnavailable, "database_unavailable");
        AssertNoInternals(result.Body);
    }

    [Fact]
    public async Task EveryDataRoute_Gives503_AndRecoversWithoutARestart()
    {
        await using var host = await _app.StartHostAsync();
        var client = host.CreateApiClient();
        var user = await _app.AddUserAsync(await _app.AddTenantAsync(), Roles.Manager);
        var persona = await _app.AddPersonaAsync(user);
        var chat = await _app.StartChatAsync(user, [persona]);

        Task<ApiResult> SendAsync(string method, string path, object? body = null, Caller? caller = null) =>
            client.SendAsync(new HttpMethod(method), path, body, (caller ?? user).Token);
        // The sessions are cached afterwards, so requests reach the routes
        ApiAssert.Ok(await SendAsync("GET", "/api/personas"));
        ApiAssert.Ok(await SendAsync("GET", "/api/personas", caller: _app.God));

        var database = MongoSwitch.Use(host, MongoSwitch.Unreachable(TimeSpan.FromMilliseconds(100)));
        foreach (var (method, path, body) in new (string, string, object?)[]
                 {
                     ("GET", "/api/dashboard/demographics", null),
                     ("GET", "/api/dashboard/token-usage", null),
                     ("GET", "/api/personas", null),
                     ("GET", $"/api/personas/{persona}", null),
                     ("POST", "/api/personas", new { name = "New" }),
                     ("POST", "/api/personas", new { id = persona, name = "Changed" }),
                     ("DELETE", $"/api/personas/{persona}", null),
                     ("DELETE", $"/api/personas/{persona}/memories/some-fact", null),
                     ("POST", "/api/arena/ask", new { personaIds = new[] { persona }, question = "?" }),
                     ("GET", "/api/chat/sessions", null),
                     ("POST", "/api/chat/sessions", new { personaIds = new[] { persona } }),
                     ("GET", $"/api/chat/sessions/{chat}", null),
                     ("GET", $"/api/chat/sessions/{chat}/messages", null),
                     ("POST", $"/api/chat/sessions/{chat}/messages", new { content = "Hello" }),
                     ("DELETE", $"/api/chat/sessions/{chat}", null)
                 })
        {
            AssertUnavailable(await SendAsync(method, path, body));
        }

        AssertUnavailable(await SendAsync("GET", "/api/status", caller: _app.God));
        AssertUnavailable(await SendAsync("POST", $"/api/chat/sessions/{chat}/compact", new { }, _app.God));

        Assert.Empty(_app.Llm.Calls);

        MongoSwitch.Use(host, database);
        ApiAssert.Ok(await SendAsync("GET", $"/api/personas/{persona}"));
        ApiAssert.Ok(await SendAsync("GET", $"/api/chat/sessions/{chat}"));
        ApiAssert.Ok(await SendAsync("GET", "/api/dashboard/demographics")); // the failed load left no broken cache or lock
        ApiAssert.Ok(await SendAsync("GET", "/api/dashboard/token-usage"));
    }

    [Fact]
    public async Task OutageDuringATurn_Gives503_AndStoresNothing()
    {
        await using var host = await _app.StartHostAsync();
        var client = host.CreateApiClient();
        var user = await _app.AddUserAsync(await _app.AddTenantAsync(), Roles.Manager);
        var chat = await _app.StartChatAsync(user, [await _app.AddPersonaAsync(user)]);
        _app.Llm.Reply = _ =>
        {
            MongoSwitch.Use(host, MongoSwitch.Unreachable(TimeSpan.FromMilliseconds(100)));
            return Task.FromResult(LlmStub.Say("Noted.", "The user has a cat."));
        };

        var result = await client.SendAsync(
            HttpMethod.Post, $"/api/chat/sessions/{chat}/messages", new { content = "Hello" }, user.Token);

        ApiAssert.Error(result, HttpStatusCode.ServiceUnavailable, "database_unavailable");
        Assert.Empty((await _app.ReadAsync(user, $"/api/chat/sessions/{chat}")).Items("messages"));
    }

    /// <summary>A connection that is lost only while the learned fact is stored, and back for saving the chat.</summary>
    [Fact]
    public async Task ShortOutageWhileAFactIsStored_DoesNotExposeInternals()
    {
        await using var host = await _app.StartHostAsync();
        var client = host.CreateApiClient();
        var user = await _app.AddUserAsync(await _app.AddTenantAsync(), Roles.Manager);
        var chat = await _app.StartChatAsync(user, [await _app.AddPersonaAsync(user)]);
        var restored = Task.CompletedTask;
        _app.Llm.Reply = _ =>
        {
            var database = MongoSwitch.Use(host, MongoSwitch.Unreachable(TimeSpan.FromSeconds(2)));
            restored = Task.Delay(TimeSpan.FromSeconds(1)).ContinueWith(_ => MongoSwitch.Use(host, database));
            return Task.FromResult(LlmStub.Say("Noted.", "The user has a cat."));
        };

        var result = await client.SendAsync(
            HttpMethod.Post, $"/api/chat/sessions/{chat}/messages", new { content = "Hello" }, user.Token);
        await restored;

        AssertNoInternals(result.Body);
    }
}
