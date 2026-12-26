using Personalities.Api.Auth;

namespace Personalities.Api.Services;

/// <summary>
/// What one caller may decide about an LLM call. The orchestrator takes provider, model and key only from here,
/// never from a request body: the central key is paid by the platform.
/// </summary>
/// <param name="ExposeDiagnostics">The caller may see provider, model and raw errors of a failed call.</param>
public sealed record LlmCallOptions(string? Provider, string? Model, string? ApiKey, bool ExposeDiagnostics)
{
    /// <summary>Overrides count only with system:llm-config; everybody else gets the configured defaults.</summary>
    public static LlmCallOptions For(ICurrentUserContext user, string? provider, string? model, string? apiKey) =>
        user.Has(Permissions.SystemLlmConfig)
            ? new LlmCallOptions(provider, model, apiKey, ExposeDiagnostics: true)
            : new LlmCallOptions(null, null, null, ExposeDiagnostics: false);
}
