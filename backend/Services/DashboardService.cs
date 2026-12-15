using Microsoft.Extensions.Caching.Memory;
using Personalities.Api.Models;
using Personalities.Api.Repositories;

namespace Personalities.Api.Services;

/// <summary>
/// Builds dashboard read models (demographics + token usage) from lightweight storage projections and keeps
/// them in IMemoryCache. Storage is only queried when the cache is cold, has expired, or a write
/// (persona / chat / arena) invalidated it through PersonaRepository change events. Label switching on the
/// demographics panel is computed from the cached persona snapshot and never touches storage.
/// </summary>
public class DashboardService
{
    private const string PersonaSnapshotKey = "dashboard:persona-demographics";
    private const string TokenUsageKey = "dashboard:token-usage";

    /// <summary>Safety-net lifetime; writes invalidate the cache immediately anyway.</summary>
    private static readonly TimeSpan SnapshotLifetime = TimeSpan.FromMinutes(10);

    /// <summary>Upper-bound age buckets (inclusive). The last bucket is open-ended.</summary>
    private static readonly (string Range, int Min, int? Max)[] AgeRanges =
    {
        ("0-12", 0, 12),
        ("13-17", 13, 17),
        ("18-24", 18, 24),
        ("25-34", 25, 34),
        ("35-44", 35, 44),
        ("45-54", 45, 54),
        ("55-64", 55, 64),
        ("65+", 65, null)
    };

    private readonly PersonaRepository _repo;
    private readonly IMemoryCache _cache;
    private readonly ILogger<DashboardService> _logger;
    private readonly SemaphoreSlim _personaLoadLock = new(1, 1);
    private readonly SemaphoreSlim _tokenLoadLock = new(1, 1);

    public DashboardService(PersonaRepository repo, IMemoryCache cache, ILogger<DashboardService> logger)
    {
        _repo = repo;
        _cache = cache;
        _logger = logger;

        _repo.PersonasChanged += InvalidatePersonas;
        _repo.ChatSessionsChanged += InvalidateTokenUsage;
        _repo.ArenaSessionsChanged += InvalidateTokenUsage;
    }

    // Bumped on every invalidation so a load that raced with a write never caches stale data.
    private int _personaVersion;
    private int _tokenVersion;

    public void InvalidatePersonas()
    {
        Interlocked.Increment(ref _personaVersion);
        _cache.Remove(PersonaSnapshotKey);
    }

    public void InvalidateTokenUsage()
    {
        Interlocked.Increment(ref _tokenVersion);
        _cache.Remove(TokenUsageKey);
    }

    // ================= DEMOGRAPHICS =================

    public async Task<DemographicsDashboardResponse> GetDemographicsAsync(string? label, bool forceRefresh = false)
    {
        if (forceRefresh)
        {
            InvalidatePersonas();
        }

        var (snapshot, fromCache) = await GetOrLoadAsync(
            PersonaSnapshotKey,
            _personaLoadLock,
            () => Volatile.Read(ref _personaVersion),
            async () => await _repo.GetPersonaDemographicRowsAsync());

        var rows = snapshot.Value;
        var selectedLabel = (label ?? string.Empty).Trim();
        var filtered = string.IsNullOrEmpty(selectedLabel)
            ? rows
            : rows.Where(r => r.Labels.Contains(selectedLabel, StringComparer.OrdinalIgnoreCase)).ToList();

        var genders = filtered
            .GroupBy(r => r.Gender, StringComparer.OrdinalIgnoreCase)
            .Select(g => new GenderCount
            {
                Gender = g.Key,
                Count = g.Count(),
                Percentage = filtered.Count == 0 ? 0 : Math.Round(g.Count() * 100.0 / filtered.Count, 1)
            })
            .OrderByDescending(g => g.Count)
            .ThenBy(g => g.Gender)
            .ToList();

        var ageBuckets = AgeRanges.Select(range =>
        {
            var inBucket = filtered
                .Where(r => r.Age >= range.Min && (range.Max == null || r.Age <= range.Max))
                .ToList();
            return new AgeBucket
            {
                Range = range.Range,
                MinAge = range.Min,
                MaxAge = range.Max,
                Count = inBucket.Count,
                ByGender = inBucket
                    .GroupBy(r => r.Gender, StringComparer.OrdinalIgnoreCase)
                    .ToDictionary(g => g.Key, g => g.Count())
            };
        }).ToList();

        AgeSummary? ageSummary = null;
        if (filtered.Count > 0)
        {
            var ages = filtered.Select(r => r.Age).OrderBy(a => a).ToList();
            var mid = ages.Count / 2;
            ageSummary = new AgeSummary
            {
                Min = ages[0],
                Max = ages[^1],
                Mean = Math.Round(ages.Average(), 1),
                Median = ages.Count % 2 == 1 ? ages[mid] : (ages[mid - 1] + ages[mid]) / 2.0
            };
        }

        return new DemographicsDashboardResponse
        {
            Label = selectedLabel,
            TotalPersonas = rows.Count,
            FilteredPersonas = filtered.Count,
            AvailableLabels = rows
                .SelectMany(r => r.Labels.Where(l => !string.IsNullOrWhiteSpace(l)).Distinct(StringComparer.OrdinalIgnoreCase))
                .GroupBy(l => l, StringComparer.OrdinalIgnoreCase)
                .Select(g => new LabelCount { Label = g.Key, Count = g.Count() })
                .OrderBy(l => l.Label)
                .ToList(),
            UnlabeledCount = rows.Count(r => r.Labels.Count == 0),
            Genders = genders,
            AgeBuckets = ageBuckets,
            AgeSummary = ageSummary,
            Cache = snapshot.ToInfo(fromCache)
        };
    }

    // ================= TOKEN USAGE =================

    public async Task<TokenUsageDashboardResponse> GetTokenUsageAsync(bool forceRefresh = false)
    {
        if (forceRefresh)
        {
            InvalidateTokenUsage();
        }

        var (snapshot, fromCache) = await GetOrLoadAsync(
            TokenUsageKey,
            _tokenLoadLock,
            () => Volatile.Read(ref _tokenVersion),
            BuildTokenUsageAsync);

        // Return a shallow copy so the cached instance's cache flag is never mutated by concurrent readers.
        var cached = snapshot.Value;
        return new TokenUsageDashboardResponse
        {
            SessionCount = cached.SessionCount,
            GroupSessionCount = cached.GroupSessionCount,
            MessageCount = cached.MessageCount,
            AssistantReplyCount = cached.AssistantReplyCount,
            MeasuredReplyCount = cached.MeasuredReplyCount,
            EstimatedReplyCount = cached.EstimatedReplyCount,
            ArenaSessionCount = cached.ArenaSessionCount,
            Totals = cached.Totals,
            Savings = cached.Savings,
            ByModel = cached.ByModel,
            Sessions = cached.Sessions,
            Cache = snapshot.ToInfo(fromCache)
        };
    }

    private async Task<TokenUsageDashboardResponse> BuildTokenUsageAsync()
    {
        var sessionsTask = _repo.GetChatSessionTokenRowsAsync();
        var arenaCountTask = _repo.GetArenaSessionCountAsync();
        await Task.WhenAll(sessionsTask, arenaCountTask);

        var sessions = sessionsTask.Result;
        var response = new TokenUsageDashboardResponse
        {
            SessionCount = sessions.Count,
            GroupSessionCount = sessions.Count(s => s.IsGroupChat),
            ArenaSessionCount = arenaCountTask.Result
        };

        var byModel = new Dictionary<(string Provider, string Model), ModelTokenUsage>();
        var savings = response.Savings;

        foreach (var session in sessions)
        {
            var messages = session.Messages.Where(m => !m.HasError).ToList();
            var summaryTokens = EstimateTokens(session.RollingSummaryLength);

            long sessionInput = 0, sessionOutput = 0, sessionAvoided = 0, sessionOverhead = 0, sessionUncompressed = 0;
            var assistantReplies = 0;

            // Running sum of the per-message history cost (content tokens + role/format framing),
            // mirroring LlmOrchestratorService.UpdateSessionContextMetrics.
            var historyPrefix = new long[messages.Count + 1];
            for (var i = 0; i < messages.Count; i++)
            {
                historyPrefix[i + 1] = historyPrefix[i] + EstimateTokens(messages[i].ContentLength) + 8;
            }

            for (var i = 0; i < messages.Count; i++)
            {
                var m = messages[i];
                if (!string.Equals(m.Role, "assistant", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                assistantReplies++;
                var measured = m.PromptTokens > 0 || m.CompletionTokens > 0;
                if (measured) response.MeasuredReplyCount++;
                else response.EstimatedReplyCount++;

                var input = m.PromptTokens > 0 ? m.PromptTokens : EstimateTokens(m.ContentLength);
                var output = m.CompletionTokens > 0 ? m.CompletionTokens : m.EstimatedTokens;
                sessionInput += input;
                sessionOutput += output;

                // Without compaction the prompt for reply i would carry the full history [0, i).
                // The active window only ever carries the last SlidingWindowSize messages, so everything
                // before (i - window) was kept out of the prompt; the rolling summary is added back as overhead.
                var excludedEnd = Math.Max(0, i - LlmOrchestratorService.SlidingWindowSize);
                var avoided = historyPrefix[excludedEnd];
                var overhead = avoided > 0 ? Math.Min(summaryTokens, avoided) : 0;
                sessionAvoided += avoided;
                sessionOverhead += overhead;
                sessionUncompressed += input + avoided - overhead;

                var key = (string.IsNullOrWhiteSpace(m.ProviderUsed) ? "Unknown" : m.ProviderUsed,
                           string.IsNullOrWhiteSpace(m.ModelUsed) ? "Unknown" : m.ModelUsed);
                if (!byModel.TryGetValue(key, out var usage))
                {
                    usage = new ModelTokenUsage { Provider = key.Item1, Model = key.Item2 };
                    byModel[key] = usage;
                }
                usage.Calls++;
                usage.InputTokens += input;
                usage.OutputTokens += output;
                usage.TotalTokens += input + output;
            }

            var compaction = (long)session.CompactionTokensSpent;
            var sessionNet = sessionAvoided - sessionOverhead - compaction;

            response.MessageCount += messages.Count;
            response.AssistantReplyCount += assistantReplies;
            response.Totals.InputTokens += sessionInput;
            response.Totals.OutputTokens += sessionOutput;
            response.Totals.CompactionTokens += compaction;

            savings.GrossTokensAvoided += sessionAvoided;
            savings.SummaryOverheadTokens += sessionOverhead;
            savings.CompactionCostTokens += compaction;
            savings.UncompressedInputTokens += sessionUncompressed;
            savings.CurrentContextTokens += session.ContextMetrics.EstimatedPromptTokens;
            savings.CurrentRawContextTokens += session.ContextMetrics.RawUncompressedTokens;
            if (session.SummarizedUpToIndex > 0)
            {
                savings.CompactedSessionCount++;
                savings.CompactedMessageCount += session.SummarizedUpToIndex;
            }

            response.Sessions.Add(new SessionTokenUsage
            {
                SessionId = session.Id,
                Title = session.Title,
                IsGroupChat = session.IsGroupChat,
                Participants = session.Participants,
                MessageCount = messages.Count,
                AssistantReplies = assistantReplies,
                InputTokens = sessionInput,
                OutputTokens = sessionOutput,
                CompactionTokens = compaction,
                TotalTokens = sessionInput + sessionOutput + compaction,
                NetTokensSaved = sessionNet,
                CompactedMessageCount = session.SummarizedUpToIndex,
                CurrentContextSavedPercentage = session.ContextMetrics.SavedPercentage,
                UpdatedAtUtc = session.UpdatedAtUtc
            });
        }

        response.Totals.TotalTokens =
            response.Totals.InputTokens + response.Totals.OutputTokens + response.Totals.CompactionTokens;

        savings.NetTokensSaved = savings.GrossTokensAvoided - savings.SummaryOverheadTokens - savings.CompactionCostTokens;
        savings.NetSavedPercentage = savings.UncompressedInputTokens > 0
            ? Math.Round(savings.NetTokensSaved * 100.0 / savings.UncompressedInputTokens, 1)
            : 0;
        savings.CurrentContextSavedPercentage = savings.CurrentRawContextTokens > 0 &&
                                                savings.CurrentRawContextTokens > savings.CurrentContextTokens
            ? Math.Round((savings.CurrentRawContextTokens - savings.CurrentContextTokens) * 100.0 / savings.CurrentRawContextTokens, 1)
            : 0;

        response.ByModel = byModel.Values.OrderByDescending(x => x.TotalTokens).ToList();
        response.Sessions = response.Sessions.OrderByDescending(s => s.TotalTokens).ToList();
        return response;
    }

    // ================= CACHE PLUMBING =================

    private sealed class Snapshot<T>
    {
        public required T Value { get; init; }
        public DateTime TakenAtUtc { get; init; }
        public DateTime ExpiresAtUtc { get; init; }

        public DashboardCacheInfo ToInfo(bool fromCache) => new()
        {
            SnapshotTakenAtUtc = TakenAtUtc,
            ExpiresAtUtc = ExpiresAtUtc,
            ServedFromCache = fromCache
        };
    }

    /// <summary>
    /// Cache-aside load with a per-key lock so concurrent cold requests trigger a single storage read.
    /// </summary>
    private async Task<(Snapshot<T> Snapshot, bool FromCache)> GetOrLoadAsync<T>(
        string key,
        SemaphoreSlim loadLock,
        Func<int> currentVersion,
        Func<Task<T>> loader)
    {
        if (_cache.TryGetValue(key, out Snapshot<T>? hit) && hit != null)
        {
            return (hit, true);
        }

        await loadLock.WaitAsync();
        try
        {
            if (_cache.TryGetValue(key, out hit) && hit != null)
            {
                return (hit, true);
            }

            var versionAtStart = currentVersion();
            var now = DateTime.UtcNow;
            var value = await loader();
            var snapshot = new Snapshot<T>
            {
                Value = value,
                TakenAtUtc = now,
                ExpiresAtUtc = now.Add(SnapshotLifetime)
            };

            if (currentVersion() == versionAtStart)
            {
                _cache.Set(key, snapshot, new MemoryCacheEntryOptions
                {
                    AbsoluteExpirationRelativeToNow = SnapshotLifetime
                });
                _logger.LogInformation("Dashboard cache '{Key}' refreshed from storage.", key);
            }

            return (snapshot, false);
        }
        finally
        {
            loadLock.Release();
        }
    }

    /// <summary>Same heuristic as LlmOrchestratorService.EstimateTokens (chars / 4, rounded up).</summary>
    private static int EstimateTokens(int contentLength) =>
        contentLength <= 0 ? 0 : Math.Max(1, (int)Math.Ceiling(contentLength / 4.0));
}
