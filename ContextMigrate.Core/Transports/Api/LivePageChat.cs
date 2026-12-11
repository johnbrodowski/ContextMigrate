using ContextMigrate.Core.Adapters;
using ContextMigrate.Core.Browser;
using ContextMigrate.Core.Export;
using ContextMigrate.Core.Models;
using Microsoft.Playwright;

namespace ContextMigrate.Core.Transports.Api;

/// <summary>
/// Multi-turn live-page chat for the Test Chat tab, generalized across any provider that has both an
/// <see cref="IPlatformAdapter"/> (composer injection + URL conversation-id extraction) and an
/// <see cref="IChatExporter"/> (session auth check + in-page API readback).
/// <para>Drives a persistent Chrome profile keyed by provider and session name (<c>{provider}-{session}</c>),
/// the same profile the "Log in &amp; save session" button logs into — so a connect reuses that login. The
/// browser runs <b>headless</b> when the profile is already logged in (no visible window to manage or
/// accidentally close); it only opens a visible window when an interactive sign-in is actually needed.</para>
/// </summary>
public sealed class LivePageChat : IDisposable
{
    private readonly IPlatformAdapter _adapter;
    private readonly IChatExporter _exporter;
    private readonly string _profileName;
    private BrowserSession? _session;
    private IPage? _page;
    private string? _conversationId;
    private bool _initialized;
    private bool _domOnly;   // chat has no id in the URL: send and read through the page

    /// <summary>Canonical provider key (e.g. "chatgpt", "claude", "deepseek", "aistudio").</summary>
    public string Provider => _adapter.Name;

    public event EventHandler<string>? OnDebugOutput;
    public event EventHandler<Exception>? OnError;

    /// <param name="provider">Registered platform key (see <see cref="PlatformRegistry"/> and <see cref="ChatExporters"/>).</param>
    /// <param name="sessionName">Chat session name; maps to the persistent Chrome profile
    /// <c>{provider}-{sessionName}</c> that holds the login.</param>
    public LivePageChat(string provider, string sessionName)
    {
        _adapter = PlatformRegistry.Create(provider);
        var shared = ChatExporters.Find(_adapter.Name)
            ?? throw new ArgumentException($"No chat exporter registered for provider '{_adapter.Name}'.", nameof(provider));
        // Own instance: exporters cache the signed-in account's token (ChatGPT bearer, Gemini at/bl), and this chat's
        // profile may be a different account than the one the Export page is using with the shared instance.
        _exporter = (IChatExporter)Activator.CreateInstance(shared.GetType())!;
        var session = string.IsNullOrWhiteSpace(sessionName) ? "default" : sessionName.Trim();
        _profileName = $"{_adapter.Name}-{session}";
    }

    private void Debug(string m) => OnDebugOutput?.Invoke(this, m);

    /// <summary>Launches the profile's Chrome (CDP), opens the provider's site, and waits until the session is
    /// authenticated (per <see cref="IChatExporter.IsAuthenticatedAsync"/>). Returns false if login isn't
    /// completed in time.</summary>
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
            Debug($"[{Provider}] no logged-in session headless — opening a visible window to sign in…");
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
        Debug($"[{Provider}] signed in — moving to a background browser; you can close the sign-in window.");
        await DisposeSessionAsync();
        if (await TryConnectAsync(headless: true, maxTicks: 6, ct)) return true;

        Debug($"[{Provider}] this site did not accept the background browser — reopening the window; keep it open while you chat.");
        await DisposeSessionAsync();
        return await TryConnectAsync(headless: false, maxTicks: 80, ct);
    }

    /// <summary>Launches the profile's Chrome (CDP), opens the provider's home URL, and polls for an
    /// authenticated session.</summary>
    private async Task<bool> TryConnectAsync(bool headless, int maxTicks, CancellationToken ct)
    {
        // Carry over a login captured earlier this run (session cookies don't survive a Chrome restart).
        var handoff = BrowserSession.GetHandoff(_profileName);
        _session = await BrowserSession.LaunchAsync(BrowserEngine.Chrome, _profileName, headless: headless,
            userAgent: headless ? handoff?.UserAgent : null);
        if (handoff is not null) await _session.ApplyHandoffAsync(handoff);
        _page = await _session.GetOrOpenPageAsync(_adapter.Selectors.UrlMatch, _adapter.Selectors.HomeUrl);
        if (!headless) { try { await _page.BringToFrontAsync(); } catch { /* visible-only nicety */ } }
        Debug($"[{Provider}] opened {_adapter.Selectors.HomeUrl} ({(headless ? "headless" : "visible")}) — checking session…");

        for (var i = 0; i < maxTicks && !ct.IsCancellationRequested; i++)
        {
            // Signed in AND the message box is on screen: an API-only check passes behind a Cloudflare "Just a moment"
            // page (ChatGPT in headless Chrome), where nothing can be typed, so that falls through to a visible window.
            if (await IsAuthenticatedAsync() && await ComposerReadyAsync()) { _initialized = true; Debug($"[{Provider}] authenticated ({(headless ? "headless" : "visible")})."); return true; }
            await Task.Delay(3000, ct);
        }
        return false;
    }

    private async Task<bool> ComposerReadyAsync()
    {
        try { return _page is not null && await _page.Locator(_adapter.Selectors.InputField).Locator("visible=true").CountAsync() > 0; }
        catch { return false; }
    }

    // Delegates to the provider's exporter auth check, guarded against mid-navigation tear-downs.
    private async Task<bool> IsAuthenticatedAsync()
    {
        try
        {
            return _page is not null && await _exporter.IsAuthenticatedAsync(_page);
        }
        catch { return false; }
    }

    /// <summary>Sends <paramref name="message"/> through the provider's composer and returns the assistant's
    /// reply. Multi-turn: after the first send the conversation persists in the page and later turns append to it.</summary>
    public async Task<string> AskAsync(string message, CancellationToken ct = default)
    {
        if (!_initialized && !await EnsureInitializedAsync(ct))
            throw new InvalidOperationException($"{Provider} chat is not initialized (not logged in).");
        ArgumentException.ThrowIfNullOrWhiteSpace(message);
        var page = _page ?? throw new InvalidOperationException($"{Provider} chat has no live page.");

        if (_domOnly) return await AskViaPageAsync(page, message, ct);
        var beforeCount = _conversationId is null ? 0 : (await ReadMessagesAsync(page, _conversationId, ct)).Count;

        // Send through the site's own composer so client-side signing / session state stays intact.
        await _adapter.InjectMessageAsync(page, new Message(Role.User, message, beforeCount));

        // First turn creates the conversation; its id appears in the page URL. Some chats never get one (AI Studio
        // with autosave off stays on /prompts/new_chat): then read the reply from the page itself for this chat.
        _conversationId ??= await WaitForConversationIdAsync(page, ct);
        if (_conversationId is null)
        {
            Debug($"[{Provider}] no conversation id in the URL ({page.Url}); reading the reply from the page instead.");
            _domOnly = true;
            return await ReadReplyFromPageAsync(page, beforeCount: 0, ct);
        }

        var reply = await WaitForReplyAsync(page, _conversationId, beforeCount, ct);
        return reply ?? "[no reply text parsed]";
    }

    // Unsaved chat: send and read back through the page (the adapter's own DOM reply wait and reader).
    private async Task<string> AskViaPageAsync(IPage page, string message, CancellationToken ct)
    {
        var before = await DomAssistantCountAsync(page);
        await _adapter.InjectMessageAsync(page, new Message(Role.User, message, 0));
        return await ReadReplyFromPageAsync(page, before, ct);
    }

    private async Task<string> ReadReplyFromPageAsync(IPage page, int beforeCount, CancellationToken ct)
    {
        await _adapter.WaitForResponseAsync(page, ct);
        var replies = (await _adapter.ReadMessagesAsync(page)).Where(m => m.Role == Role.Assistant).ToList();
        return replies.Count > beforeCount ? replies[^1].Content : "[no reply text parsed]";
    }

    private async Task<int> DomAssistantCountAsync(IPage page)
    {
        try { return (await _adapter.ReadMessagesAsync(page)).Count(m => m.Role == Role.Assistant); }
        catch { return 0; }
    }

    private async Task<string?> WaitForConversationIdAsync(IPage page, CancellationToken ct)
    {
        for (var i = 0; i < 15 && !ct.IsCancellationRequested; i++)
        {
            if (_adapter.ExtractConversationId(page.Url) is { Length: > 0 } id) return id;
            await Task.Delay(1000, ct);
        }
        return _adapter.ExtractConversationId(page.Url);
    }

    // Polls the provider's exporter reader until a new assistant turn has arrived and its text stops changing
    // (while the reply streams), so we return the complete message rather than a partial one.
    private async Task<string?> WaitForReplyAsync(IPage page, string convId, int beforeCount, CancellationToken ct)
    {
        string? lastText = null;
        var stableHits = 0;
        for (var i = 0; i < 90 && !ct.IsCancellationRequested; i++)
        {
            await Task.Delay(2000, ct);
            IReadOnlyList<Message> messages;
            try { messages = await ReadMessagesAsync(page, convId, ct); }
            catch { continue; /* conversation endpoint may briefly 404 or be empty right after send */ }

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
        var session = await _exporter.ReadAsync(page, new ChatSummary(convId, "", null, null), ct);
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

    /// <summary>Closes the browser and waits for it (use on app exit, where a fire-and-forget close would be cut off
    /// and leave a headless Chrome holding the profile).</summary>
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
