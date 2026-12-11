using Microsoft.Playwright;

namespace ContextMigrate.Core.Transports.Api;

/// <summary>
/// Runs a provider API request from INSIDE a logged-in Playwright page via <c>fetch()</c>, so it inherits
/// the browser's cookies, session, and TLS/JA3 fingerprint. This sails past Cloudflare/anti-bot walls that
/// 403 a raw .NET <see cref="System.Net.Http.HttpClient"/> (claude.ai in particular) while still returning
/// the provider's full JSON. Readers prefer this when a live page is available; the headless HttpClient
/// path remains for credential-only (no-browser) runs.
/// </summary>
internal static class InPageApi
{
    /// <summary>Same-origin GET executed in the page. <paramref name="page"/> must already be on the
    /// provider's origin (e.g. the open source conversation). Non-2xx becomes a <see cref="TransportException"/>
    /// so the resilient reader fails over to DOM scraping.</summary>
    public static async Task<string> GetAsync(
        IPage page, string url, IReadOnlyDictionary<string, string>? headers, string provider, CancellationToken ct = default)
    {
        try
        {
            return await page.EvaluateAsync<string>(
                @"async (a) => {
                    const resp = await fetch(a.url, { method: 'GET', headers: a.headers || {}, credentials: 'include' });
                    const body = await resp.text();
                    if (!resp.ok) throw new Error('HTTP ' + resp.status + ': ' + body.slice(0, 200));
                    return body;
                }",
                new Dictionary<string, object?> { ["url"] = url, ["headers"] = headers });
        }
        catch (Exception ex) when (DomTransportErrors.ShouldFailover(ex))
        {
            throw new TransportException(TransportKind.Api, $"{provider} in-page API GET failed: {ex.Message}", ex);
        }
    }

    /// <summary>Same-origin JSON POST executed in the page. The body is sent as <c>application/json</c>
    /// (plus any <paramref name="headers"/>); the full response text is returned — for a streamed
    /// (SSE) endpoint this resolves once the stream completes, which is exactly the "wait for the turn to
    /// land" semantics the senders want. Non-2xx becomes a <see cref="TransportException"/> (failover).</summary>
    public static async Task<string> PostJsonAsync(
        IPage page, string url, string jsonBody, IReadOnlyDictionary<string, string>? headers, string provider, CancellationToken ct = default)
    {
        try
        {
            return await page.EvaluateAsync<string>(
                @"async (a) => {
                    const h = Object.assign({ 'content-type': 'application/json' }, a.headers || {});
                    const resp = await fetch(a.url, { method: 'POST', headers: h, body: a.body, credentials: 'include' });
                    const body = await resp.text();
                    if (!resp.ok) throw new Error('HTTP ' + resp.status + ': ' + body.slice(0, 200));
                    return body;
                }",
                new Dictionary<string, object?> { ["url"] = url, ["body"] = jsonBody, ["headers"] = headers });
        }
        catch (Exception ex) when (DomTransportErrors.ShouldFailover(ex))
        {
            throw new TransportException(TransportKind.Api, $"{provider} in-page API POST failed: {ex.Message}", ex);
        }
    }
}
