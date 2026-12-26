using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Personalities.Api.Auth;
using Personalities.Api.Tests.Infrastructure;

namespace Personalities.Api.Tests.Endpoints;

/// <summary>
/// What tenants get from every route they may call: exactly the fields of frontend-shared/types.ts, so no telemetry,
/// and memories only in a single persona.
/// </summary>
[Collection(LlmEndpointsCollection.Name)]
public class TenantAnswerTests
{
    private const string SinglePersona = "GET /api/personas/{id}";

    /// <summary>Every route a tenant may call and its type in types.ts; null when it has no body.</summary>
    private static readonly Dictionary<string, string?> TypeOf = new()
    {
        ["GET /api/dashboard/demographics"] = "DemographicsDashboard",
        ["GET /api/dashboard/token-usage"] = "TokenUsageDashboard",

        ["GET /api/factors/catalog"] = "FactorCatalog",
        ["GET /api/personas"] = "PersonaCharacter[]",
        [SinglePersona] = "PersonaCharacter",
        ["POST /api/personas"] = "PersonaCharacter",
        ["DELETE /api/personas/{id}"] = null,
        ["POST /api/personas/{id}/clone"] = "PersonaCharacter",
        ["DELETE /api/personas/{personaId}/memories/{factId}"] = null,

        ["POST /api/arena/ask"] = "ArenaAskResponse",
        ["GET /api/chat/sessions"] = "ChatSession[]",
        ["POST /api/chat/sessions"] = "ChatSession",
        ["GET /api/chat/sessions/{id}"] = "ChatSession",
        ["DELETE /api/chat/sessions/{id}"] = null,
        ["GET /api/chat/sessions/{id}/messages"] = "ChatMessagesPageResponse",
        ["POST /api/chat/sessions/{id}/messages"] = "ChatMessageTurnResponse",

        ["GET /api/users"] = "TenantUser[]",
        ["POST /api/users"] = "TenantUser",
        ["PUT /api/users/{id}"] = "TenantUser",
        ["DELETE /api/users/{id}"] = null,
        ["POST /api/users/{id}/reset-password"] = "TenantUser",
        ["GET /api/tenant/packages"] = "TenantPackage[]",
        ["PUT /api/tenant/packages/{key}"] = "TenantPackage"
    };

    /// <summary>The types that god gets as Platform....</summary>
    private static readonly string[] WithPlatformType =
    [
        "PersonaCharacter", "ArenaAskResponse", "ChatSession", "ChatMessageTurnResponse", "ChatMessagesPageResponse",
        "DemographicsDashboard", "TokenUsageDashboard"
    ];

    private static readonly TypeScriptTypes Types = TypeScriptTypes.OfFrontend();

    private readonly TenancyFixture _app;

    public TenantAnswerTests(TenancyFixture app)
    {
        _app = app;
        _app.Llm.Reset();
    }

    private string[] TelemetryMarks => ["SUMMARY-MARK", "stub-model", "Ollama", _app.Llm.BaseUrl];

    [Fact]
    public void Table_NamesEveryRouteOfATenant() => Assert.Equal(
        ApiRoutes.All.Where(r => r.Roles.Intersect([Roles.Manager, Roles.User]).Any()).Select(r => r.ToString()).Order(),
        TypeOf.Keys.Order());

    [Theory]
    [InlineData(Roles.Manager)]
    [InlineData(Roles.User)]
    public async Task Tenants_GetExactlyTheirFields(string role)
    {
        var (package, tenant) = await ArrangeAsync();
        var caller = await _app.AddUserAsync(tenant, role);

        var answers = await WalkAsync(caller, package, canManage: role == Roles.Manager);

        AssertComplete(answers, role);
        foreach (var (route, body) in answers)
        {
            AssertIs(TypeOf[route], body, route);
            Assert.All(TelemetryMarks, mark => Assert.DoesNotContain(mark, body));
            // Optional in the type, so the check above does not find it
            Assert.True(route == SinglePersona || !body.Contains("memoryFacts"), $"{route} sent memories");
            Assert.True(route == SinglePersona || !body.Contains("FACT-MARK"), $"{route} sent a memory");
        }

        Assert.Contains(answers, a => a.Route == SinglePersona && a.Body.Contains("FACT-MARK"));

        // Only the answers are reduced; the platform's dashboard needs what is stored
        var chat = await TenancyFixture.LatestAsync(_app.Database.Chats, caller);
        var reply = chat["Messages"].AsBsonArray.First(m => m["Role"] == "assistant");
        Assert.Equal(("stub-model", LlmStub.PromptTokens), (reply["ModelUsed"].AsString, reply["PromptTokens"].AsInt32));
        Assert.Equal("SUMMARY-MARK", chat["RollingSummary"]);
        Assert.NotEmpty(chat["MemoryFacts"].AsBsonArray);
        Assert.Equal("stub-model", (await TenancyFixture.LatestAsync(_app.Database.Arena, caller))["Results"][0]["ModelUsed"]);
    }

    /// <summary>The control: the same calls do produce everything that the test above does not find.</summary>
    [Fact]
    public async Task God_GetsEverythingFromTheSameCalls()
    {
        var (package, tenant) = await ArrangeAsync();

        var answers = await WalkAsync(_app.God.In(tenant), package, canManage: true);

        AssertComplete(answers, Roles.God);
        foreach (var (route, body) in answers)
        {
            var type = TypeOf[route];
            var hasPlatformType = WithPlatformType.Contains(type?.Replace("[]", ""));
            AssertIs(hasPlatformType ? $"Platform{type}" : type, body, route);
        }

        Assert.All(TelemetryMarks, mark => Assert.Contains(answers, a => a.Body.Contains(mark)));
        foreach (var route in new[] { "GET /api/personas", "GET /api/chat/sessions/{id}", "POST /api/chat/sessions/{id}/messages" })
        {
            Assert.Contains(answers, a => a.Route == route && a.Body.Contains("FACT-MARK"));
        }
    }

    // ================= THE WALK =================

    private async Task<(string Package, string Tenant)> ArrangeAsync()
    {
        var package = await _app.AddPackageAsync();
        await _app.AddPersonaAsync(_app.God, "Good", package);
        await _app.AddPersonaAsync(_app.God, "Bad", package);

        // The same reply suits the arena and the chat
        var good = JsonSerializer.Serialize(new
        {
            answer = "Yes.", preferenceRanking = new[] { "A", "B" }, innerMonologue = "Hm.", triggeredFactors = new[] { "Age" },
            reply = "Yes.", newMemoryFact = "The user keeps FACT-MARK.", isConfidential = false
        });
        _app.Llm.Reply = call =>
            call.IsCompaction ? Task.FromResult(LlmStub.Summary("SUMMARY-MARK"))
            : call.System.Contains("Bad") && call.User.Contains("BREAK") ? throw new LlmFailure(500, $"stub-model on {_app.Llm.BaseUrl}")
            : Task.FromResult(good);
        return (package, await _app.AddTenantAsync([package]));
    }

    /// <summary>Calls every route the caller may use, always successfully, and returns the answers.</summary>
    private async Task<List<(string Route, string Body)>> WalkAsync(Caller caller, string package, bool canManage)
    {
        var answers = new List<(string Route, string Body)>();

        async Task<JsonElement> CallAsync(string route, object? body = null, string query = "", params string[] ids)
        {
            var (method, path) = (route.Split(' ')[0], route.Split(' ')[1]);
            foreach (var id in ids)
            {
                path = new Regex(@"\{\w+\}").Replace(path, id, count: 1);
            }

            var result = await _app.SendAsync(caller, new HttpMethod(method), path + query, body);
            Assert.True(result.Status is HttpStatusCode.OK or HttpStatusCode.NoContent, $"{route} answered {(int)result.Status}");
            answers.Add((route, result.Body));
            return result.Status == HttpStatusCode.OK ? result.Json : default;
        }

        var personas = (await CallAsync("GET /api/personas")).EnumerateArray().ToDictionary(p => p.Text("name"), p => p.Text("id"));
        var (good, bad) = (personas["Good"], personas["Bad"]);
        string[] both = [good, bad];

        await CallAsync("POST /api/arena/ask", new { personaIds = both, question = "BREAK" });
        await CallAsync("POST /api/arena/ask", new { personaIds = both, question = "?", options = new[] { "A", "B" } });

        var chat = (await CallAsync("POST /api/chat/sessions", new { personaIds = both })).Text("id");
        for (var turn = 1; turn <= 7; turn++) // enough for the server to summarize on its own
        {
            await CallAsync("POST /api/chat/sessions/{id}/messages", new { content = $"Turn {turn}" }, ids: chat);
        }

        var broken = await CallAsync("POST /api/chat/sessions/{id}/messages", new { content = "BREAK" }, ids: chat);
        Assert.Equal(bad, Assert.Single(broken.Items("errors")).Text("personaId"));
        await CallAsync("GET /api/chat/sessions/{id}", ids: chat);
        await CallAsync("GET /api/chat/sessions/{id}/messages", query: "?limit=5&beforeIndex=10", ids: chat);
        await CallAsync("GET /api/chat/sessions");
        var second = (await CallAsync("POST /api/chat/sessions", new { personaIds = new[] { good } })).Text("id");
        await CallAsync("DELETE /api/chat/sessions/{id}", ids: second);

        await CallAsync("GET /api/personas");
        var fact = (await CallAsync(SinglePersona, ids: good)).Items("memoryFacts")[0].Text("id");
        if (canManage)
        {
            var own = (await CallAsync("POST /api/personas", new
            {
                name = "Own", labels = new[] { "x" }, customFactors = new[] { new { key = "k", label = "L", value = "V" } }
            })).Text("id");
            await CallAsync("POST /api/personas", new { id = own, name = "Own again" });
            await CallAsync("POST /api/personas/{id}/clone", ids: good);
            await CallAsync("GET /api/dashboard/demographics");
            await CallAsync("GET /api/dashboard/token-usage");
            await CallAsync("GET /api/factors/catalog");
            await CallAsync("DELETE /api/personas/{id}", ids: own);

            var user = (await CallAsync("POST /api/users",
                new { email = TestSecrets.NewEmail("u"), displayName = "U", password = TestSecrets.NewPassword(), role = "user" })).Text("id");
            await CallAsync("PUT /api/users/{id}", new { displayName = "V", role = "user", isActive = true }, ids: user);
            await CallAsync("POST /api/users/{id}/reset-password", new { newPassword = TestSecrets.NewPassword() }, ids: user);
            await CallAsync("DELETE /api/users/{id}", ids: user);
            await CallAsync("GET /api/users");

            await CallAsync("GET /api/tenant/packages");
            await CallAsync("PUT /api/tenant/packages/{key}", new { enabled = true }, ids: package);
        }

        await CallAsync("DELETE /api/personas/{personaId}/memories/{factId}", ids: [good, fact]);
        return answers;
    }

    private static void AssertComplete(List<(string Route, string Body)> answers, string role) => Assert.Equal(
        ApiRoutes.All.Where(r => r.Roles.Contains(role) && TypeOf.ContainsKey(r.ToString())).Select(r => r.ToString()).Order(),
        answers.Select(a => a.Route).Distinct().Order());

    private static void AssertIs(string? type, string body, string route)
    {
        if (type == null)
        {
            Assert.Empty(body);
            return;
        }

        var problems = Types.Mismatches(type, JsonDocument.Parse(body).RootElement);
        Assert.True(problems.Count == 0, $"{route}: {string.Join("; ", problems.Take(20))}");
    }
}
