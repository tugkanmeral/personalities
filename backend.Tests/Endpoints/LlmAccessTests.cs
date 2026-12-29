using System.Text.Json;
using MongoDB.Bson;
using Personalities.Api.Auth;
using Personalities.Api.Tests.Infrastructure;

namespace Personalities.Api.Tests.Endpoints;

/// <summary>The central LLM key is paid by the platform: only god chooses provider, model and key, and sees raw errors.</summary>
[Collection(LlmEndpointsCollection.Name)]
public class LlmAccessTests
{
    private const string SecretDetail = "STUB-SECRET-DETAIL";

    private readonly TenancyFixture _app;

    public LlmAccessTests(TenancyFixture app)
    {
        _app = app;
        _app.Llm.Reset();
    }

    /// <summary>A caller of the role in a new tenant (god: in the platform) and a persona they can use.</summary>
    private async Task<(Caller Caller, string Persona)> ArrangeAsync(string role)
    {
        var tenant = await _app.AddTenantAsync();
        var persona = await _app.AddPersonaAsync(_app.God.In(tenant));
        return (role == Roles.God ? _app.God.In(tenant) : await _app.AddUserAsync(tenant, role), persona);
    }

    /// <summary>The value of a field that only god gets; for tenants the field must be missing.</summary>
    private static void AssertSentToGodOnly(string role, string? expected, JsonElement json, string field)
    {
        if (role == Roles.God)
        {
            Assert.Equal(expected, json.Text(field));
        }
        else
        {
            Assert.False(json.TryGetProperty(field, out _), $"{field} was sent to a {role}");
        }
    }

    // ================= OVERRIDES =================

    [Theory]
    [InlineData(Roles.User, "Ollama")]
    [InlineData(Roles.User, "Gemini")]
    [InlineData(Roles.Manager, "Ollama")]
    [InlineData(Roles.Manager, "Gemini")]
    [InlineData(Roles.God, "Ollama")]
    [InlineData(Roles.God, "Gemini")]
    public async Task Overrides_ReachTheLlm_OnlyFromGod(string role, string provider)
    {
        var (caller, persona) = await ArrangeAsync(role);
        const string model = "chosen-model", key = "chosen-key";
        var expected = role != Roles.God ? ("Ollama", "stub-model", null)
            : provider == "Gemini" ? ("Gemini", model, key)
            : ("Ollama", model, (string?)null);

        async Task<ApiResult> AssertCallsAsync(int calls, Task<ApiResult> request, bool compaction = false)
        {
            var before = _app.Llm.Calls.Count;
            var result = await request;
            ApiAssert.Ok(result);
            var made = _app.Llm.Calls.Skip(before).ToList();
            Assert.Equal(calls, made.Count);
            Assert.All(made, c => Assert.Equal(expected, (c.Provider, c.Model, c.ApiKey)));
            Assert.Equal(compaction, made.Any(c => c.IsCompaction));
            return result;
        }

        var arena = await AssertCallsAsync(1, _app.PostAsync(caller, "/api/arena/ask",
            new { personaIds = new[] { persona }, question = "?", provider, model, apiKeyOverride = key }));
        AssertSentToGodOnly(role, expected.Item2, Assert.Single(arena.Json.Items("results")), "modelUsed");
        Assert.Equal(expected.Item2, (await TenancyFixture.LatestAsync(_app.Database.Arena, caller))["Results"][0]["ModelUsed"]);

        var chat = $"/api/chat/sessions/{await _app.StartChatAsync(caller, [persona])}";
        Task<ApiResult> SendAsync() => _app.PostAsync(
            caller, $"{chat}/messages", new { content = "Hello", provider, model, apiKeyOverride = key });

        // Six turns are 12 messages; the seventh crosses the threshold and adds a summary on its own
        for (var turn = 1; turn <= 6; turn++)
        {
            var sent = await AssertCallsAsync(1, SendAsync());
            AssertSentToGodOnly(role, expected.Item2, sent.Json.Items("newMessages")[1], "modelUsed");
        }

        var automatic = await AssertCallsAsync(2, SendAsync(), compaction: true);
        AssertSentToGodOnly(role, "A summary.", automatic.Json.GetProperty("session"), "rollingSummary");

        await AssertCallsAsync(1, SendAsync());
        if (role == Roles.God)
        {
            await AssertCallsAsync(1, _app.PostAsync(caller, $"{chat}/compact", new { provider, model, apiKeyOverride = key }), compaction: true);
        }

        var stored = (await TenancyFixture.StoredAsync(_app.Database.Chats, chat.Split('/')[^1]))!;
        Assert.Equal("A summary.", stored["RollingSummary"]);
        Assert.All(stored["Messages"].AsBsonArray.Where(m => m["Role"] == "assistant"), m => Assert.Equal(expected.Item2, m["ModelUsed"]));
        Assert.DoesNotContain(key, stored.ToString());
    }

    [Fact]
    public async Task PermissionWrittenIntoTheDatabase_StillDoesNotAllowOverrides()
    {
        var tenant = await _app.AddTenantAsync();
        var persona = await _app.AddPersonaAsync(_app.God.In(tenant));
        var user = await _app.Api.CreateUserAsync(tenant, configure: u => u.ExtraPermissions = [Permissions.SystemLlmConfig]);
        var caller = new Caller(user.Id, (await _app.Api.LoginAsync(user)).AccessToken);

        ApiAssert.Ok(await _app.PostAsync(caller, "/api/arena/ask",
            new { personaIds = new[] { persona }, question = "?", provider = "Ollama", model = "chosen-model" }));

        Assert.Equal("stub-model", Assert.Single(_app.Llm.Calls).Model);
    }

    // ================= ERRORS =================

    [Theory]
    [InlineData(Roles.User, "text")]
    [InlineData(Roles.User, "json")]
    [InlineData(Roles.User, "disconnect")]
    [InlineData(Roles.Manager, "json")]
    [InlineData(Roles.God, "text")]
    [InlineData(Roles.God, "json")]
    public async Task ProviderErrors_AreShownToGodOnly(string role, string failure)
    {
        var (caller, persona) = await ArrangeAsync(role);
        var chat = await _app.StartChatAsync(caller, [persona]);
        ApiAssert.Ok(await _app.SayAsync(caller, chat, "Works"));
        ApiAssert.Ok(await _app.SayAsync(caller, chat, "Works again"));
        var stored = await TenancyFixture.StoredAsync(_app.Database.Chats, chat);
        Exception reason = failure switch
        {
            "text" => new LlmFailure(500, $"{SecretDetail}: model stub-model on {_app.Llm.BaseUrl}"),
            "json" => new LlmFailure(429,
                JsonSerializer.Serialize(new { error = new { code = 429, status = "RESOURCE_EXHAUSTED", message = SecretDetail } })),
            _ => new InvalidOperationException()
        };
        _app.Llm.Reply = _ => throw reason;

        var arena = await _app.PostAsync(caller, "/api/arena/ask", new { personaIds = new[] { persona }, question = "?" });
        ApiAssert.Ok(arena);
        var answer = Assert.Single(arena.Json.Items("results"));
        Assert.True(answer.Flag("hasError"));
        Assert.StartsWith("[LLM Connection Error", answer.Text("answer"));

        var turn = await _app.SayAsync(caller, chat, "Fails");
        ApiAssert.Ok(turn);
        var error = Assert.Single(turn.Json.Items("errors"));
        Assert.Empty(turn.Json.Items("newMessages"));

        var (storedArena, storedChat) = (await TenancyFixture.LatestAsync(_app.Database.Arena, caller),
            await TenancyFixture.StoredAsync(_app.Database.Chats, chat));
        Assert.Equal(stored!["Messages"], storedChat!["Messages"]); // the failed turn left no message
        if (role == Roles.God)
        {
            Assert.Contains(SecretDetail, answer.Text("warningMessage"));
            Assert.Contains(SecretDetail, error.Text("errorMessage"));
            Assert.Equal(("Ollama", "stub-model"), (error.Text("provider"), error.Text("model")));
            Assert.Equal(("Ollama", "stub-model"), (answer.Text("providerUsed"), answer.Text("modelUsed")));
            return;
        }

        Assert.All(["warningMessage", "providerUsed", "modelUsed"], field => AssertSentToGodOnly(role, null, answer, field));
        Assert.Equal(["personaId", "personaName"], error.EnumerateObject().Select(p => p.Name).Order());
        AssertNoDetails(answer.ToString());
        AssertNoDetails(error.ToString());
        AssertNoDetails(storedArena.ToString());
        var storedAnswer = storedArena["Results"][0];
        Assert.Equal("The AI service could not answer. Please try again.", storedAnswer["WarningMessage"]);
        Assert.Equal(("", ""), (storedAnswer["ProviderUsed"].AsString, storedAnswer["ModelUsed"].AsString));

        // A failed summary falls back to an excerpt of the chat and says nothing about the reason
        _app.Llm.Reply = call => call.IsCompaction ? throw reason : Task.FromResult(LlmStub.Say("Fine."));
        for (var i = 3; i <= 7; i++)
        {
            var sent = await _app.SayAsync(caller, chat, $"Turn {i}");
            ApiAssert.Ok(sent);
            Assert.DoesNotContain(SecretDetail, sent.Body);
        }

        storedChat = await TenancyFixture.StoredAsync(_app.Database.Chats, chat);
        Assert.Contains("Works", storedChat!["RollingSummary"].AsString);
        Assert.DoesNotContain(SecretDetail, storedChat.ToString());

        // The operator still finds the reason
        Assert.True(failure == "disconnect" || _app.Host.Logs.AllText.Contains(SecretDetail));
    }

    private void AssertNoDetails(string text)
    {
        foreach (var detail in new[] { SecretDetail, "Ollama", "Gemini", "stub-model", "127.0.0.1" })
        {
            Assert.DoesNotContain(detail, text, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public async Task PartlyFailedGroupTurn_KeepsTheGoodReply_AndHidesTheReason()
    {
        var tenant = await _app.AddTenantAsync();
        var (good, bad) = (await _app.AddPersonaAsync(_app.God.In(tenant), "Good"), await _app.AddPersonaAsync(_app.God.In(tenant), "Bad"));
        var user = await _app.AddUserAsync(tenant);
        var chat = await _app.StartChatAsync(user, [good, bad]);
        _app.Llm.Reply = call => call.System.Contains("Bad")
            ? throw new LlmFailure(500, SecretDetail)
            : Task.FromResult(LlmStub.Say("Fine."));

        var turn = await _app.SayAsync(user, chat, "Hello");

        ApiAssert.Ok(turn);
        Assert.Equal(["user", "assistant"], turn.Json.Items("newMessages").Select(m => m.Text("role")));
        Assert.Equal(bad, Assert.Single(turn.Json.Items("errors")).Text("personaId"));
        Assert.DoesNotContain(SecretDetail, turn.Body);
        Assert.DoesNotContain(SecretDetail, (await TenancyFixture.StoredAsync(_app.Database.Chats, chat))!.ToString());
    }

    // ================= STATUS AND THE CONFIGURED KEY =================

    [Fact]
    public async Task Status_GivesGodTheInfrastructure_InEveryTenant()
    {
        var tenant = await _app.AddTenantAsync();
        foreach (var caller in new[] { _app.God, _app.God.In(tenant) })
        {
            var status = await _app.ReadAsync(caller, "/api/status");
            Assert.Equal(
            [
                "databaseName", "defaultProvider", "geminiConfigured", "geminiDefaultModel", "mongoConnected",
                "ollamaAvailableModels", "ollamaBaseUrl", "ollamaDefaultModel", "personaCount"
            ], status.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));
            Assert.Equal(["stub-model"], status.Texts("ollamaAvailableModels"));
            Assert.False(status.Flag("geminiConfigured"));
        }

        Assert.Equal(0, (await _app.ReadAsync(_app.God.In(tenant), "/api/status")).Number("personaCount"));
    }

    [Theory]
    [InlineData("YOUR_GEMINI_API_KEY", "", null)]
    [InlineData("YOUR_GEMINI_API_KEY", "YOUR_GEMINI_API_KEY", null)]
    [InlineData("  ", "", null)]
    [InlineData("YOUR_GEMINI_API_KEY", "key-of-the-environment", "key-of-the-environment")]
    [InlineData("configured-key", "key-of-the-environment", "configured-key")]
    public async Task PlaceholderKey_CountsAsMissing_AndOnlyGodLearnsOfTheSwitch(string configured, string environment, string? used)
    {
        await using var host = await _app.StartHostAsync(new()
        {
            ["LlmSettings:DefaultProvider"] = "Gemini",
            ["LlmSettings:Gemini:ApiKey"] = configured,
            ["LlmSettings:Gemini:DefaultModel"] = "gemini-stub",
            ["GEMINI_API_KEY"] = environment
        });
        var client = host.CreateApiClient();
        var tenant = await _app.AddTenantAsync();
        var persona = await _app.AddPersonaAsync(_app.God.In(tenant));
        var user = await _app.AddUserAsync(tenant);
        var status = await client.GetAsync("/api/status", _app.God.Token);
        Assert.Equal(used != null, status.Json.Flag("geminiConfigured"));
        Assert.DoesNotContain("key-of", status.Body);
        Assert.DoesNotContain("configured-key", status.Body);

        foreach (var caller in new[] { user, _app.God.In(tenant) })
        {
            _app.Llm.Reset();
            var arena = await client.SendAsync(HttpMethod.Post, "/api/arena/ask",
                new { personaIds = new[] { persona }, question = "?" }, caller.Token, tenantHeader: caller.TenantHeader);
            ApiAssert.Ok(arena);

            var call = Assert.Single(_app.Llm.Calls);
            Assert.Equal(used == null ? ("Ollama", "stub-model", null) : ("Gemini", "gemini-stub", used), (call.Provider, call.Model, call.ApiKey));
            var answer = Assert.Single(arena.Json.Items("results"));
            var stored = (await TenancyFixture.LatestAsync(_app.Database.Arena, caller))["Results"][0]["WarningMessage"];
            if (used == null && caller != user)
            {
                Assert.Contains("not configured", answer.Text("warningMessage"));
            }
            else
            {
                AssertSentToGodOnly(caller == user ? Roles.User : Roles.God, null, answer, "warningMessage");
                Assert.Equal(BsonNull.Value, stored);
            }
        }
    }
}
