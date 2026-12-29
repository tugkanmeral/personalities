using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using MongoDB.Bson;
using MongoDB.Driver;
using Personalities.Api.Auth;
using Personalities.Api.Models;
using Personalities.Api.Services;

namespace Personalities.Api.Tests.Infrastructure;

/// <summary>Somebody who sends requests; TenantHeader is the tenant god has selected.</summary>
public sealed record Caller(string UserId, string Token, string? TenantHeader = null)
{
    public Caller In(string tenantId) => this with { TenantHeader = tenantId };
}

/// <summary>
/// One application with a recording LLM stub, shared by the tenant isolation tests. Every test creates its own
/// tenants, packages and personas, so tests do not see each other's data. Only god does: never count for god.
/// </summary>
public sealed class TenancyFixture : IAsyncLifetime
{
    public const string Name = "Tenancy";

    private ApiFixture _api = null!;

    public LlmStub Llm { get; } = new();
    public ApiFixture Api => _api;
    public ApiFactory Host => _api.Factory;
    public TestDatabase Database => _api.Database;
    public Caller God { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        _api = new ApiFixture { Overrides = LlmSettings, ConfigureServices = InterceptGemini };
        await _api.InitializeAsync();
        God = CallerFor(await Database.Users.Find(x => x.Role == Roles.God).SingleAsync());
    }

    public async Task DisposeAsync()
    {
        await _api.DisposeAsync();
        await Llm.DisposeAsync();
    }

    private Dictionary<string, string?> LlmSettings => new()
    {
        ["LlmSettings:DefaultProvider"] = "Ollama",
        ["LlmSettings:Ollama:BaseUrl"] = Llm.BaseUrl,
        ["LlmSettings:Ollama:DefaultModel"] = "stub-model"
    };

    private void InterceptGemini(IServiceCollection services) =>
        services.AddHttpClient<LlmOrchestratorService>().AddHttpMessageHandler(Llm.InterceptGemini);

    /// <summary>Another application on the same database, for tests that disturb it or need other settings.</summary>
    public Task<ApiFactory> StartHostAsync(
        Dictionary<string, string?>? overrides = null,
        Action<IServiceCollection>? configureServices = null,
        string environment = "Production")
    {
        var settings = LlmSettings;
        foreach (var (key, value) in overrides ?? [])
        {
            settings[key] = value;
        }

        return _api.CreateFactory(settings, services =>
        {
            InterceptGemini(services);
            configureServices?.Invoke(services);
        }, environment).StartAsync();
    }

    // ================= DATA =================

    /// <summary>A tenant for which the packages are allowed and enabled.</summary>
    public async Task<string> AddTenantAsync(string[]? packages = null, int maxCustomPersonas = 0)
    {
        var tenant = await _api.CreateTenantAsync();
        await SetTenantAsync(tenant.Id, Builders<Tenant>.Update
            .Set(x => x.AllowedPackageKeys, [.. packages ?? []])
            .Set(x => x.EnabledPackageKeys, [.. packages ?? []])
            .Set(x => x.MaxCustomPersonas, maxCustomPersonas));
        return tenant.Id;
    }

    public Task SetTenantAsync(string id, UpdateDefinition<Tenant> update) =>
        Database.Tenants.UpdateOneAsync(x => x.Id == id, update);

    public Task ClosePackagesAsync(string tenantId) =>
        SetTenantAsync(tenantId, Builders<Tenant>.Update.Set(x => x.EnabledPackageKeys, []));

    public async Task<string> AddPackageAsync(bool published = true)
    {
        var key = $"pack-{Guid.NewGuid():N}";
        await Database.Packages.InsertOneAsync(
            new PersonaPackage { Id = key, DisplayName = key, IsPublished = published });
        return key;
    }

    public async Task<Caller> AddUserAsync(
        string tenantId, string role = Roles.User, string[]? extra = null, string[]? revoked = null)
    {
        var user = ApiFixture.NewUser(tenantId, role);
        user.ExtraPermissions = [.. extra ?? []];
        user.RevokedPermissions = [.. revoked ?? []];
        await Database.Users.InsertOneAsync(user);
        return CallerFor(user);
    }

    private Caller CallerFor(AppUser user) => new(user.Id, new TokenForge(_api.Secrets, user).Sign());

    public Task<string> AddGlobalPersonaAsync(params string[] labels) => AddPersonaAsync(God, "Global", labels);

    public async Task<string> AddPersonaAsync(Caller caller, string name = "Persona", params string[] labels) =>
        Id(await PostAsync(caller, "/api/personas", new { name, labels }));

    public static async Task<BsonDocument?> StoredAsync(IMongoCollection<BsonDocument> collection, string id) =>
        await collection.Find(new BsonDocument("_id", id)).FirstOrDefaultAsync();

    /// <summary>The newest chat or arena round of the caller; tenants are not told the id of an arena round.</summary>
    public static Task<BsonDocument> LatestAsync(IMongoCollection<BsonDocument> collection, Caller caller) =>
        collection.Find(new BsonDocument("OwnerUserId", caller.UserId)).Sort(new BsonDocument("CreatedAtUtc", -1)).FirstAsync();

    // ================= REQUESTS =================

    public Task<ApiResult> SendAsync(Caller caller, HttpMethod method, string path, object? body = null) =>
        _api.Client.SendAsync(method, path, body, caller.Token, tenantHeader: caller.TenantHeader);

    public Task<ApiResult> GetAsync(Caller caller, string path) => SendAsync(caller, HttpMethod.Get, path);

    public Task<ApiResult> PostAsync(Caller caller, string path, object? body = null) =>
        SendAsync(caller, HttpMethod.Post, path, body ?? new { });

    public Task<ApiResult> PutAsync(Caller caller, string path, object body) =>
        SendAsync(caller, HttpMethod.Put, path, body);

    public Task<ApiResult> DeleteAsync(Caller caller, string path) => SendAsync(caller, HttpMethod.Delete, path);

    /// <summary>The body of a successful GET.</summary>
    public async Task<JsonElement> ReadAsync(Caller caller, string path)
    {
        var result = await GetAsync(caller, path);
        ApiAssert.Ok(result);
        return result.Json;
    }

    public async Task<string[]> ListIdsAsync(Caller caller, string path) =>
        (await ReadAsync(caller, path)).EnumerateArray().Select(x => x.Text("id")).ToArray();

    public async Task<string> StartChatAsync(Caller caller, string[] personaIds, string? title = null) =>
        Id(await PostAsync(caller, "/api/chat/sessions", new { personaIds, title }));

    public Task<ApiResult> SayAsync(
        Caller caller, string sessionId, string content, string[]? targetPersonaIds = null) =>
        PostAsync(caller, $"/api/chat/sessions/{sessionId}/messages", new { content, targetPersonaIds });

    /// <summary>Sends a message and returns the only prompt this caused.</summary>
    public async Task<LlmCall> PromptOfAsync(Caller caller, string sessionId, string content = "Hello")
    {
        var before = Llm.Calls.Count;
        ApiAssert.Ok(await SayAsync(caller, sessionId, content));
        return Assert.Single(Llm.Calls.Skip(before));
    }

    private static string Id(ApiResult result)
    {
        ApiAssert.Ok(result);
        return result.Json.Text("id");
    }
}

public static class JsonExtensions
{
    public static string Text(this JsonElement json, string property) => json.GetProperty(property).GetString()!;
    public static int Number(this JsonElement json, string property) => json.GetProperty(property).GetInt32();
    public static bool Flag(this JsonElement json, string property) => json.GetProperty(property).GetBoolean();

    public static JsonElement[] Items(this JsonElement json, string property) =>
        json.GetProperty(property).EnumerateArray().ToArray();

    public static string[] Texts(this JsonElement json, string property) =>
        json.Items(property).Select(x => x.GetString()!).ToArray();
}

[CollectionDefinition(TenancyFixture.Name)]
public sealed class TenancyCollection : ICollectionFixture<TenancyFixture>;
