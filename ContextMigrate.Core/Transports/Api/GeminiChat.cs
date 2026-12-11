using System.Text;
using System.Text.Json;

namespace ContextMigrate.Core.Transports.Api;

/// <summary>
/// Browser-free, multi-turn chat client for Gemini — the send+receive counterpart to the migration-only
/// <see cref="GeminiApiSender"/>. Authenticates with harvested session cookies (no live browser), scrapes
/// the <c>at/bl/f.sid</c> tokens from <c>/app</c>, drives <c>StreamGenerate</c>, parses the model's reply,
/// and chains <c>c_/r_/rc_</c> across turns so it behaves like a real conversation in the Test Chat tab.
/// </summary>
public sealed class GeminiChat : IDisposable
{
    private readonly SessionCredentials _creds;
    private HttpClient? _http;
    private (string At, string Bl, string FSid) _tokens;
    private (string C, string R, string Rc)? _ids;
    private bool _initialized;

    public event EventHandler<string>? OnDebugOutput;
    public event EventHandler<Exception>? OnError;

    /// <summary>When true, the raw StreamGenerate response is emitted to <see cref="OnDebugOutput"/> —
    /// used while reverse-engineering / verifying the reply parser.</summary>
    public bool DumpRawResponse { get; set; }

    public GeminiChat(SessionCredentials creds) => _creds = creds ?? throw new ArgumentNullException(nameof(creds));

    private void Debug(string m) => OnDebugOutput?.Invoke(this, m);

    public async Task<bool> EnsureInitializedAsync(CancellationToken ct = default)
    {
        if (_initialized) return true;
        try
        {
            _http = ApiHttp.CreateClient(_creds);
            using var resp = await _http.GetAsync($"{GeminiPayloads.BaseUrl}/app", ct);
            await ApiHttp.EnsureUsableAsync(resp, "gemini", allowHtml: true);
            var html = await resp.Content.ReadAsStringAsync(ct);

            var at = GeminiPayloads.AtToken().Match(html);
            var bl = GeminiPayloads.BlToken().Match(html);
            var fsid = GeminiPayloads.FSidToken().Match(html);
            if (!at.Success || !bl.Success)
            {
                Debug("[gemini] could not scrape at/bl from /app — credentials may be stale.");
                return false;
            }
            _tokens = (at.Groups[1].Value, bl.Groups[1].Value, fsid.Success ? fsid.Groups[1].Value : "");
            Debug($"[gemini] initialized (bl={_tokens.Bl}, f.sid={_tokens.FSid}).");
            _initialized = true;
            return true;
        }
        catch (Exception ex)
        {
            OnError?.Invoke(this, ex);
            return false;
        }
    }

    public async Task<string> AskAsync(string message, CancellationToken ct = default)
    {
        if (!_initialized && !await EnsureInitializedAsync(ct))
            throw new InvalidOperationException("Gemini chat is not initialized (token scrape failed).");
        ArgumentException.ThrowIfNullOrWhiteSpace(message);

        var body = new StringContent(
            $"f.req={Uri.EscapeDataString(GeminiPayloads.BuildFReq(message, _ids))}&at={Uri.EscapeDataString(_tokens.At)}",
            Encoding.UTF8, "application/x-www-form-urlencoded");

        var reqid = Random.Shared.Next(10000, 99999);
        var url = $"{GeminiPayloads.BaseUrl}{GeminiPayloads.StreamPath}" +
                  $"?bl={Uri.EscapeDataString(_tokens.Bl)}&f.sid={Uri.EscapeDataString(_tokens.FSid)}&hl=en&_reqid={reqid}&rt=c";

        using var req = new HttpRequestMessage(HttpMethod.Post, url) { Content = body };
        req.Headers.Add("Origin", GeminiPayloads.BaseUrl);
        req.Headers.Add("Referer", $"{GeminiPayloads.BaseUrl}/");
        req.Headers.Add("X-Same-Domain", "1");

        var resp = await _http!.SendAsync(req, HttpCompletionOption.ResponseContentRead, ct);
        await ApiHttp.EnsureUsableAsync(resp, "gemini");
        var raw = await resp.Content.ReadAsStringAsync(ct);
        if (DumpRawResponse)
            Debug($"[gemini] RAW RESPONSE ({raw.Length} chars):\n{raw[..Math.Min(raw.Length, 6000)]}");

        var ids = GeminiPayloads.ParseConversationIds(raw);
        if (ids is { } v) _ids = v;

        var reply = GeminiResponse.ExtractReply(raw);
        if (string.IsNullOrEmpty(reply) && ids is null)
            throw new TransportException(TransportKind.Api,
                "Gemini StreamGenerate returned no conversation id and no reply — payload rejected or response shape drifted.");
        return reply ?? "[no reply text parsed]";
    }

    public void Dispose()
    {
        _http?.Dispose();
        _http = null;
    }
}

/// <summary>Parses the model's reply text out of a Gemini <c>StreamGenerate</c> response. The response is
/// an anti-JSON-prefixed sequence of length-delimited chunks; the chat payload rides inside a
/// <c>["wrb.fr", null, "&lt;json-string&gt;"]</c> envelope. Implemented against a live response capture.</summary>
internal static class GeminiResponse
{
    public static string? ExtractReply(string raw)
    {
        // The response streams partial candidates ("PO" → "PONG" → "PONG."); each later chunk supersedes
        // the previous, so keep the LAST non-empty reply found.
        string? last = null;
        foreach (var payload in EnumerateWrbFrPayloads(raw))
        {
            try
            {
                using var doc = JsonDocument.Parse(payload);
                var reply = FindReply(doc.RootElement);
                if (!string.IsNullOrEmpty(reply)) last = reply;
            }
            catch (JsonException) { /* not the chunk we want */ }
        }
        return last;
    }

    // Yields the inner JSON-string payload of each ["wrb.fr", null, "<json>"] envelope in the stream.
    private static IEnumerable<string> EnumerateWrbFrPayloads(string raw)
    {
        foreach (var line in raw.Split('\n'))
        {
            var t = line.Trim();
            if (t.Length < 2 || t[0] != '[') continue;
            JsonDocument? doc = null;
            try { doc = JsonDocument.Parse(t); } catch (JsonException) { }
            if (doc is null) continue;
            using (doc)
            {
                foreach (var env in doc.RootElement.EnumerateArray())
                {
                    if (env.ValueKind == JsonValueKind.Array && env.GetArrayLength() >= 3
                        && env[0].ValueKind == JsonValueKind.String && env[0].GetString() == "wrb.fr"
                        && env[2].ValueKind == JsonValueKind.String)
                    {
                        yield return env[2].GetString()!;
                    }
                }
            }
        }
    }

    // Decoded payload shape (verified live 2026-06-16):
    //   [ null, [c_id, r_id], …, …, [ [ rc_id, [REPLY_TEXT], … ] ], … ]
    // i.e. the candidate reply text is at payload[4][0][1][0]. Metadata-only chunks have payload[2] as an
    // object (title/session blob) and no candidate array, so they return null.
    private static string? FindReply(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Array || root.GetArrayLength() < 5) return null;
        var cands = root[4];
        if (cands.ValueKind != JsonValueKind.Array || cands.GetArrayLength() < 1) return null;
        var first = cands[0];
        if (first.ValueKind != JsonValueKind.Array || first.GetArrayLength() < 2) return null;
        var textArr = first[1];
        if (textArr.ValueKind != JsonValueKind.Array || textArr.GetArrayLength() < 1) return null;
        return textArr[0].ValueKind == JsonValueKind.String ? textArr[0].GetString() : null;
    }
}
