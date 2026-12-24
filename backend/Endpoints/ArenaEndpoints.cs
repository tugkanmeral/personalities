using Personalities.Api.Auth;
using Personalities.Api.Models;
using Personalities.Api.Repositories;
using Personalities.Api.Services;

namespace Personalities.Api.Endpoints;

/// <summary>Multi-persona arena: ask one question or evaluate options.</summary>
public static class ArenaEndpoints
{
    public static void MapArenaEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/api/arena/ask", async (
            ArenaAskRequest request,
            ICurrentUserContext user,
            PersonaRepository personas,
            ChatRepository chats,
            LlmOrchestratorService orchestrator,
            CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(request.Question))
            {
                return ApiResults.Invalid("Please enter a question.");
            }

            var personaIds = ApiResults.DistinctIds(request.PersonaIds);
            if (personaIds.Count == 0)
            {
                return ApiResults.Invalid("Please select at least one persona.");
            }

            var scope = user.ToScope();
            var selected = await personas.GetVisibleByIdsAsync(scope, personaIds, withMemories: false, ct);
            if (selected.Count < personaIds.Count)
            {
                return ApiResults.PersonaNotFound();
            }

            var options = LlmCallOptions.For(user, request.Provider, request.Model, request.ApiKeyOverride);
            var response = await orchestrator.AskArenaAsync(selected, request, options);
            await chats.SaveArenaSessionAsync(scope, response);

            return Results.Ok(response);
        }).RequirePermission(Permissions.ArenaUse);
    }
}
