using System.Text.Json;
using System.Text.Json.Nodes;
using ContextMigrate.Core.Models;
using Microsoft.Playwright;

namespace ContextMigrate.Core.Transports.Api;

/// <summary>
/// chat.deepseek.com internal API (from <c>HARs/chat.deepseek.com.har</c>). Every call carries
/// <c>Authorization: Bearer &lt;token&gt;</c>, where the token is the one the web client keeps in
/// <c>localStorage["userToken"]</c>; the requests therefore run inside the logged-in page. Responses are
/// wrapped as <c>{code, msg, data:{biz_code, biz_msg, biz_data}}</c> and report errors with HTTP 200 and a
/// non-zero <c>code</c>/<c>biz_code</c>.
/// <para>Sending is not done over the API: <c>/api/v0/chat/completion</c> needs a solved proof-of-work
/// (<c>x-ds-pow-response</c>, DeepSeekHashV1 in WASM) plus anti-bot headers, so sends stay on the DOM.</para>
/// </summary>
internal static class DeepSeekApi
{
    public const string BaseUrl = "https://chat.deepseek.com";

    /// <summary>GET a DeepSeek API path from inside the page with the page's own bearer token, and return the
    /// unwrapped <c>biz_data</c>. A missing token, HTTP error or non-zero code becomes a <see cref="TransportException"/>.</summary>
    public static async Task<JsonNode> GetAsync(IPage page, string pathAndQuery, CancellationToken ct = default)
    {
        string body;
        try
        {
            body = await page.EvaluateAsync<string>(
                @"async (url) => {
                    let token = null;
                    try {
                        const raw = localStorage.getItem('userToken');
                        if (raw) { try { const j = JSON.parse(raw); token = (j && typeof j === 'object') ? j.value : j; } catch { token = raw; } }
                    } catch { }
                    if (!token) throw new Error('no DeepSeek userToken in localStorage (not signed in?)');
                    const resp = await fetch(url, { credentials: 'include', headers: {
                        'authorization': 'Bearer ' + token, 'x-client-platform': 'web', 'x-client-locale': 'en_US' } });
                    const text = await resp.text();
                    if (!resp.ok) throw new Error('HTTP ' + resp.status + ': ' + text.slice(0, 200));
                    return text;
                }", BaseUrl + pathAndQuery);
        }
        catch (Exception ex) when (DomTransportErrors.ShouldFailover(ex))
        {
            throw new TransportException(TransportKind.Api, $"deepseek in-page API GET failed: {ex.Message}", ex);
        }
        return Unwrap(body);
    }

    /// <summary>Unwraps <c>{code, data:{biz_code, biz_data}}</c>; any non-zero code is an error.</summary>
    internal static JsonNode Unwrap(string json)
    {
        var root = JsonNode.Parse(json);
        var code = root?["code"]?.GetValue<int>() ?? -1;
        var data = root?["data"];
        var biz = data?["biz_code"]?.GetValue<int>() ?? -1;
        if (code != 0 || biz != 0 || data?["biz_data"] is not { } bizData)
            throw new TransportException(TransportKind.Api,
                $"DeepSeek API error (code {code}, biz_code {biz}): {root?["msg"] ?? data?["biz_msg"]}");
        return bizData;
    }

    /// <summary><c>biz_data</c> of <c>/api/v0/chat_session/fetch_page</c> → (sessions, has_more).</summary>
    internal static (List<JsonNode> Sessions, bool HasMore) ParsePage(JsonNode bizData) =>
        ((bizData["chat_sessions"] as JsonArray ?? []).Where(s => s?["id"] is not null).Select(s => s!).ToList(),
         bizData["has_more"]?.GetValue<bool>() == true);

    /// <summary><c>biz_data</c> of <c>/api/v0/chat/history_messages</c> → the canonical messages of the active
    /// branch. The response holds the whole edit/regenerate tree; the branch shown in the UI is the chain from
    /// <c>chat_session.current_message_id</c> back through <c>parent_id</c>. User text is the REQUEST fragments
    /// (attached files are noted by name); assistant text is the RESPONSE fragments — THINK/search fragments
    /// are left out of the prose but kept in <see cref="Message.Raw"/>.</summary>
    internal static List<Message> ParseHistory(JsonNode bizData)
    {
        var all = (bizData["chat_messages"] as JsonArray ?? []).Where(m => m is not null).Select(m => m!).ToList();
        var byId = new Dictionary<long, JsonNode>();
        foreach (var m in all)
            if (m["message_id"] is JsonValue v && v.TryGetValue<long>(out var id)) byId[id] = m;

        var chain = new List<JsonNode>();
        if (bizData["chat_session"]?["current_message_id"] is JsonValue cv && cv.TryGetValue<long>(out var cur))
        {
            var seen = new HashSet<long>();
            for (long? at = cur; at is { } a && seen.Add(a) && byId.TryGetValue(a, out var node); )
            {
                chain.Add(node);
                at = node["parent_id"] is JsonValue pv && pv.TryGetValue<long>(out var p) ? p : null;
            }
            chain.Reverse();
        }
        if (chain.Count == 0) chain = all; // no current pointer → keep the server's order

        var result = new List<Message>();
        foreach (var m in chain)
        {
            var isUser = string.Equals(m["role"]?.GetValue<string>(), "USER", StringComparison.OrdinalIgnoreCase);
            var text = Text(m["fragments"] as JsonArray, isUser);
            if (text.Length == 0) text = ContextMigrate.Core.Export.ChatAssets.Placeholder("deepseek", m, isUser ? Role.User : Role.Assistant) ?? "";
            if (text.Length == 0) continue;
            result.Add(new Message(isUser ? Role.User : Role.Assistant, text, result.Count,
                Seconds(m["inserted_at"]), null, JsonSerializer.SerializeToElement(m)));
        }
        return result;
    }

    private static string Text(JsonArray? fragments, bool isUser)
    {
        var parts = new List<string>();
        foreach (var f in fragments ?? [])
        {
            var type = f?["type"]?.GetValue<string>() ?? "";
            if (isUser && type == "FILE")
            {
                foreach (var file in f!["files"] as JsonArray ?? [])
                    if (file?["file_name"]?.GetValue<string>() is { Length: > 0 } name) parts.Add($"[attached file: {name}]");
            }
            else if ((isUser ? type == "REQUEST" : type == "RESPONSE")
                     && f!["content"]?.GetValue<string>() is { Length: > 0 } content)
                parts.Add(content);
        }
        return string.Join("\n\n", parts).Trim();
    }

    /// <summary>DeepSeek timestamps are float Unix seconds (e.g. <c>1771109654.648</c>).</summary>
    internal static DateTimeOffset? Seconds(JsonNode? n) =>
        n is JsonValue v && v.TryGetValue<double>(out var s) && s > 0
            ? DateTimeOffset.FromUnixTimeMilliseconds((long)(s * 1000)) : null;
}

/// <summary>Reads a DeepSeek conversation (by chat session id) over the in-page API.</summary>
public sealed class DeepSeekApiReader : IChatReader
{
    public TransportKind Kind => TransportKind.Api;
    public string Provider => "deepseek";

    // The bearer token lives in the page's localStorage, so a live page is required.
    public bool CanServe(ChatContext ctx) => !string.IsNullOrEmpty(ctx.ConversationId) && ctx.Page is not null;

    public Task<Session> ReadAsync(ChatContext ctx, CancellationToken ct = default)
        => ApiHttp.GuardAsync(Provider, ct, async () =>
    {
        if (ctx.Page is null || string.IsNullOrEmpty(ctx.ConversationId))
            throw new TransportException(Kind, "DeepSeek API read needs a live page and a chat session id.");
        var biz = await DeepSeekApi.GetAsync(ctx.Page,
            $"/api/v0/chat/history_messages?chat_session_id={Uri.EscapeDataString(ctx.ConversationId)}", ct);
        return new Session(Provider, DeepSeekApi.ParseHistory(biz), DateTimeOffset.UtcNow);
    });
}
