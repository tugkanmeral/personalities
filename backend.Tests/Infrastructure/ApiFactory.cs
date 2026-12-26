using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Personalities.Api.Configuration;
using Personalities.Api.Repositories;

namespace Personalities.Api.Tests.Infrastructure;

/// <summary>
/// The real application on a test database. Every setting the tests depend on is set here and wins over
/// appsettings.json and environment variables; only the connection string comes from there.
/// </summary>
public sealed class ApiFactory : WebApplicationFactory<Program>
{
    /// <summary>Nothing listens on port 1, so connecting fails quickly.</summary>
    public const string UnreachableMongo = "mongodb://127.0.0.1:1";

    private readonly Dictionary<string, string?> _settings;
    private readonly Action<IServiceCollection>? _configureServices;
    private readonly string _environment;

    public CapturedLogs Logs { get; } = new();

    public ApiFactory(
        string databaseName,
        TestSecrets secrets,
        IReadOnlyDictionary<string, string?>? overrides = null,
        Action<IServiceCollection>? configureServices = null,
        string environment = "Production")
    {
        TestDatabaseSettings.RequireTestDatabase(databaseName);
        _configureServices = configureServices;
        _environment = environment;
        _settings = new Dictionary<string, string?>
        {
            ["MongoDbSettings:DatabaseName"] = databaseName,
            ["JwtSettings:Issuer"] = TestSecrets.Issuer,
            ["JwtSettings:Audience"] = TestSecrets.Audience,
            ["JwtSettings:SigningKey"] = secrets.SigningKey,
            ["JwtSettings:AccessTokenMinutes"] = "20",
            ["JwtSettings:RefreshTokenDays"] = "14",
            ["JwtSettings:RefreshReuseGraceSeconds"] = "10",
            ["JWT_SIGNING_KEY"] = "",
            ["BootstrapGodSettings:Email"] = secrets.GodEmail,
            ["BootstrapGodSettings:DisplayName"] = "Test God",
            ["BootstrapGodSettings:Password"] = secrets.GodPassword,
            ["BOOTSTRAP_GOD_EMAIL"] = "",
            ["BOOTSTRAP_GOD_PASSWORD"] = "",
            // TestServer has no client IP, so all tests share one rate-limit bucket
            ["AuthRateLimitSettings:LoginPermitPerMinute"] = "100000",
            ["AuthRateLimitSettings:RefreshPermitPerMinute"] = "100000",
            // No test may reach a real LLM
            ["LlmSettings:Gemini:ApiKey"] = "",
            ["GEMINI_API_KEY"] = "",
            ["LlmSettings:Ollama:BaseUrl"] = "http://127.0.0.1:1"
        };
        foreach (var (key, value) in overrides ?? new Dictionary<string, string?>())
        {
            _settings[key] = value;
        }

        TestDatabaseSettings.RequireTestDatabase(_settings["MongoDbSettings:DatabaseName"]);
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment(_environment);
        foreach (var (key, value) in _settings)
        {
            builder.UseSetting(key, value);
        }

        builder.ConfigureLogging(logging => logging.ClearProviders().AddProvider(Logs));
        builder.ConfigureTestServices(services =>
        {
            services.AddSingleton<IStartupFilter, ProbeEndpoints>();
            _configureServices?.Invoke(services);
        });
    }

    /// <summary>A client without automatic cookies, so tests see and send exactly what they state.</summary>
    public ApiClient CreateApiClient(string baseAddress = "http://localhost")
    {
        var http = CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri(baseAddress),
            HandleCookies = false,
            AllowAutoRedirect = false
        });

        TestDatabaseSettings.RequireTestDatabase(
            Services.GetRequiredService<IOptions<MongoDbSettings>>().Value.DatabaseName);
        return new ApiClient(http);
    }

    /// <summary>Starts the host and waits until indexes, the system tenant and god exist.</summary>
    public async Task<ApiFactory> StartAsync()
    {
        CreateApiClient();
        await Services.GetRequiredService<MongoContext>().GetDatabaseAsync();
        return this;
    }

    public T Get<T>() where T : notnull => Services.GetRequiredService<T>();
}
