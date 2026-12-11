using System.Text.Json;
using ContextMigrate.Core.Adapters;
using ContextMigrate.Core.Browser;
using ContextMigrate.Core.Transports;
using ContextMigrate.Core.Transports.Api;

namespace ContextMigrate
{
    /// <summary>
    /// HTTP control surface for <see cref="Form1"/>. Implements <see cref="IAppControl"/> by driving the
    /// app's existing button flows on the UI thread — no migration/capture logic is duplicated here.
    /// The two-phase semantics are preserved: /open runs phase 1 (PerformClick with no session open),
    /// /migrate runs phase 2 (PerformClick with a session open), and disabled buttons reject overlap.
    /// </summary>
    public partial class Form1 : IAppControl
    {
        private HttpControlServer? _http;

        // Recent-log ring buffer, populated by Log() so /status and /log can read back what's on screen.
        private readonly object _ringLock = new();
        private readonly Queue<string> _logRing = new();
        private const int LogRingCapacity = 1000;

        private void AddToLogRing(string message)
        {
            lock (_ringLock)
            {
                _logRing.Enqueue(message);
                while (_logRing.Count > LogRingCapacity) _logRing.Dequeue();
            }
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            StartHttpControlServer();
        }

        private void StartHttpControlServer()
        {
            var port = HttpControlServer.ResolvePort();
            if (port is null)
            {
                Log("HTTP control server disabled (CTXMIGRATE_HTTP=off).");
                return;
            }

            try
            {
                _http = new HttpControlServer(this, port.Value, Log);
                _http.Start();
            }
            catch (Exception ex)
            {
                Log($"HTTP control server failed to start on port {port}: {ex.Message}");
                _http?.Dispose();
                _http = null;
            }
        }

        // ---- IAppControl: every method hops to the UI thread, since it touches WinForms state. ----

        private T OnUi<T>(Func<T> f)
            => IsHandleCreated && InvokeRequired ? (T)Invoke(f) : f();

        public object GetSnapshot() => OnUi<object>(() => new
        {
            State = DeriveState(),
            Source = cmbSource.SelectedItem as string,
            Destination = cmbDestination.SelectedItem as string,
            Engine = cmbEngine.SelectedItem as string,
            Profile = txtProfile.Text,
            DryRun = chkDryRun.Checked,
            CaptureNet = chkCaptureNet.Checked,
            Replay = chkReplay.Checked,
            Transport = _migTransport.ToString(),
            DestinationTransports = cmbDestination.SelectedItem is string d
                ? TransportRegistry.Available(d).Select(t => t.ToString()).ToArray()
                : null,
            HarvestedCredentials = PlatformRegistry.Names.Where(n => _credStore.Has(n)).ToArray(),
            MigrateSessionOpen = _migSession is not null,
            CaptureSessionOpen = _captureSession is not null,
            RecentLog = GetRecentLog(20)
        });

        public IReadOnlyList<string> GetRecentLog(int count)
        {
            lock (_ringLock)
                return _logRing.Reverse().Take(Math.Clamp(count, 1, LogRingCapacity)).Reverse().ToList();
        }

        private string DeriveState()
        {
            if (_captureSession is not null) return btnCapture.Enabled ? "capture-window-open" : "capturing";
            if (_migSession is not null) return btnMigrate.Enabled ? "windows-open" : "migrating";
            if (!btnUpdateBrowsers.Enabled) return "updating-browsers";
            return "idle";
        }

        public CommandOutcome ApplyConfig(ControlConfig cfg) => OnUi(() => ApplyConfigCore(cfg));

        /// <summary>Sets selections/flags from <paramref name="cfg"/>; returns an error on an unknown
        /// platform or engine. UI-thread only.</summary>
        private CommandOutcome ApplyConfigCore(ControlConfig cfg)
        {
            if (cfg.From is { } from)
            {
                if (ResolvePlatform(from) is not { } canon)
                    return new CommandOutcome(false, $"Unknown source platform '{from}'. Known: {string.Join(", ", PlatformRegistry.Names)}.");
                cmbSource.SelectedItem = canon;
            }
            if (cfg.To is { } to)
            {
                if (ResolvePlatform(to) is not { } canon)
                    return new CommandOutcome(false, $"Unknown destination platform '{to}'. Known: {string.Join(", ", PlatformRegistry.Names)}.");
                cmbDestination.SelectedItem = canon;
            }
            if (cfg.Engine is { } engine)
            {
                if (!Enum.TryParse<BrowserEngine>(engine, ignoreCase: true, out var parsed))
                    return new CommandOutcome(false, $"Unknown engine '{engine}'. Supported: {string.Join(", ", Enum.GetNames<BrowserEngine>())}.");
                cmbEngine.SelectedItem = parsed.ToString();
            }
            if (cfg.Profile is { } profile) txtProfile.Text = profile;
            if (cfg.Preamble is { } preamble) txtPreamble.Text = preamble;
            if (cfg.TrailingPrompt is { } trailing) txtTrailing.Text = trailing;
            if (cfg.DryRun is { } dry) chkDryRun.Checked = dry;
            if (cfg.CaptureNet is { } cap) chkCaptureNet.Checked = cap;
            if (cfg.Replay is { } rep) chkReplay.Checked = rep;
            if (cfg.Transport is { } tp)
            {
                if (!Enum.TryParse<TransportPreference>(tp, ignoreCase: true, out var pref))
                    return new CommandOutcome(false, $"Unknown transport '{tp}'. Use: auto, dom, api.");
                _migTransport = pref;
            }

            return new CommandOutcome(true, "Config applied.", SnapshotConfig());
        }

        private static string? ResolvePlatform(string name)
            => PlatformRegistry.Names.FirstOrDefault(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase));

        private object SnapshotConfig() => new
        {
            source = cmbSource.SelectedItem as string,
            destination = cmbDestination.SelectedItem as string,
            engine = cmbEngine.SelectedItem as string,
            profile = txtProfile.Text,
            dryRun = chkDryRun.Checked,
            captureNet = chkCaptureNet.Checked,
            replay = chkReplay.Checked,
            transport = _migTransport.ToString(),
            preamble = txtPreamble.Text,
            trailingPrompt = txtTrailing.Text
        };

        public CommandOutcome Open(ControlConfig? cfg) => OnUi(() =>
        {
            if (_migSession is not null)
                return new CommandOutcome(false, "A migration session is already open. Call /migrate to run it, or /cancel first.");
            if (cfg is not null && ApplyConfigCore(cfg) is { Ok: false } bad) return bad;
            if (!btnMigrate.Enabled) return new CommandOutcome(false, "Busy — try again shortly.");

            btnMigrate.PerformClick(); // phase 1: opens source + destination windows
            return new CommandOutcome(true, "Opening source and destination windows. Navigate them, then POST /migrate. Poll /status.", SnapshotConfig());
        });

        public CommandOutcome Migrate() => OnUi(() =>
        {
            if (_migSession is null)
                return new CommandOutcome(false, "No migration session open. POST /open first.");
            if (!btnMigrate.Enabled) return new CommandOutcome(false, "A migration is already running.");

            btnMigrate.PerformClick(); // phase 2: runs the migration on the open windows
            return new CommandOutcome(true, "Migration started. Poll /status or /log for progress.");
        });

        public CommandOutcome Cancel() => OnUi(() =>
        {
            if (_migSession is not null) { _ = DisposeMigrationAsync(); return new CommandOutcome(true, "Migration session canceled."); }
            if (_captureSession is not null) { _ = DisposeCaptureAsync(); return new CommandOutcome(true, "Capture session canceled."); }
            return new CommandOutcome(false, "Nothing to cancel.");
        });

        public CommandOutcome CaptureOpen(ControlConfig? cfg) => OnUi(() =>
        {
            if (_captureSession is not null)
                return new CommandOutcome(false, "A capture window is already open. Call /capture/save, or /cancel first.");
            if (cfg is not null && ApplyConfigCore(cfg) is { Ok: false } bad) return bad;
            if (!btnCapture.Enabled) return new CommandOutcome(false, "Busy — try again shortly.");

            btnCapture.PerformClick(); // phase 1: opens source provider for capture
            return new CommandOutcome(true, "Opening source for capture. Log in / chat, then POST /capture/save.", SnapshotConfig());
        });

        public CommandOutcome CaptureSave() => OnUi(() =>
        {
            if (_captureSession is null)
                return new CommandOutcome(false, "No capture window open. POST /capture/open first.");
            if (!btnCapture.Enabled) return new CommandOutcome(false, "A capture is already saving.");

            btnCapture.PerformClick(); // phase 2: snapshot DOM, then tear down
            return new CommandOutcome(true, "Capturing DOM. Poll /log for the saved path.");
        });

        public CommandOutcome UpdateBrowsers() => OnUi(() =>
        {
            if (!btnUpdateBrowsers.Enabled) return new CommandOutcome(false, "Browser update already in progress.");
            btnUpdateBrowsers.PerformClick();
            return new CommandOutcome(true, "Updating browser binaries. Poll /log for progress.");
        });

        /// <summary>Send one turn to duck.ai through the in-page custom API and return its reply.
        /// Requires an open duck.ai window (POST /open with {"to":"duckduckgo"} first). Body is either
        /// {"message":"…"} for a single user turn, or {"messages":[{"role","content"}],"model":"…"} to
        /// pre-fill role-tagged context with the user turn last — duck answers as the assistant.</summary>
        public async Task<CommandOutcome> DuckAskAsync(string body)
        {
            // Snapshot the open destination page on the UI thread; Playwright itself is thread-agnostic.
            var (dest, page) = OnUi(() => (_migDest, _migDestPage));
            if (page is null || dest is null || !string.Equals(dest.Name, "duckduckgo", StringComparison.OrdinalIgnoreCase))
                return new CommandOutcome(false, "No duck.ai window open. POST /open with {\"to\":\"duckduckgo\"} first.");

            string? single = null, messagesJson = null;
            string model = "tinfoil/gpt-oss-120b"; // duck.ai free default; mirrors DuckDuckGoApiSender.Model
            try
            {
                if (!string.IsNullOrWhiteSpace(body))
                {
                    using var doc = JsonDocument.Parse(body);
                    var r = doc.RootElement;
                    if (r.TryGetProperty("model", out var m) && m.ValueKind == JsonValueKind.String)
                        model = m.GetString()!;
                    if (r.TryGetProperty("messages", out var arr) && arr.ValueKind == JsonValueKind.Array)
                        messagesJson = arr.GetRawText();
                    else if (r.TryGetProperty("message", out var msg) && msg.ValueKind == JsonValueKind.String)
                        single = msg.GetString();
                }
            }
            catch (Exception ex) { return new CommandOutcome(false, $"Bad request body: {ex.Message}"); }

            if (single is null && messagesJson is null)
                return new CommandOutcome(false,
                    "Provide {\"message\":\"…\"} or {\"messages\":[{\"role\":\"user\",\"content\":\"…\"}]}.");

            Log("[duck/ask] sending to duck.ai…");
            try
            {
                var reply = await DuckInPage.SendAsync(page, model, single ?? "", "duckduckgo", CancellationToken.None, messagesJson);
                Log($"[duck/ask] reply ({reply.Length} chars): {reply}");
                return new CommandOutcome(true, "Duck replied.", new { reply, model });
            }
            catch (Exception ex)
            {
                Log($"[duck/ask] failed: {ex.Message}");
                return new CommandOutcome(false, $"Duck ask failed: {ex.Message}");
            }
        }
    }
}
