using Microsoft.Extensions.Options;
using Personalities.Api.Auth;
using Personalities.Api.Configuration;
using Personalities.Api.Repositories;
using Personalities.Api.Services;

namespace Personalities.Api.Endpoints;

public static class StatusEndpoints
{
    public static void MapStatusEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/health", () => Results.Ok(new { status = "ok" })).AllowAnonymous();

        app.MapGet("/api/status", async (
            ICurrentUserContext user,
            PersonaRepository personas,
            MongoContext mongo,
            LlmOrchestratorService orchestrator,
            IOptions<LlmSettings> llmOptions,
            IOptions<MongoDbSettings> mongoOptions,
            CancellationToken ct) =>
        {
            var personaCount = await personas.CountVisibleAsync(user.ToScope(), ct);
            if (!user.Has(Permissions.SystemLlmConfig))
            {
                return Results.Ok(new { mongoConnected = mongo.IsReady, personaCount });
            }

            var llm = llmOptions.Value;
            return Results.Ok(new
            {
                mongoConnected = mongo.IsReady,
                databaseName = mongoOptions.Value.DatabaseName,
                personaCount,
                defaultProvider = llm.DefaultProvider,
                geminiConfigured = llm.Gemini.ApiKey.Length > 0,
                geminiDefaultModel = llm.Gemini.DefaultModel,
                ollamaBaseUrl = llm.Ollama.BaseUrl,
                ollamaDefaultModel = llm.Ollama.DefaultModel,
                ollamaAvailableModels = await orchestrator.GetLocalOllamaModelsAsync()
            });
        }).RequireAuthorization();
    }
}
