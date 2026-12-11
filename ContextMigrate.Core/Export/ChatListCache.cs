using System.Text.Json;
using Microsoft.Playwright;

namespace ContextMigrate.Core.Export;

/// <summary>
/// The saved chat list of one provider, at <c>&lt;root&gt;/_lists/&lt;provider&gt;.json</c>. After the first full listing,
/// later listings only page until they reach chats already saved here unchanged, then merge — so an account with
/// thousands of chats costs one or two list requests when only a few are new.
/// </summary>
public sealed class ChatListCache
{
    public const string FolderName = "_lists";

    private sealed record Stored(string Provider, DateTimeOffset SavedAt, bool IncludesArchived, List<ChatSummary> Chats);

    private readonly string _path;
    private readonly string _provider;

    public ChatListCache(string root, string provider)
    {
        _provider = provider;
        _path = Path.Combine(Path.GetFullPath(root), FolderName, ChatExportWriter.SafeName(provider) + ".json");
    }

    /// <summary>The saved list, or null when there is none (or it can't be read).</summary>
    public (List<ChatSummary> Chats, bool IncludesArchived)? Load()
    {
        if (!File.Exists(_path)) return null;
        try
        {
            var s = JsonSerializer.Deserialize<Stored>(File.ReadAllText(_path), ChatExportWriter.JsonOptions);
            return s?.Chats is null ? null : (s.Chats, s.IncludesArchived);
        }
        catch (JsonException) { return null; }
    }

    public void Save(IReadOnlyList<ChatSummary> chats, bool includesArchived)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        var tmp = _path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(
            new Stored(_provider, DateTimeOffset.UtcNow, includesArchived, [.. chats]), ChatExportWriter.JsonOptions));
        File.Move(tmp, _path, overwrite: true);
    }

    /// <summary>Saved chats overlaid with the freshly listed ones (fresh wins), newest first. Chats deleted on the site
    /// stay in the saved list until a full re-list.</summary>
    public static List<ChatSummary> Merge(IEnumerable<ChatSummary> saved, IEnumerable<ChatSummary> fresh)
    {
        var all = saved.ToDictionary(c => c.Id);
        foreach (var c in fresh) all[c.Id] = c;
        return [.. all.Values.OrderByDescending(c => c.UpdatedAt ?? c.CreatedAt ?? DateTimeOffset.MinValue)];
    }

    /// <summary>
    /// Lists the provider's chats using the saved list: a full listing the first time (or when <paramref name="full"/>,
    /// or when archived chats are wanted but the saved list lacks them), otherwise only the new/changed head. Saves
    /// the merged result and returns it.
    /// </summary>
    public static async Task<IReadOnlyList<ChatSummary>> ListAsync(
        IPage page, IChatExporter exporter, string root, bool includeArchived, bool full,
        Action<string> log, CancellationToken ct = default)
    {
        var cache = new ChatListCache(root, exporter.Provider);
        var saved = full ? null : cache.Load();
        if (saved is { } s && (s.IncludesArchived || !includeArchived))
        {
            var known = s.Chats.Where(c => c.UpdatedAt is not null).ToDictionary(c => c.Id, c => c.UpdatedAt);
            var fresh = await exporter.ListAsync(page, includeArchived, ct,
                c => c.UpdatedAt is { } u && known.TryGetValue(c.Id, out var have) && have == u);
            var newOrChanged = fresh.Count(c => !(c.UpdatedAt is { } u && known.TryGetValue(c.Id, out var have) && have == u));
            var merged = Merge(s.Chats, fresh);
            cache.Save(merged, s.IncludesArchived || includeArchived);
            log($"[{exporter.Provider}] chat list: {newOrChanged} new or changed, {merged.Count} in total (saved list reused; tick \"Force\" to re-list everything).");
            return merged;
        }

        var all = await exporter.ListAsync(page, includeArchived, ct);
        cache.Save(all, includeArchived);
        log($"[{exporter.Provider}] chat list: {all.Count} chats (full listing, saved for next time).");
        return all;
    }
}
