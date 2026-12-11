using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ContextMigrate.Core.Models;


namespace ContextMigrate.Core.Transports.Api;

/// <summary>
/// Builders for Claude's internal API. Endpoint shapes from this session's HAR
/// (<c>/api/organizations/{org}/chat_conversations…</c>); the completion body is reconstructed from the
/// standard claude.ai web payload — VERIFY LIVE. Pure (no I/O) for testing.
/// </summary>
internal static class ClaudePayloads
{
    public const string BaseUrl = "https://claude.ai";
    public const string RootParentMessageUuid = "00000000-0000-4000-8000-000000000000";

    public static string NewConversation(string conversationUuid) =>
        new JsonObject { ["uuid"] = conversationUuid, ["name"] = "" }.ToJsonString();

    public static string Completion(string prompt, string timezone = "America/New_York") =>
        new JsonObject
        {
            ["prompt"] = prompt,
            ["parent_message_uuid"] = RootParentMessageUuid,
            ["timezone"] = timezone,
            ["attachments"] = new JsonArray(),
            ["files"] = new JsonArray(),
            ["sync_sources"] = new JsonArray(),
            ["rendering_mode"] = "messages"
        }.ToJsonString();
}

/// <summary>Browser-free sender for Claude: resolves the org, creates a conversation, posts one
/// completion carrying the combined summary block. DOM is its fallback.</summary>
public sealed class ClaudeApiSender : IChatSender
{
    public TransportKind Kind => TransportKind.Api;
    public string Provider => "claude";

    // Can serve with either a live page (in-page fetch — preferred, clears Cloudflare) or harvested creds.
    public bool CanServe(ChatContext ctx) =>
        ctx.Page is not null || ctx.Credentials?.IsUsable(TimeSpan.FromDays(14)) == true;

    public Task SendAsync(ChatContext ctx, OutgoingChat chat, CancellationToken ct = default)
        => ApiHttp.GuardAsync(Provider, ct, async () =>
    {
        if (chat.Messages.Count == 0) return;
        var message = ApiHttp.Combine(chat, ctx, Provider);
        var headers = new Dictionary<string, string> { ["anthropic-client-platform"] = "web_claude_ai" };
        var conversationUuid = Guid.NewGuid().ToString();

        // Preferred: drive the API from inside the logged-in page (clears Cloudflare's anti-bot wall).
        if (ctx.Page is not null)
        {
            var org = ClaudeApi.ParseOrgUuid(
                await InPageApi.GetAsync(ctx.Page, $"{ClaudePayloads.BaseUrl}/api/organizations", headers, Provider, ct));
            // 1) Create the conversation.
            await InPageApi.PostJsonAsync(ctx.Page,
                $"{ClaudePayloads.BaseUrl}/api/organizations/{org}/chat_conversations",
                ClaudePayloads.NewConversation(conversationUuid), headers, Provider, ct);
            // 2) One completion carrying the combined summary block (SSE; the POST resolves when it ends).
            var sseHeaders = new Dictionary<string, string>(headers) { ["accept"] = "text/event-stream" };
            await InPageApi.PostJsonAsync(ctx.Page,
                $"{ClaudePayloads.BaseUrl}/api/organizations/{org}/chat_conversations/{conversationUuid}/completion",
                ClaudePayloads.Completion(message), sseHeaders, Provider, ct);
            return;
        }

        // Headless fallback: raw HttpClient with harvested credentials (no live browser available).
        if (ctx.Credentials is null)
            throw new TransportException(Kind, "Claude API send needs a live page or harvested credentials.");
        using var http = ApiHttp.CreateClient(ctx.Credentials);
        http.DefaultRequestHeaders.Add("anthropic-client-platform", "web_claude_ai");

        var orgId = await ClaudeApi.ResolveOrgAsync(http, ctx.Credentials, ct);
        await PostJsonAsync(http,
            $"{ClaudePayloads.BaseUrl}/api/organizations/{orgId}/chat_conversations",
            ClaudePayloads.NewConversation(conversationUuid), ct);
        var resp = await PostJsonAsync(http,
            $"{ClaudePayloads.BaseUrl}/api/organizations/{orgId}/chat_conversations/{conversationUuid}/completion",
            ClaudePayloads.Completion(message), ct, stream: true);
        await foreach (var _ in ApiHttp.ReadSseAsync(resp, ct)) { /* drain to completion */ }
    });

    private async Task<HttpResponseMessage> PostJsonAsync(
        HttpClient http, string url, string json, CancellationToken ct, bool stream = false)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        };
        req.Headers.Add("Accept", stream ? "text/event-stream" : "*/*");
        req.Headers.Add("Origin", ClaudePayloads.BaseUrl);
        req.Headers.Add("Referer", $"{ClaudePayloads.BaseUrl}/");
        var resp = await http.SendAsync(req,
            stream ? HttpCompletionOption.ResponseHeadersRead : HttpCompletionOption.ResponseContentRead, ct);
        await ApiHttp.EnsureUsableAsync(resp, Provider);
        return resp;
    }
}

/// <summary>Shared Claude API helpers.</summary>
internal static class ClaudeApi
{
    /// <summary>Org uuid from harvested tokens if present, else the first org from /api/organizations.</summary>
    public static async Task<string> ResolveOrgAsync(HttpClient http, SessionCredentials creds, CancellationToken ct)
    {
        if (creds.Tokens is { } t && t.TryGetValue("org", out var orgFromCreds) && !string.IsNullOrEmpty(orgFromCreds))
            return orgFromCreds;

        using var resp = await http.GetAsync($"{ClaudePayloads.BaseUrl}/api/organizations", ct);
        await ApiHttp.EnsureUsableAsync(resp, "claude");
        return ParseOrgUuid(await resp.Content.ReadAsStringAsync(ct));
    }

    /// <summary>Picks the org uuid from an /api/organizations body. Prefers an org whose capabilities
    /// include "chat" — the first org is often an API/console-only org that cannot create chat
    /// conversations (verified: chat orgs carry capabilities:["chat",…]).</summary>
    public static string ParseOrgUuid(string json)
    {
        var orgs = JsonNode.Parse(json) as JsonArray
            ?? throw new TransportException(TransportKind.Api, "Claude API: /api/organizations did not return a list.");

        static bool CanChat(JsonNode? o) =>
            o?["capabilities"] is JsonArray caps &&
            caps.Any(c => string.Equals(c?.GetValue<string>(), "chat", StringComparison.OrdinalIgnoreCase));

        var uuid = (orgs.FirstOrDefault(CanChat) ?? orgs.FirstOrDefault())?["uuid"]?.GetValue<string>();
        return uuid ?? throw new TransportException(TransportKind.Api, "Claude API: could not resolve an organization uuid.");
    }
}

/// <summary>
/// Reads a Claude source conversation (by id) over the internal API into the canonical
/// <see cref="Session"/>. Serves only when a conversation id and credentials are present, else DOM
/// reads the open page. Response shape reconstructed from the claude.ai web API — VERIFY LIVE.
/// </summary>
public sealed class ClaudeApiReader : IChatReader
{
    public TransportKind Kind => TransportKind.Api;
    public string Provider => "claude";

    // Can serve with either a live page (in-page fetch — preferred, sails past Cloudflare) or harvested
    // credentials (headless HttpClient fallback). A conversation id is always required.
    public bool CanServe(ChatContext ctx) =>
        !string.IsNullOrEmpty(ctx.ConversationId)
        && (ctx.Page is not null || ctx.Credentials?.IsUsable(TimeSpan.FromDays(14)) == true);

    private const string ConvQuery = "?tree=True&rendering_mode=messages&render_all_tools=true&consistency=strong";

    public Task<Session> ReadAsync(ChatContext ctx, CancellationToken ct = default)
        => ApiHttp.GuardAsync(Provider, ct, async () =>
    {
        if (string.IsNullOrEmpty(ctx.ConversationId))
            throw new TransportException(Kind, "Claude API read needs a conversation id.");

        var headers = new Dictionary<string, string> { ["anthropic-client-platform"] = "web_claude_ai" };

        // Preferred: fetch from inside the logged-in page (inherits cookies + TLS fingerprint, so
        // Cloudflare's anti-bot wall — which 403s a raw HttpClient on claude.ai — lets it through).
        if (ctx.Page is not null)
        {
            var orgsJson = await InPageApi.GetAsync(ctx.Page, $"{ClaudePayloads.BaseUrl}/api/organizations", headers, Provider, ct);
            var org = ClaudeApi.ParseOrgUuid(orgsJson);
            var convJson = await InPageApi.GetAsync(ctx.Page,
                $"{ClaudePayloads.BaseUrl}/api/organizations/{org}/chat_conversations/{ctx.ConversationId}{ConvQuery}", headers, Provider, ct);
            return new Session(Provider, ParseMessages(convJson), DateTimeOffset.UtcNow);
        }

        // Headless fallback: raw HttpClient with harvested credentials (no live browser available).
        if (ctx.Credentials is null)
            throw new TransportException(Kind, "Claude API read needs a live page or harvested credentials.");
        using var http = ApiHttp.CreateClient(ctx.Credentials);
        http.DefaultRequestHeaders.Add("anthropic-client-platform", "web_claude_ai");
        var orgId = await ClaudeApi.ResolveOrgAsync(http, ctx.Credentials, ct);

        using var resp = await http.GetAsync(
            $"{ClaudePayloads.BaseUrl}/api/organizations/{orgId}/chat_conversations/{ctx.ConversationId}{ConvQuery}", ct);
        await ApiHttp.EnsureUsableAsync(resp, Provider);
        return new Session(Provider, ParseMessages(await resp.Content.ReadAsStringAsync(ct)), DateTimeOffset.UtcNow);
    });

    internal static IReadOnlyList<Message> ParseMessages(string json)
    {
        var messages = new List<Message>();
        var index = 0;
        foreach (var m in JsonNode.Parse(json)?["chat_messages"] as JsonArray ?? [])
        {
            var sender = m?["sender"]?.GetValue<string>();
            var role = string.Equals(sender, "human", StringComparison.OrdinalIgnoreCase) ? Role.User : Role.Assistant;
            var text = ExtractText(m);
            if (string.IsNullOrEmpty(text)) text = ContextMigrate.Core.Export.ChatAssets.Placeholder("claude", m, role) ?? "";   // file-only turn
            if (m is null || string.IsNullOrEmpty(text)) continue;
            DateTimeOffset? ts = DateTimeOffset.TryParse(m["created_at"]?.GetValue<string>(), out var t) ? t : null;
            // Preserve Claude's entire message object verbatim (uuid, created_at, content blocks, …).
            messages.Add(new Message(role, text, index++, ts, Metadata: null, Raw: JsonSerializer.SerializeToElement(m)));
        }
        return messages;
    }

    /// <summary>Claude messages carry text either as a top-level "text" or in a "content" block array.</summary>
    private static string? ExtractText(JsonNode? message)
    {
        var top = message?["text"]?.GetValue<string>();
        if (!string.IsNullOrEmpty(top)) return top;

        if (message?["content"] is JsonArray blocks)
        {
            // Only "text" blocks are the conversation prose; skip thinking/tool_use/tool_result blocks.
            var sb = new StringBuilder();
            foreach (var b in blocks)
            {
                if (!string.Equals(b?["type"]?.GetValue<string>(), "text", StringComparison.OrdinalIgnoreCase))
                    continue;
                if (b?["text"]?.GetValue<string>() is { Length: > 0 } t) sb.Append(t);
            }
            return sb.Length > 0 ? sb.ToString() : null;
        }
        return null;
    }
}
