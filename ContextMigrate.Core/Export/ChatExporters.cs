namespace ContextMigrate.Core.Export;

/// <summary>Registry of providers that support bulk export.</summary>
public static class ChatExporters
{
    public static IReadOnlyList<IChatExporter> All { get; } = [new ClaudeExporter(), new GrokExporter(), new ChatGptExporter(), new GeminiExporter(), new DeepSeekExporter(), new AiStudioExporter(), new CopilotExporter(), new PerplexityExporter()];

    public static IChatExporter? Find(string provider) =>
        All.FirstOrDefault(e => string.Equals(e.Provider, provider, StringComparison.OrdinalIgnoreCase));
}
