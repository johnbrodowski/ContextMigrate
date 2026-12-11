namespace ContextMigrate.Core.Adapters;

/// <summary>How a platform's input is submitted once filled.</summary>
public enum SendTrigger
{
    /// <summary>Press Enter in the input field.</summary>
    Enter,
    /// <summary>Click the send button selector.</summary>
    Button
}

/// <summary>
/// CSS selectors and quirks for one platform's web UI. Isolating these here means
/// a UI change only touches one adapter's selector set.
/// </summary>
public sealed record PlatformSelectors(
    string UrlMatch,
    string HomeUrl,
    string MessageContainer,
    string UserMessage,
    string AssistantMessage,
    string InputField,
    SendTrigger SendTrigger,
    string SendButton);
