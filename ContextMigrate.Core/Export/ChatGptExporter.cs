using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ContextMigrate.Core.Models;
using ContextMigrate.Core.Transports;
using ContextMigrate.Core.Transports.Api;
using Microsoft.Playwright;

namespace ContextMigrate.Core.Export;

/// <summary>
/// ChatGPT: <c>/backend-api/conversations</c> (offset-paged sidebar list) + <c>/backend-api/conversation/{id}</c>
/// (full message tree). The web client's own read adds <c>num_turns=10</c> with cursor paging, so the
/// un-paged singular endpoint is used to get the whole chat in one call. Auth is the page's session
/// access token (<c>/api/auth/session</c>) sent as a Bearer header.
/// </summary>
public sealed class ChatGptExporter : IChatExporter
{
    private const int PageSize = 100;
    private Dictionary<string, string>? _headers;

    public string Provider => "chatgpt";
    public string UrlMatch => "chatgpt.com";
    public string HomeUrl => "https://chatgpt.com/";
    public Action<string>? Log { get; set; }

    private const string SessionScript =
        "async () => { const r = await fetch('/api/auth/session', { credentials: 'include' }); if (!r.ok) return null; " +
        "const t = (await r.json()).accessToken; if (!t) return null; " +
        "const did = (document.cookie.match(/(?:^|; )oai-did=([^;]+)/) || [])[1] || ''; " +
        "return JSON.stringify({ token: t, did }); }";

    public async Task<bool> IsAuthenticatedAsync(IPage page)
    {
        if (!page.Url.Contains(UrlMatch, StringComparison.OrdinalIgnoreCase)) return false;
        _headers = null;
        return await Headers(page) is not null;
    }

    public async Task<IReadOnlyList<ChatSummary>> ListAsync(IPage page, bool includeArchived, CancellationToken ct = default,
        Func<ChatSummary, bool>? isCached = null)
    {
        var headers = await Headers(page) ?? throw new TransportException(TransportKind.Api, "ChatGPT: no session access token (not signed in).");
        var all = new Dictionary<string, ChatSummary>();
        foreach (var archived in includeArchived ? new[] { false, true } : new[] { false })
        {
            for (var offset = 0; ; )
            {
                if (offset > 0) await ExportThrottle.PauseAsync(1500, ct);
                var json = await InPageApi.GetAsync(page,
                    $"https://chatgpt.com/backend-api/conversations?offset={offset}&limit={PageSize}&order=updated" +
                    $"&is_archived={(archived ? "true" : "false")}", headers, Provider, ct);
                var root = JsonNode.Parse(json);
                var items = root?["items"] as JsonArray ?? [];
                var parsed = items.Select(ParseItem).OfType<ChatSummary>().ToList();
                foreach (var s in parsed) all[s.Id] = s;
                offset += items.Count;
                var total = root?["total"]?.GetValue<int>() ?? 0;
                if (items.Count == 0 || offset >= total || ListPaging.ReachedCached(parsed, isCached)) break;
            }
        }
        return all.Values.OrderByDescending(c => c.UpdatedAt).ToList();
    }

    public async Task<Session> ReadAsync(IPage page, ChatSummary chat, CancellationToken ct = default)
    {
        var headers = await Headers(page) ?? throw new TransportException(TransportKind.Api, "ChatGPT: no session access token (not signed in).");
        var json = await InPageApi.GetAsync(page, $"https://chatgpt.com/backend-api/conversation/{chat.Id}", headers, Provider, ct);
        return new Session(Provider, ParseMessages(json), DateTimeOffset.UtcNow);
    }

    /// <summary>The Bearer (+ device id) headers the backend API needs; also used to download files.</summary>
    internal Task<Dictionary<string, string>?> AuthHeadersAsync(IPage page) => Headers(page);

    private async Task<Dictionary<string, string>?> Headers(IPage page)
    {
        if (_headers is not null) return _headers;
        var s = await page.EvaluateAsync<string?>(SessionScript);
        if (s is null) return null;
        var node = JsonNode.Parse(s)!;
        _headers = new Dictionary<string, string> { ["authorization"] = "Bearer " + node["token"]!.GetValue<string>() };
        if (node["did"]?.GetValue<string>() is { Length: > 0 } did) _headers["oai-device-id"] = did;
        return _headers;
    }

    internal static ChatSummary? ParseItem(JsonNode? c)
    {
        if (c?["id"]?.GetValue<string>() is not { Length: > 0 } id) return null;
        return new ChatSummary(id, c["title"]?.GetValue<string>() ?? "",
            ClaudeExporter.Date(c["create_time"]), ClaudeExporter.Date(c["update_time"]),
            JsonSerializer.SerializeToElement(c));
    }

    /// <summary>Walks <c>mapping</c> from <c>current_node</c> to the root (the branch on screen), or reads the
    /// flat <c>messages</c> array of the paged endpoint; keeps visible user/assistant turns with text.</summary>
    internal static IReadOnlyList<Message> ParseMessages(string json)
    {
        var root = JsonNode.Parse(json);
        var nodes = new List<JsonNode>();
        if (root?["mapping"] is JsonObject mapping)
        {
            var seen = new HashSet<string>();
            // Official exports may lack current_node: fall back to the last-child path from the root.
            for (var id = root["current_node"]?.GetValue<string>() ?? LastLeaf(mapping); id is not null && seen.Add(id); )
            {
                var node = mapping[id];
                if (node is null) break;
                if (node["message"] is { } m) nodes.Add(m);
                id = node["parent"]?.GetValue<string>();
            }
            nodes.Reverse();
        }
        else if (root?["messages"] is JsonArray flat)
            nodes.AddRange(flat.Where(m => m is not null)!);

        var result = new List<Message>();
        foreach (var m in nodes)
        {
            var role = m["author"]?["role"]?.GetValue<string>();
            if (m["metadata"]?["is_visually_hidden_from_conversation"]?.GetValue<bool>() == true) continue;
            // Image generation lands in a "tool" message with no text: keep it (as the assistant's) when it carries images.
            var text = role is "user" or "assistant" ? ExtractText(m["content"]) : "";
            if (string.IsNullOrWhiteSpace(text))
                text = role is "user" or "assistant" or "tool"
                    ? ChatAssets.Placeholder("chatgpt", m, role == "user" ? Role.User : Role.Assistant) ?? "" : "";
            if (string.IsNullOrWhiteSpace(text)) continue;
            DateTimeOffset? ts = m["create_time"] is JsonValue v && v.TryGetValue<double>(out var secs)
                ? DateTimeOffset.FromUnixTimeMilliseconds((long)(secs * 1000)) : null;
            result.Add(new Message(role == "user" ? Role.User : Role.Assistant, text, result.Count, ts,
                Metadata: null, Raw: JsonSerializer.SerializeToElement(m)));
        }
        return result;
    }

    private static string? LastLeaf(JsonObject mapping)
    {
        var id = mapping.FirstOrDefault(kv => kv.Value?["parent"] is null).Key;
        for (var guard = 0; id is not null && guard < 1_000_000; guard++)
        {
            if (mapping[id]?["children"] is not JsonArray { Count: > 0 } kids) return id;
            id = kids[kids.Count - 1]?.GetValue<string>();
        }
        return id;
    }

    private static string ExtractText(JsonNode? content)
    {
        if (content is null) return "";
        var sb = new StringBuilder();
        if (content["parts"] is JsonArray parts)
        {
            foreach (var p in parts)
            {
                var piece = p is JsonValue v && v.TryGetValue<string>(out var s) ? s : p?["text"]?.GetValue<string>();
                if (string.IsNullOrEmpty(piece)) continue;
                if (sb.Length > 0) sb.Append('\n');
                sb.Append(piece);
            }
        }
        else if (content["text"]?.GetValue<string>() is { Length: > 0 } t) sb.Append(t);   // code / execution output
        return sb.ToString();
    }
}
