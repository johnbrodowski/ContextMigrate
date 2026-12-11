using ContextMigrate.Core.Adapters;
using ContextMigrate.Core.Browser;
using ContextMigrate.Core.Capture;
using ContextMigrate.Core.Migration;
using ContextMigrate.Core.Transports;
using Microsoft.Playwright;

namespace ContextMigrate
{
    public partial class Form1 : Form
    {
        public Form1()
        {
            InitializeComponent();
            ApplyTheme();
            LoadPlatforms();
        }

        private void LoadPlatforms()
        {
            var names = PlatformRegistry.Names.ToArray();
            cmbSource.Items.AddRange(names);
            cmbDestination.Items.AddRange(names);

            if (names.Length > 0) cmbSource.SelectedIndex = 0;
            if (names.Length > 1) cmbDestination.SelectedIndex = 1;
            else if (names.Length > 0) cmbDestination.SelectedIndex = 0;

            cmbEngine.Items.AddRange(Enum.GetNames<BrowserEngine>());
            cmbEngine.SelectedItem = nameof(BrowserEngine.Chromium);

            txtPreamble.Text = MigrationRoutine.DefaultPreamble;
            txtTrailing.Text = MigrationRoutine.DefaultTrailingPrompt;

            InitChatTab();
            InitExportTab();
            InitPaceSettings();
            InitLibraryPage();
        }

        private BrowserSession? _migSession;
        private IPage? _migSourcePage;
        private IPage? _migDestPage;
        private IPlatformAdapter? _migSource;
        private IPlatformAdapter? _migDest;
        private bool _migDryRun;
        private bool _migCaptureNet;
        private MigrationMode _migMode;

        private readonly SessionCredentialStore _credStore = new();
        // Which transport the migration prefers: Auto (DOM first, API fallback), Dom, or Api. Settable
        // over the HTTP control surface (/config transport=…). A field (not a property) to avoid the
        // WinForms designer-serialization analyzer.
        private TransportPreference _migTransport = TransportPreference.Auto;

        private async void btnMigrate_Click(object? sender, EventArgs e)
        {
            // Step 2: run the migration on the windows the user has set up.
            if (_migSession is not null)
            {
                btnMigrate.Enabled = false;
                try
                {
                    var engine = new MigrationEngine();
                    engine.Progress += OnProgress;
                    var destCreds = _credStore.Load(_migDest!.Name);
                    var srcCreds = _credStore.Load(_migSource!.Name);
                    var result = await engine.RunOnPagesAsync(
                        _migSource!, _migSourcePage!, _migDest!, _migDestPage!,
                        new MigrationOptions
                        {
                            DryRun = _migDryRun,
                            Mode = _migMode,
                            Preamble = txtPreamble.Text,
                            TrailingPrompt = txtTrailing.Text,
                            NetworkCaptureDirectory = _migCaptureNet
                                ? Path.Combine(AppContext.BaseDirectory, "captures",
                                    $"netcap-{_migDest!.Name}-{DateTime.Now:yyyyMMdd-HHmmss}")
                                : null
                        },
                        destinationCredentials: destCreds,
                        transport: _migTransport,
                        sourceCredentials: srcCreds);

                    Log("");
                    Log(result.Message);
                    Log($"Saved session: {result.SavedPath}");
                }
                catch (Exception ex)
                {
                    LogError("Migration", ex);
                }
                finally
                {
                    await DisposeMigrationAsync();
                    btnMigrate.Enabled = true;
                }
                return;
            }

            // Step 1: open the source + destination windows and wait.
            if (cmbSource.SelectedItem is not string from || cmbDestination.SelectedItem is not string to)
                return;

            if (from == to)
            {
                MessageBox.Show("Source and destination must differ.", "ContextMigrate",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            var selectedEngine = Enum.TryParse<BrowserEngine>(cmbEngine.SelectedItem as string, out var eng)
                ? eng
                : BrowserEngine.Chromium;
            var profileName = string.IsNullOrWhiteSpace(txtProfile.Text) ? null : txtProfile.Text.Trim();
            _migDryRun = chkDryRun.Checked;
            _migCaptureNet = chkCaptureNet.Checked;
            _migMode = chkReplay.Checked ? MigrationMode.PerTurnReplay : MigrationMode.BlockTransplant;

            btnMigrate.Enabled = false;
            btnCapture.Enabled = false;
            btnUpdateBrowsers.Enabled = false;
            progress.Value = 0;
            txtLog.Clear();
            Log($"Opening {from} (source) and {to} (destination) — {selectedEngine}/{profileName ?? "default"}…");
            Log("• Navigate the SOURCE window to the conversation you want to migrate.");
            Log("• Make sure the DESTINATION window is on the target chat (e.g. a new chat).");
            Log("• Then click 'Migrate — run now'.");

            try
            {
                _migSource = PlatformRegistry.Create(from);
                _migDest = PlatformRegistry.Create(to);
                var harPath = _migCaptureNet
                    ? Path.Combine(AppContext.BaseDirectory, "captures",
                        $"har-{from}-to-{to}-{DateTime.Now:yyyyMMdd-HHmmss}", "session.har")
                    : null;
                if (harPath is not null)
                    Log($"Recording full HAR → {harPath} (flushed when the windows close).");
                _migSession = await BrowserSession.LaunchAsync(selectedEngine, profileName, harPath: harPath);
                _migSourcePage = await _migSession.GetOrOpenPageAsync(
                    _migSource.Selectors.UrlMatch, _migSource.Selectors.HomeUrl);
                // Browser-free destinations (e.g. DuckDuckGo via the headless API) open no window —
                // the send runs through the API transport with no page.
                _migDestPage = _migDest.RequiresBrowser
                    ? await _migSession.GetOrOpenWindowAsync(_migDest.Selectors.UrlMatch, _migDest.Selectors.HomeUrl)
                    : null;
                await _migSourcePage.BringToFrontAsync();

                // Opportunistically harvest credentials from this logged-in session so the standalone
                // API transport can run later (and as a live fallback partner to the DOM path now).
                await _migSession.HarvestCredentialsAsync(_credStore, _migSource.Name, _migSourcePage);
                if (_migDestPage is not null)
                    await _migSession.HarvestCredentialsAsync(_credStore, _migDest.Name, _migDestPage);

                btnMigrate.Text = "Migrate — run now";
            }
            catch (Exception ex)
            {
                LogError("Opening", ex);
                await DisposeMigrationAsync();
            }
            finally
            {
                btnMigrate.Enabled = true;
            }
        }

        private async Task DisposeMigrationAsync()
        {
            if (_migSession is not null)
            {
                try { await _migSession.DisposeAsync(); }
                catch (Exception ex) when (!MigrationEngine.IsPageClosedError(ex))
                { Log($"Warning: migration cleanup failed: {ex.Message}"); }
                catch { /* browser already closed — expected */ }
            }
            _migSession = null;
            _migSourcePage = null;
            _migDestPage = null;
            _migSource = null;
            _migDest = null;
            btnMigrate.Text = "Migrate";
            btnCapture.Enabled = true;
            btnUpdateBrowsers.Enabled = true;
        }

        private async void btnUpdateBrowsers_Click(object? sender, EventArgs e)
        {
            btnUpdateBrowsers.Enabled = false;
            btnMigrate.Enabled = false;
            btnCapture.Enabled = false;
            Log("Updating browser binaries to the highest available revisions…");
            try
            {
                var updater = new PlaywrightBrowserUpdater(BrowserSession.MsPlaywrightRoot);
                updater.Log += Log;
                await Task.Run(() => updater.UpdateAllAsync());
                Log("Browser update complete.");
            }
            catch (Exception ex)
            {
                LogError("Browser update", ex);
            }
            finally
            {
                btnUpdateBrowsers.Enabled = true;
                btnMigrate.Enabled = true;
                btnCapture.Enabled = true;
            }
        }

        private BrowserSession? _captureSession;
        private IPage? _capturePage;
        private IPlatformAdapter? _captureAdapter;

        private async void btnCapture_Click(object? sender, EventArgs e)
        {
            // Second click: snapshot the open page, then tear the session down.
            if (_captureSession is not null)
            {
                btnCapture.Enabled = false;
                try
                {
                    var dir = Path.Combine(AppContext.BaseDirectory, "captures",
                        $"{_captureAdapter!.Name}-{DateTime.Now:yyyyMMdd-HHmmss}");
                    var manifest = await DomCapture.CaptureAsync(_capturePage!, _captureAdapter, dir);
                    Log("");
                    Log(DomCapture.Summarize(manifest));
                    Log($"Saved capture → {dir}");
                }
                catch (Exception ex)
                {
                    LogError("Capture", ex);
                }
                finally
                {
                    await DisposeCaptureAsync();
                    btnCapture.Enabled = true;
                }
                return;
            }

            // First click: open the selected source provider in the logged-in profile and wait.
            if (cmbSource.SelectedItem is not string from)
                return;

            var selectedEngine = Enum.TryParse<BrowserEngine>(cmbEngine.SelectedItem as string, out var eng)
                ? eng
                : BrowserEngine.Chromium;
            var profileName = string.IsNullOrWhiteSpace(txtProfile.Text) ? null : txtProfile.Text.Trim();

            btnCapture.Enabled = false;
            btnMigrate.Enabled = false;
            try
            {
                _captureAdapter = PlatformRegistry.Create(from);
                Log($"Opening {from} for capture ({selectedEngine}/{profileName ?? "default"})…");
                Log("Log in if prompted, have a short conversation, then click 'Capture DOM (save & close)'.");
                _captureSession = await BrowserSession.LaunchAsync(selectedEngine, profileName);
                _capturePage = await _captureSession.GetOrOpenPageAsync(
                    _captureAdapter.Selectors.UrlMatch, _captureAdapter.Selectors.HomeUrl);
                btnCapture.Text = "Capture DOM (save && close)";
            }
            catch (Exception ex)
            {
                LogError("Opening capture", ex);
                await DisposeCaptureAsync();
            }
            finally
            {
                btnCapture.Enabled = true;
            }
        }

        private async Task DisposeCaptureAsync()
        {
            if (_captureSession is not null)
            {
                try { await _captureSession.DisposeAsync(); }
                catch (Exception ex) when (!MigrationEngine.IsPageClosedError(ex))
                { Log($"Warning: capture cleanup failed: {ex.Message}"); }
                catch { /* browser already closed — expected */ }
            }
            _captureSession = null;
            _capturePage = null;
            _captureAdapter = null;
            btnCapture.Text = "Capture DOM (open source)";
            btnMigrate.Enabled = true;
        }

        protected override async void OnFormClosing(FormClosingEventArgs e)
        {
            _http?.Dispose();
            _exportCts?.Cancel();
            await CloseBrowserAsync();
            await DisposeCaptureAsync();
            await DisposeMigrationAsync();
            DisposeChat();
            base.OnFormClosing(e);
        }

        private void OnProgress(MigrationProgress p)
        {
            if (InvokeRequired)
            {
                BeginInvoke(() => OnProgress(p));
                return;
            }

            if (p.Total > 0)
            {
                progress.Maximum = p.Total;
                progress.Value = Math.Min(p.Current, p.Total);
            }
            Log($"[{p.Current}/{p.Total}] {p.Status}");
        }

        private void Log(string message)
        {
            if (InvokeRequired)
            {
                BeginInvoke(() => Log(message));
                return;
            }
            txtLog.AppendText(message + Environment.NewLine);
            AddToLogRing(message);
        }

        /// <summary>Logs a failure as a clean, human line — a closed window or cancellation is an
        /// expected stop, not a raw error dump.</summary>
        private void LogError(string context, Exception ex)
        {
            if (MigrationEngine.IsPageClosedError(ex))
                Log($"{context} stopped — the browser window was closed.");
            else if (ex is OperationCanceledException)
                Log($"{context} canceled.");
            else
                Log($"{context} error: {ex.Message}");
        }
    }
}
