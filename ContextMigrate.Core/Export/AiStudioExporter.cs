using System.Text.Json;
using ContextMigrate.Core.Models;
using ContextMigrate.Core.Transports;
using ContextMigrate.Core.Transports.Api;
using Microsoft.Playwright;

namespace ContextMigrate.Core.Export;

/// <summary>Google AI Studio: <c>ListPrompts</c> (the Library, token-paged) + <see cref="AiStudioApiReader"/>
/// (<c>ResolveDriveResource</c>).</summary>
public sealed class AiStudioExporter : IChatExporter
{
    private const int PageSize = 100;

    public string Provider => "aistudio";
    public string UrlMatch => "aistudio.google.com";
    public string HomeUrl => "https://aistudio.google.com/library";
    public Action<string>? Log { get; set; }

    public async Task<bool> IsAuthenticatedAsync(IPage page)
    {
        if (!page.Url.Contains(UrlMatch, StringComparison.OrdinalIgnoreCase)) return false;
        try { await AiStudioApi.RpcAsync(page, "ListPrompts", "[1]"); return true; }
        catch (TransportException) { return false; }
    }

    // ListPrompts takes [pageSize] or [pageSize, pageToken]; the response's index 1 is the next token,
    // absent on the last page (HAR: a 100-item page with a token, then a 30-item page without one).
    public async Task<IReadOnlyList<ChatSummary>> ListAsync(IPage page, bool includeArchived, CancellationToken ct = default,
        Func<ChatSummary, bool>? isCached = null)
    {
        var all = new Dictionary<string, ChatSummary>();
        string? token = null;
        for (var pages = 0; pages < 500; pages++)
        {
            if (pages > 0) await ExportThrottle.PauseAsync(1500, ct);
            var body = token is null ? $"[{PageSize}]" : JsonSerializer.Serialize(new object[] { PageSize, token });
            var (items, next) = AiStudioApi.ParseList(await AiStudioApi.RpcAsync(page, "ListPrompts", body, ct));
            var parsed = items.Select(i => new ChatSummary(i.Id, i.Title, null, i.Updated, JsonSerializer.SerializeToElement(i.Raw))).ToList();
            foreach (var s in parsed) all[s.Id] = s;
            if (next is null || items.Count == 0 || ListPaging.ReachedCached(parsed, isCached)) break;
            token = next;
        }
        return all.Values.OrderByDescending(c => c.UpdatedAt).ToList();
    }

    public Task<Session> ReadAsync(IPage page, ChatSummary chat, CancellationToken ct = default) =>
        new AiStudioApiReader().ReadAsync(new ChatContext { Page = page, ConversationId = chat.Id }, ct);
}
