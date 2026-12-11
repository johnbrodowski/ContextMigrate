namespace ContextMigrate.Core.Models;

/// <summary>
/// A captured conversation in the canonical format that the temp folder persists.
/// </summary>
public sealed record Session(
    string SourcePlatform,
    IReadOnlyList<Message> Messages,
    DateTimeOffset CreatedAt);
