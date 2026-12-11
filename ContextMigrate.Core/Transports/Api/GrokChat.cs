using ContextMigrate.Core.Adapters;
using ContextMigrate.Core.Browser;
using ContextMigrate.Core.Models;
using Microsoft.Playwright;

namespace ContextMigrate.Core.Transports.Api;

/// <summary>
/// Multi-turn Grok chat for the Test Chat tab. Unlike the duck.ai / Gemini chat clients, this one is NOT
/// browser-free: Grok gates its chat-generation endpoints behind a per-request, client-signed
/// <c>x-statsig-id</c> that only grok.com's own JS can produce (a direct API POST gets HTTP 403
/// "Request rejected by anti-bot rules" — see <see cref="GrokApiReader"/>). So we send through grok's own
/// composer in a live, logged-in page (the page mints the statsig), then read the reply back over the
/// in-page API (<c>response-node</c> + <c>load-responses</c>, which are NOT anti-bot-gated).
/// <para>The page comes from a persistent Chrome profile keyed by session name (<c>grok-{session}</c>), the
/// same profile the "Log in &amp; save session" button logs into — so a connect reuses that login. The
/// browser runs <b>headless</b> when the profile is already logged in (no visible window to manage or
/// accidentally close); it only opens a visible window when an interactive sign-in is actually needed.</para>
/// </summary>
public sealed class GrokChat : IDisposable
{
    private readonly string _profileName;
    private readonly GrokAdapter _adapter = new();
    private BrowserSession? _session;
    private IPage? _page;
    private string? _conversationId;
    private bool _initialized;

    public event EventHandler<string>? OnDebugOutput;
    public event EventHandler<Exception>? OnError;

    /// <param name="sessionName">Chat session name; maps to the persistent Chrome profile
    /// <c>grok-{sessionName}</c> that holds the login.</param>
    public GrokChat(string sessionName)
        => _profileName = $"grok-{(string.IsNullOrWhiteSpace(sessionName) ? "default" : sessionName.Trim())}";

    private void Debug(string m) => OnDebugOutput?.Invoke(this, m);

    /// <summary>Launches the profile's Chrome (CDP), opens grok.com, and waits until the session is
    /// authenticated (an in-page <c>/rest/user-settings</c> returns 200 while on grok.com). Returns false
    /// if login isn't completed in time.</summary>
    public async Task<bool> EnsureInitializedAsync(CancellationToken ct = default)
    {
        if (_initialized) return true;
        try
        {
            // Prefer headless: when the profile is already logged in there's no window to manage — and
            // nothing to accidentally close, which would otherwise kill the only thing that can send. A
            // logged-in profile authenticates within a few seconds, so this fails fast when login is needed.
            if (await TryConnectAsync(headless: true, maxTicks: 6, ct)) return true;

            // No headless session → a login is required. Reopen visibly for interactive sign-in; the
            // persistent profile then holds the login, so subsequent connects go back to headless.
            Debug("[grok] no logged-in session headless — opening a visible window to sign in…");
            await DisposeSessionAsync();
            if (!await TryConnectAsync(headless: false, maxTicks: 80, ct)) return false;
            return await MoveToBackgroundAsync(ct);
        }
        catch (Exception ex)
        {
            OnError?.Invoke(this, ex);
            return false;
        }
    }

    /// <summary>After an interactive sign-in, hands the login to a headless browser so the visible window can be
    /// closed. If the site rejects the headless browser, reopens the visible window (still signed in) and keeps it.</summary>
    private async Task<bool> MoveToBackgroundAsync(CancellationToken ct)
    {
        await _session!.CaptureHandoffAsync(_page!, _profileName);
        Debug("[grok] signed in — moving to a background browser; you can close the sign-in window.");
        await DisposeSessionAsync();
        if (await TryConnectAsync(headless: true, maxTicks: 6, ct)) return true;

        Debug("[grok] this site did not accept the background browser — reopening the window; keep it open while you chat.");
        await DisposeSessionAsync();
        return await TryConnectAsync(headless: false, maxTicks: 80, ct);
    }

    /// <summary>Launches the profile's Chrome (CDP), opens grok.com, and polls for an authenticated session.
    /// Returns true once <c>/rest/user-settings</c> returns 200 while on grok.com.</summary>
    private async Task<bool> TryConnectAsync(bool headless, int maxTicks, CancellationToken ct)
    {
        // Carry over a login captured earlier this run (session cookies don't survive a Chrome restart).
        var handoff = BrowserSession.GetHandoff(_profileName);
        _session = await BrowserSession.LaunchAsync(BrowserEngine.Chrome, _profileName, headless: headless,
            userAgent: headless ? handoff?.UserAgent : null);
        if (handoff is not null) await _session.ApplyHandoffAsync(handoff);
        _page = await _session.GetOrOpenPageAsync(_adapter.Selectors.UrlMatch, _adapter.Selectors.HomeUrl);
        if (!headless) { try { await _page.BringToFrontAsync(); } catch { /* visible-only nicety */ } }
        Debug($"[grok] opened grok.com ({(headless ? "headless" : "visible")}) — checking session…");

        for (var i = 0; i < maxTicks && !ct.IsCancellationRequested; i++)
        {
            if (await IsAuthenticatedAsync(ct)) { _initialized = true; Debug($"[grok] authenticated ({(headless ? "headless" : "visible")})."); return true; }
            await Task.Delay(3000, ct);
        }
        return false;
    }

    // A 200 from /rest/user-settings while on grok.com means logged in (logged-out returns 401/400, and a
    // relative fetch mid-OAuth would be off grok.com). Guarded against navigation tear-downs.
    private async Task<bool> IsAuthenticatedAsync(CancellationToken ct)
    {
        try
        {
            if (_page is null || !_page.Url.Contains("grok.com", StringComparison.OrdinalIgnoreCase)) return false;
            var status = await _page.EvaluateAsync<int>(
                "async () => (await fetch('/rest/user-settings', { credentials: 'include' })).status");
            return status == 200;
        }
        catch { return false; }
    }

    /// <summary>Sends <paramref name="message"/> through the composer and returns Grok's reply. Multi-turn:
    /// after the first send the conversation persists in the page and later turns append to it.</summary>
    public async Task<string> AskAsync(string message, CancellationToken ct = default)
    {
        if (!_initialized && !await EnsureInitializedAsync(ct))
            throw new InvalidOperationException("Grok chat is not initialized (not logged in).");
        ArgumentException.ThrowIfNullOrWhiteSpace(message);
        var page = _page ?? throw new InvalidOperationException("Grok chat has no live page.");

        var beforeCount = _conversationId is null ? 0 : (await ReadMessagesAsync(page, _conversationId, ct)).Count;

        // Send through grok's own composer (fill the ProseMirror contenteditable + Enter). Grok's client
        // attaches the statsig the anti-bot wall requires — which a direct API POST cannot.
        await _adapter.InjectMessageAsync(page, new Message(Role.User, message, beforeCount));

        // First turn creates the conversation; its id appears in the URL (grok.com/c/{id}).
        _conversationId ??= await WaitForConversationIdAsync(page, ct);
        if (_conversationId is null)
            throw new TransportException(TransportKind.Api, "Grok: no conversation id appeared after sending (composer may not have submitted).");

        var reply = await WaitForReplyAsync(page, _conversationId, beforeCount, ct);
        return reply ?? "[no reply text parsed]";
    }

    private async Task<string?> WaitForConversationIdAsync(IPage page, CancellationToken ct)
    {
        for (var i = 0; i < 30 && !ct.IsCancellationRequested; i++)
        {
            if (_adapter.ExtractConversationId(page.Url) is { Length: > 0 } id) return id;
            await Task.Delay(1000, ct);
        }
        return _adapter.ExtractConversationId(page.Url);
    }

    // Polls the in-page reader until a new assistant turn has arrived and its text stops changing (grok
    // streams the reply), so we return the complete message rather than a partial one.
    private async Task<string?> WaitForReplyAsync(IPage page, string convId, int beforeCount, CancellationToken ct)
    {
        string? lastText = null;
        var stableHits = 0;
        for (var i = 0; i < 90 && !ct.IsCancellationRequested; i++)
        {
            await Task.Delay(2000, ct);
            IReadOnlyList<Message> messages;
            try { messages = await ReadMessagesAsync(page, convId, ct); }
            catch { continue; /* response-node briefly empty/404 right after send */ }

            var last = messages.Count > 0 ? messages[^1] : null;
            if (messages.Count <= beforeCount || last is null || last.Role != Role.Assistant || last.Content.Length == 0)
                continue;

            if (last.Content == lastText) { if (++stableHits >= 2) return last.Content; }
            else { lastText = last.Content; stableHits = 0; }
        }
        return lastText; // best effort if it never fully settled
    }

    private async Task<IReadOnlyList<Message>> ReadMessagesAsync(IPage page, string convId, CancellationToken ct)
    {
        var ctx = new ChatContext { Page = page, ConversationId = convId };
        var session = await new GrokApiReader().ReadAsync(ctx, ct);
        return session.Messages;
    }

    // Tears down the live browser (awaitable) and releases the profile lock — used before relaunching the
    // same profile in a different mode (headless → visible for login).
    private async Task DisposeSessionAsync()
    {
        var s = _session;
        _session = null;
        _page = null;
        _initialized = false;
        if (s is not null) { try { await s.DisposeAsync(); } catch { /* best effort */ } }
    }

    /// <summary>Closes the browser and waits for it (use on app exit).</summary>
    public Task CloseAsync() => DisposeSessionAsync();

    public void Dispose()
    {
        var s = _session;
        _session = null;
        _page = null;
        _initialized = false;
        // BrowserSession is IAsyncDisposable; the chat tab disposes synchronously, so fire-and-forget.
        if (s is not null) _ = Task.Run(async () => { try { await s.DisposeAsync(); } catch { /* best effort */ } });
    }
}
