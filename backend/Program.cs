using Microsoft.Extensions.Options;
using Personalities.Api.Auth;
using Personalities.Api.Configuration;
using Personalities.Api.Endpoints;
using Personalities.Api.Models;
using Personalities.Api.Repositories;
using Personalities.Api.Services;

var builder = WebApplication.CreateBuilder(args);

builder.Services.Configure<MongoDbSettings>(
    builder.Configuration.GetSection("MongoDbSettings"));
builder.Services.Configure<LlmSettings>(
    builder.Configuration.GetSection("LlmSettings"));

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

builder.Services.AddOpenApi();

// Unreadable request bodies end as a bare status code in every environment (Development would throw and expose
// parser details); UseRequestErrorBodies then adds the error contract.
builder.Services.PostConfigure<RouteHandlerOptions>(options => options.ThrowOnBadRequest = false);

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.UseCors("FrontendPolicy");
app.UseRequestErrorBodies();

// Order matters: storage errors raised while validating a token must reach MongoUnavailableMiddleware, and the
// tenant is resolved after authorization so 401/403 win over 404.
app.UseMiddleware<MongoUnavailableMiddleware>();
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();
app.UseMiddleware<TenantContextMiddleware>();

// 0. Liveness & Authentication (everything not marked AllowAnonymous requires a signed-in user)
app.MapGet("/api/health", () => Results.Ok(new { status = "ok" })).AllowAnonymous();
app.MapAuthEndpoints();

// 1. System & Connection Status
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
    var llm = llmOptions.Value;
    var hasGeminiKey = !string.IsNullOrWhiteSpace(llm.Gemini.ApiKey) ||
                       !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("GEMINI_API_KEY"));
    var ollamaModels = await orchestrator.GetLocalOllamaModelsAsync();

    return Results.Ok(new
    {
        mongoConnected = mongo.IsReady,
        databaseName = mongoOptions.Value.DatabaseName,
        personaCount,
        defaultProvider = llm.DefaultProvider,
        geminiConfigured = hasGeminiKey,
        geminiDefaultModel = llm.Gemini.DefaultModel,
        ollamaBaseUrl = llm.Ollama.BaseUrl,
        ollamaDefaultModel = llm.Ollama.DefaultModel,
        ollamaAvailableModels = ollamaModels
    });
});

// 1b. Dashboard (served from DashboardService's in-memory cache; storage is only read on cold/invalidated cache)
app.MapGet("/api/dashboard/demographics", async (
    string? label, bool? refresh, ICurrentUserContext user, DashboardService dashboard) =>
{
    var result = await dashboard.GetDemographicsAsync(user.ToScope(), label, refresh ?? false);
    return Results.Ok(result);
});

app.MapGet("/api/dashboard/token-usage", async (
    bool? refresh, ICurrentUserContext user, DashboardService dashboard) =>
{
    var result = await dashboard.GetTokenUsageAsync(user.ToScope(), refresh ?? false);
    return Results.Ok(result);
});

// 2. Extensible Factor Catalog
app.MapGet("/api/factors/catalog", (FactorCatalogService catalogService) =>
{
    return Results.Ok(catalogService.GetCatalog());
});

// 3. Persona List & CRUD Operations
// Every handler turns the caller into a TenantScope once; the repositories only return and change what it allows.
app.MapGet("/api/personas", async (
    string? label, ICurrentUserContext user, PersonaRepository personas, CancellationToken ct) =>
{
    var list = await personas.ListVisibleAsync(user.ToScope(), label, ct);
    return Results.Ok(list);
});

app.MapGet("/api/personas/{id}", async (
    string id, ICurrentUserContext user, PersonaRepository personas, CancellationToken ct) =>
{
    var persona = await personas.GetVisibleAsync(user.ToScope(), id, ct);
    return persona is not null ? Results.Ok(persona) : PersonaNotFound();
});

app.MapPost("/api/personas", async (
    PersonaInput input, ICurrentUserContext user, PersonaRepository personas, CancellationToken ct) =>
{
    if (string.IsNullOrWhiteSpace(input.Name))
    {
        return Error(StatusCodes.Status400BadRequest, "Persona name is required.", "validation_error");
    }

    var result = await personas.SaveAsync(user.ToScope(), input, ct);
    return result.Status == PersonaWriteStatus.Ok ? Results.Ok(result.Persona) : PersonaWriteError(result.Status);
});

app.MapPost("/api/personas/preview-compile", (PersonaInput input, PersonaCompilerService compiler) =>
{
    var persona = new PersonaCharacter { Id = input.Id ?? string.Empty };
    input.ApplyTo(persona);
    return Results.Ok(compiler.CompilePersona(persona));
});

app.MapDelete("/api/personas/{id}", async (
    string id, ICurrentUserContext user, PersonaRepository personas, CancellationToken ct) =>
{
    var result = await personas.DeleteAsync(user.ToScope(), id, ct);
    return result.Status == PersonaWriteStatus.Ok ? Results.NoContent() : PersonaWriteError(result.Status);
});

app.MapDelete("/api/personas/{personaId}/memories/{factId}", async (
    string personaId,
    string factId,
    ICurrentUserContext user,
    PersonaRepository personas,
    PersonaMemoryRepository memories,
    CancellationToken ct) =>
{
    var scope = user.ToScope();
    if (await personas.GetVisibleAsync(scope, personaId, ct) is null)
    {
        return PersonaNotFound();
    }

    return await memories.DeleteAsync(scope, personaId, factId, user.Has(Permissions.MemoriesManage), ct) switch
    {
        MemoryDeleteResult.Ok => Results.NoContent(),
        MemoryDeleteResult.Forbidden => Error(StatusCodes.Status403Forbidden,
            "You can only delete memories from your own chats.", "memory_not_owned"),
        _ => Error(StatusCodes.Status404NotFound, "Memory not found.", "memory_not_found")
    };
});

// 4. Multi-Persona Arena (Ask Question / Evaluate Options)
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
        return Error(StatusCodes.Status400BadRequest, "Please enter a question.", "validation_error");
    }

    var personaIds = DistinctIds(request.PersonaIds);
    if (personaIds.Count == 0)
    {
        return Error(StatusCodes.Status400BadRequest, "Please select at least one persona.", "validation_error");
    }

    var scope = user.ToScope();
    var selected = await personas.GetVisibleByIdsAsync(scope, personaIds, withMemories: false, ct);
    if (selected.Count < personaIds.Count)
    {
        return PersonaNotFound();
    }

    var response = await orchestrator.AskArenaAsync(selected, request);
    await chats.SaveArenaSessionAsync(scope, response);

    return Results.Ok(response);
});

// 5. Persona Chat (1-on-1 & Group Chat with Cross-Session Memory & Token Optimization)
app.MapGet("/api/chat/sessions", async (
    string? personaId, ICurrentUserContext user, ChatRepository chats, CancellationToken ct) =>
{
    var sessions = await chats.ListSessionSummariesAsync(user.ToScope(), personaId, ct);
    return Results.Ok(sessions);
});

app.MapGet("/api/chat/sessions/{id}", async (
    string id, int? limit, ICurrentUserContext user, ChatRepository chats, CancellationToken ct) =>
{
    var session = await chats.GetSessionPaginatedAsync(user.ToScope(), id, limit ?? 10, ct);
    return session is not null ? Results.Ok(session) : SessionNotFound();
});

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
});

app.MapPost("/api/chat/sessions", async (
    CreateChatSessionRequest request,
    ICurrentUserContext user,
    PersonaRepository personas,
    ChatRepository chats,
    LlmOrchestratorService orchestrator,
    CancellationToken ct) =>
{
    var personaIds = DistinctIds(request.PersonaIds);
    if (personaIds.Count == 0)
    {
        return Error(StatusCodes.Status400BadRequest,
            "Please select at least one persona to start a chat.", "validation_error");
    }

    var scope = user.ToScope();
    var participants = await personas.GetVisibleByIdsAsync(scope, personaIds, withMemories: true, ct);
    if (participants.Count < personaIds.Count)
    {
        return PersonaNotFound();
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
});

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
        return Error(StatusCodes.Status400BadRequest,
            "Provide message content or select a message to reply to.", "validation_error");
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
});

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

    await orchestrator.CompactChatSessionAsync(
        session,
        participants,
        request?.Provider,
        request?.Model,
        request?.ApiKeyOverride);

    var saved = await chats.SaveSessionAsync(scope, session);
    return saved == ChatSaveResult.Saved
        ? Results.Ok(ChatRepository.CreatePaginatedSessionView(session, 10))
        : SessionSaveError(saved);
});

app.MapDelete("/api/chat/sessions/{id}", async (
    string id, ICurrentUserContext user, ChatRepository chats, CancellationToken ct) =>
{
    var deleted = await chats.DeleteSessionAsync(user.ToScope(), id, ct);
    return deleted ? Results.NoContent() : SessionNotFound();
});

app.Run();

static List<string> DistinctIds(List<string>? ids) =>
    (ids ?? new List<string>()).Where(x => !string.IsNullOrWhiteSpace(x)).Distinct().ToList();

// The session's personas in order, or null if the caller can no longer see all of them (deleted, package closed)
static async Task<List<PersonaCharacter>?> GetAvailableParticipantsAsync(
    PersonaRepository personas, TenantScope scope, ChatSession session, CancellationToken ct)
{
    var ids = session.Participants.Select(p => p.PersonaId).Distinct().ToList();
    var participants = await personas.GetVisibleByIdsAsync(scope, ids, withMemories: true, ct);
    return participants.Count > 0 && participants.Count == ids.Count ? participants : null;
}

static IResult Error(int statusCode, string message, string code) =>
    Results.Json(new ApiError(message, code), statusCode: statusCode);

// The same answer whether the id does not exist or belongs to somebody else
static IResult PersonaNotFound() => Error(StatusCodes.Status404NotFound, "Persona not found.", "persona_not_found");

static IResult SessionNotFound() =>
    Error(StatusCodes.Status404NotFound, "Chat session not found.", "session_not_found");

static IResult PersonaUnavailable() => Error(StatusCodes.Status409Conflict,
    "A persona in this chat is no longer available.", "persona_unavailable");

static IResult PersonaWriteError(PersonaWriteStatus status) => status switch
{
    PersonaWriteStatus.ReadOnly => Error(StatusCodes.Status403Forbidden,
        "You cannot change this persona.", "persona_read_only"),
    PersonaWriteStatus.LimitReached => Error(StatusCodes.Status409Conflict,
        "The tenant has reached its limit of custom personas.", "persona_limit_reached"),
    _ => PersonaNotFound()
};

static IResult SessionSaveError(ChatSaveResult result) => result == ChatSaveResult.Conflict
    ? Error(StatusCodes.Status409Conflict,
        "The chat was changed by another request. Reload it and try again.", "session_conflict")
    : SessionNotFound();
