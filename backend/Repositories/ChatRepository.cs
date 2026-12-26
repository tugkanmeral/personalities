using Microsoft.Extensions.Options;
using MongoDB.Bson;
using MongoDB.Bson.Serialization;
using MongoDB.Bson.Serialization.Attributes;
using MongoDB.Driver;
using Personalities.Api.Auth;
using Personalities.Api.Configuration;
using Personalities.Api.Models;

namespace Personalities.Api.Repositories;

public enum ChatSaveResult
{
    Saved,
    NotFound,

    /// <summary>Another request saved the session after it was loaded.</summary>
    Conflict
}

/// <summary>
/// Chat and arena sessions. A session belongs to one user in one tenant, and every query here filters on both,
/// except the token accounting, which covers the whole tenant.
/// </summary>
public class ChatRepository
{
    private readonly MongoContext _mongo;
    private readonly MongoDbSettings _settings;

    public ChatRepository(MongoContext mongo, IOptions<MongoDbSettings> settings)
    {
        _mongo = mongo;
        _settings = settings.Value;
    }

    /// <summary>Raised with the tenant id after any chat session save/delete so read-model caches can invalidate.</summary>
    public event Action<string>? ChatSessionsChanged;

    /// <summary>Raised with the tenant id after an Arena session is stored so read-model caches can invalidate.</summary>
    public event Action<string>? ArenaSessionsChanged;

    // ================= CHAT SESSIONS: WRITES =================

    /// <summary>Stores a new session under a new id, owned by the caller.</summary>
    public async Task InsertSessionAsync(TenantScope scope, ChatSession session, CancellationToken ct)
    {
        session.Id = Guid.NewGuid().ToString("N");
        session.Revision = 0;
        PrepareForSave(scope, session);

        var sessions = await SessionsAsync(ct);
        try
        {
            await sessions.InsertOneAsync(session, cancellationToken: ct);
        }
        finally
        {
            ChatSessionsChanged?.Invoke(scope.TenantId);
        }
    }

    /// <summary>
    /// Saves a session loaded with GetSessionAsync. Never inserts: a session deleted meanwhile stays deleted, and
    /// an outdated copy does not overwrite a newer one. Not cancellable, so a paid LLM reply is not lost when the
    /// client disconnects.
    /// </summary>
    public async Task<ChatSaveResult> SaveSessionAsync(TenantScope scope, ChatSession session)
    {
        PrepareForSave(scope, session);
        var loadedRevision = session.Revision;
        session.Revision = loadedRevision + 1;

        var sessions = await SessionsAsync(CancellationToken.None);
        try
        {
            // Uses built-in _id_ unique index
            var result = await sessions.ReplaceOneAsync(
                OwnById(scope, session.Id) & Builders<ChatSession>.Filter.Eq(x => x.Revision, loadedRevision),
                session);
            if (result.MatchedCount > 0)
            {
                return ChatSaveResult.Saved;
            }

            return await sessions.Find(OwnById(scope, session.Id)).AnyAsync()
                ? ChatSaveResult.Conflict
                : ChatSaveResult.NotFound;
        }
        finally
        {
            ChatSessionsChanged?.Invoke(scope.TenantId);
        }
    }

    private static void PrepareForSave(TenantScope scope, ChatSession session)
    {
        session.TenantId = scope.TenantId;
        session.OwnerUserId = scope.UserId;

        // Never persist LLM error messages into the chat message stream
        session.Messages?.RemoveAll(IsErrorMessage);

        session.ParticipantPersonaIds = session.Participants
            .Select(p => p.PersonaId)
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Distinct()
            .ToList();
        session.IsGroupChat = session.Participants.Count > 1;
        session.UpdatedAtUtc = DateTime.UtcNow;
    }

    public async Task<bool> DeleteSessionAsync(TenantScope scope, string id, CancellationToken ct)
    {
        // Uses built-in _id_ unique index
        var sessions = await SessionsAsync(ct);
        try
        {
            return (await sessions.DeleteOneAsync(OwnById(scope, id), ct)).DeletedCount > 0;
        }
        finally
        {
            ChatSessionsChanged?.Invoke(scope.TenantId);
        }
    }

    // ================= CHAT SESSIONS: READS =================

    public async Task<ChatSession?> GetSessionAsync(TenantScope scope, string id, CancellationToken ct)
    {
        // Uses built-in _id_ unique index
        var sessions = await SessionsAsync(ct);
        var session = await sessions.Find(OwnById(scope, id)).FirstOrDefaultAsync(ct);
        session?.Messages?.RemoveAll(IsErrorMessage);
        return session;
    }

    /// <summary>
    /// Creates a lightweight paginated HTTP view of a full in-memory ChatSession containing only the latest <paramref name="limit"/> messages.
    /// </summary>
    public static ChatSession CreatePaginatedSessionView(ChatSession source, int limit = 10)
    {
        var safeLimit = Math.Clamp(limit, 1, 100);
        var cleanMessages = (source.Messages ?? new List<ChatMessage>())
            .Where(m => !IsErrorMessage(m))
            .ToList();

        var total = cleanMessages.Count;
        var startIndex = Math.Max(0, total - safeLimit);
        var pageMessages = cleanMessages.Skip(startIndex).ToList();

        var metrics = source.ContextMetrics ?? new ChatContextMetrics();
        metrics.TotalMessageCount = total;

        return new ChatSession
        {
            Id = source.Id,
            Title = source.Title,
            IsGroupChat = source.IsGroupChat,
            ParticipantPersonaIds = source.ParticipantPersonaIds,
            Participants = source.Participants,
            RollingSummary = source.RollingSummary,
            SummarizedUpToIndex = source.SummarizedUpToIndex,
            CompactionTokensSpent = source.CompactionTokensSpent,
            MemoryFacts = source.MemoryFacts,
            Messages = pageMessages,
            ContextMetrics = metrics,
            CreatedAtUtc = source.CreatedAtUtc,
            UpdatedAtUtc = source.UpdatedAtUtc,
            MessagesStartIndex = startIndex,
            HasMoreMessages = startIndex > 0,
            TotalMessagesCount = total
        };
    }

    /// <summary>
    /// Lists the caller's chat session summaries, most recently updated first, WITHOUT transferring message arrays.
    /// </summary>
    public async Task<List<ChatSession>> ListSessionSummariesAsync(
        TenantScope scope, string? personaId, CancellationToken ct)
    {
        // Uses ix_chatSessions_tenantId_ownerUserId_updatedAtUtc_desc, or with a persona
        // ix_chatSessions_tenantId_ownerUserId_participantPersonaIds_updatedAtUtc_desc
        var filter = Own(scope);
        if (!string.IsNullOrWhiteSpace(personaId))
        {
            filter &= Builders<ChatSession>.Filter.AnyEq(x => x.ParticipantPersonaIds, personaId);
        }

        var sessions = await SessionsAsync(ct);
        var addCountStage = new BsonDocument("$addFields", new BsonDocument
        {
            {
                "ContextMetrics.TotalMessageCount",
                new BsonDocument("$size", new BsonDocument("$ifNull", new BsonArray { "$Messages", new BsonArray() }))
            }
        });
        var excludeMessagesStage = new BsonDocument("$project", new BsonDocument("Messages", 0));

        var list = await sessions
            .Aggregate()
            .Match(filter)
            .SortByDescending(x => x.UpdatedAtUtc)
            .AppendStage<ChatSession>(addCountStage)
            .AppendStage<ChatSession>(excludeMessagesStage)
            .ToListAsync(ct);

        foreach (var s in list)
        {
            var total = s.ContextMetrics?.TotalMessageCount ?? 0;
            s.Messages = new List<ChatMessage>();
            s.TotalMessagesCount = total;
            s.MessagesStartIndex = total;
            s.HasMoreMessages = total > 0;
        }

        return list;
    }

    /// <summary>
    /// Retrieves a chat session along with only its latest <paramref name="limit"/> messages, using the built-in
    /// _id_ unique index and a server-side $slice projection.
    /// </summary>
    public async Task<ChatSession?> GetSessionPaginatedAsync(
        TenantScope scope, string id, int limit, CancellationToken ct)
    {
        var safeLimit = Math.Clamp(limit, 1, 100);
        var sessions = await SessionsAsync(ct);

        // Uses built-in _id_ unique index
        var addCountStage = new BsonDocument("$addFields", new BsonDocument
        {
            {
                "ContextMetrics.TotalMessageCount",
                new BsonDocument("$size", new BsonDocument("$ifNull", new BsonArray { "$Messages", new BsonArray() }))
            }
        });
        var sliceLatestStage = new BsonDocument("$addFields", new BsonDocument
        {
            {
                "Messages",
                new BsonDocument("$slice", new BsonArray
                {
                    new BsonDocument("$ifNull", new BsonArray { "$Messages", new BsonArray() }),
                    -safeLimit
                })
            }
        });

        var session = await sessions
            .Aggregate()
            .Match(OwnById(scope, id))
            .AppendStage<ChatSession>(addCountStage)
            .AppendStage<ChatSession>(sliceLatestStage)
            .FirstOrDefaultAsync(ct);

        if (session == null)
        {
            return null;
        }

        session.Messages?.RemoveAll(IsErrorMessage);
        var loadedCount = session.Messages?.Count ?? 0;
        var total = Math.Max(loadedCount, session.ContextMetrics?.TotalMessageCount ?? loadedCount);
        var startIndex = Math.Max(0, total - loadedCount);

        session.TotalMessagesCount = total;
        session.MessagesStartIndex = startIndex;
        session.HasMoreMessages = startIndex > 0;
        return session;
    }

    /// <summary>
    /// Fetches an older page of messages for a chat session before a cursor message ID or message index,
    /// using the built-in _id_ unique index and server-side array slicing.
    /// </summary>
    public async Task<ChatMessagesPageResponse?> GetMessagesPageAsync(
        TenantScope scope,
        string id,
        int limit,
        int? beforeIndex,
        string? beforeMessageId,
        CancellationToken ct)
    {
        var safeLimit = Math.Clamp(limit, 1, 100);
        var sessions = await SessionsAsync(ct);

        // Uses built-in _id_ unique index
        var stage1 = new BsonDocument("$addFields", new BsonDocument
        {
            { "_allMsgs", new BsonDocument("$ifNull", new BsonArray { "$Messages", new BsonArray() }) },
            { "_totalCount", new BsonDocument("$size", new BsonDocument("$ifNull", new BsonArray { "$Messages", new BsonArray() })) },
            {
                "_msgIds",
                new BsonDocument("$map", new BsonDocument
                {
                    { "input", new BsonDocument("$ifNull", new BsonArray { "$Messages", new BsonArray() }) },
                    { "as", "m" },
                    { "in", new BsonDocument("$ifNull", new BsonArray { "$$m._id", "$$m.Id" }) }
                })
            }
        });

        BsonValue fallbackEndExpr = beforeIndex.HasValue
            ? new BsonDocument("$min", new BsonArray
            {
                "$_totalCount",
                new BsonDocument("$max", new BsonArray { 0, beforeIndex.Value })
            })
            : "$_totalCount";

        BsonValue endIdxExpr;
        if (!string.IsNullOrWhiteSpace(beforeMessageId))
        {
            // $literal: a client value starting with "$" would otherwise be evaluated as an expression
            var foundIdxExpr = new BsonDocument("$indexOfArray", new BsonArray
            {
                "$_msgIds",
                new BsonDocument("$literal", beforeMessageId)
            });
            endIdxExpr = new BsonDocument("$cond", new BsonArray
            {
                new BsonDocument("$gte", new BsonArray { foundIdxExpr, 0 }),
                foundIdxExpr,
                fallbackEndExpr
            });
        }
        else
        {
            endIdxExpr = fallbackEndExpr;
        }

        var stage2 = new BsonDocument("$addFields", new BsonDocument("_endIdx", endIdxExpr));

        var startIdxExpr = new BsonDocument("$max", new BsonArray
        {
            0,
            new BsonDocument("$subtract", new BsonArray { "$_endIdx", safeLimit })
        });

        var stage3 = new BsonDocument("$addFields", new BsonDocument
        {
            { "_startIdx", startIdxExpr },
            { "_sliceCount", new BsonDocument("$subtract", new BsonArray { "$_endIdx", startIdxExpr }) }
        });

        var projectStage = new BsonDocument("$project", new BsonDocument
        {
            { "_id", 1 },
            { "TotalCount", "$_totalCount" },
            { "StartIndex", "$_startIdx" },
            {
                "Messages",
                new BsonDocument("$cond", new BsonArray
                {
                    new BsonDocument("$gt", new BsonArray { "$_sliceCount", 0 }),
                    new BsonDocument("$slice", new BsonArray { "$_allMsgs", "$_startIdx", "$_sliceCount" }),
                    new BsonArray()
                })
            }
        });

        var projected = await sessions
            .Aggregate()
            .Match(OwnById(scope, id))
            .AppendStage<ProjectedChatMessagesPage>(stage1)
            .AppendStage<ProjectedChatMessagesPage>(stage2)
            .AppendStage<ProjectedChatMessagesPage>(stage3)
            .AppendStage<ProjectedChatMessagesPage>(projectStage)
            .FirstOrDefaultAsync(ct);

        if (projected == null)
        {
            return null;
        }

        projected.Messages.RemoveAll(IsErrorMessage);

        return new ChatMessagesPageResponse
        {
            SessionId = projected.Id,
            Messages = projected.Messages,
            StartIndex = projected.StartIndex,
            TotalCount = projected.TotalCount,
            HasMore = projected.StartIndex > 0
        };
    }

    /// <summary>
    /// The caller's most recent other sessions with a persona. Their content goes into the persona's prompt, so
    /// sessions of other users must never be returned.
    /// </summary>
    public async Task<List<ChatSession>> GetRecentOtherSessionsAsync(
        TenantScope scope, string personaId, string excludeSessionId, int maxSessions, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(personaId) || maxSessions <= 0)
        {
            return new List<ChatSession>();
        }

        // Uses ix_chatSessions_tenantId_ownerUserId_participantPersonaIds_updatedAtUtc_desc, bounded by the limit
        var sessions = await SessionsAsync(ct);
        var candidates = await sessions
            .Find(Own(scope) & Builders<ChatSession>.Filter.AnyEq(x => x.ParticipantPersonaIds, personaId))
            .SortByDescending(x => x.UpdatedAtUtc)
            .Limit(maxSessions + 4)
            .ToListAsync(ct);

        foreach (var session in candidates)
        {
            session.Messages?.RemoveAll(IsErrorMessage);
        }

        return candidates
            .Where(s => s.Id != excludeSessionId && s.Messages is { Count: > 0 })
            .Take(maxSessions)
            .ToList();
    }

    // ================= ARENA =================

    /// <summary>Not cancellable, so the answers are recorded even when the client disconnects.</summary>
    public async Task SaveArenaSessionAsync(TenantScope scope, ArenaAskResponse session)
    {
        session.TenantId = scope.TenantId;
        session.OwnerUserId = scope.UserId;

        var arena = await ArenaAsync(CancellationToken.None);
        await arena.InsertOneAsync(session);
        ArenaSessionsChanged?.Invoke(scope.TenantId);
    }

    public async Task<long> CountArenaSessionsAsync(string tenantId, CancellationToken ct)
    {
        // Uses ix_arenaSessions_tenantId_createdAtUtc_desc
        var arena = await ArenaAsync(ct);
        return await arena.CountDocumentsAsync(x => x.TenantId == tenantId, cancellationToken: ct);
    }

    // ================= DASHBOARD READ-MODEL PROJECTIONS =================

    /// <summary>
    /// Reads a token-accounting projection of every chat session in the tenant. Message contents are reduced
    /// server-side to their character length ($strLenCP) so large conversations are not transferred. Includes
    /// titles of all users: DashboardService masks those the caller does not own.
    /// </summary>
    public async Task<List<ChatSessionTokenRow>> GetTokenRowsAsync(string tenantId, CancellationToken ct)
    {
        var messageMap = new BsonDocument("$map", new BsonDocument
        {
            { "input", new BsonDocument("$ifNull", new BsonArray { "$Messages", new BsonArray() }) },
            { "as", "m" },
            {
                "in", new BsonDocument
                {
                    { "Role", "$$m.Role" },
                    { "PersonaId", "$$m.PersonaId" },
                    { "ContentLength", new BsonDocument("$strLenCP", new BsonDocument("$ifNull", new BsonArray { "$$m.Content", "" })) },
                    { "EstimatedTokens", "$$m.EstimatedTokens" },
                    { "PromptTokens", "$$m.PromptTokens" },
                    { "CompletionTokens", "$$m.CompletionTokens" },
                    { "ProviderUsed", "$$m.ProviderUsed" },
                    { "ModelUsed", "$$m.ModelUsed" },
                    { "HasError", "$$m.HasError" }
                }
            }
        });

        var projectStage = new BsonDocument("$project", new BsonDocument
        {
            { "OwnerUserId", 1 },
            { "Title", 1 },
            { "IsGroupChat", 1 },
            { "Participants", 1 },
            { "CompactionTokensSpent", 1 },
            { "SummarizedUpToIndex", 1 },
            { "ContextMetrics", 1 },
            { "CreatedAtUtc", 1 },
            { "UpdatedAtUtc", 1 },
            { "RollingSummaryLength", new BsonDocument("$strLenCP", new BsonDocument("$ifNull", new BsonArray { "$RollingSummary", "" })) },
            { "Messages", messageMap }
        });

        // Uses ix_chatSessions_tenantId_updatedAtUtc_desc before the projection stage
        var sessions = await SessionsAsync(ct);
        var docs = await sessions
            .Aggregate()
            .Match(x => x.TenantId == tenantId)
            .SortByDescending(x => x.UpdatedAtUtc)
            .AppendStage<BsonDocument>(projectStage)
            .ToListAsync(ct);

        return docs.Select(ToChatSessionTokenRow).ToList();
    }

    private static ChatSessionTokenRow ToChatSessionTokenRow(BsonDocument d)
    {
        static int Int(BsonDocument doc, string name) =>
            doc.TryGetValue(name, out var v) && v.IsNumeric ? v.ToInt32() : 0;
        static string Str(BsonDocument doc, string name) =>
            doc.TryGetValue(name, out var v) && v.IsString ? v.AsString : string.Empty;
        static DateTime Date(BsonDocument doc, string name) =>
            doc.TryGetValue(name, out var v) && v.IsValidDateTime ? v.ToUniversalTime() : DateTime.MinValue;

        var participants = d.TryGetValue("Participants", out var pv) && pv.IsBsonArray
            ? pv.AsBsonArray.Where(x => x.IsBsonDocument)
                .Select(x => BsonSerializer.Deserialize<ChatParticipant>(x.AsBsonDocument))
                .ToList()
            : new List<ChatParticipant>();

        var metrics = d.TryGetValue("ContextMetrics", out var cv) && cv.IsBsonDocument
            ? BsonSerializer.Deserialize<ChatContextMetrics>(cv.AsBsonDocument)
            : new ChatContextMetrics();

        var messages = d.TryGetValue("Messages", out var mv) && mv.IsBsonArray
            ? mv.AsBsonArray.Where(x => x.IsBsonDocument).Select(x =>
            {
                var m = x.AsBsonDocument;
                return new ChatMessageTokenRow
                {
                    Role = Str(m, "Role"),
                    PersonaId = Str(m, "PersonaId"),
                    ContentLength = Int(m, "ContentLength"),
                    EstimatedTokens = Int(m, "EstimatedTokens"),
                    PromptTokens = Int(m, "PromptTokens"),
                    CompletionTokens = Int(m, "CompletionTokens"),
                    ProviderUsed = Str(m, "ProviderUsed"),
                    ModelUsed = Str(m, "ModelUsed"),
                    HasError = m.TryGetValue("HasError", out var e) && e.IsBoolean && e.AsBoolean
                };
            }).ToList()
            : new List<ChatMessageTokenRow>();

        return new ChatSessionTokenRow
        {
            Id = d["_id"].ToString() ?? string.Empty,
            OwnerUserId = Str(d, "OwnerUserId"),
            Title = Str(d, "Title"),
            IsGroupChat = d.TryGetValue("IsGroupChat", out var g) && g.IsBoolean && g.AsBoolean,
            Participants = participants,
            CompactionTokensSpent = Int(d, "CompactionTokensSpent"),
            SummarizedUpToIndex = Int(d, "SummarizedUpToIndex"),
            RollingSummaryLength = Int(d, "RollingSummaryLength"),
            ContextMetrics = metrics,
            Messages = messages,
            CreatedAtUtc = Date(d, "CreatedAtUtc"),
            UpdatedAtUtc = Date(d, "UpdatedAtUtc")
        };
    }

    [BsonIgnoreExtraElements]
    private sealed class ProjectedChatMessagesPage
    {
        [BsonId]
        [BsonRepresentation(BsonType.String)]
        public string Id { get; set; } = string.Empty;

        public int TotalCount { get; set; }
        public int StartIndex { get; set; }
        public List<ChatMessage> Messages { get; set; } = new();
    }

    // ================= HELPERS =================

    private static FilterDefinition<ChatSession> Own(TenantScope scope) =>
        Builders<ChatSession>.Filter.Eq(x => x.TenantId, scope.TenantId) &
        Builders<ChatSession>.Filter.Eq(x => x.OwnerUserId, scope.UserId);

    private static FilterDefinition<ChatSession> OwnById(TenantScope scope, string id) =>
        Builders<ChatSession>.Filter.Eq(x => x.Id, id) & Own(scope);

    /// <summary>Error texts that older versions stored as chat messages.</summary>
    private static bool IsErrorMessage(ChatMessage m) =>
        m.HasError || (m.Content != null && m.Content.StartsWith("[LLM Connection Error"));

    private async Task<IMongoCollection<ChatSession>> SessionsAsync(CancellationToken ct) =>
        (await _mongo.GetDatabaseAsync(ct)).GetCollection<ChatSession>(_settings.ChatSessionsCollectionName);

    private async Task<IMongoCollection<ArenaAskResponse>> ArenaAsync(CancellationToken ct) =>
        (await _mongo.GetDatabaseAsync(ct)).GetCollection<ArenaAskResponse>(_settings.ArenaHistoryCollectionName);
}
