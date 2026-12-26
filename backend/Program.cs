using Personalities.Api.Auth;
using Personalities.Api.Configuration;
using Personalities.Api.Endpoints;
using Personalities.Api.Repositories;
using Personalities.Api.Services;

var builder = WebApplication.CreateBuilder(args);

builder.Services.Configure<MongoDbSettings>(
    builder.Configuration.GetSection("MongoDbSettings"));
builder.Services.AddOptions<LlmSettings>()
    .BindConfiguration("LlmSettings")
    .PostConfigure<IConfiguration>((o, config) => o.Gemini.ApiKey =
        ConfigPlaceholders.ValueOrFallback(o.Gemini.ApiKey, config["GEMINI_API_KEY"]).Trim());

builder.Services.AddSingleton<PersonaCompilerService>();
builder.Services.AddSingleton<FactorCatalogService>();
builder.Services.AddMemoryCache();
builder.Services.AddPersonaLabAuth();
builder.Services.AddSingleton<IMongoInitializer, PersonaDataInitializer>();
builder.Services.AddSingleton<PersonaMemoryRepository>();
builder.Services.AddSingleton<PersonaRepository>();
builder.Services.AddSingleton<ChatRepository>();
builder.Services.AddSingleton<DashboardService>();
builder.Services.AddHttpClient<LlmOrchestratorService>()
    .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
    {
        ConnectTimeout = TimeSpan.FromSeconds(10),
        SslOptions = new System.Net.Security.SslClientAuthenticationOptions
        {
            EnabledSslProtocols = System.Security.Authentication.SslProtocols.Tls12
        }
    });

builder.Services.AddCors(options =>
{
    options.AddPolicy("FrontendPolicy", policy =>
    {
        policy
            .WithOrigins("http://localhost:3000", "http://127.0.0.1:3000")
            .AllowAnyHeader()
            .AllowAnyMethod();
    });
});

builder.Services.AddPlatformFields();
builder.Services.AddOpenApi();

// Unreadable request bodies end as a bare status code in every environment (Development would throw and expose
// parser details); UseErrorBodies then adds the error contract.
builder.Services.PostConfigure<RouteHandlerOptions>(options => options.ThrowOnBadRequest = false);

var app = builder.Build();
PromptTemplates.RequireAll(app.Environment.ContentRootPath);

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.UseNoStoreForApi();
app.UseCors("FrontendPolicy");
app.UseErrorBodies();

// Order matters: storage errors raised while validating a token must reach MongoUnavailableMiddleware, and the
// tenant is resolved after authorization so 401/403 win over 404.
app.UseMiddleware<MongoUnavailableMiddleware>();
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();
app.UseMiddleware<TenantContextMiddleware>();

// Every route names its permission; anything without a policy still requires a signed-in user (fallback policy)
var api = app.MapApi();
api.MapStatusEndpoints();
api.MapAuthEndpoints();
api.MapTenantEndpoints();
api.MapUserEndpoints();
api.MapPackageEndpoints();
api.MapDashboardEndpoints();
api.MapPersonaEndpoints();
api.MapArenaEndpoints();
api.MapChatEndpoints();

app.Run();
