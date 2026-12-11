using System.Text.Json;
using System.Text.Json.Nodes;
using ContextMigrate.Core.Models;
using ContextMigrate.Core.Transports;
using ContextMigrate.Core.Transports.Api;
using Microsoft.Playwright;

namespace ContextMigrate.Core.Export;

/// <summary>Grok: <c>/rest/app-chat/conversations</c> (sidebar list) + the existing <see cref="GrokApiReader"/>.</summary>
public sealed class GrokExporter : IChatExporter
{
    public string Provider => "grok";
    public string UrlMatch => "grok.com";
    public string HomeUrl => "https://grok.com/";
    public Action<string>? Log { get; set; }

    // grok.com serves anonymous guests too (user-settings is 200 for them), so "signed in" means the
    // conversation list is non-empty. A signed-in account with zero chats therefore waits out the timeout.
    public async Task<bool> IsAuthenticatedAsync(IPage page) =>
        page.Url.Contains(UrlMatch, StringComparison.OrdinalIgnoreCase)
        && await page.EvaluateAsync<bool>(
            "async () => { const r = await fetch('/rest/app-chat/conversations?pageSize=1', { credentials: 'include' }); " +
            "return r.ok && ((await r.json()).conversations || []).length > 0; }");

    // The captured list response carries no paging token (all 54 chats came back for pageSize=60), so
    // when a page comes back full, re-request with a bigger pageSize until it is not.
    public async Task<IReadOnlyList<ChatSummary>> ListAsync(IPage page, bool includeArchived, CancellationToken ct = default,
        Func<ChatSummary, bool>? isCached = null)
    {
        for (var size = 60; ; size *= 4)
        {
            if (size > 60) await ExportThrottle.PauseAsync(1500, ct);
            var json = await InPageApi.GetAsync(page, $"{GrokPayloads.BaseUrl}/rest/app-chat/conversations?pageSize={size}", null, Provider, ct);
            var items = ParseList(json);            if (items.Count == 0 && JsonNode.Parse(json)?["conversations"] is null)
                throw new TransportException(TransportKind.Api, $"Grok list returned no 'conversations' (schema changed?): {json[..Math.Min(300, json.Length)]}");
            if (items.Count < size || size >= 5000 || ListPaging.ReachedCached(items, isCached)) return items;
        }
    }

    public async Task<Session> ReadAsync(IPage page, ChatSummary chat, CancellationToken ct = default)
    {
        try { return await new GrokApiReader().ReadAsync(new ChatContext { Page = page, ConversationId = chat.Id }, ct); }
        catch (TransportException ex) when (ex.Message.Contains("response-node returned no responses", StringComparison.Ordinal))
        {
            return new Session(Provider, [], DateTimeOffset.UtcNow);   // a chat with no turns yet (empty / abandoned)
        }
    }

    internal static List<ChatSummary> ParseList(string json)
    {
        var list = new List<ChatSummary>();
        foreach (var c in JsonNode.Parse(json)?["conversations"] as JsonArray ?? [])
        {
            if (c?["conversationId"]?.GetValue<string>() is not { Length: > 0 } id) continue;
            list.Add(new ChatSummary(id, c["title"]?.GetValue<string>() ?? "",
                ClaudeExporter.Date(c["createTime"]), ClaudeExporter.Date(c["modifyTime"]),
                JsonSerializer.SerializeToElement(c)));
        }
        return list.OrderByDescending(c => c.UpdatedAt).ToList();
    }
}
