using System.Text.Json;
using Personalities.Api.Auth;
using Personalities.Api.Tests.Infrastructure;

namespace Personalities.Api.Tests.Endpoints;

/// <summary>The real answers against frontend-shared/types.ts, which the UI trusts without checking.</summary>
[Collection(LlmEndpointsCollection.Name)]
public class FrontendContractTests
{
    private static readonly TypeScriptTypes Types = TypeScriptTypes.OfFrontend();

    private readonly TenancyFixture _app;

    public FrontendContractTests(TenancyFixture app)
    {
        _app = app;
        _app.Llm.Reset();
    }

    private static JsonElement AssertIs(string type, ApiResult result)
    {
        ApiAssert.Ok(result);
        Assert.Empty(Types.Mismatches(type, result.Json));
        return result.Json;
    }

    [Fact]
    public void Checker_ReportsWhatIsWrong()
    {
        static List<string> Check(string type, string json) => Types.Mismatches(type, JsonDocument.Parse(json).RootElement);

        Assert.Empty(Check("LabelCount", """{"label":"x","count":1}"""));
        Assert.Equal(["LabelCount.label is missing", "LabelCount.count: \"1\" is not number"], Check("LabelCount", """{"count":"1"}"""));
        Assert.Single(Check("LabelCount[]", """[{"label":null,"count":1}]"""));
        Assert.Single(Check("UserRole", "\"admin\""));
        Assert.Empty(Check("AgeSummary | null", "null"));
        Assert.Contains("TenantPackage.key is missing", Check("TenantPackage", "{}")); // inherited
    }

    [Fact]
    public async Task AdministrationAnswers_MatchTheFrontendTypes()
    {
        var (god, tenant) = (_app.God, await _app.AddTenantAsync());
        var account = await _app.Api.CreateUserAsync(tenant, Roles.Manager);
        var login = await _app.Api.LoginAsync(account);
        AssertIs("AuthSession", login);
        AssertIs("AuthSession", await _app.Api.LoginGodAsync());
        AssertIs("AuthSession", await _app.Api.Client.RefreshAsync(login.RefreshToken));
        AssertIs("AuthUser", await _app.Api.Client.MeAsync(login.AccessToken));
        var manager = new Caller(account.Id, login.AccessToken);

        var key = AssertIs("PersonaPackage", await _app.PostAsync(god, "/api/packages", new
        {
            key = $"pack-{Guid.NewGuid():N}", displayName = "P", description = "", category = "", isDefaultIncluded = false
        })).Text("key");
        AssertIs("PersonaPackage", await _app.PutAsync(god, $"/api/packages/{key}/publish", new { published = true }));
        AssertIs("PersonaPackage", await _app.PutAsync(god, $"/api/packages/{key}",
            new { displayName = "P", description = "", category = "", isDefaultIncluded = false }));
        AssertIs("PersonaPackage[]", await _app.GetAsync(god, "/api/packages"));

        AssertIs("Tenant", await _app.PutAsync(god, $"/api/tenants/{tenant}/allowed-packages", new { packageKeys = new[] { key } }));
        AssertIs("Tenant", await _app.PutAsync(god, $"/api/tenants/{tenant}",
            new { name = "T", status = "Active", plan = "", maxUsers = 0, maxCustomPersonas = 0 }));
        AssertIs("Tenant[]", await _app.GetAsync(god, "/api/tenants"));
        AssertIs("Tenant", await _app.PostAsync(god, "/api/tenants", new
        {
            name = "T", slug = $"t-{Guid.NewGuid():N}", plan = "", maxUsers = 0, maxCustomPersonas = 0,
            manager = new { email = TestSecrets.NewEmail("m"), displayName = "M", password = TestSecrets.NewPassword() }
        }));
        AssertIs("TenantUser", await _app.PostAsync(god, $"/api/tenants/{tenant}/managers",
            new { email = TestSecrets.NewEmail("m"), displayName = "M", password = TestSecrets.NewPassword() }));

        Assert.NotEmpty(AssertIs("TenantPackage[]", await _app.GetAsync(manager, "/api/tenant/packages")).EnumerateArray());
        AssertIs("TenantPackage", await _app.PutAsync(manager, $"/api/tenant/packages/{key}", new { enabled = true }));

        var user = AssertIs("TenantUser", await _app.PostAsync(manager, "/api/users",
            new { email = TestSecrets.NewEmail("u"), displayName = "U", password = TestSecrets.NewPassword(), role = "user" })).Text("id");
        AssertIs("TenantUser", await _app.PutAsync(manager, $"/api/users/{user}", new { displayName = "U", role = "manager", isActive = false }));
        AssertIs("TenantUser", await _app.PostAsync(manager, $"/api/users/{user}/reset-password", new { newPassword = TestSecrets.NewPassword() }));
        AssertIs("TenantUser[]", await _app.GetAsync(manager, "/api/users"));

        AssertIs("SystemStatus", await _app.GetAsync(god, "/api/status"));
        AssertIs("SystemStatus", await _app.GetAsync(manager, "/api/status"));
        AssertIs("FactorCatalog", await _app.GetAsync(manager, "/api/factors/catalog"));
    }

    [Fact]
    public async Task WorkspaceAnswers_MatchTheFrontendTypes()
    {
        var package = await _app.AddPackageAsync();
        var tenant = await _app.AddTenantAsync([package]);
        var (manager, user) = (await _app.AddUserAsync(tenant, Roles.Manager), await _app.AddUserAsync(tenant));

        // An empty workspace first: that is where optional parts are missing
        AssertIs("DemographicsDashboard", await _app.GetAsync(await _app.AddUserAsync(await _app.AddTenantAsync(), Roles.Manager),
            "/api/dashboard/demographics"));
        AssertIs("TokenUsageDashboard", await _app.GetAsync(manager, "/api/dashboard/token-usage"));

        var persona = await _app.AddGlobalPersonaAsync(package);
        var own = AssertPersona(await _app.PostAsync(manager, "/api/personas", new
        {
            name = "Own", labels = new[] { "x" }, customFactors = new[] { new { key = "k", label = "L", value = "V" } }
        }), readOnly: false).Text("id");
        AssertPersona(await _app.PostAsync(manager, "/api/personas", new { id = own, name = "Own again" }), readOnly: false);
        AssertPersona(await _app.PostAsync(manager, $"/api/personas/{persona}/clone"), readOnly: false);
        AssertPersona(await _app.GetAsync(user, $"/api/personas/{persona}"), readOnly: true);
        AssertIs("PersonaCharacter", await _app.PostAsync(_app.God, "/api/personas/preview-compile", new { name = "Preview" }));

        _app.Llm.Reply = call => Task.FromResult(call.IsCompaction ? LlmStub.Summary("S") : LlmStub.Say("Noted.", "A fact."));
        AssertIs("ArenaAskResponse", await _app.PostAsync(user, "/api/arena/ask",
            new { personaIds = new[] { persona, own }, question = "?", options = new[] { "A", "B" } }));
        var chat = AssertIs("ChatSession", await _app.PostAsync(user, "/api/chat/sessions", new { personaIds = new[] { persona, own } })).Text("id");
        var turn = AssertIs("ChatMessageTurnResponse", await _app.SayAsync(user, chat, "Hello"));
        Assert.NotEmpty(turn.Items("newlyLearnedFacts"));
        AssertIs("ChatMessageTurnResponse", await _app.SayAsync(user, chat, "Hello again"));
        AssertIs("ChatSession", await _app.PostAsync(user, $"/api/chat/sessions/{chat}/compact"));
        AssertIs("ChatSession", await _app.GetAsync(user, $"/api/chat/sessions/{chat}"));
        AssertIs("ChatSession[]", await _app.GetAsync(user, "/api/chat/sessions"));
        AssertIs("ChatMessagesPageResponse", await _app.GetAsync(user, $"/api/chat/sessions/{chat}/messages?limit=2"));
        var list = AssertIs("PersonaCharacter[]", await _app.GetAsync(user, "/api/personas"));
        Assert.Contains(list.EnumerateArray(), p => p.Items("memoryFacts").Length > 0);

        _app.Llm.Reply = _ => throw new LlmFailure(500, "down");
        AssertIs("ArenaAskResponse", await _app.PostAsync(user, "/api/arena/ask", new { personaIds = new[] { persona }, question = "?" }));
        Assert.NotEmpty(AssertIs("ChatMessageTurnResponse", await _app.SayAsync(user, chat, "Fails")).Items("errors"));

        AssertIs("DemographicsDashboard", await _app.GetAsync(manager, "/api/dashboard/demographics"));
        Assert.NotEmpty(AssertIs("TokenUsageDashboard", await _app.GetAsync(manager, "/api/dashboard/token-usage")).Items("sessions"));
    }

    // Optional in types.ts, but a persona without them is locked in the UI
    private static JsonElement AssertPersona(ApiResult result, bool readOnly)
    {
        var persona = AssertIs("PersonaCharacter", result);
        Assert.Equal(readOnly, persona.Flag("isReadOnly"));
        Assert.Equal(readOnly ? "global" : "tenant", persona.Text("scope"));
        return persona;
    }
}
