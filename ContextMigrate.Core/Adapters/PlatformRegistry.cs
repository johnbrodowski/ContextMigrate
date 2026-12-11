namespace ContextMigrate.Core.Adapters;

/// <summary>
/// Resolves a platform key to its adapter. Add new platforms here as they come online.
/// </summary>
public static class PlatformRegistry
{
    /// <summary>Platform keys with an adapter, for GUI/CLI selection.</summary>
    public static IReadOnlyList<string> Names { get; } = ["chatgpt", "claude", "gemini", "grok", "deepseek", "aistudio", "duckduckgo"];

    public static IPlatformAdapter Create(string name) => name.Trim().ToLowerInvariant() switch
    {
        "chatgpt" => new ChatGptAdapter(),
        "claude" => new ClaudeAdapter(),
        "gemini" => new GeminiAdapter(),
        "grok" => new GrokAdapter(),
        "deepseek" => new DeepSeekAdapter(),
        "aistudio" => new AiStudioAdapter(),
        "duckduckgo" => new DuckDuckGoAdapter(),
        _ => throw new ArgumentException(
            $"Unknown platform '{name}'. Supported: {string.Join(", ", Names)}.")
    };
}
