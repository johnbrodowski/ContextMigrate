using System.Text.Json;

namespace ContextMigrate.Core.Models;

/// <summary>
/// One message in a canonical session. <see cref="Content"/> preserves the
/// platform's markdown verbatim; <see cref="Index"/> is the zero-based order.
/// <see cref="Raw"/> holds the provider's complete, untruncated source object
/// (tokens, model, timestamps, search results, …) exactly as returned, when the
/// reader can supply it — nothing is thinned down. Null for readers (e.g. DOM
/// scraping) that have only the rendered text.
/// </summary>
public sealed record Message(
    Role Role,
    string Content,
    int Index,
    DateTimeOffset? Timestamp = null,
    IReadOnlyDictionary<string, string>? Metadata = null,
    JsonElement? Raw = null);
