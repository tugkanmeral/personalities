using System.Text.Json.Serialization;

namespace Personalities.Api.Models;

// ================= DASHBOARD: CACHED READ MODELS =================
// These are projection/read models only (never persisted). They are built from lightweight
// MongoDB projections and kept in IMemoryCache by DashboardService.

/// <summary>
/// Minimal persona projection used for demographic aggregation (no prompts, memories, or psychology payloads).
/// </summary>
public class PersonaDemographicRow
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string AvatarEmoji { get; set; } = "🧑";
    public List<string> Labels { get; set; } = new();
    public int Age { get; set; }
    public string Gender { get; set; } = "Unspecified";
}

/// <summary>
/// Minimal chat session projection used for token accounting (message contents reduced to their lengths).
/// </summary>
public class ChatSessionTokenRow
{
    public string Id { get; set; } = string.Empty;
    public string? OwnerUserId { get; set; }
    public string Title { get; set; } = string.Empty;
    public bool IsGroupChat { get; set; }
    public List<ChatParticipant> Participants { get; set; } = new();
    public int CompactionTokensSpent { get; set; }
    public int SummarizedUpToIndex { get; set; }
    public int RollingSummaryLength { get; set; }
    public ChatContextMetrics ContextMetrics { get; set; } = new();
    public List<ChatMessageTokenRow> Messages { get; set; } = new();
    public DateTime CreatedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
}

public class ChatMessageTokenRow
{
    public string Role { get; set; } = "user";
    public string? PersonaId { get; set; }
    public int ContentLength { get; set; }
    public int EstimatedTokens { get; set; }
    public int PromptTokens { get; set; }
    public int CompletionTokens { get; set; }
    public string ProviderUsed { get; set; } = string.Empty;
    public string ModelUsed { get; set; } = string.Empty;
    public bool HasError { get; set; }
}

public class DashboardCacheInfo
{
    /// <summary>When the underlying data snapshot was read from storage.</summary>
    public DateTime SnapshotTakenAtUtc { get; set; }

    /// <summary>When the snapshot expires even if no write invalidates it first.</summary>
    public DateTime ExpiresAtUtc { get; set; }

    /// <summary>True when this response was served without a storage round-trip.</summary>
    public bool ServedFromCache { get; set; }
}

public class LabelCount
{
    public string Label { get; set; } = string.Empty;
    public int Count { get; set; }
}

public class GenderCount
{
    public string Gender { get; set; } = string.Empty;
    public int Count { get; set; }
    public double Percentage { get; set; }
}

public class AgeBucket
{
    public string Range { get; set; } = string.Empty;

    [PlatformOnly]
    public int MinAge { get; set; }

    /// <summary>Inclusive upper bound; null for the open-ended last bucket.</summary>
    [PlatformOnly]
    public int? MaxAge { get; set; }

    public int Count { get; set; }

    /// <summary>Count per gender inside this bucket (for stacked bars).</summary>
    [PlatformOnly]
    public Dictionary<string, int> ByGender { get; set; } = new();
}

public class AgeSummary
{
    public int Min { get; set; }
    public int Max { get; set; }
    public double Mean { get; set; }

    [PlatformOnly]
    public double Median { get; set; }
}

public class DemographicsDashboardResponse
{
    /// <summary>Selected label filter; empty means all personas.</summary>
    public string Label { get; set; } = string.Empty;
    public int TotalPersonas { get; set; }
    public int FilteredPersonas { get; set; }
    public List<LabelCount> AvailableLabels { get; set; } = new();

    [PlatformOnly]
    public int UnlabeledCount { get; set; }
    public List<GenderCount> Genders { get; set; } = new();
    public List<AgeBucket> AgeBuckets { get; set; } = new();
    public AgeSummary? AgeSummary { get; set; }

    [PlatformOnly]
    public DashboardCacheInfo Cache { get; set; } = new();
}

public class TokenTotals
{
    public long InputTokens { get; set; }
    public long OutputTokens { get; set; }
    public long CompactionTokens { get; set; }
    public long TotalTokens { get; set; }
}

public class TokenSavingsSummary
{
    /// <summary>Estimated input tokens kept out of prompts by the sliding window + rolling summary.</summary>
    public long GrossTokensAvoided { get; set; }

    /// <summary>Estimated tokens the rolling summary itself added back into those prompts.</summary>
    public long SummaryOverheadTokens { get; set; }

    /// <summary>Tokens spent on the compaction (summarization) LLM calls.</summary>
    public long CompactionCostTokens { get; set; }

    /// <summary>GrossTokensAvoided - SummaryOverheadTokens - CompactionCostTokens.</summary>
    public long NetTokensSaved { get; set; }

    /// <summary>Input tokens that a "send the full history every turn" strategy would have used.</summary>
    public long UncompressedInputTokens { get; set; }

    /// <summary>Net savings as a percentage of UncompressedInputTokens.</summary>
    public double NetSavedPercentage { get; set; }

    /// <summary>Sum of the stored per-session next-turn context size (optimized).</summary>
    public long CurrentContextTokens { get; set; }

    /// <summary>Sum of the stored per-session next-turn context size without compaction.</summary>
    public long CurrentRawContextTokens { get; set; }

    /// <summary>Next-turn context reduction across all sessions, in percent.</summary>
    public double CurrentContextSavedPercentage { get; set; }

    public int CompactedSessionCount { get; set; }
    public int CompactedMessageCount { get; set; }
}

public class ModelTokenUsage
{
    public string Provider { get; set; } = string.Empty;
    public string Model { get; set; } = string.Empty;
    public int Calls { get; set; }
    public long InputTokens { get; set; }
    public long OutputTokens { get; set; }
    public long TotalTokens { get; set; }
}

public class SessionTokenUsage
{
    public string SessionId { get; set; } = string.Empty;

    [JsonIgnore]
    public string? OwnerUserId { get; set; }

    /// <summary>Replaced by a generic text for sessions of other users.</summary>
    public string Title { get; set; } = string.Empty;
    public bool IsGroupChat { get; set; }
    public List<ChatParticipant> Participants { get; set; } = new();
    public int MessageCount { get; set; }
    public int AssistantReplies { get; set; }
    public long InputTokens { get; set; }
    public long OutputTokens { get; set; }
    public long CompactionTokens { get; set; }
    public long TotalTokens { get; set; }
    public long NetTokensSaved { get; set; }
    public int CompactedMessageCount { get; set; }
    public int CurrentContextSavedPercentage { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
}

public class TokenUsageDashboardResponse
{
    public int SessionCount { get; set; }

    [PlatformOnly]
    public int GroupSessionCount { get; set; }
    public int MessageCount { get; set; }

    [PlatformOnly]
    public int AssistantReplyCount { get; set; }

    /// <summary>Assistant replies whose token counts came from the provider's usage metadata.</summary>
    [PlatformOnly]
    public int MeasuredReplyCount { get; set; }

    /// <summary>Assistant replies whose token counts were estimated from text length (chars / 4).</summary>
    [PlatformOnly]
    public int EstimatedReplyCount { get; set; }

    public long ArenaSessionCount { get; set; }

    [PlatformOnly]
    public TokenTotals Totals { get; set; } = new();

    [PlatformOnly]
    public TokenSavingsSummary Savings { get; set; } = new();

    [PlatformOnly]
    public List<ModelTokenUsage> ByModel { get; set; } = new();

    [PlatformOnly]
    public List<SessionTokenUsage> Sessions { get; set; } = new();

    [PlatformOnly]
    public DashboardCacheInfo Cache { get; set; } = new();
}
