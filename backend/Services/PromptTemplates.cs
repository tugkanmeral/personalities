namespace Personalities.Api.Services;

/// <summary>The prompt template files. There is no fallback text: a missing file stops the startup.</summary>
public static class PromptTemplates
{
    public const string SystemPrompt = "system-prompt-template.md";
    public const string ArenaUser = "arena-user-prompt-template.md";
    public const string ChatTurn = "chat-turn-prompt-template.md";
    public const string ChatSummary = "chat-summary-prompt-template.md";

    public static string PathOf(string contentRootPath, string fileName) =>
        Path.Combine(contentRootPath, "Prompts", fileName);

    public static void RequireAll(string contentRootPath)
    {
        var missing = new[] { SystemPrompt, ArenaUser, ChatTurn, ChatSummary }
            .Where(fileName => !File.Exists(PathOf(contentRootPath, fileName)))
            .ToList();
        if (missing.Count > 0)
        {
            throw new InvalidOperationException(
                $"Prompt templates are missing in {Path.Combine(contentRootPath, "Prompts")}: {string.Join(", ", missing)}.");
        }
    }
}
