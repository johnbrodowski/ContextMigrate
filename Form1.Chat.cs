using ContextMigrate.Core.Adapters;
using ContextMigrate.Core.Browser;
using ContextMigrate.Core.Transports;
using ContextMigrate.Core.Transports.Api;

namespace ContextMigrate
{
    /// <summary>
    /// "Test Chat" tab — a send/receive harness for every provider. duck.ai runs browser-free through
    /// <see cref="DuckAIChat"/> (VQD handshake, anonymous) and Gemini through <see cref="GeminiChat"/> using a
    /// stored login session's cookies. Grok (<see cref="GrokChat"/>) and ChatGPT/Claude/DeepSeek/AI Studio
    /// (<see cref="LivePageChat"/>) drive a live logged-in page (send via composer, read the reply back over
    /// the in-page API). Sessions let you keep several logins per provider (e.g. a throwaway "free" account vs.
    /// your "paid" one) and switch between them, so you can experiment without risking your main account. New
    /// sessions are created by logging in through a one-off browser window, after which the cookies are
    /// harvested and stored (and the persistent profile, keyed by session name, holds the login).
    /// </summary>
    public partial class Form1
    {
        private DuckAIChat? _duckChat;
        private GeminiChat? _gemChat;
        private GrokChat? _grokChat;
        private LivePageChat? _liveChat;

        // duck.ai proxy state: the control-API client, the address of the proxy currently in use, and the
        // set of proxy addresses we've already burned this session (so rotation skips them).
        private ProxyPoolControl? _duckProxyControl;
        private string? _duckCurrentProxyAddr;
        private readonly HashSet<string> _duckFailedProxies = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>Populates the provider list with every registered platform; defaults to duck.ai.</summary>
        private void InitChatTab()
        {
            foreach (var name in PlatformRegistry.Names)
                cmbChatProvider.Items.Add(name);
            cmbChatProvider.SelectedIndexChanged += (_, _) => RefreshChatSessions();
            if (cmbChatProvider.Items.Contains("duckduckgo")) cmbChatProvider.SelectedItem = "duckduckgo";
            else if (cmbChatProvider.Items.Count > 0) cmbChatProvider.SelectedIndex = 0;
            cmbChatAnon.SelectedIndex = 0; // Mixed
            chkChatUseProxy.CheckedChanged += (_, _) => UpdateProxyControls();
            RefreshChatSessions();
            btnChatSend.Enabled = false;
            // Close the live-page browsers on exit; otherwise their headless Chrome outlives the app and holds the
            // profile, and the next Connect on that session cannot start a browser.
            FormClosed += (_, _) => Task.Run(async () =>
            {
                if (_liveChat is { } live) await live.CloseAsync();
                if (_grokChat is { } grok) await grok.CloseAsync();
            }).Wait(TimeSpan.FromSeconds(8));
        }

        /// <summary>Swaps the row-2 controls for the selected provider: duck.ai (anonymous — no login) shows
        /// the proxy options; other providers show the session dropdown. Then repopulates the sessions.</summary>
        private void RefreshChatSessions()
        {
            cmbChatSession.Items.Clear();
            if (cmbChatProvider.SelectedItem is not string provider) return;

            bool duck = IsDuck(provider);
            // duck.ai gets the proxy controls; session/login controls belong to the other providers.
            chkChatUseProxy.Visible = lblChatAnon.Visible = cmbChatAnon.Visible = btnChatChangeProxy.Visible = duck;
            lblChatSession.Visible = cmbChatSession.Visible = btnChatAddSession.Visible = !duck;
            // Controls first shown after the form gets their handles late, which reverses their order in the row.
            flowChatSession.Controls.SetChildIndex(lblChatSession, 0);
            flowChatSession.Controls.SetChildIndex(cmbChatSession, 1);
            flowChatSession.Controls.SetChildIndex(btnChatAddSession, 2);

            if (duck) { UpdateProxyControls(); return; }

            foreach (var s in _credStore.ListSessions(provider)) cmbChatSession.Items.Add(s);
            var active = _credStore.GetActiveSession(provider);
            if (cmbChatSession.Items.Contains(active)) cmbChatSession.SelectedItem = active;
            else if (cmbChatSession.Items.Count > 0) cmbChatSession.SelectedIndex = 0;
            else cmbChatSession.Text = SessionCredentialStore.DefaultSession;
        }

        /// <summary>Enables the anonymity dropdown and "Change proxy" button only when they're usable —
        /// duck.ai selected with "Use proxy" on (and, for the button, an active proxy connection).</summary>
        private void UpdateProxyControls()
        {
            bool duck = cmbChatProvider.SelectedItem is string p && IsDuck(p);
            bool useProxy = duck && chkChatUseProxy.Checked;
            cmbChatAnon.Enabled = useProxy;
            btnChatChangeProxy.Enabled = useProxy && _duckChat is not null && _duckCurrentProxyAddr is not null;
        }

        /// <summary>Maps the anonymity dropdown to the control-API query value.</summary>
        private string AnonArg() => cmbChatAnon.SelectedItem as string switch
        {
            "Anon" => "anon",
            "Non-anon" => "nonanon",
            _ => "mixed",
        };

        private string SelectedSession()
        {
            var s = (cmbChatSession.SelectedItem as string ?? cmbChatSession.Text).Trim();
            return s.Length == 0 ? SessionCredentialStore.DefaultSession : s;
        }

        private async void btnChatOpen_Click(object? sender, EventArgs e)
        {
            if (cmbChatProvider.SelectedItem is not string provider) { AppendChat("Pick a provider first."); return; }

            btnChatOpen.Enabled = false;
            try
            {
                DisposeChat();
                txtChatLog.Clear();
                if (IsDuck(provider)) await ConnectDuckAsync();
                else if (IsGemini(provider)) await ConnectGeminiAsync(provider);
                else if (IsGrok(provider)) await ConnectGrokAsync(provider);
                else if (IsLivePage(provider)) await ConnectLivePageAsync(provider);
                else AppendChat($"[{provider}] chat isn't wired yet.");
            }
            catch (Exception ex)
            {
                AppendChat($"[error connecting] {ex.Message}");
                DisposeChat();
            }
            finally { btnChatOpen.Enabled = true; }
        }

        private async Task ConnectDuckAsync()
        {
            AppendChat("— connecting to duck.ai (browser-free, custom API)…");
            _duckFailedProxies.Clear();
            _duckCurrentProxyAddr = null;

            if (chkChatUseProxy.Checked)
            {
                // Try proxies (skipping burned ones) until one establishes a session — never connect direct.
                if (!await ConnectThroughProxyAsync(maxTries: 5))
                {
                    AppendChat("[couldn't establish a duck.ai session through any available proxy — not connecting. "
                             + "Try again, pick a different anonymity, or uncheck \"Use proxy\".]");
                    DisposeChat();
                    return;
                }
            }
            else if (!await StartDuckSessionAsync(null))
            {
                AppendChat("[failed to initialize duck.ai session — the VQD handshake was rejected (headless 418).]");
                DisposeChat();
                return;
            }

            AppendChat($"Connected{(_duckChat!.CurrentProxyAddress is { } p ? $" via proxy {p}" : "")}. Type a message and Send (Enter sends).");
            btnChatSend.Enabled = true;
            UpdateProxyControls();
        }

        // Pulls one concrete proxy from the ProxyPool control API, filtered by the selected anonymity and
        // skipping addresses already burned this session. Returns null (with an on-screen reason) when the
        // app is unreachable or nothing matches — the caller then refuses to connect (never direct).
        private async Task<System.Net.IWebProxy?> AcquireDuckProxyAsync()
        {
            _duckProxyControl ??= new ProxyPoolControl();
            try
            {
                var choice = await _duckProxyControl.GetProxyAsync(AnonArg(), _duckFailedProxies);
                if (choice is null)
                {
                    AppendChat($"[no {AnonArg()} proxy available from ProxyPool right now — not connecting. "
                             + "Try a different anonymity, or uncheck \"Use proxy\".]");
                    return null;
                }
                _duckCurrentProxyAddr = choice.Address;
                AppendChat($"— using {choice.Anonymity} proxy {choice.Address} ({choice.Type})");
                return new System.Net.WebProxy(choice.Address);
            }
            catch (Exception ex)
            {
                AppendChat($"[ProxyPool control API not reachable at {_duckProxyControl.BaseUrl} ({ex.Message}) — not "
                         + "connecting. Start the ProxyPool app, or uncheck \"Use proxy\".]");
                return null;
            }
        }

        // (Re)builds the duck.ai session through `proxy` (or direct when null) and runs the VQD handshake.
        private async Task<bool> StartDuckSessionAsync(System.Net.IWebProxy? proxy)
        {
            _duckChat?.Dispose();
            _duckChat = proxy is null ? new DuckAIChat() : new DuckAIChat(proxy);
            _duckChat.OnDebugOutput += (s, msg) => Log(msg);
            _duckChat.OnError += (s, ex) => AppendChat($"[error] {ex.Message}");
            var model = ChatModel();
            if (model is not null) _duckChat.SetModel(model);
            return await _duckChat.EnsureInitializedAsync();
        }

        // Acquires proxies for the selected anonymity (skipping burned ones) and tries each until one
        // initialises a duck.ai session, up to maxTries. Proxies that fail to connect are burned so the
        // next attempt moves on. Returns true once a session is live.
        private async Task<bool> ConnectThroughProxyAsync(int maxTries)
        {
            for (int i = 0; i < maxTries; i++)
            {
                var proxy = await AcquireDuckProxyAsync();
                if (proxy is null) return false; // API unreachable, or no more proxies match (message shown)
                if (await StartDuckSessionAsync(proxy)) return true;
                AppendChat($"[proxy {_duckCurrentProxyAddr} couldn't establish a duck.ai session — trying another…]");
                await BurnCurrentProxyAsync();
            }
            return false;
        }

        // Marks the current proxy failed locally (so AcquireDuckProxyAsync excludes it next time) and reports
        // it to the pool so it rotates away too. Clears _duckCurrentProxyAddr.
        private async Task BurnCurrentProxyAsync()
        {
            if (_duckCurrentProxyAddr is not { } cur) return;
            _duckFailedProxies.Add(cur);
            _duckCurrentProxyAddr = null;
            if (_duckProxyControl is not null)
                try { await _duckProxyControl.ReportFailureAsync(cur); } catch { /* best effort */ }
        }

        private async void btnChatChangeProxy_Click(object? sender, EventArgs e)
        {
            if (_duckChat is null || _duckCurrentProxyAddr is null) return;
            btnChatChangeProxy.Enabled = false;
            btnChatSend.Enabled = false;
            try
            {
                await BurnCurrentProxyAsync();
                AppendChat("— manual change: switching proxy…");
                if (await ConnectThroughProxyAsync(maxTries: 5))
                    AppendChat($"Reconnected via proxy {_duckChat?.CurrentProxyAddress}.");
                else
                {
                    AppendChat("[no other working proxy available right now — try a different anonymity.]");
                    DisposeChat();
                }
            }
            catch (Exception ex) { AppendChat($"[change-proxy error] {ex.Message}"); }
            finally
            {
                btnChatSend.Enabled = _duckChat is not null;
                UpdateProxyControls();
            }
        }

        private async Task ConnectGeminiAsync(string provider)
        {
            var session = SelectedSession();
            var creds = _credStore.Load(provider, session);
            if (creds is null)
            {
                AppendChat($"No saved \"{session}\" session for {provider}. Click \"Log in & save session…\" to create one.");
                return;
            }
            _credStore.SetActiveSession(provider, session);
            AppendChat($"— connecting to Gemini (session \"{session}\", browser-free)…");
            _gemChat = new GeminiChat(creds);
            _gemChat.OnDebugOutput += (s, m) => Log(m);
            _gemChat.OnError += (s, ex) => AppendChat($"[error] {ex.Message}");

            if (!await _gemChat.EnsureInitializedAsync())
            {
                AppendChat("[failed to initialize Gemini — token scrape failed; the session may be stale. Re-run \"Log in & save session…\".]");
                DisposeChat();
                return;
            }
            AppendChat("Connected. Type a message and Send (Enter sends).");
            btnChatSend.Enabled = true;
        }

        private async Task ConnectGrokAsync(string provider)
        {
            var session = SelectedSession();
            _credStore.SetActiveSession(provider, session);
            // Grok is NOT browser-free: its anti-bot wall needs grok.com's own JS to sign requests, so we
            // drive a live logged-in page (send via composer, read the reply over the in-page API).
            AppendChat($"— connecting to Grok (session \"{session}\", live page — Grok's anti-bot needs the browser)…");
            _grokChat = new GrokChat(session);
            _grokChat.OnDebugOutput += (s, m) => Log(m);
            _grokChat.OnError += (s, ex) => AppendChat($"[error] {ex.Message}");

            if (!await _grokChat.EnsureInitializedAsync())
            {
                AppendChat("[failed to initialize Grok — not logged in. Sign into the Chrome window that opened, " +
                           "or use \"Log in & save session…\" first, then Connect again.]");
                DisposeChat();
                return;
            }
            AppendChat("Connected. Type a message and Send (Enter sends).");
            btnChatSend.Enabled = true;
        }

        private async Task ConnectLivePageAsync(string provider)
        {
            var session = SelectedSession();
            _credStore.SetActiveSession(provider, session);
            AppendChat($"— connecting to {provider} (session \"{session}\", live page)…");
            _liveChat = new LivePageChat(provider, session);
            _liveChat.OnDebugOutput += (s, m) => Log(m);
            _liveChat.OnError += (s, ex) => AppendChat($"[error] {ex.Message}");

            if (!await _liveChat.EnsureInitializedAsync())
            {
                AppendChat($"[failed to initialize {provider} — not logged in. Sign into the Chrome window that opened, " +
                           "or use \"Log in & save session…\" first, then Connect again.]");
                DisposeChat();
                return;
            }
            AppendChat("Connected. Type a message and Send (Enter sends).");
            btnChatSend.Enabled = true;
        }

        /// <summary>Opens a one-off browser to log into the selected provider, then harvests the session's
        /// cookies under the typed session name so the headless chat can reuse them.</summary>
        private async void btnChatAddSession_Click(object? sender, EventArgs e)
        {
            if (cmbChatProvider.SelectedItem is not string provider || IsDuck(provider))
            {
                AppendChat("Pick an authenticated provider (e.g. gemini) first — duck.ai needs no login.");
                return;
            }
            var session = SelectedSession();

            btnChatAddSession.Enabled = false;
            BrowserSession? browser = null;
            try
            {
                var adapter = PlatformRegistry.Create(provider);
                var profile = $"{provider}-{session}";
                AppendChat($"Opening Chrome to log into {provider} for session \"{session}\"…");
                // Chrome-over-CDP is the most reliable for login-locked sites (Google/Cloudflare often
                // block sign-in inside an automation-flagged Chromium).
                browser = await BrowserSession.LaunchAsync(BrowserEngine.Chrome, profile);
                var page = await browser.GetOrOpenPageAsync(adapter.Selectors.UrlMatch, adapter.Selectors.HomeUrl);
                await page.BringToFrontAsync();

                var res = MessageBox.Show(this,
                    $"Log into the {provider} account you want to save as session \"{session}\", then click OK.\n\n" +
                    "Tip: use a different session name per account (e.g. \"free\" and \"paid\").",
                    "Save login session", MessageBoxButtons.OKCancel, MessageBoxIcon.Information);

                if (res != DialogResult.OK)
                {
                    AppendChat("Cancelled — session not saved.");
                    return;
                }

                // Keep the live login in memory so Connect can start headless, signed in, without this window.
                try { await browser.CaptureHandoffAsync(page, profile); } catch { /* best effort */ }
                var ok = await browser.HarvestCredentialsAsync(_credStore, provider, page, session);
                AppendChat(ok
                    ? $"Saved session \"{session}\" for {provider}. Select it and click Connect."
                    : "[harvest failed — are you logged in? Try again.]");
                RefreshChatSessions();
                if (cmbChatSession.Items.Contains(session)) cmbChatSession.SelectedItem = session;
            }
            catch (Exception ex)
            {
                AppendChat($"[login/harvest error] {ex.Message}");
            }
            finally
            {
                if (browser is not null) await browser.DisposeAsync();
                btnChatAddSession.Enabled = true;
            }
        }

        private async void btnChatSend_Click(object? sender, EventArgs e) => await SendChatAsync();

        private void txtChatInput_KeyDown(object? sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Enter && !e.Shift) { e.SuppressKeyPress = true; _ = SendChatAsync(); }
        }

        private async Task SendChatAsync()
        {
            if (_duckChat is null && _gemChat is null && _grokChat is null && _liveChat is null) { AppendChat("[connect first — click \"Connect\"]"); return; }
            var msg = txtChatInput.Text.Trim();
            if (msg.Length == 0) return;

            txtChatInput.Clear();
            btnChatSend.Enabled = false;
            AppendChat("You: " + msg);
            try
            {
                if (_duckChat is not null)
                    await SendDuckAsync(msg);                                            // auto-rotates proxy on failure
                else if (_gemChat is not null)
                    AppendChat("Gemini: " + await _gemChat.AskAsync(msg));               // chains c_/r_/rc_ internally
                else if (_grokChat is not null)
                    AppendChat("Grok: " + await _grokChat.AskAsync(msg));                // sends via composer, reads back over the API
                else if (_liveChat is not null)
                    AppendChat($"{_liveChat.Provider}: " + await _liveChat.AskAsync(msg));
            }
            catch (Exception ex)
            {
                AppendChat($"[error] {ex.Message}");
            }
            finally
            {
                btnChatSend.Enabled = _duckChat is not null || _gemChat is not null || _grokChat is not null || _liveChat is not null;
                UpdateProxyControls();
            }
        }

        // Sends one duck.ai turn (multi-turn history is internal). When routing through a proxy, a failure
        // auto-rotates to the next proxy and retries, up to a few distinct proxies, before surfacing the error.
        private async Task SendDuckAsync(string msg)
        {
            const int maxProxyTries = 3;
            bool useProxy = chkChatUseProxy.Checked && _duckCurrentProxyAddr is not null;
            int attempt = 0;
            while (true)
            {
                try
                {
                    AppendChat("duck.ai: " + await _duckChat!.AskAsync(msg, ChatModel()));
                    return;
                }
                catch (Exception ex)
                {
                    if (!useProxy || ++attempt >= maxProxyTries)
                    {
                        AppendChat($"[error] {ex.Message}");
                        return;
                    }
                    AppendChat($"[send failed via proxy ({ex.Message})] — auto-rotating to another proxy…");
                    await BurnCurrentProxyAsync();
                    if (!await ConnectThroughProxyAsync(maxTries: 3))
                    {
                        AppendChat("[no other working proxy — giving up on this message.]");
                        return;
                    }
                }
            }
        }

        private string? ChatModel() => string.IsNullOrWhiteSpace(txtChatModel.Text) ? null : txtChatModel.Text.Trim();

        private static bool IsDuck(string name) => string.Equals(name, "duckduckgo", StringComparison.OrdinalIgnoreCase);
        private static bool IsGemini(string name) => string.Equals(name, "gemini", StringComparison.OrdinalIgnoreCase);
        private static bool IsGrok(string name) => string.Equals(name, "grok", StringComparison.OrdinalIgnoreCase);
        private static bool IsLivePage(string name) =>
            string.Equals(name, "chatgpt", StringComparison.OrdinalIgnoreCase)
            || string.Equals(name, "claude", StringComparison.OrdinalIgnoreCase)
            || string.Equals(name, "deepseek", StringComparison.OrdinalIgnoreCase)
            || string.Equals(name, "aistudio", StringComparison.OrdinalIgnoreCase);

        private void AppendChat(string line)
        {
            if (InvokeRequired) { BeginInvoke(() => AppendChat(line)); return; }
            txtChatLog.AppendText(line + Environment.NewLine + Environment.NewLine);
        }

        private void DisposeChat()
        {
            _duckChat?.Dispose();
            _duckChat = null;
            _duckProxyControl?.Dispose();
            _duckProxyControl = null;
            _duckCurrentProxyAddr = null;
            _gemChat?.Dispose();
            _gemChat = null;
            _grokChat?.Dispose();
            _grokChat = null;
            _liveChat?.Dispose();
            _liveChat = null;
            btnChatSend.Enabled = false;
            UpdateProxyControls();
        }
    }
}
