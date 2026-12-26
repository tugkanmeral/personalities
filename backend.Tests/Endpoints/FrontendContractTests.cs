using System.Text.Json;
using Personalities.Api.Auth;
using Personalities.Api.Tests.Infrastructure;

namespace Personalities.Api.Tests.Endpoints;

/// <summary>
/// The real answers against frontend-shared/types.ts, which the UI trusts without checking. TenantAnswerTests covers
/// the routes that tenants may call.
/// </summary>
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
        Assert.Equal(["LabelCount.model is not in LabelCount"], Check("LabelCount", """{"label":"x","count":1,"model":"m"}"""));
    }

    [Fact]
    public void Checker_LetsAnExtensionReplaceAnInheritedField()
    {
        var types = new TypeScriptTypes("""
            export interface Item { id: string; }
            export interface PlatformItem extends Item { tokens: number; }
            export interface Page { items: Item[]; }
            export interface PlatformPage extends Page { items: PlatformItem[]; }
            """);
        var json = JsonDocument.Parse("""{"items":[{"id":"a","tokens":1}]}""").RootElement;

        Assert.Empty(types.Mismatches("PlatformPage", json));
        Assert.Equal(["Page.items[0].tokens is not in Item"], types.Mismatches("Page", json));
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

        AssertIs("SystemStatus", await _app.GetAsync(god, "/api/status"));
    }

    [Fact]
    public async Task EmptyWorkspace_MatchesTheFrontendTypes()
    {
        var tenant = await _app.AddTenantAsync();
        var manager = await _app.AddUserAsync(tenant, Roles.Manager);

        AssertIs("DemographicsDashboard", await _app.GetAsync(manager, "/api/dashboard/demographics"));
        AssertIs("TokenUsageDashboard", await _app.GetAsync(manager, "/api/dashboard/token-usage"));
        AssertIs("PlatformDemographicsDashboard", await _app.GetAsync(_app.God.In(tenant), "/api/dashboard/demographics"));
        AssertIs("PlatformTokenUsageDashboard", await _app.GetAsync(_app.God.In(tenant), "/api/dashboard/token-usage"));
    }

    [Fact]
    public async Task PlatformOnlyRoutes_MatchTheFrontendTypes()
    {
        AssertIs("PlatformPersonaCharacter", await _app.PostAsync(_app.God, "/api/personas/preview-compile", new { name = "Preview" }));

        var god = _app.God.In(await _app.AddTenantAsync());
        var chat = await _app.StartChatAsync(god, [await _app.AddPersonaAsync(god)]);
        ApiAssert.Ok(await _app.SayAsync(god, chat, "Hello"));
        ApiAssert.Ok(await _app.SayAsync(god, chat, "Hello again"));
        var compacted = AssertIs("PlatformChatSession", await _app.PostAsync(god, $"/api/chat/sessions/{chat}/compact"));
        Assert.Equal("A summary.", compacted.Text("rollingSummary"));
    }

    /// <summary>Optional in types.ts, but a persona without them is locked in the UI.</summary>
    [Fact]
    public async Task Personas_SayWhetherTheyCanBeChanged()
    {
        var package = await _app.AddPackageAsync();
        var tenant = await _app.AddTenantAsync([package]);
        var (manager, user) = (await _app.AddUserAsync(tenant, Roles.Manager), await _app.AddUserAsync(tenant));
        var persona = await _app.AddGlobalPersonaAsync(package);

        var own = AssertPersona(await _app.PostAsync(manager, "/api/personas", new { name = "Own" }), readOnly: false).Text("id");
        AssertPersona(await _app.PostAsync(manager, "/api/personas", new { id = own, name = "Own again" }), readOnly: false);
        AssertPersona(await _app.PostAsync(manager, $"/api/personas/{persona}/clone"), readOnly: false);
        AssertPersona(await _app.GetAsync(user, $"/api/personas/{persona}"), readOnly: true);
    }

    private static JsonElement AssertPersona(ApiResult result, bool readOnly)
    {
        var persona = AssertIs("PersonaCharacter", result);
        Assert.Equal(readOnly, persona.Flag("isReadOnly"));
        Assert.Equal(readOnly ? "global" : "tenant", persona.Text("scope"));
        return persona;
    }
}
