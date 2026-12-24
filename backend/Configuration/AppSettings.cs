namespace Personalities.Api.Configuration;

public class MongoDbSettings
{
    public string ConnectionString { get; set; } = "mongodb://localhost:27017";
    public string DatabaseName { get; set; } = "PersonalitiesDb";
    public string PersonasCollectionName { get; set; } = "Personas";
    public string ArenaHistoryCollectionName { get; set; } = "ArenaSessions";
    public string ChatSessionsCollectionName { get; set; } = "ChatSessions";
    public string MigrationsCollectionName { get; set; } = "SchemaMigrations";
    public string TenantsCollectionName { get; set; } = "Tenants";
    public string UsersCollectionName { get; set; } = "Users";
    public string RefreshTokensCollectionName { get; set; } = "RefreshTokens";
    public string PersonaPackagesCollectionName { get; set; } = "PersonaPackages";
    public string PersonaMemoriesCollectionName { get; set; } = "PersonaMemories";
}

public class JwtSettings
{
    public string Issuer { get; set; } = "PersonaLab";
    public string Audience { get; set; } = "PersonaLab.Client";

    /// <summary>HS256 key, at least 32 bytes. The JWT_SIGNING_KEY environment variable is used when this is unset.</summary>
    public string SigningKey { get; set; } = "";
    public int AccessTokenMinutes { get; set; } = 20;
    public int RefreshTokenDays { get; set; } = 14;

    /// <summary>
    /// A refresh token that was rotated within this window is treated as a concurrent refresh (409) instead of
    /// token theft (family revoked). 0 = strict.
    /// </summary>
    public int RefreshReuseGraceSeconds { get; set; } = 10;
}

/// <summary>
/// First platform admin, created only while no god user exists. BOOTSTRAP_GOD_EMAIL / BOOTSTRAP_GOD_PASSWORD
/// environment variables are used when Email / Password are unset.
/// </summary>
public class BootstrapGodSettings
{
    public string Email { get; set; } = "";
    public string DisplayName { get; set; } = "Platform Admin";
    public string Password { get; set; } = "";
}

/// <summary>Per client IP limits for the authentication endpoints.</summary>
public class AuthRateLimitSettings
{
    public int LoginPermitPerMinute { get; set; } = 10;
    public int RefreshPermitPerMinute { get; set; } = 60;
}

public static class ConfigPlaceholders
{
    /// <summary>True for blank values and for the placeholders shipped in appsettings.Example.json.</summary>
    public static bool IsUnset(string? value) =>
        string.IsNullOrWhiteSpace(value) ||
        value.Trim().StartsWith("YOUR_", StringComparison.OrdinalIgnoreCase) ||
        value.Contains("CHANGE_ME", StringComparison.OrdinalIgnoreCase) ||
        value.Contains("PLACEHOLDER", StringComparison.OrdinalIgnoreCase);

    /// <summary>The configured value, else the environment variable, else empty. Placeholders count as unset.</summary>
    public static string ValueOrFallback(string value, string? fallback)
    {
        if (!IsUnset(value))
        {
            return value;
        }

        return IsUnset(fallback) ? string.Empty : fallback!;
    }
}

public class LlmSettings
{
    public string DefaultProvider { get; set; } = "Gemini"; // "Gemini" or "Ollama"
    public GeminiSettings Gemini { get; set; } = new();
    public OllamaSettings Ollama { get; set; } = new();
}

public class GeminiSettings
{
    /// <summary>
    /// Empty when no usable key is configured. The GEMINI_API_KEY environment variable is used when this is unset.
    /// </summary>
    public string ApiKey { get; set; } = "";
    public string DefaultModel { get; set; } = "gemini-3.5-flash";
}

public class OllamaSettings
{
    public string BaseUrl { get; set; } = "http://localhost:11434";
    public string DefaultModel { get; set; } = "hf.co/inclusionAI/Ling-3.0-tiny-GGUF:Q4_K_M";
}
