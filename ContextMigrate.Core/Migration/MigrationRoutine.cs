namespace ContextMigrate.Core.Migration;

/// <summary>
/// Default templates for the block-transplant routine: a framing <see cref="DefaultPreamble"/>
/// sent first (so the destination treats the dump as context, not as prompts to answer), and a
/// <see cref="DefaultTrailingPrompt"/> left unsent in the input box for the user to review and send.
/// <c>{source}</c> / <c>{destination}</c> placeholders are filled by <see cref="Format"/>.
/// </summary>
public static class MigrationRoutine
{
    public const string DefaultPreamble =
        "I'm migrating a conversation from {source} to {destination}. I'll paste the full prior " +
        "exchange next as context. Please don't reply to each line — just read it and reply " +
        "\"Ready\" once you've absorbed it.";

    public const string DefaultTrailingPrompt =
        "That's the prior conversation. Continue from where we left off.";

    /// <summary>Substitutes the <c>{source}</c> and <c>{destination}</c> placeholders.</summary>
    public static string Format(string template, string source, string destination)
        => (template ?? string.Empty)
            .Replace("{source}", source, StringComparison.OrdinalIgnoreCase)
            .Replace("{destination}", destination, StringComparison.OrdinalIgnoreCase);
}
