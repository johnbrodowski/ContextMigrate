using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace ContextMigrate.Core.Transports.Api;

/// <summary>
/// Builders/parsers for Gemini's <c>StreamGenerate</c> internal API (positional <c>f.req</c> arrays),
/// reconstructed from this session's HAR. The append shape (with <c>c_/r_/rc_</c> IDs) was captured
/// directly; the new-conversation shape uses empty IDs. The positional format is sensitive, but the
/// short form below was VERIFIED LIVE on 2026-06-16 against a free consumer account (a fresh-capture
/// HAR replay via <c>--gemini-har-ask</c>): the server minted conversation ids and accepted the turn.
/// Pure (no I/O) for testing.
/// </summary>
internal static partial class GeminiPayloads
{
    public const string BaseUrl = "https://gemini.google.com";
    public const string StreamPath = "/_/BardChatUi/data/assistant.lamda.BardFrontendService/StreamGenerate";

    /// <summary>
    /// Inner <c>f.req</c> array. <paramref name="ids"/> = (c_, r_, rc_); null = new chat.
    /// <para>
    /// Shapes verified against this session's captured StreamGenerate traffic: the message array is
    /// <c>[text,0,null,null,null,null,0]</c>, element 1 is <c>["en"]</c>, and element 2 is the
    /// <b>10-slot</b> conversation array <c>[c_,r_,rc_,null,null,null,null,null,null,""]</c> (empty
    /// strings for a new chat). The live web client appends a ~2400-char server-minted blob token plus
    /// ~78 more positional fields; that blob is opaque (issued by Google, not reproducible offline).
    /// VERIFIED LIVE 2026-06-16 (free account): omitting all of it and sending only this 3-element short
    /// form is accepted — the server mints conversation ids and processes the turn.
    /// </para>
    /// </summary>
    public static string BuildFReq(string message, (string C, string R, string Rc)? ids)
    {
        var convo = ids is { } v
            ? new JsonArray(v.C, v.R, v.Rc, null, null, null, null, null, null, "")
            : new JsonArray("", "", "", null, null, null, null, null, null, "");

        var inner = new JsonArray
        {
            new JsonArray(message, 0, null, null, null, null, 0),
            new JsonArray("en"),
            convo
        };

        // f.req is [null, "<inner-as-json-string>"]
        var outer = new JsonArray(null, inner.ToJsonString());
        return outer.ToJsonString();
    }

    /// <summary>Extracts (c_, r_, rc_) from a StreamGenerate response so the next turn can chain onto it.</summary>
    public static (string C, string R, string Rc)? ParseConversationIds(string responseBody)
    {
        // Response is anti-JSON-prefixed chunked frames; the conversation IDs appear as "c_…","r_…","rc_…".
        var c = CId().Match(responseBody);
        var r = RId().Match(responseBody);
        var rc = RcId().Match(responseBody);
        if (c.Success && r.Success && rc.Success)
            return (c.Value, r.Value, rc.Value);
        return null;
    }

    // Lookbehind so c_/r_ don't match inside rc_ (the response lists c_…,r_… before rc_…).
    [GeneratedRegex(@"(?<![a-z])c_[0-9a-f]{16}")] private static partial Regex CId();
    [GeneratedRegex(@"(?<![a-z])r_[0-9a-f]{16}")] private static partial Regex RId();
    [GeneratedRegex(@"(?<![a-z])rc_[0-9a-f]{16}")] private static partial Regex RcId();

    // Tokens scraped from the /app HTML for a browser-free request.
    [GeneratedRegex("\"SNlM0e\":\"(.*?)\"")] public static partial Regex AtToken();
    [GeneratedRegex("\"cfb2h\":\"(.*?)\"")] public static partial Regex BlToken();
    [GeneratedRegex("\"FdrFJe\":\"(.*?)\"")] public static partial Regex FSidToken();
}

/// <summary>Browser-free sender for Gemini: scrapes the page tokens with harvested cookies, then drives
/// <c>StreamGenerate</c> into a new chat. Most fragile of the API transports — DOM is its fallback.</summary>
public sealed class GeminiApiSender : IChatSender
{
    public TransportKind Kind => TransportKind.Api;
    public string Provider => "gemini";
    public bool CanServe(ChatContext ctx) => ctx.Credentials?.IsUsable(TimeSpan.FromDays(14)) == true;

    public Task SendAsync(ChatContext ctx, OutgoingChat chat, CancellationToken ct = default)
        => ApiHttp.GuardAsync(Provider, ct, async () =>
    {
        if (ctx.Credentials is null)
            throw new TransportException(Kind, "Gemini API send needs harvested credentials.");
        if (chat.Messages.Count == 0) return;

        using var http = ApiHttp.CreateClient(ctx.Credentials);
        var (at, bl, fsid) = await ScrapeTokensAsync(http, ctx.Credentials, ct);

        // One StreamGenerate into a new chat (empty c_/r_/rc_) carrying the combined summary block.
        var body = new StringContent(
            $"f.req={Uri.EscapeDataString(GeminiPayloads.BuildFReq(ApiHttp.Combine(chat, ctx, Provider), ids: null))}&at={Uri.EscapeDataString(at)}",
            Encoding.UTF8, "application/x-www-form-urlencoded");

        var reqid = Random.Shared.Next(10000, 99999);
        var url = $"{GeminiPayloads.BaseUrl}{GeminiPayloads.StreamPath}?bl={Uri.EscapeDataString(bl)}&f.sid={Uri.EscapeDataString(fsid)}&hl=en&_reqid={reqid}&rt=c";
        using var req = new HttpRequestMessage(HttpMethod.Post, url) { Content = body };
        req.Headers.Add("Origin", GeminiPayloads.BaseUrl);          // boq endpoints validate Origin
        req.Headers.Add("Referer", $"{GeminiPayloads.BaseUrl}/");
        req.Headers.Add("X-Same-Domain", "1");                      // boq endpoints require this; cookie-only auth (no SAPISIDHASH) per HAR
        var resp = await http.SendAsync(req, HttpCompletionOption.ResponseContentRead, ct);
        await ApiHttp.EnsureUsableAsync(resp, Provider);
        // StreamGenerate answers 200 even when it rejects the payload; the turn only landed if the
        // response carries conversation ids. Treat their absence as a failure so it fails over to DOM
        // rather than silently reporting success with nothing in Gemini.
        var body2 = await resp.Content.ReadAsStringAsync(ct);
        if (GeminiPayloads.ParseConversationIds(body2) is null)
            throw new TransportException(Kind,
                "Gemini API: 200 but no conversation id in the response — the payload was rejected (the positional f.req shape may have drifted).");
    });

    /// <summary>Loads the /app HTML with the harvested cookies and scrapes the at/bl/f.sid tokens.</summary>
    private async Task<(string At, string Bl, string FSid)> ScrapeTokensAsync(
        HttpClient http, SessionCredentials creds, CancellationToken ct)
    {
        // Prefer harvested tokens (if the credential store scraped them); else fetch the page now.
        if (creds.Tokens is { } t && t.TryGetValue("at", out var ha) && t.TryGetValue("bl", out var hb) && t.TryGetValue("fsid", out var hf))
            return (ha, hb, hf);

        using var resp = await http.GetAsync($"{GeminiPayloads.BaseUrl}/app", ct);
        await ApiHttp.EnsureUsableAsync(resp, Provider, allowHtml: true); // /app is always HTML; auth is judged by token-scrape below
        var html = await resp.Content.ReadAsStringAsync(ct);

        var at = GeminiPayloads.AtToken().Match(html);
        var bl = GeminiPayloads.BlToken().Match(html);
        var fsid = GeminiPayloads.FSidToken().Match(html);
        if (!at.Success || !bl.Success)
            throw new TransportException(Kind, "Gemini API: could not scrape at/bl tokens from /app (credentials may be stale).");

        return (at.Groups[1].Value, bl.Groups[1].Value, fsid.Success ? fsid.Groups[1].Value : "");
    }
}
