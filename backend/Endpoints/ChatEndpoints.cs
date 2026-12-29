using Personalities.Api.Auth;
using Personalities.Api.Models;
using Personalities.Api.Repositories;
using Personalities.Api.Services;

namespace Personalities.Api.Endpoints;

/// <summary>1-on-1 and group chats with cross-session memory. A user only ever reaches their own chats.</summary>
public static class ChatEndpoints
{
    public static void MapChatEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/chat/sessions", async (
            string? personaId, ICurrentUserContext user, ChatRepository chats, CancellationToken ct) =>
        {
            var sessions = await chats.ListSessionSummariesAsync(user.ToScope(), personaId, ct);
            return Results.Ok(sessions);
        }).RequirePermission(Permissions.ChatUse);

        app.MapGet("/api/chat/sessions/{id}", async (
            string id, int? limit, ICurrentUserContext user, ChatRepository chats, CancellationToken ct) =>
        {
            var session = await chats.GetSessionPaginatedAsync(user.ToScope(), id, limit ?? 10, ct);
            return session is not null ? Results.Ok(session) : SessionNotFound();
        }).RequirePermission(Permissions.ChatUse);

        app.MapGet("/api/chat/sessions/{id}/messages", async (
            string id,
            int? limit,
            int? beforeIndex,
            string? beforeMessageId,
            ICurrentUserContext user,
            ChatRepository chats,
            CancellationToken ct) =>
        {
            var page = await chats.GetMessagesPageAsync(user.ToScope(), id, limit ?? 10, beforeIndex, beforeMessageId, ct);
            return page is not null ? Results.Ok(page) : SessionNotFound();
        }).RequirePermission(Permissions.ChatUse);

        app.MapPost("/api/chat/sessions", async (
            CreateChatSessionRequest request,
            ICurrentUserContext user,
            PersonaRepository personas,
            ChatRepository chats,
            LlmOrchestratorService orchestrator,
            CancellationToken ct) =>
        {
            var personaIds = ApiResults.DistinctIds(request.PersonaIds);
            if (personaIds.Count == 0)
            {
                return ApiResults.Invalid("Please select at least one persona to start a chat.");
            }

            var scope = user.ToScope();
            var participants = await personas.GetVisibleByIdsAsync(scope, personaIds, withMemories: true, ct);
            if (participants.Count < personaIds.Count)
            {
                return ApiResults.PersonaNotFound();
            }

            var isGroup = participants.Count > 1;
            var defaultTitle = !string.IsNullOrWhiteSpace(request.Title)
                ? request.Title.Trim()
                : isGroup
                    ? $"Group: {string.Join(", ", participants.Select(p => p.Name))}"
                    : $"Chat with {participants[0].Name}";

            var session = new ChatSession
            {
                Title = defaultTitle,
                Participants = participants.Select(p => new ChatParticipant
                {
                    PersonaId = p.Id,
                    Name = p.Name,
                    AvatarEmoji = p.AvatarEmoji,
                    SummaryTagline = p.SummaryTagline
                }).ToList()
            };

            orchestrator.UpdateSessionContextMetrics(session, participants);
            await chats.InsertSessionAsync(scope, session, ct);
            return Results.Ok(ChatRepository.CreatePaginatedSessionView(session, 10));
        }).RequirePermission(Permissions.ChatUse);

        app.MapPost("/api/chat/sessions/{id}/messages", async (
            string id,
            SendChatMessageRequest request,
            ICurrentUserContext user,
            PersonaRepository personas,
            PersonaMemoryRepository memories,
            ChatRepository chats,
            LlmOrchestratorService orchestrator,
            CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(request.Content) && string.IsNullOrWhiteSpace(request.ReplyToMessageId))
            {
                return ApiResults.Invalid("Provide message content or select a message to reply to.");
            }

            var scope = user.ToScope();
            var session = await chats.GetSessionAsync(scope, id, ct);
            if (session == null)
            {
                return SessionNotFound();
            }

            var participants = await GetAvailableParticipantsAsync(personas, scope, session, ct);
            if (participants == null)
            {
                return PersonaUnavailable();
            }

            // The caller's own recent sessions with each participating persona
            var recentSessionsTasks = participants.Select(async p =>
            {
                var otherSessions = await chats.GetRecentOtherSessionsAsync(scope, p.Id, session.Id, maxSessions: 3, ct);
                return (PersonaId: p.Id, Sessions: otherSessions);
            });
            var recentSessionsResults = await Task.WhenAll(recentSessionsTasks);
            var recentOtherSessionsByPersona = recentSessionsResults.ToDictionary(x => x.PersonaId, x => x.Sessions);

            var turnResponse = await orchestrator.ProcessChatTurnAsync(
                session,
                participants,
                request,
                LlmCallOptions.For(user, request.Provider, request.Model, request.ApiKeyOverride),
                async (personaId, newFact) =>
                {
                    var savedFact = await memories.AddAsync(scope, personaId, newFact);
                    // Also refresh in-memory speaker object so subsequent turns or metrics reflect it
                    var targetPersona = participants.FirstOrDefault(p => p.Id == personaId);
                    if (targetPersona != null && savedFact != null &&
                        targetPersona.MemoryFacts.All(f => f.Id != savedFact.Id))
                    {
                        targetPersona.MemoryFacts.Add(savedFact);
                    }
                    return savedFact;
                },
                recentOtherSessionsByPersona);

            var saved = await chats.SaveSessionAsync(scope, turnResponse.Session);
            if (saved != ChatSaveResult.Saved)
            {
                return SessionSaveError(saved);
            }

            turnResponse.Session = ChatRepository.CreatePaginatedSessionView(turnResponse.Session, 10);
            return Results.Ok(turnResponse);
        }).RequirePermission(Permissions.ChatUse);

        app.MapPost("/api/chat/sessions/{id}/compact", async (
            string id,
            CompactChatSessionRequest? request,
            ICurrentUserContext user,
            PersonaRepository personas,
            ChatRepository chats,
            LlmOrchestratorService orchestrator,
            CancellationToken ct) =>
        {
            var scope = user.ToScope();
            var session = await chats.GetSessionAsync(scope, id, ct);
            if (session == null)
            {
                return SessionNotFound();
            }

            var participants = await GetAvailableParticipantsAsync(personas, scope, session, ct);
            if (participants == null)
            {
                return PersonaUnavailable();
            }

            var options = LlmCallOptions.For(user, request?.Provider, request?.Model, request?.ApiKeyOverride);
            await orchestrator.CompactChatSessionAsync(session, participants, options);

            var saved = await chats.SaveSessionAsync(scope, session);
            return saved == ChatSaveResult.Saved
                ? Results.Ok(ChatRepository.CreatePaginatedSessionView(session, 10))
                : SessionSaveError(saved);
        }).RequirePermission(Permissions.SystemLlmConfig);

        app.MapDelete("/api/chat/sessions/{id}", async (
            string id, ICurrentUserContext user, ChatRepository chats, CancellationToken ct) =>
        {
            var deleted = await chats.DeleteSessionAsync(user.ToScope(), id, ct);
            return deleted ? Results.NoContent() : SessionNotFound();
        }).RequirePermission(Permissions.ChatUse);
    }

    // The session's personas in order, or null if the caller can no longer see all of them (deleted, package closed)
    private static async Task<List<PersonaCharacter>?> GetAvailableParticipantsAsync(
        PersonaRepository personas, TenantScope scope, ChatSession session, CancellationToken ct)
    {
        var ids = session.Participants.Select(p => p.PersonaId).Distinct().ToList();
        var participants = await personas.GetVisibleByIdsAsync(scope, ids, withMemories: true, ct);
        return participants.Count > 0 && participants.Count == ids.Count ? participants : null;
    }

    private static IResult SessionNotFound() =>
        ApiResults.Error(StatusCodes.Status404NotFound, "Chat session not found.", "session_not_found");

    private static IResult PersonaUnavailable() => ApiResults.Error(StatusCodes.Status409Conflict,
        "A persona in this chat is no longer available.", "persona_unavailable");

    private static IResult SessionSaveError(ChatSaveResult result) => result == ChatSaveResult.Conflict
        ? ApiResults.Error(StatusCodes.Status409Conflict,
            "The chat was changed by another request. Reload it and try again.", "session_conflict")
        : SessionNotFound();
}
