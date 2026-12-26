using System.Text.Json.Serialization;
using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;
using Personalities.Api.Services;

namespace Personalities.Api.Models;

public static class PersonaScope
{
    /// <summary>Owned by the platform; tenants see it through persona packages.</summary>
    public const string Global = "global";

    /// <summary>Owned by exactly one tenant.</summary>
    public const string Tenant = "tenant";
}

[BsonIgnoreExtraElements]
public class PersonaCharacter
{
    [BsonId]
    [BsonRepresentation(BsonType.String)]
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    /// <summary>See PersonaScope. Null = not migrated yet, visible to nobody.</summary>
    public string? Scope { get; set; }

    /// <summary>The owning tenant; null for global personas.</summary>
    [JsonIgnore]
    public string? TenantId { get; set; }

    [JsonIgnore]
    public string? CreatedByUserId { get; set; }

    /// <summary>The persona this one was cloned from.</summary>
    public string? SourceTemplatePersonaId { get; set; }

    /// <summary>Computed per caller, never stored.</summary>
    [BsonIgnore]
    public bool IsReadOnly { get; set; }

    public string Name { get; set; } = string.Empty;
    public string AvatarEmoji { get; set; } = "🧑";
    public string SummaryTagline { get; set; } = string.Empty;

    /// <summary>
    /// Group labels (kebab-case, e.g. "turkey-istanbul-cekmekoy") marking personas created together as one set.
    /// Organizational metadata only: it is NOT part of the character identity and is never sent to the LLM.
    /// </summary>
    public List<string> Labels { get; set; } = new();

    public DemographicsSection Demographics { get; set; } = new();
    public SocioEconomicSection SocioEconomic { get; set; } = new();
    public BigFiveSection BigFive { get; set; } = new();
    public ValuesAndInterestsSection ValuesAndInterests { get; set; } = new();

    /// <summary>
    /// Extensible dynamic factor list allowing new character attributes to be added without schema changes.
    /// </summary>
    public List<CustomFactor> CustomFactors { get; set; } = new();

    /// <summary>
    /// Persistent cross-session memory vault for this persona (remembered across 1-on-1 and Group Chats).
    /// Stored per tenant in PersonaMemories and filled per request; never part of the persona document, because
    /// a global persona is shared by all tenants. Null means "not sent", which is not the same as "remembers nothing".
    /// </summary>
    [BsonIgnore]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<PersonaMemoryFact> MemoryFacts { get; set; } = new();

    /// <summary>
    /// Synthesized psychological profile derived from raw character factors.
    /// </summary>
    [PlatformOnly]
    public SynthesizedPsychology SynthesizedProfile { get; set; } = new();

    /// <summary>
    /// Compiled Markdown System Prompt sent to the LLM as the system instruction.
    /// </summary>
    [PlatformOnly]
    public string CompiledSystemPromptMd { get; set; } = string.Empty;

    [PlatformOnly]
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
}

/// <summary>
/// The only persona type bound from request bodies. Ownership, timestamps, memories and compiled fields are
/// missing on purpose: whatever a client sends for them is dropped.
/// </summary>
public class PersonaInput
{
    /// <summary>Empty creates a new persona.</summary>
    public string? Id { get; set; }
    public string? Name { get; set; }
    public string? AvatarEmoji { get; set; }
    public string? SummaryTagline { get; set; }
    public List<string?>? Labels { get; set; }
    public DemographicsSection? Demographics { get; set; }
    public SocioEconomicSection? SocioEconomic { get; set; }
    public BigFiveSection? BigFive { get; set; }
    public ValuesAndInterestsSection? ValuesAndInterests { get; set; }
    public List<CustomFactor?>? CustomFactors { get; set; }

    /// <summary>The character definition of an existing persona, without its id and labels.</summary>
    public static PersonaInput CopyOf(PersonaCharacter source) => new()
    {
        Name = source.Name,
        AvatarEmoji = source.AvatarEmoji,
        SummaryTagline = source.SummaryTagline,
        Demographics = source.Demographics,
        SocioEconomic = source.SocioEconomic,
        BigFive = source.BigFive,
        ValuesAndInterests = source.ValuesAndInterests,
        CustomFactors = source.CustomFactors?.ToList<CustomFactor?>()
    };

    /// <summary>Overwrites the editable fields of the persona; missing sections and lists become defaults.</summary>
    public void ApplyTo(PersonaCharacter persona)
    {
        persona.Name = Name ?? string.Empty;
        persona.AvatarEmoji = string.IsNullOrWhiteSpace(AvatarEmoji) ? "🧑" : AvatarEmoji;
        persona.SummaryTagline = SummaryTagline ?? string.Empty;
        persona.Labels = PersonaLabels.Normalize(Labels);
        persona.Demographics = Demographics ?? new DemographicsSection();
        persona.SocioEconomic = SocioEconomic ?? new SocioEconomicSection();
        persona.BigFive = BigFive ?? new BigFiveSection();
        persona.ValuesAndInterests = ValuesAndInterests ?? new ValuesAndInterestsSection();
        persona.ValuesAndInterests.Interests ??= new List<string>();
        persona.ValuesAndInterests.Dislikes ??= new List<string>();
        persona.CustomFactors = (CustomFactors ?? new List<CustomFactor?>()).OfType<CustomFactor>().ToList();
    }
}

[BsonIgnoreExtraElements]
public class DemographicsSection
{
    public int Age { get; set; } = 30;
    public string Gender { get; set; } = "Unspecified";
    public string Country { get; set; } = "United States";
    public string City { get; set; } = "Austin";
    public string GrowingUpEnvironment { get; set; } = "Metropolitan / Urban Center";
    public string MaritalStatus { get; set; } = "Single";
}

[BsonIgnoreExtraElements]
public class SocioEconomicSection
{
    /// <summary>
    /// Financial status during childhood / pre-adulthood (ages 0-18).
    /// </summary>
    public string ChildhoodFinancialStatus { get; set; } = "Standard Middle Class (Balanced)";

    /// <summary>
    /// Current financial status in adulthood (or "Dependent on Family" for children).
    /// </summary>
    public string CurrentFinancialStatus { get; set; } = "Standard / Balanced Salary Earner";

    public string EducationLevel { get; set; } = "Bachelor's Degree";
    public string EducationField { get; set; } = "";
    public string Profession { get; set; } = "";
    public string FinancialAttitude { get; set; } = "Value-for-Money & Functionality Focused (Analytical Consumer)";
}

[BsonIgnoreExtraElements]
public class BigFiveSection
{
    /// <summary>0-100: Conventional/Concrete <-> Curious/Innovative/Abstract</summary>
    public int Openness { get; set; } = 50;

    /// <summary>0-100: Spontaneous/Flexible <-> Organized/Disciplined/Analytical</summary>
    public int Conscientiousness { get; set; } = 50;

    /// <summary>0-100: Introverted/Reserved <-> Extraverted/Sociable/Energetic</summary>
    public int Extraversion { get; set; } = 50;

    /// <summary>0-100: Competitive/Skeptical/Direct <-> Cooperative/Empathetic/Warm</summary>
    public int Agreeableness { get; set; } = 50;

    /// <summary>0-100: Calm/Emotionally Stable <-> Anxious/Emotionally Reactive</summary>
    public int Neuroticism { get; set; } = 50;
}

[BsonIgnoreExtraElements]
public class ValuesAndInterestsSection
{
    public List<string> Interests { get; set; } = new();
    public List<string> Dislikes { get; set; } = new();
    public string CoreMotivation { get; set; } = "Acquiring Knowledge, Technology, and Competence";
    public string DecisionStyle { get; set; } = "Analytical, Data-Driven, and Engineering-Minded";
    public string SpeechStyleNote { get; set; } = "";
}

[BsonIgnoreExtraElements]
public class CustomFactor
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public string Category { get; set; } = "General";
    public string Key { get; set; } = string.Empty;
    public string Label { get; set; } = string.Empty;
    public string Value { get; set; } = string.Empty;
    public string InfluenceDescription { get; set; } = string.Empty;
}

[BsonIgnoreExtraElements]
public class SynthesizedPsychology
{
    public string DevelopmentalSummary { get; set; } = string.Empty;
    public string FinancialPsychology { get; set; } = string.Empty;
    public string CognitiveAndDecisionFilter { get; set; } = string.Empty;
    public string LinguisticTone { get; set; } = string.Empty;
    public List<string> BehavioralRules { get; set; } = new();
}

/// <summary>A memory fact as exposed by the API and as embedded in chat sessions. The vault stores PersonaMemory.</summary>
[BsonIgnoreExtraElements]
public class PersonaMemoryFact
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..10];

    /// <summary>The user whose chat produced the fact; null when unknown (migrated data).</summary>
    public string? OwnerUserId { get; set; }

    [PlatformOnly]
    public string PersonaId { get; set; } = string.Empty;

    [PlatformOnly]
    public string PersonaName { get; set; } = string.Empty;
    public string Fact { get; set; } = string.Empty;

    /// <summary>
    /// True if this fact is a secret, mistake, confession, or confidential detail shared in a private 1-on-1 chat.
    /// Confidential facts are remembered by the persona in Group Chats but NEVER revealed to other participants.
    /// </summary>
    public bool IsConfidential { get; set; }

    /// <summary>
    /// "1on1" or "group"
    /// </summary>
    [PlatformOnly]
    public string SourceMode { get; set; } = "1on1";

    /// <summary>
    /// Human-readable room and co-participant provenance (e.g., "Group Chat with Maya Lin" or "Private 1-on-1 with User").
    /// </summary>
    [PlatformOnly]
    public string SourceContextLabel { get; set; } = string.Empty;

    [PlatformOnly]
    public string SourceSessionId { get; set; } = string.Empty;
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}

/// <summary>
/// One fact a persona remembers inside one tenant; shared by all users of that tenant, never across tenants.
/// Not derived from PersonaMemoryFact: that type is embedded in chat sessions and must not carry a tenant id.
/// </summary>
[BsonIgnoreExtraElements]
public class PersonaMemory
{
    /// <summary>Derived from tenant, persona and fact text (PersonaMemoryRepository.FactId), so duplicates collide.</summary>
    [BsonId]
    [BsonRepresentation(BsonType.String)]
    public string Id { get; set; } = string.Empty;

    public string TenantId { get; set; } = string.Empty;
    public string? OwnerUserId { get; set; }
    public string PersonaId { get; set; } = string.Empty;
    public string PersonaName { get; set; } = string.Empty;
    public string Fact { get; set; } = string.Empty;
    public bool IsConfidential { get; set; }
    public string SourceMode { get; set; } = "1on1";
    public string SourceContextLabel { get; set; } = string.Empty;
    public string SourceSessionId { get; set; } = string.Empty;
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    /// <summary>Only the owner learns which chat session the fact came from.</summary>
    public PersonaMemoryFact ToFact(string callerUserId) => new()
    {
        Id = Id,
        OwnerUserId = OwnerUserId,
        PersonaId = PersonaId,
        PersonaName = PersonaName,
        Fact = Fact,
        IsConfidential = IsConfidential,
        SourceMode = SourceMode,
        SourceContextLabel = SourceContextLabel,
        SourceSessionId = OwnerUserId == callerUserId ? SourceSessionId : string.Empty,
        CreatedAtUtc = CreatedAtUtc
    };
}
