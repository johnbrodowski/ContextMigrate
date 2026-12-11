using System.Net;
using System.Runtime.CompilerServices;

namespace ContextMigrate.Core.Transports.Api;

/// <summary>
/// Shared plumbing for the standalone (browser-free) API transports: builds an <see cref="HttpClient"/>
/// seeded with the cookies + User-Agent harvested from a logged-in session, reads Server-Sent-Events,
/// and maps HTTP failures to <see cref="TransportException"/> so the resilient wrapper can fail over to
/// the DOM transport.
/// </summary>
internal static class ApiHttp
{
    /// <summary>Builds an <see cref="HttpClient"/> that presents the harvested session — same cookies,
    /// same User-Agent (so Cloudflare <c>cf_clearance</c> stays valid) — with browser-like headers.</summary>
    public static HttpClient CreateClient(SessionCredentials creds)
    {
        var jar = new CookieContainer();
        foreach (var c in creds.Cookies)
        {
            // Cookie values MUST be sent verbatim — auth cookies (Google SAPISID/APISID, Cloudflare
            // cf_clearance, etc.) routinely contain '/', '=', ':'. Percent-encoding them invalidates the
            // session. Send raw; only if the value has a truly reserved delimiter (',', ';') do we quote
            // it so it still survives, and only skip a cookie that cannot be represented at all.
            var path = string.IsNullOrEmpty(c.Path) ? "/" : c.Path;
            try { jar.Add(new Cookie(c.Name, c.Value, path, c.Domain)); }
            catch
            {
                try { jar.Add(new Cookie(c.Name, "\"" + c.Value + "\"", path, c.Domain)); }
                catch { /* genuinely unusable cookie — skip rather than fail the whole client */ }
            }
        }

        var handler = new HttpClientHandler
        {
            CookieContainer = jar,
            UseCookies = true,
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate | DecompressionMethods.Brotli,
            AllowAutoRedirect = true
        };

        var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(120) };
        var ua = string.IsNullOrWhiteSpace(creds.UserAgent)
            ? "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36"
            : creds.UserAgent;
        client.DefaultRequestHeaders.Add("User-Agent", ua);
        client.DefaultRequestHeaders.Add("Accept-Language", "en-US,en;q=0.9");
        return client;
    }

    /// <summary>Throws a <see cref="TransportException"/> if the response is an auth/anti-bot/transport
    /// failure (401/403/418/429/5xx, or an HTML challenge body) — the signal to fail over to DOM.
    /// <para>Pass <paramref name="allowHtml"/> = true when the endpoint legitimately returns HTML (e.g.
    /// fetching the app page to scrape tokens); auth is then judged by the caller (token present or not),
    /// not by content-type, so an authenticated HTML page is not mistaken for a login wall.</para></summary>
    public static async Task EnsureUsableAsync(HttpResponseMessage resp, string provider, bool allowHtml = false)
    {
        if (resp.IsSuccessStatusCode)
        {
            // A Cloudflare/login HTML page returned with 200 is still a failure for a JSON endpoint.
            var ctype = resp.Content.Headers.ContentType?.MediaType ?? "";
            if (!allowHtml && ctype.Contains("text/html", StringComparison.OrdinalIgnoreCase))
                throw new TransportException(TransportKind.Api,
                    $"{provider} API returned an HTML page (likely a login/Cloudflare wall) — credentials may be stale.");
            return;
        }

        var code = (int)resp.StatusCode;
        var body = await SafeReadAsync(resp);
        throw new TransportException(TransportKind.Api,
            $"{provider} API HTTP {code} {resp.StatusCode}. {Trim(body)}");
    }

    /// <summary>Reads an SSE stream as a sequence of decoded <c>data:</c> payloads (skips comments/[DONE]).</summary>
    public static async IAsyncEnumerable<string> ReadSseAsync(
        HttpResponseMessage resp, [EnumeratorCancellation] CancellationToken ct = default)
    {
        await using var stream = await resp.Content.ReadAsStreamAsync(ct);
        using var reader = new StreamReader(stream);
        string? line;
        while ((line = await reader.ReadLineAsync(ct)) is not null)
        {
            if (!line.StartsWith("data:", StringComparison.Ordinal)) continue;
            var data = line[5..].Trim();
            if (data.Length == 0 || data == "[DONE]") continue;
            yield return data;
        }
    }

    /// <summary>Reads a response body as a sequence of non-empty lines (for newline-delimited JSON
    /// streams, e.g. Grok).</summary>
    public static async IAsyncEnumerable<string> ReadLinesAsync(
        HttpResponseMessage resp, [EnumeratorCancellation] CancellationToken ct = default)
    {
        await using var stream = await resp.Content.ReadAsStreamAsync(ct);
        using var reader = new StreamReader(stream);
        string? line;
        while ((line = await reader.ReadLineAsync(ct)) is not null)
        {
            if (line.Length > 0) yield return line;
        }
    }

    /// <summary>Runs an API operation, converting any unexpected failure (network, JSON, etc.) into a
    /// <see cref="TransportException"/> so the resilient wrapper fails over to DOM. Cancellation and
    /// already-classified transport failures propagate unchanged.</summary>
    public static async Task<T> GuardAsync<T>(string provider, CancellationToken ct, Func<Task<T>> body)
    {
        try { return await body(); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; } // genuine user cancel
        catch (TransportException) { throw; }
        // Anything else — network error, HTTP timeout, JSON parse — is failover-worthy.
        catch (Exception ex) { throw new TransportException(TransportKind.Api, $"{provider} API failed: {ex.Message}", ex); }
    }

    public static Task GuardAsync(string provider, CancellationToken ct, Func<Task> body)
        => GuardAsync(provider, ct, async () => { await body(); return true; });

    /// <summary>Joins an <see cref="OutgoingChat"/>'s messages into a single user turn — the API
    /// transports deliver the summary as one message rather than chaining multi-turn over the wire.</summary>
    public static string Combine(OutgoingChat chat) => string.Join("\n\n", chat.Messages);

    /// <summary>As <see cref="Combine(OutgoingChat)"/>, but also echoes the exact outgoing text to the
    /// context's debug sink (if one is set) so the message each provider is being sent is visible in the
    /// app log. Use this from the senders' send paths; the no-context overload remains for callers with
    /// nothing to log to.</summary>
    public static string Combine(OutgoingChat chat, ChatContext ctx, string provider)
    {
        var msg = Combine(chat);
        ctx.Diagnostic?.Invoke($"[{provider}] sending {chat.Messages.Count} message(s) ({msg.Length} chars):\n{msg}");
        return msg;
    }

    private static async Task<string> SafeReadAsync(HttpResponseMessage resp)
    {
        try { return await resp.Content.ReadAsStringAsync(); }
        catch { return ""; }
    }

    private static string Trim(string s) => s.Length <= 300 ? s : s[..300] + "…";
}
