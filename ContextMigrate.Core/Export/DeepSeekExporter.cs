using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using ContextMigrate.Core.Models;
using ContextMigrate.Core.Transports;
using ContextMigrate.Core.Transports.Api;
using Microsoft.Playwright;

namespace ContextMigrate.Core.Export;

/// <summary>DeepSeek: <c>/api/v0/chat_session/fetch_page</c> (sidebar list) + <see cref="DeepSeekApiReader"/>
/// (<c>/api/v0/chat/history_messages</c>).</summary>
public sealed class DeepSeekExporter : IChatExporter
{
    public string Provider => "deepseek";
    public string UrlMatch => "chat.deepseek.com";
    public string HomeUrl => "https://chat.deepseek.com/";
    public Action<string>? Log { get; set; }

    public async Task<bool> IsAuthenticatedAsync(IPage page)
    {
        if (!page.Url.Contains(UrlMatch, StringComparison.OrdinalIgnoreCase)) return false;
        try { await DeepSeekApi.GetAsync(page, "/api/v0/users/current"); return true; }
        catch (TransportException) { return false; }
    }

    // The web client pages the list with an lte cursor of (pinned, updated_at) taken from the last row of
    // the previous page (main.js: fetch_page?lte_cursor.pinned=…&lte_cursor.updated_at=…). Pinned and
    // unpinned chats are separate cursor runs; the pinned run is best-effort (not in the HAR).
    public async Task<IReadOnlyList<ChatSummary>> ListAsync(IPage page, bool includeArchived, CancellationToken ct = default,
        Func<ChatSummary, bool>? isCached = null)
    {
        var all = new Dictionary<string, ChatSummary>();
        try { await ListRunAsync(page, pinned: true, all, ct); }
        catch (TransportException ex) { Log?.Invoke($"[deepseek] pinned chats not listed ({ex.Message}); continuing with the rest."); }
        await ListRunAsync(page, pinned: false, all, ct, isCached);
        return all.Values.OrderByDescending(c => c.UpdatedAt).ToList();
    }

    private async Task ListRunAsync(IPage page, bool pinned, Dictionary<string, ChatSummary> all, CancellationToken ct,
        Func<ChatSummary, bool>? isCached = null)
    {
        var flag = pinned ? "true" : "false";
        string? cursor = null;
        for (var pages = 0; pages < 500; pages++)
        {
            if (pages > 0) await ExportThrottle.PauseAsync(1500, ct);
            var query = $"/api/v0/chat_session/fetch_page?lte_cursor.pinned={flag}"
                        + (cursor is null ? "" : $"&lte_cursor.updated_at={cursor}");
            var (sessions, hasMore) = DeepSeekApi.ParsePage(await DeepSeekApi.GetAsync(page, query, ct));
            var added = 0;
            var parsed = new List<ChatSummary>();
            foreach (var s in sessions)
            {
                if ((s["pinned"]?.GetValue<bool>() == true) != pinned) continue;
                if (ParseItem(s) is not { } item) continue;
                parsed.Add(item);
                if (all.TryAdd(item.Id, item)) added++;
            }
            if (!hasMore || sessions.Count == 0 || added == 0 || ListPaging.ReachedCached(parsed, isCached)) return;
            cursor = sessions[^1]["updated_at"]?.GetValue<double>().ToString("R", CultureInfo.InvariantCulture);
            if (cursor is null) return;
        }
    }

    public Task<Session> ReadAsync(IPage page, ChatSummary chat, CancellationToken ct = default) =>
        new DeepSeekApiReader().ReadAsync(new ChatContext { Page = page, ConversationId = chat.Id }, ct);

    internal static ChatSummary? ParseItem(JsonNode? s)
    {
        if (s?["id"]?.GetValue<string>() is not { Length: > 0 } id) return null;
        return new ChatSummary(id, s["title"]?.GetValue<string>() ?? "",
            DeepSeekApi.Seconds(s["inserted_at"]), DeepSeekApi.Seconds(s["updated_at"]),
            JsonSerializer.SerializeToElement(s));
    }
}
