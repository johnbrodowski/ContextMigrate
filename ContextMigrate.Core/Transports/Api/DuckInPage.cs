using System.Text.Json;
using Microsoft.Playwright;

namespace ContextMigrate.Core.Transports.Api;

/// <summary>
/// Sends a duck.ai chat turn from INSIDE a logged-in Playwright page. duck.ai gates <c>/duckchat/v1/chat</c>
/// behind a VQD bot challenge whose <c>client_hashes</c> include a live DOM fingerprint and a bot-detection
/// result — values a headless <see cref="System.Net.Http.HttpClient"/> can only fake as "0", which the
/// server rejects with 418. Running the challenge in the real browser (<c>eval</c> of the challenge JS the
/// site itself serves) produces authentic fingerprints, so the token is accepted. The whole flow — fetch a
/// fresh challenge, solve it, sha256 the raw client values, attach <c>x-fe-version</c>, POST the chat — runs
/// in one <c>page.evaluate</c> so the token never leaves the browser. Verified live (gpt-5-mini, HTTP 200).
/// </summary>
public static class DuckInPage
{
    // One round-trip in the page: solve VQD authentically, then stream the chat. Resolves when the SSE
    // stream completes, returning the assistant's reply text. Args: { model, message, messagesJson }.
    private const string SendJs = @"
async (a) => {
  // 1. Fresh VQD challenge (base64 JS in the x-vqd-hash-1 response header).
  const st = await fetch('/duckchat/v1/status', { headers: { 'x-vqd-accept': '1' }, credentials: 'include' });
  const challenge = st.headers.get('x-vqd-hash-1');
  if (!challenge) throw new Error('no VQD challenge header (status ' + st.status + ')');

  // 2. Solve in the real browser. The challenge is an async IIFE that returns the token object with RAW
  //    client values [userAgent, domFingerprint, botResult] computed from the live DOM/navigator.
  const tok = await eval(atob(challenge));

  // 3. The site sha256-base64s each raw client value before sending; do the same in-browser.
  const sha256b64 = async (s) => {
    const buf = await crypto.subtle.digest('SHA-256', new TextEncoder().encode(String(s)));
    return btoa(String.fromCharCode(...new Uint8Array(buf)));
  };
  tok.client_hashes = await Promise.all(tok.client_hashes.map(sha256b64));

  // 4. The eval result's meta carries v/challenge_id/timestamp/debug; the site adds origin/stack/duration.
  const bundle = [...document.scripts].map(s => s.src).find(s => /entry\.duckai\.[a-f0-9]+\.js/.test(s)) || '';
  tok.meta = tok.meta || {};
  tok.meta.origin = location.origin;
  tok.meta.stack = 'Error\nat l (' + bundle + ':2:1071868)\nat async ' + bundle + ':2:1181289';
  tok.meta.duration = '50';
  const token = btoa(JSON.stringify(tok));

  // 5. x-fe-version is data-version-tag + '-' + data-version-sha from the root <html>.
  const el = document.documentElement;
  const fe = el.getAttribute('data-version-tag') + '-' + el.getAttribute('data-version-sha');
  const signals = btoa(JSON.stringify({ start: Date.now() - 3000, events: [{ name: 'startNewChat_free', delta: 120 }], end: 3000 }));

  // 6. Build the messages array: either a full role-tagged context (messagesJson, with the user turn
  //    last) or a single user turn. Assistant turns use duck.ai's { content:'', parts:[…] } shape.
  const raw = a.messagesJson ? JSON.parse(a.messagesJson) : [{ role: 'user', content: a.message }];
  const messages = raw.map(m => m.role === 'assistant'
    ? { role: 'assistant', content: '', parts: [{ type: 'text', text: m.content || '' }] }
    : { role: 'user', content: m.content || '' });
  const payload = {
    model: a.model,
    metadata: { toolChoice: { NewsSearch: false, VideosSearch: false, LocalSearch: false, WeatherForecast: false } },
    messages: messages,
    canUseTools: true, reasoningEffort: 'low',
    canUseApproxLocation: null, canDelegateImageGeneration: null, canUseWebSearch: null
  };
  // x-ddg-journey-id: a per-conversation id the current bundle attaches to the chat POST (32 hex chars).
  const journeyId = (crypto.randomUUID ? crypto.randomUUID() : '').replace(/-/g, '') || Date.now().toString(16);
  const resp = await fetch('/duckchat/v1/chat', {
    method: 'POST',
    headers: { 'content-type': 'application/json', 'accept': 'text/event-stream',
               'x-vqd-hash-1': token, 'x-fe-version': fe, 'x-fe-signals': signals,
               'x-ddg-journey-id': journeyId },
    body: JSON.stringify(payload), credentials: 'include'
  });
  const body = await resp.text();
  if (!resp.ok) throw new Error('HTTP ' + resp.status + ': ' + body.slice(0, 200));
  // duck.ai streams the reply as SSE: 'data: {""message"":""…""}' chunks until 'data: [DONE]'.
  // Concatenate the message fields into the assistant's full reply text.
  let reply = '';
  for (const ln of body.split('\n')) {
    if (!ln.startsWith('data:')) continue;
    const d = ln.slice(5).trim();
    if (!d || d === '[DONE]' || d[0] !== '{') continue;
    try { const j = JSON.parse(d); if (j.message) reply += j.message; } catch (e) {}
  }
  return reply;
}";

    /// <summary>
    /// Solves the VQD challenge in <paramref name="page"/> and posts a single chat turn carrying
    /// <paramref name="message"/>. <paramref name="page"/> must already be on a duck.ai chat page. Non-2xx
    /// (including the 418 challenge rejection) becomes a <see cref="TransportException"/> so the resilient
    /// sender can fail over.
    /// </summary>
    public static async Task<string> SendAsync(
        IPage page, string model, string message, string provider, CancellationToken ct = default, string? messagesJson = null)
    {
        try
        {
            // The VQD bot-check reads globals the duck.ai bundle sets at runtime (e.g. __DDG_BE_VERSION__),
            // so the script must have executed before we solve — wait for the load event and that global.
            await page.WaitForLoadStateAsync(LoadState.Load);
            await page.WaitForFunctionAsync("() => !!window.__DDG_BE_VERSION__", null,
                new PageWaitForFunctionOptions { Timeout = 30_000 });

            // Returns the assistant's reply text (parsed from the SSE stream inside the page).
            return await page.EvaluateAsync<string>(
                SendJs,
                new Dictionary<string, object?> { ["model"] = model, ["message"] = message, ["messagesJson"] = messagesJson });
        }
        catch (Exception ex) when (DomTransportErrors.ShouldFailover(ex))
        {
            throw new TransportException(TransportKind.Api, $"{provider} in-page chat failed: {ex.Message}", ex);
        }
    }
}
