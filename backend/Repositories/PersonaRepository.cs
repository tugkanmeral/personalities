using System.Text.Json;
using Microsoft.Extensions.Options;
using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;
using MongoDB.Driver;
using Personalities.Api.Configuration;
using Personalities.Api.Models;
using Personalities.Api.Services;

namespace Personalities.Api.Repositories;

public class PersonaRepository
{
    private const int MaxMemoryFactsPerPersona = 20;

    private readonly MongoDbSettings _settings;
    private readonly PersonaCompilerService _compiler;
    private readonly ILogger<PersonaRepository> _logger;
    private readonly string _contentRootPath;
    private readonly string _fallbackFilePath;
    private readonly string _chatFallbackFilePath;
    private readonly SemaphoreSlim _lock = new(1, 1);

    private IMongoCollection<PersonaCharacter>? _personasCollection;
    private IMongoCollection<ArenaAskResponse>? _arenaHistoryCollection;
    private IMongoCollection<ChatSession>? _chatSessionsCollection;
    private IMongoCollection<BsonDocument>? _migrationsCollection;
    private bool _mongoChecked;
    private bool _mongoAvailable;

    public PersonaRepository(
        IOptions<MongoDbSettings> settings,
        PersonaCompilerService compiler,
        IWebHostEnvironment env,
        ILogger<PersonaRepository> logger)
    {
        _settings = settings.Value;
        _compiler = compiler;
        _logger = logger;
        _contentRootPath = env.ContentRootPath;

        var dataDir = Path.Combine(env.ContentRootPath, "Data");
        Directory.CreateDirectory(dataDir);
        _fallbackFilePath = Path.Combine(dataDir, "personas_store.json");
        _chatFallbackFilePath = Path.Combine(dataDir, "chat_sessions_store.json");
    }

    /// <summary>Raised after any persona create/update/delete so read-model caches can invalidate.</summary>
    public event Action? PersonasChanged;

    /// <summary>Raised after any chat session save/delete so read-model caches can invalidate.</summary>
    public event Action? ChatSessionsChanged;

    /// <summary>Raised after an Arena session is stored so read-model caches can invalidate.</summary>
    public event Action? ArenaSessionsChanged;

    public bool IsMongoConnected => _mongoAvailable;
    public string ActiveDatabaseName => _settings.DatabaseName;

    private async Task<bool> EnsureStorageReadyAsync()
    {
        if (_mongoChecked)
        {
            return _mongoAvailable;
        }

        await _lock.WaitAsync();
        try
        {
            if (_mongoChecked)
            {
                return _mongoAvailable;
            }

            try
            {
                var mongoUrl = MongoUrl.Create(_settings.ConnectionString);
                var clientSettings = MongoClientSettings.FromUrl(mongoUrl);
                clientSettings.ServerSelectionTimeout = TimeSpan.FromSeconds(2);
                clientSettings.ConnectTimeout = TimeSpan.FromSeconds(2);

                var client = new MongoClient(clientSettings);
                var database = client.GetDatabase(_settings.DatabaseName);

                await database.RunCommandAsync((Command<MongoDB.Bson.BsonDocument>)"{ping:1}");

                _personasCollection = database.GetCollection<PersonaCharacter>(_settings.PersonasCollectionName);
                _arenaHistoryCollection = database.GetCollection<ArenaAskResponse>(_settings.ArenaHistoryCollectionName);
                _chatSessionsCollection = database.GetCollection<ChatSession>(_settings.ChatSessionsCollectionName);
                _migrationsCollection = database.GetCollection<BsonDocument>(_settings.MigrationsCollectionName);
                _mongoAvailable = true;

                await EnsureIndexesAsync();

                // Backfill MemoryFacts on legacy Personas / ChatSessions documents. "$exists: false" cannot be
                // served by any sensible index (MemoryFacts is an array of subdocuments), so the full scan runs
                // once and is then recorded in the migrations collection (looked up via the built-in _id_ index).
                await RunOnceAsync("2026-12-backfill-memoryfacts", async () =>
                {
                    await _personasCollection.UpdateManyAsync(
                        Builders<PersonaCharacter>.Filter.Exists(x => x.MemoryFacts, false),
                        Builders<PersonaCharacter>.Update.Set(x => x.MemoryFacts, new List<PersonaMemoryFact>()));

                    await _chatSessionsCollection.UpdateManyAsync(
                        Builders<ChatSession>.Filter.Exists(x => x.MemoryFacts, false),
                        Builders<ChatSession>.Update.Set(x => x.MemoryFacts, new List<PersonaMemoryFact>()));
                });

                // Exact emptiness check without a COLLSCAN: walks one key of ix_personas_updatedAtUtc_desc.
                var hasAnyPersona = await _personasCollection
                    .Find(FilterDefinition<PersonaCharacter>.Empty)
                    .SortByDescending(x => x.UpdatedAtUtc)
                    .Limit(1)
                    .Project(Builders<PersonaCharacter>.Projection.Include(x => x.Id))
                    .AnyAsync();
                var seeds = hasAnyPersona
                    ? new List<PersonaCharacter>()
                    : SeedPersonas.LoadFromFile(_contentRootPath, _compiler);
                if (!hasAnyPersona && seeds.Count > 0)
                {
                    await _personasCollection.InsertManyAsync(seeds);
                    _logger.LogInformation("Seeded {Count} initial personas into MongoDB collection '{Collection}'.",
                        seeds.Count, _settings.PersonasCollectionName);
                }
            }
            catch (Exception ex)
            {
                _mongoAvailable = false;
                _logger.LogWarning("Could not connect to MongoDB ({Message}). Using local JSON fallback store: {Path}",
                    ex.Message, _fallbackFilePath);

                if (!File.Exists(_fallbackFilePath))
                {
                    var seeds = SeedPersonas.LoadFromFile(_contentRootPath, _compiler);
                    await SaveFallbackFileAsync(seeds);
                }
            }

            _mongoChecked = true;
            return _mongoAvailable;
        }
        finally
        {
            _lock.Release();
        }
    }

    /// <summary>
    /// Runs a one-time data migration and records it by key in the migrations collection, so expensive
    /// unindexable maintenance queries never repeat on later startups. Marker lookups use the built-in _id_ index.
    /// </summary>
    private async Task RunOnceAsync(string migrationId, Func<Task> migration)
    {
        if (_migrationsCollection == null)
        {
            return;
        }

        var byId = Builders<BsonDocument>.Filter.Eq("_id", migrationId);
        if (await _migrationsCollection.Find(byId).Limit(1).AnyAsync())
        {
            return;
        }

        await migration();

        await _migrationsCollection.ReplaceOneAsync(
            byId,
            new BsonDocument { { "_id", migrationId }, { "AppliedAtUtc", DateTime.UtcNow } },
            new ReplaceOptions { IsUpsert = true });

        _logger.LogInformation("Applied one-time MongoDB migration '{MigrationId}'.", migrationId);
    }

    /// <summary>
    /// Ensures all MongoDB queries and sorts across Personas, ArenaSessions, and ChatSessions
    /// are backed by dedicated B-Tree indexes following the ESR (Equality, Sort, Range) rule.
    /// </summary>
    private async Task EnsureIndexesAsync()
    {
        try
        {
            if (_personasCollection != null)
            {
                var personaUpdatedIndex = new CreateIndexModel<PersonaCharacter>(
                    Builders<PersonaCharacter>.IndexKeys.Descending(x => x.UpdatedAtUtc),
                    new CreateIndexOptions { Name = "ix_personas_updatedAtUtc_desc" });

                // ESR Rule: Equality on Labels (multikey) + Sort on UpdatedAtUtc (-1)
                var personaLabelsUpdatedIndex = new CreateIndexModel<PersonaCharacter>(
                    Builders<PersonaCharacter>.IndexKeys
                        .Ascending(x => x.Labels)
                        .Descending(x => x.UpdatedAtUtc),
                    new CreateIndexOptions { Name = "ix_personas_labels_updatedAtUtc_desc" });

                await _personasCollection.Indexes.CreateManyAsync(new[]
                {
                    personaUpdatedIndex,
                    personaLabelsUpdatedIndex
                });
            }

            if (_arenaHistoryCollection != null)
            {
                var arenaCreatedIndex = new CreateIndexModel<ArenaAskResponse>(
                    Builders<ArenaAskResponse>.IndexKeys.Descending(x => x.CreatedAtUtc),
                    new CreateIndexOptions { Name = "ix_arenaSessions_createdAtUtc_desc" });

                await _arenaHistoryCollection.Indexes.CreateOneAsync(arenaCreatedIndex);
            }

            if (_chatSessionsCollection != null)
            {
                var chatUpdatedIndex = new CreateIndexModel<ChatSession>(
                    Builders<ChatSession>.IndexKeys.Descending(x => x.UpdatedAtUtc),
                    new CreateIndexOptions { Name = "ix_chatSessions_updatedAtUtc_desc" });

                // ESR Rule: Equality on ParticipantPersonaIds (multikey) + Sort on UpdatedAtUtc (-1)
                var chatParticipantUpdatedIndex = new CreateIndexModel<ChatSession>(
                    Builders<ChatSession>.IndexKeys
                        .Ascending(x => x.ParticipantPersonaIds)
                        .Descending(x => x.UpdatedAtUtc),
                    new CreateIndexOptions { Name = "ix_chatSessions_participant_updatedAtUtc_desc" });

                await _chatSessionsCollection.Indexes.CreateManyAsync(new[]
                {
                    chatUpdatedIndex,
                    chatParticipantUpdatedIndex
                });
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning("Could not ensure MongoDB indexes: {Message}", ex.Message);
        }
    }

    public async Task<List<PersonaCharacter>> GetAllAsync(string? label = null)
    {
        var normalizedLabel = label?.Trim();

        if (await EnsureStorageReadyAsync() && _personasCollection != null)
        {
            if (!string.IsNullOrEmpty(normalizedLabel))
            {
                // Uses ix_personas_labels_updatedAtUtc_desc (ESR: Equality on Labels + Sort on UpdatedAtUtc)
                var filter = Builders<PersonaCharacter>.Filter.AnyEq(x => x.Labels, normalizedLabel);
                return await _personasCollection
                    .Find(filter)
                    .SortByDescending(x => x.UpdatedAtUtc)
                    .ToListAsync();
            }

            // Uses ix_personas_updatedAtUtc_desc
            return await _personasCollection
                .Find(FilterDefinition<PersonaCharacter>.Empty)
                .SortByDescending(x => x.UpdatedAtUtc)
                .ToListAsync();
        }

        var list = await LoadFallbackFileAsync();
        if (!string.IsNullOrEmpty(normalizedLabel))
        {
            return list
                .Where(p => p.Labels != null && p.Labels.Any(l => string.Equals(l, normalizedLabel, StringComparison.Ordinal)))
                .ToList();
        }

        return list;
    }

    public async Task<PersonaCharacter?> GetByIdAsync(string id)
    {
        if (await EnsureStorageReadyAsync() && _personasCollection != null)
        {
            // Uses built-in _id_ unique index
            return await _personasCollection
                .Find(x => x.Id == id)
                .FirstOrDefaultAsync();
        }

        var list = await LoadFallbackFileAsync();
        return list.FirstOrDefault(x => x.Id == id);
    }

    public async Task<List<PersonaCharacter>> GetByIdsAsync(List<string> ids)
    {
        if (await EnsureStorageReadyAsync() && _personasCollection != null)
        {
            // Uses built-in _id_ unique index
            var filter = Builders<PersonaCharacter>.Filter.In(x => x.Id, ids);
            return await _personasCollection.Find(filter).ToListAsync();
        }

        var list = await LoadFallbackFileAsync();
        return list.Where(x => ids.Contains(x.Id)).ToList();
    }

    public async Task<PersonaCharacter> UpsertAsync(PersonaCharacter persona)
    {
        try
        {
            return await UpsertCoreAsync(persona);
        }
        finally
        {
            PersonasChanged?.Invoke();
        }
    }

    private async Task<PersonaCharacter> UpsertCoreAsync(PersonaCharacter persona)
    {
        if (string.IsNullOrWhiteSpace(persona.Id))
        {
            persona.Id = Guid.NewGuid().ToString("N");
        }

        persona.Labels = (persona.Labels ?? new List<string>())
            .Select(l => l?.Trim() ?? string.Empty)
            .Where(l => !string.IsNullOrEmpty(l))
            .Distinct(StringComparer.Ordinal)
            .ToList();

        // Preserve existing MemoryFacts if the Studio form payload did not include them
        if (persona.MemoryFacts == null || persona.MemoryFacts.Count == 0)
        {
            var existing = await GetByIdAsync(persona.Id);
            if (existing?.MemoryFacts != null && existing.MemoryFacts.Count > 0)
            {
                persona.MemoryFacts = existing.MemoryFacts;
            }
        }

        _compiler.CompilePersona(persona);

        if (await EnsureStorageReadyAsync() && _personasCollection != null)
        {
            // Uses built-in _id_ unique index
            await _personasCollection.ReplaceOneAsync(
                x => x.Id == persona.Id,
                persona,
                new ReplaceOptions { IsUpsert = true });
            return persona;
        }

        var list = await LoadFallbackFileAsync();
        var existingIndex = list.FindIndex(x => x.Id == persona.Id);
        if (existingIndex >= 0)
        {
            list[existingIndex] = persona;
        }
        else
        {
            list.Insert(0, persona);
        }

        await SaveFallbackFileAsync(list);
        return persona;
    }

    public async Task<bool> DeleteAsync(string id)
    {
        try
        {
            return await DeleteCoreAsync(id);
        }
        finally
        {
            PersonasChanged?.Invoke();
        }
    }

    private async Task<bool> DeleteCoreAsync(string id)
    {
        if (await EnsureStorageReadyAsync() && _personasCollection != null)
        {
            // Uses built-in _id_ unique index
            var result = await _personasCollection.DeleteOneAsync(x => x.Id == id);
            return result.DeletedCount > 0;
        }

        var list = await LoadFallbackFileAsync();
        var removed = list.RemoveAll(x => x.Id == id);
        if (removed > 0)
        {
            await SaveFallbackFileAsync(list);
            return true;
        }

        return false;
    }

    /// <summary>
    /// Adds a persistent cross-session memory fact to a persona's vault, deduplicating and capping
    /// at MaxMemoryFactsPerPersona so cross-session prompt token usage stays O(1).
    /// </summary>
    public async Task<PersonaMemoryFact?> AddPersonaMemoryFactAsync(string personaId, PersonaMemoryFact newFact)
    {
        if (string.IsNullOrWhiteSpace(newFact.Fact))
        {
            return null;
        }

        var persona = await GetByIdAsync(personaId);
        if (persona == null)
        {
            return null;
        }

        persona.MemoryFacts ??= new List<PersonaMemoryFact>();
        var normalizedNew = newFact.Fact.Trim();

        // Check if an equivalent fact already exists
        var existing = persona.MemoryFacts.FirstOrDefault(f =>
            string.Equals(f.Fact.Trim(), normalizedNew, StringComparison.OrdinalIgnoreCase));

        if (existing != null)
        {
            if (newFact.IsConfidential && !existing.IsConfidential)
            {
                existing.IsConfidential = true;
                persona.UpdatedAtUtc = DateTime.UtcNow;
                await SavePersonaDirectAsync(persona);
            }
            return existing;
        }

        newFact.Fact = normalizedNew;
        persona.MemoryFacts.Add(newFact);

        // Bound vault size to MaxMemoryFactsPerPersona (prioritize keeping confidential secrets + newest facts)
        if (persona.MemoryFacts.Count > MaxMemoryFactsPerPersona)
        {
            var victim = persona.MemoryFacts
                .OrderBy(f => f.IsConfidential ? 1 : 0)
                .ThenBy(f => f.CreatedAtUtc)
                .First();
            persona.MemoryFacts.Remove(victim);
        }

        persona.UpdatedAtUtc = DateTime.UtcNow;
        await SavePersonaDirectAsync(persona);
        return newFact;
    }

    public async Task<bool> DeletePersonaMemoryFactAsync(string personaId, string factId)
    {
        var persona = await GetByIdAsync(personaId);
        if (persona?.MemoryFacts == null)
        {
            return false;
        }

        var removed = persona.MemoryFacts.RemoveAll(f => f.Id == factId);
        if (removed == 0)
        {
            return false;
        }

        persona.UpdatedAtUtc = DateTime.UtcNow;
        await SavePersonaDirectAsync(persona);
        return true;
    }

    private async Task SavePersonaDirectAsync(PersonaCharacter persona)
    {
        if (await EnsureStorageReadyAsync() && _personasCollection != null)
        {
            // Uses built-in _id_ unique index
            await _personasCollection.ReplaceOneAsync(
                x => x.Id == persona.Id,
                persona,
                new ReplaceOptions { IsUpsert = true });
            return;
        }

        var list = await LoadFallbackFileAsync();
        var idx = list.FindIndex(x => x.Id == persona.Id);
        if (idx >= 0)
        {
            list[idx] = persona;
            await SaveFallbackFileAsync(list);
        }
    }

    public async Task SaveArenaSessionAsync(ArenaAskResponse session)
    {
        if (await EnsureStorageReadyAsync() && _arenaHistoryCollection != null)
        {
            try
            {
                await _arenaHistoryCollection.InsertOneAsync(session);
                ArenaSessionsChanged?.Invoke();
            }
            catch (Exception ex)
            {
                _logger.LogWarning("Could not save Arena session to MongoDB: {Message}", ex.Message);
            }
        }
    }

    // ================= DASHBOARD READ-MODEL PROJECTIONS =================

    /// <summary>
    /// Reads a minimal demographic projection of every persona (Name, Emoji, Labels, Age, Gender).
    /// Walks ix_personas_updatedAtUtc_desc (no in-memory sort) and never transfers prompts, memories or psychology payloads.
    /// Intended to be called through DashboardService, which caches the result in memory.
    /// </summary>
    public async Task<List<PersonaDemographicRow>> GetPersonaDemographicRowsAsync()
    {
        if (await EnsureStorageReadyAsync() && _personasCollection != null)
        {
            var projection = Builders<PersonaCharacter>.Projection
                .Include(x => x.Name)
                .Include(x => x.AvatarEmoji)
                .Include(x => x.Labels)
                .Include(x => x.Demographics.Age)
                .Include(x => x.Demographics.Gender);

            var docs = await _personasCollection
                .Find(FilterDefinition<PersonaCharacter>.Empty)
                .SortByDescending(x => x.UpdatedAtUtc)
                .Project<PersonaCharacter>(projection)
                .ToListAsync();

            return docs.Select(ToDemographicRow).ToList();
        }

        var list = await LoadFallbackFileAsync();
        return list.Select(ToDemographicRow).ToList();
    }

    private static PersonaDemographicRow ToDemographicRow(PersonaCharacter p) => new()
    {
        Id = p.Id,
        Name = p.Name,
        AvatarEmoji = p.AvatarEmoji,
        Labels = p.Labels ?? new List<string>(),
        Age = p.Demographics?.Age ?? 0,
        Gender = string.IsNullOrWhiteSpace(p.Demographics?.Gender) ? "Unspecified" : p.Demographics.Gender.Trim()
    };

    /// <summary>
    /// Reads a token-accounting projection of every chat session. Message contents are reduced server-side to
    /// their character length ($strLenCP) so large conversations are not transferred.
    /// Walks ix_chatSessions_updatedAtUtc_desc (no in-memory sort). Intended to be called through DashboardService.
    /// </summary>
    public async Task<List<ChatSessionTokenRow>> GetChatSessionTokenRowsAsync()
    {
        if (await EnsureStorageReadyAsync() && _chatSessionsCollection != null)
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

            // Uses ix_chatSessions_updatedAtUtc_desc (Sort) before the projection stage
            var docs = await _chatSessionsCollection
                .Aggregate()
                .SortByDescending(x => x.UpdatedAtUtc)
                .AppendStage<BsonDocument>(projectStage)
                .ToListAsync();

            return docs.Select(ToChatSessionTokenRow).ToList();
        }

        var sessions = await LoadChatFallbackFileAsync();
        return sessions
            .OrderByDescending(s => s.UpdatedAtUtc)
            .Select(s => new ChatSessionTokenRow
            {
                Id = s.Id,
                Title = s.Title,
                IsGroupChat = s.IsGroupChat,
                Participants = s.Participants ?? new List<ChatParticipant>(),
                CompactionTokensSpent = s.CompactionTokensSpent,
                SummarizedUpToIndex = s.SummarizedUpToIndex,
                RollingSummaryLength = s.RollingSummary?.Length ?? 0,
                ContextMetrics = s.ContextMetrics ?? new ChatContextMetrics(),
                CreatedAtUtc = s.CreatedAtUtc,
                UpdatedAtUtc = s.UpdatedAtUtc,
                Messages = (s.Messages ?? new List<ChatMessage>()).Select(m => new ChatMessageTokenRow
                {
                    Role = m.Role,
                    PersonaId = m.PersonaId,
                    ContentLength = m.Content?.Length ?? 0,
                    EstimatedTokens = m.EstimatedTokens,
                    PromptTokens = m.PromptTokens,
                    CompletionTokens = m.CompletionTokens,
                    ProviderUsed = m.ProviderUsed,
                    ModelUsed = m.ModelUsed,
                    HasError = m.HasError
                }).ToList()
            })
            .ToList();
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
                .Select(x => MongoDB.Bson.Serialization.BsonSerializer.Deserialize<ChatParticipant>(x.AsBsonDocument))
                .ToList()
            : new List<ChatParticipant>();

        var metrics = d.TryGetValue("ContextMetrics", out var cv) && cv.IsBsonDocument
            ? MongoDB.Bson.Serialization.BsonSerializer.Deserialize<ChatContextMetrics>(cv.AsBsonDocument)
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

    /// <summary>
    /// Returns the Arena session count from collection metadata (no document scan).
    /// </summary>
    public async Task<long> GetArenaSessionCountAsync()
    {
        if (await EnsureStorageReadyAsync() && _arenaHistoryCollection != null)
        {
            return await _arenaHistoryCollection.EstimatedDocumentCountAsync();
        }

        return 0;
    }

    // ================= CHAT SESSIONS REPOSITORY METHODS =================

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

    /// <summary>
    /// Creates a lightweight paginated HTTP view of a full in-memory ChatSession containing only the latest <paramref name="limit"/> messages.
    /// </summary>
    public static ChatSession CreatePaginatedSessionView(ChatSession source, int limit = 10)
    {
        var safeLimit = Math.Clamp(limit, 1, 100);
        var cleanMessages = (source.Messages ?? new List<ChatMessage>())
            .Where(m => !m.HasError && (m.Content == null || !m.Content.StartsWith("[LLM Connection Error")))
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
    /// Lists chat session summaries sorted by UpdatedAtUtc descending WITHOUT transferring message arrays.
    /// Uses ix_chatSessions_participant_updatedAtUtc_desc (with personaId) or ix_chatSessions_updatedAtUtc_desc.
    /// </summary>
    public async Task<List<ChatSession>> GetChatSessionsSummaryAsync(string? personaId = null)
    {
        if (await EnsureStorageReadyAsync() && _chatSessionsCollection != null)
        {
            FilterDefinition<ChatSession> filter;
            if (!string.IsNullOrWhiteSpace(personaId))
            {
                // Uses compound multikey index: ix_chatSessions_participant_updatedAtUtc_desc (ESR: Equality + Sort)
                filter = Builders<ChatSession>.Filter.AnyEq(x => x.ParticipantPersonaIds, personaId);
            }
            else
            {
                // Uses ix_chatSessions_updatedAtUtc_desc (Sort)
                filter = FilterDefinition<ChatSession>.Empty;
            }

            var addCountStage = new BsonDocument("$addFields", new BsonDocument
            {
                {
                    "ContextMetrics.TotalMessageCount",
                    new BsonDocument("$size", new BsonDocument("$ifNull", new BsonArray { "$Messages", new BsonArray() }))
                }
            });
            var excludeMessagesStage = new BsonDocument("$project", new BsonDocument("Messages", 0));

            var list = await _chatSessionsCollection
                .Aggregate()
                .Match(filter)
                .SortByDescending(x => x.UpdatedAtUtc)
                .AppendStage<ChatSession>(addCountStage)
                .AppendStage<ChatSession>(excludeMessagesStage)
                .ToListAsync();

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

        var sessions = await LoadChatFallbackFileAsync();
        if (!string.IsNullOrWhiteSpace(personaId))
        {
            sessions = sessions
                .Where(s => s.ParticipantPersonaIds.Contains(personaId))
                .ToList();
        }

        return sessions
            .OrderByDescending(s => s.UpdatedAtUtc)
            .Select(s =>
            {
                var cleanCount = (s.Messages ?? new List<ChatMessage>())
                    .Count(m => !m.HasError && (m.Content == null || !m.Content.StartsWith("[LLM Connection Error")));
                var metrics = s.ContextMetrics ?? new ChatContextMetrics();
                metrics.TotalMessageCount = cleanCount;

                return new ChatSession
                {
                    Id = s.Id,
                    Title = s.Title,
                    IsGroupChat = s.IsGroupChat,
                    ParticipantPersonaIds = s.ParticipantPersonaIds,
                    Participants = s.Participants,
                    RollingSummary = s.RollingSummary,
                    SummarizedUpToIndex = s.SummarizedUpToIndex,
                    CompactionTokensSpent = s.CompactionTokensSpent,
                    MemoryFacts = s.MemoryFacts,
                    Messages = new List<ChatMessage>(),
                    ContextMetrics = metrics,
                    CreatedAtUtc = s.CreatedAtUtc,
                    UpdatedAtUtc = s.UpdatedAtUtc,
                    MessagesStartIndex = cleanCount,
                    HasMoreMessages = cleanCount > 0,
                    TotalMessagesCount = cleanCount
                };
            })
            .ToList();
    }

    /// <summary>
    /// Retrieves a chat session by ID along with only its latest <paramref name="limit"/> messages (default 10),
    /// using the built-in _id_ unique index and server-side $slice projection.
    /// </summary>
    public async Task<ChatSession?> GetChatSessionPaginatedAsync(string id, int limit = 10)
    {
        var safeLimit = Math.Clamp(limit, 1, 100);

        if (await EnsureStorageReadyAsync() && _chatSessionsCollection != null)
        {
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

            var session = await _chatSessionsCollection
                .Aggregate()
                .Match(x => x.Id == id)
                .AppendStage<ChatSession>(addCountStage)
                .AppendStage<ChatSession>(sliceLatestStage)
                .FirstOrDefaultAsync();

            if (session == null)
            {
                return null;
            }

            session.Messages?.RemoveAll(m => m.HasError || (m.Content != null && m.Content.StartsWith("[LLM Connection Error")));
            var loadedCount = session.Messages?.Count ?? 0;
            var total = Math.Max(loadedCount, session.ContextMetrics?.TotalMessageCount ?? loadedCount);
            var startIndex = Math.Max(0, total - loadedCount);

            session.TotalMessagesCount = total;
            session.MessagesStartIndex = startIndex;
            session.HasMoreMessages = startIndex > 0;
            return session;
        }

        var fallbackSession = await GetChatSessionByIdAsync(id);
        return fallbackSession == null ? null : CreatePaginatedSessionView(fallbackSession, safeLimit);
    }

    /// <summary>
    /// Fetches an older page of messages for a chat session before a cursor message ID or message index,
    /// using the built-in _id_ unique index and server-side array slicing.
    /// </summary>
    public async Task<ChatMessagesPageResponse?> GetChatMessagesPageAsync(
        string id,
        int limit = 10,
        int? beforeIndex = null,
        string? beforeMessageId = null)
    {
        var safeLimit = Math.Clamp(limit, 1, 100);

        if (await EnsureStorageReadyAsync() && _chatSessionsCollection != null)
        {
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
                var foundIdxExpr = new BsonDocument("$indexOfArray", new BsonArray { "$_msgIds", beforeMessageId });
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

            var projected = await _chatSessionsCollection
                .Aggregate()
                .Match(x => x.Id == id)
                .AppendStage<ProjectedChatMessagesPage>(stage1)
                .AppendStage<ProjectedChatMessagesPage>(stage2)
                .AppendStage<ProjectedChatMessagesPage>(stage3)
                .AppendStage<ProjectedChatMessagesPage>(projectStage)
                .FirstOrDefaultAsync();

            if (projected == null)
            {
                return null;
            }

            projected.Messages.RemoveAll(m => m.HasError || (m.Content != null && m.Content.StartsWith("[LLM Connection Error")));

            return new ChatMessagesPageResponse
            {
                SessionId = projected.Id,
                Messages = projected.Messages,
                StartIndex = projected.StartIndex,
                TotalCount = projected.TotalCount,
                HasMore = projected.StartIndex > 0
            };
        }

        var session = await GetChatSessionByIdAsync(id);
        if (session == null)
        {
            return null;
        }

        var allMsgs = session.Messages ?? new List<ChatMessage>();
        var totalCount = allMsgs.Count;
        var endExclusive = totalCount;

        if (!string.IsNullOrWhiteSpace(beforeMessageId))
        {
            var foundIdx = allMsgs.FindIndex(m => m.Id == beforeMessageId);
            if (foundIdx >= 0)
            {
                endExclusive = foundIdx;
            }
            else if (beforeIndex.HasValue)
            {
                endExclusive = Math.Clamp(beforeIndex.Value, 0, totalCount);
            }
        }
        else if (beforeIndex.HasValue)
        {
            endExclusive = Math.Clamp(beforeIndex.Value, 0, totalCount);
        }

        var startIdx = Math.Max(0, endExclusive - safeLimit);
        var sliceCount = Math.Max(0, endExclusive - startIdx);
        var slice = sliceCount > 0 ? allMsgs.GetRange(startIdx, sliceCount) : new List<ChatMessage>();

        return new ChatMessagesPageResponse
        {
            SessionId = session.Id,
            Messages = slice,
            StartIndex = startIdx,
            TotalCount = totalCount,
            HasMore = startIdx > 0
        };
    }

    public async Task<List<ChatSession>> GetChatSessionsAsync(string? personaId = null)
    {
        List<ChatSession> list;
        if (await EnsureStorageReadyAsync() && _chatSessionsCollection != null)
        {
            if (!string.IsNullOrWhiteSpace(personaId))
            {
                // Uses compound multikey index: ix_chatSessions_participant_updatedAtUtc_desc
                // ESR Rule: Equality on ParticipantPersonaIds, Sort on UpdatedAtUtc (-1)
                var filter = Builders<ChatSession>.Filter.AnyEq(x => x.ParticipantPersonaIds, personaId);
                list = await _chatSessionsCollection
                    .Find(filter)
                    .SortByDescending(x => x.UpdatedAtUtc)
                    .ToListAsync();
            }
            else
            {
                // Uses ix_chatSessions_updatedAtUtc_desc
                list = await _chatSessionsCollection
                    .Find(FilterDefinition<ChatSession>.Empty)
                    .SortByDescending(x => x.UpdatedAtUtc)
                    .ToListAsync();
            }
        }
        else
        {
            var sessions = await LoadChatFallbackFileAsync();
            if (!string.IsNullOrWhiteSpace(personaId))
            {
                sessions = sessions
                    .Where(s => s.ParticipantPersonaIds.Contains(personaId))
                    .ToList();
            }

            list = sessions
                .OrderByDescending(s => s.UpdatedAtUtc)
                .ToList();
        }

        foreach (var s in list)
        {
            s.Messages?.RemoveAll(m => m.HasError || (m.Content != null && m.Content.StartsWith("[LLM Connection Error")));
        }

        return list;
    }

    /// <summary>
    /// Retrieves the most recent other chat sessions that a persona participated in (excluding the active session)
    /// using the compound multikey index ix_chatSessions_participant_updatedAtUtc_desc (ESR: Equality + Sort).
    /// </summary>
    public async Task<List<ChatSession>> GetRecentOtherChatSessionsAsync(
        string personaId,
        string excludeSessionId,
        int maxSessions = 3)
    {
        if (string.IsNullOrWhiteSpace(personaId) || maxSessions <= 0)
        {
            return new List<ChatSession>();
        }

        List<ChatSession> candidates;
        if (await EnsureStorageReadyAsync() && _chatSessionsCollection != null)
        {
            // Uses compound multikey index: ix_chatSessions_participant_updatedAtUtc_desc
            // ESR Rule: Equality on ParticipantPersonaIds, Sort on UpdatedAtUtc (-1), bounded Limit
            var filter = Builders<ChatSession>.Filter.AnyEq(x => x.ParticipantPersonaIds, personaId);
            candidates = await _chatSessionsCollection
                .Find(filter)
                .SortByDescending(x => x.UpdatedAtUtc)
                .Limit(maxSessions + 4)
                .ToListAsync();
        }
        else
        {
            var allSessions = await LoadChatFallbackFileAsync();
            candidates = allSessions
                .Where(s => s.ParticipantPersonaIds.Contains(personaId))
                .OrderByDescending(s => s.UpdatedAtUtc)
                .Take(maxSessions + 4)
                .ToList();
        }

        var result = new List<ChatSession>(maxSessions);
        foreach (var s in candidates)
        {
            if (s.Id == excludeSessionId)
            {
                continue;
            }

            s.Messages?.RemoveAll(m => m.HasError || (m.Content != null && m.Content.StartsWith("[LLM Connection Error")));
            if (s.Messages == null || s.Messages.Count == 0)
            {
                continue;
            }

            result.Add(s);
            if (result.Count >= maxSessions)
            {
                break;
            }
        }

        return result;
    }

    public async Task<ChatSession?> GetChatSessionByIdAsync(string id)
    {
        ChatSession? session;
        if (await EnsureStorageReadyAsync() && _chatSessionsCollection != null)
        {
            // Uses built-in _id_ unique index
            session = await _chatSessionsCollection
                .Find(x => x.Id == id)
                .FirstOrDefaultAsync();
        }
        else
        {
            var sessions = await LoadChatFallbackFileAsync();
            session = sessions.FirstOrDefault(s => s.Id == id);
        }

        session?.Messages?.RemoveAll(m => m.HasError || (m.Content != null && m.Content.StartsWith("[LLM Connection Error")));
        return session;
    }

    public async Task<ChatSession> SaveChatSessionAsync(ChatSession session)
    {
        try
        {
            return await SaveChatSessionCoreAsync(session);
        }
        finally
        {
            ChatSessionsChanged?.Invoke();
        }
    }

    private async Task<ChatSession> SaveChatSessionCoreAsync(ChatSession session)
    {
        if (string.IsNullOrWhiteSpace(session.Id))
        {
            session.Id = Guid.NewGuid().ToString("N");
        }

        // Never persist LLM error messages into the chat message stream
        session.Messages?.RemoveAll(m => m.HasError || (m.Content != null && m.Content.StartsWith("[LLM Connection Error")));

        session.ParticipantPersonaIds = session.Participants
            .Select(p => p.PersonaId)
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Distinct()
            .ToList();
        session.IsGroupChat = session.Participants.Count > 1;
        session.UpdatedAtUtc = DateTime.UtcNow;

        if (await EnsureStorageReadyAsync() && _chatSessionsCollection != null)
        {
            // Uses built-in _id_ unique index
            await _chatSessionsCollection.ReplaceOneAsync(
                x => x.Id == session.Id,
                session,
                new ReplaceOptions { IsUpsert = true });
            return session;
        }

        var sessions = await LoadChatFallbackFileAsync();
        var existingIdx = sessions.FindIndex(s => s.Id == session.Id);
        if (existingIdx >= 0)
        {
            sessions[existingIdx] = session;
        }
        else
        {
            sessions.Insert(0, session);
        }

        await SaveChatFallbackFileAsync(sessions);
        return session;
    }

    public async Task<bool> DeleteChatSessionAsync(string id)
    {
        try
        {
            return await DeleteChatSessionCoreAsync(id);
        }
        finally
        {
            ChatSessionsChanged?.Invoke();
        }
    }

    private async Task<bool> DeleteChatSessionCoreAsync(string id)
    {
        if (await EnsureStorageReadyAsync() && _chatSessionsCollection != null)
        {
            // Uses built-in _id_ unique index
            var res = await _chatSessionsCollection.DeleteOneAsync(x => x.Id == id);
            return res.DeletedCount > 0;
        }

        var sessions = await LoadChatFallbackFileAsync();
        var removed = sessions.RemoveAll(s => s.Id == id);
        if (removed > 0)
        {
            await SaveChatFallbackFileAsync(sessions);
            return true;
        }

        return false;
    }

    private async Task<List<PersonaCharacter>> LoadFallbackFileAsync()
    {
        if (!File.Exists(_fallbackFilePath))
        {
            var seeds = SeedPersonas.LoadFromFile(_contentRootPath, _compiler);
            await SaveFallbackFileAsync(seeds);
            return seeds;
        }

        var json = await File.ReadAllTextAsync(_fallbackFilePath);
        return JsonSerializer.Deserialize<List<PersonaCharacter>>(json, new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true
        }) ?? new List<PersonaCharacter>();
    }

    private async Task SaveFallbackFileAsync(List<PersonaCharacter> list)
    {
        var json = JsonSerializer.Serialize(list, new JsonSerializerOptions
        {
            WriteIndented = true
        });
        await File.WriteAllTextAsync(_fallbackFilePath, json);
    }

    private async Task<List<ChatSession>> LoadChatFallbackFileAsync()
    {
        if (!File.Exists(_chatFallbackFilePath))
        {
            return new List<ChatSession>();
        }

        var json = await File.ReadAllTextAsync(_chatFallbackFilePath);
        return JsonSerializer.Deserialize<List<ChatSession>>(json, new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true
        }) ?? new List<ChatSession>();
    }

    private async Task SaveChatFallbackFileAsync(List<ChatSession> sessions)
    {
        var json = JsonSerializer.Serialize(sessions, new JsonSerializerOptions
        {
            WriteIndented = true
        });
        await File.WriteAllTextAsync(_chatFallbackFilePath, json);
    }
}
