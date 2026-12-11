using System.Text.Json;
using ContextMigrate.Core.Models;
using Microsoft.Playwright;

namespace ContextMigrate.Core.Export;

/// <summary>One sidebar entry from a provider's chat list. <see cref="Raw"/> is the provider's list item verbatim.</summary>
public sealed record ChatSummary(
    string Id,
    string Title,
    DateTimeOffset? CreatedAt,
    DateTimeOffset? UpdatedAt,
    JsonElement? Raw = null);

/// <summary>A chat as written to <c>&lt;out&gt;/&lt;provider&gt;/&lt;id&gt;.json</c>.</summary>
public sealed record ExportedChat(
    string Provider,
    string Id,
    string Title,
    DateTimeOffset? CreatedAt,
    DateTimeOffset? UpdatedAt,
    DateTimeOffset ExportedAt,
    IReadOnlyList<Message> Messages,
    JsonElement? Listing,
    IReadOnlyList<ExportedAsset>? Assets = null);

/// <summary>Row of <c>index.json</c>; <see cref="File"/> is relative to the export root.</summary>
public sealed record ExportIndexEntry(
    string Provider,
    string Id,
    string Title,
    DateTimeOffset? CreatedAt,
    DateTimeOffset? UpdatedAt,
    DateTimeOffset ExportedAt,
    int MessageCount,
    string File,
    int? AssetCount = null);

public sealed record ExportOptions(
    string OutputDirectory,
    bool IncludeArchived = false,
    bool Force = false,
    int? Limit = null,
    int DelayMs = 4000,
    int? MaxReads = null,
    bool FullList = false,
    bool DownloadAssets = true);

public sealed record ExportResult(int Listed, int Exported, int Skipped, int Failed);

/// <summary>
/// Lists and reads every chat of one provider from inside its logged-in page, replaying the same
/// sidebar-list and open-chat requests the provider's web client makes.
/// </summary>
public interface IChatExporter
{
    string Provider { get; }
    /// <summary>Substring of the provider tab's URL (tab reuse + "is the page on the site yet").</summary>
    string UrlMatch { get; }
    string HomeUrl { get; }
    /// <summary>Optional sink for exporter warnings (set by the runner).</summary>
    Action<string>? Log { get; set; }
    /// <summary>True once the page is on the provider's origin and a same-origin authenticated request succeeds.</summary>
    Task<bool> IsAuthenticatedAsync(IPage page);
    /// <summary>Lists the sidebar, newest first. When <paramref name="isCached"/> is given (true = this chat is already
    /// in the saved list with the same <c>UpdatedAt</c>), the exporter may stop paging once a page ends in cached chats
    /// (see <see cref="ListPaging.ReachedCached"/>), returning only what is new or changed.</summary>
    Task<IReadOnlyList<ChatSummary>> ListAsync(IPage page, bool includeArchived, CancellationToken ct = default,
        Func<ChatSummary, bool>? isCached = null);
    Task<Session> ReadAsync(IPage page, ChatSummary chat, CancellationToken ct = default);
}

/// <summary>Incremental listing: every provider's sidebar is ordered by last activity, so a new chat or a chat with
/// a new message is at the top. Once a page ends in a run of chats we already have unchanged, everything after it is
/// unchanged too and paging can stop.</summary>
public static class ListPaging
{
    /// <summary>True when the page (in server order) ends in at least <c>min(3, count)</c> cached chats whose
    /// <c>UpdatedAt</c> descends — a pinned or starred chat out of order at the top does not prevent the stop, but an
    /// unordered page (unknown sort) never stops early.</summary>
    public static bool ReachedCached(IReadOnlyList<ChatSummary> page, Func<ChatSummary, bool>? isCached)
    {
        if (isCached is null || page.Count == 0) return false;
        var need = Math.Min(3, page.Count);
        for (var i = page.Count - 1; i >= page.Count - need; i--)
        {
            if (page[i].UpdatedAt is not { } u || !isCached(page[i])) return false;
            if (i < page.Count - 1 && u < page[i + 1].UpdatedAt) return false;
        }
        return true;
    }
}
