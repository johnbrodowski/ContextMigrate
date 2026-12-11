using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ContextMigrate.Core.Models;
using Microsoft.Playwright;

namespace ContextMigrate.Core.Transports.Api;

/// <summary>
/// Pure request-body builders for Grok's internal chat API, kept separate from the I/O so they can be
/// unit-tested without a network. Shapes mirror the captured traffic
/// (<c>/rest/app-chat/conversations/new</c> and <c>…/{id}/responses</c>).
/// <para>NOTE: the chat-<b>generation</b> POSTs these build (<c>conversations/new</c>, <c>…/responses</c>)
/// are gated by Grok's anti-bot rules — they require a per-request, client-signed <c>x-statsig-id</c> that
/// neither a raw HttpClient nor a direct in-page <c>fetch</c> can produce (both get HTTP 403 "Request
/// rejected by anti-bot rules"; verified 2026-06-17). Grok <b>send</b> therefore goes through the DOM
/// composer (<see cref="ContextMigrate.Core.Adapters.GrokAdapter"/>), not this builder. The read endpoints
/// (response-node / load-responses) are NOT gated and work in-page — see <see cref="GrokApiReader"/>.</para>
/// </summary>
internal static class GrokPayloads
{
    public const string BaseUrl = "https://grok.com";
    public const string DefaultModel = "grok-3";

    public static string NewConversation(string message) => Build(message, model: DefaultModel).ToJsonString();

    public static string Response(string message, string parentResponseId)
    {
        var o = Build(message, model: null);
        o["parentResponseId"] = parentResponseId;
        return o.ToJsonString();
    }

    private static JsonObject Build(string message, string? model)
    {
        var o = new JsonObject
        {
            ["message"] = message,
            ["modeId"] = "fast",
            ["fileAttachments"] = new JsonArray(),
            ["imageAttachments"] = new JsonArray(),
            ["disableSearch"] = false,
            ["enableImageGeneration"] = false,
            ["returnImageBytes"] = false,
            ["returnRawGrokInXaiRequest"] = false,
            ["enableImageStreaming"] = false,
            ["imageGenerationCount"] = 0,
            ["forceConcise"] = false,
            ["toolOverrides"] = new JsonObject(),
            ["enableSideBySide"] = false,
            ["sendFinalMetadata"] = true,
            ["isReasoning"] = false,
            ["disableTextFollowUps"] = true
        };
        if (model is not null) o["modelName"] = model; // present only on conversation creation
        return o;
    }
}

/// <summary>
/// Sends the summary block into a NEW Grok chat over the internal API. Creates a conversation with the
/// first message, then chains the rest by <c>parentResponseId</c>.
/// <para>KNOWN-BLOCKED: the create/responses POSTs are rejected by Grok's anti-bot rules (HTTP 403) without
/// a client-signed <c>x-statsig-id</c> — see <see cref="GrokPayloads"/>. This sender is kept as a
/// last-resort fallback only; the real Grok send path is the DOM composer (registered first for Grok in
/// <c>TransportRegistry</c>). It will fail until/unless the statsig signer is reproduced.</para>
/// </summary>
public sealed class GrokApiSender : IChatSender
{
    public TransportKind Kind => TransportKind.Api;
    public string Provider => "grok";
    public bool CanServe(ChatContext ctx) => ctx.Credentials?.IsUsable(TimeSpan.FromDays(14)) == true;

    public Task SendAsync(ChatContext ctx, OutgoingChat chat, CancellationToken ct = default)
        => ApiHttp.GuardAsync(Provider, ct, async () =>
    {
        if (ctx.Credentials is null)
            throw new TransportException(Kind, "Grok API send needs harvested credentials.");
        if (chat.Messages.Count == 0) return;

        using var http = ApiHttp.CreateClient(ctx.Credentials);

        // The summary block goes as a single new conversation (no multi-turn chaining needed over the
        // API). TrailingFill is dropped — the API path has no input box to leave it unsent in.
        var stream = await PostAsync(http, $"{GrokPayloads.BaseUrl}/rest/app-chat/conversations/new",
            GrokPayloads.NewConversation(ApiHttp.Combine(chat, ctx, Provider)), ct);
        var (conversationId, _) = ParseStream(stream);
        if (conversationId is null)
            throw new TransportException(Kind, "Grok API: no conversation id in the create response (schema may have changed).");
    });

    private async Task<string> PostAsync(HttpClient http, string url, string json, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        };
        req.Headers.Add("Accept", "*/*");
        req.Headers.Add("Origin", GrokPayloads.BaseUrl);
        req.Headers.Add("Referer", $"{GrokPayloads.BaseUrl}/");
        var resp = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
        await ApiHttp.EnsureUsableAsync(resp, Provider);
        var sb = new StringBuilder();
        await foreach (var line in ApiHttp.ReadLinesAsync(resp, ct)) sb.AppendLine(line);
        return sb.ToString();
    }

    /// <summary>Pulls the conversation id and the final assistant responseId out of Grok's NDJSON stream.</summary>
    private static (string? ConversationId, string? LastResponseId) ParseStream(string ndjson)
    {
        string? convId = null, lastResp = null;
        foreach (var line in ndjson.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            JsonNode? node;
            try { node = JsonNode.Parse(line); } catch { continue; }
            var result = node?["result"];
            if (result is null) continue;

            convId ??= result["conversationId"]?.GetValue<string>()
                       ?? result["conversation"]?["conversationId"]?.GetValue<string>();
            var rid = result["responseId"]?.GetValue<string>()
                      ?? result["response"]?["responseId"]?.GetValue<string>();
            if (rid is not null) lastResp = rid;
        }
        return (convId, lastResp);
    }
}

/// <summary>
/// Reads a Grok source conversation (by id) over the internal API into the canonical
/// <see cref="Session"/>. Only serves when a conversation id and credentials are present — otherwise
/// the DOM reader (open page) handles it. Response shape reconstructed from the HAR — VERIFY LIVE.
/// </summary>
public sealed class GrokApiReader : IChatReader
{
    public TransportKind Kind => TransportKind.Api;
    public string Provider => "grok";

    // Can serve with either a live page (in-page fetch — preferred, sails past Cloudflare + anti-bot) or
    // harvested credentials (headless HttpClient fallback). A conversation id is always required.
    public bool CanServe(ChatContext ctx) =>
        !string.IsNullOrEmpty(ctx.ConversationId)
        && (ctx.Page is not null || ctx.Credentials?.IsUsable(TimeSpan.FromDays(14)) == true);

    public Task<Session> ReadAsync(ChatContext ctx, CancellationToken ct = default)
        => ApiHttp.GuardAsync(Provider, ct, async () =>
    {
        if (string.IsNullOrEmpty(ctx.ConversationId))
            throw new TransportException(Kind, "Grok API read needs a conversation id.");

        var baseConv = $"{GrokPayloads.BaseUrl}/rest/app-chat/conversations/{ctx.ConversationId}";

        // Two-step read, mirroring the web client and verified live (2026-06-17): (1) GET the response-node
        // tree for the ordered response ids, (2) POST load-responses with that explicit id list to get the
        // message bodies. conversations_v2 carries only metadata (no turns), so it is not used here.
        var (nodeJson, responsesJson) = ctx.Page is not null
            ? await ReadInPageAsync(ctx.Page, baseConv, ct)
            : await ReadHeadlessAsync(ctx, baseConv, ct);

        var orderedIds = ParseResponseNodeIds(nodeJson);
        if (orderedIds.Count == 0)
            throw new TransportException(Kind, "Grok API: response-node returned no responses (schema may have changed).");

        return new Session(Provider, ParseMessages(responsesJson, orderedIds), DateTimeOffset.UtcNow);
    });

    /// <summary>Preferred path: fetch from inside the logged-in page so the request inherits cookies + the
    /// browser TLS fingerprint and clears Cloudflare/anti-bot (a raw HttpClient is 403'd on grok.com).
    /// The reads are GETs plus the load-responses POST, none of which are anti-bot-gated (verified live).</summary>
    private static async Task<(string NodeJson, string ResponsesJson)> ReadInPageAsync(
        IPage page, string baseConv, CancellationToken ct)
    {
        var nodeJson = await InPageApi.GetAsync(page, $"{baseConv}/response-node", null, "grok", ct);
        var orderedIds = ParseResponseNodeIds(nodeJson);
        var ids = new JsonArray();
        foreach (var id in orderedIds) ids.Add(id);
        var responsesJson = await InPageApi.PostJsonAsync(page, $"{baseConv}/load-responses",
            new JsonObject { ["responseIds"] = ids }.ToJsonString(), null, "grok", ct);
        return (nodeJson, responsesJson);
    }

    /// <summary>Headless fallback (no live browser): raw HttpClient with harvested credentials. Subject to
    /// Cloudflare/anti-bot on grok.com, so the in-page path above is strongly preferred.</summary>
    private static async Task<(string NodeJson, string ResponsesJson)> ReadHeadlessAsync(
        ChatContext ctx, string baseConv, CancellationToken ct)
    {
        if (ctx.Credentials is null)
            throw new TransportException(TransportKind.Api, "Grok API read needs a live page or harvested credentials.");

        using var http = ApiHttp.CreateClient(ctx.Credentials);
        using var nodeReq = new HttpRequestMessage(HttpMethod.Get, $"{baseConv}/response-node");
        nodeReq.Headers.Add("Referer", $"{GrokPayloads.BaseUrl}/");
        var nodeResp = await http.SendAsync(nodeReq, ct);
        await ApiHttp.EnsureUsableAsync(nodeResp, "grok");
        var nodeJson = await nodeResp.Content.ReadAsStringAsync(ct);

        var ids = new JsonArray();
        foreach (var id in ParseResponseNodeIds(nodeJson)) ids.Add(id);
        using var req = new HttpRequestMessage(HttpMethod.Post, $"{baseConv}/load-responses")
        {
            Content = new StringContent(
                new JsonObject { ["responseIds"] = ids }.ToJsonString(), Encoding.UTF8, "application/json")
        };
        req.Headers.Add("Origin", GrokPayloads.BaseUrl);
        req.Headers.Add("Referer", $"{GrokPayloads.BaseUrl}/");
        var resp = await http.SendAsync(req, ct);
        await ApiHttp.EnsureUsableAsync(resp, "grok");
        return (nodeJson, await resp.Content.ReadAsStringAsync(ct));
    }

    /// <summary>Ordered response ids from the response-node tree (conversation order).</summary>
    private static List<string> ParseResponseNodeIds(string json)
    {
        var ids = new List<string>();
        foreach (var n in JsonNode.Parse(json)?["responseNodes"] as JsonArray ?? [])
            if (n?["responseId"]?.GetValue<string>() is { Length: > 0 } id) ids.Add(id);
        return ids;
    }

    /// <summary>Maps load-responses bodies (sender "human"/"ASSISTANT" + message) into the canonical
    /// session, emitted in the response-node order rather than whatever order the server returns.</summary>
    private static IReadOnlyList<Message> ParseMessages(string json, IReadOnlyList<string> order)
    {
        var array = JsonNode.Parse(json)?["responses"] as JsonArray ?? [];
        var byId = new Dictionary<string, JsonNode>();
        foreach (var item in array)
        {
            var id = item?["responseId"]?.GetValue<string>();
            var text = item?["message"]?.GetValue<string>();
            if (string.IsNullOrEmpty(text)) text = ContextMigrate.Core.Export.ChatAssets.Placeholder("grok", item, Role.Assistant);   // image-only reply
            if (item is null || string.IsNullOrEmpty(id) || string.IsNullOrEmpty(text)) continue;
            byId[id] = item;
        }

        // Build a canonical message while preserving the provider's ENTIRE response object verbatim in
        // Raw (tokens, model, createTime, chunks, search results, …) — nothing thinned or truncated.
        static Message Build(JsonNode item, int i)
        {
            var sender = item["sender"]?.GetValue<string>() ?? "";
            var role = string.Equals(sender, "human", StringComparison.OrdinalIgnoreCase) ? Role.User : Role.Assistant;
            var text = item["message"]?.GetValue<string>() is { Length: > 0 } t0 ? t0
                : ContextMigrate.Core.Export.ChatAssets.Placeholder("grok", item, role) ?? "";
            DateTimeOffset? ts = DateTimeOffset.TryParse(item["createTime"]?.GetValue<string>(), out var t) ? t : null;
            return new Message(role, text, i, ts, Metadata: null, Raw: JsonSerializer.SerializeToElement(item));
        }

        var messages = new List<Message>();
        foreach (var id in order)
            if (byId.TryGetValue(id, out var item)) messages.Add(Build(item, messages.Count));

        // Fallback to raw array order if id-matching yielded nothing (schema drift safety net).
        if (messages.Count == 0)
            foreach (var item in array)
            {
                if (item is null || string.IsNullOrEmpty(item["message"]?.GetValue<string>())) continue;
                messages.Add(Build(item, messages.Count));
            }
        return messages;
    }
}
