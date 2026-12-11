using System.Text.RegularExpressions;
using ContextMigrate.Core.Browser;
using ContextMigrate.Core.Export;
using ContextMigrate.Core.Migration;

namespace ContextMigrate
{
    /// <summary>Export page and the plumbing it shares with the Chats page: one Chrome session, one busy state,
    /// per-provider pacing and the cool-down check.</summary>
    public partial class Form1
    {
        private CancellationTokenSource? _exportCts;
        private BrowserSession? _browser;
        private bool _busy;
        private int _runReads;   // chat lines logged by the runner in this operation (reads attempted)
        private ChatExportWriter? _writerCache;
        private string? _writerCacheDir;

        private static readonly Regex ExportProgressLine = new(@"^\[\w+\]\s+(\d+)/(\d+)\s", RegexOptions.Compiled);

        private void InitExportTab()
        {
            txtExpOut.Text = !string.IsNullOrWhiteSpace(_exportSettings.OutputDirectory)
                ? _exportSettings.OutputDirectory
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "ChatExports");
            txtExpOut.Leave += (_, _) => SaveOutputDirectory();
            cmbImportProvider.Items.AddRange(OfficialExportImporter.Providers.ToArray<object>());
            cmbImportProvider.SelectedIndex = 0;
            cmbConvertFormat.Items.AddRange(["LM Studio", "ChatGPT format", "Claude Code", "All"]);
            cmbConvertFormat.SelectedIndex = 0;
        }

        private void SaveOutputDirectory()
        {
            _exportSettings.OutputDirectory = txtExpOut.Text.Trim();
            _exportSettings.Save();
        }

        /// <summary>One writer per output folder (its constructor scans every chat file), refreshed after each export.</summary>
        private ChatExportWriter GetWriter()
        {
            var dir = Path.GetFullPath(txtExpOut.Text.Trim());
            if (_writerCache is null || _writerCacheDir != dir) { _writerCache = new ChatExportWriter(dir); _writerCacheDir = dir; }
            return _writerCache;
        }

        private void InvalidateWriter() => _writerCache = null;

        private IReadOnlyList<IChatExporter> SelectedExporters()
        {
            var picked = new List<string>();
            if (chkExpClaude.Checked) picked.Add("claude");
            if (chkExpGrok.Checked) picked.Add("grok");
            if (chkExpChatGpt.Checked) picked.Add("chatgpt");
            if (chkExpGemini.Checked) picked.Add("gemini");
            if (chkExpDeepSeek.Checked) picked.Add("deepseek");
            if (chkExpAiStudio.Checked) picked.Add("aistudio");
            if (chkExpCopilot.Checked) picked.Add("copilot");
            if (chkExpPerplexity.Checked) picked.Add("perplexity");
            return ChatExporters.All.Where(e => picked.Contains(e.Provider)).ToList();
        }

        private ExportOptions OptionsFor(string provider, bool archived, bool force, int? limit)
        {
            var pace = _exportSettings.PaceFor(provider);
            return new ExportOptions(txtExpOut.Text.Trim(), archived, force, limit, pace.PauseMs,
                pace.MaxChatsPerRun > 0 ? pace.MaxChatsPerRun : null);
        }

        /// <summary>True (after logging why) when the provider is still inside its mandatory cool-down.</summary>
        private bool InCooldown(string provider)
        {
            var left = _exportSettings.CooldownRemaining(provider, DateTimeOffset.UtcNow);
            if (left <= TimeSpan.Zero) return false;
            Log($"[{provider}] cool-down: wait {ExportSettings.Describe(left)} before reading from it again (Settings → Export pace).");
            return true;
        }

        private void SetBusy(bool busy, bool canStop)
        {
            _busy = busy;
            btnExpStart.Enabled = btnImport.Enabled = btnConvert.Enabled = btnLibLoad.Enabled = btnLibExport.Enabled = !busy;
            btnExpStop.Enabled = btnLibStop.Enabled = busy && canStop;
            btnLibRead.Enabled = !busy && CanReadSelected();
            UpdateBrowserState();
            if (!busy) progress.Value = 0;
        }

        /// <summary>Runs one long operation with the busy state, a cancel token and uniform error handling.</summary>
        private async Task RunBusyAsync(string what, bool canStop, Func<CancellationToken, Task> work)
        {
            SetBusy(true, canStop);
            _exportCts = new CancellationTokenSource();
            try { await work(_exportCts.Token); }
            catch (OperationCanceledException) { Log($"{what} stopped."); }
            catch (Exception ex)
            {
                LogError(what, ex);
                if (MigrationEngine.IsPageClosedError(ex)) await CloseBrowserAsync();   // the user closed the Chrome window
            }
            finally
            {
                _exportCts.Dispose();
                _exportCts = null;
                SetBusy(false, false);
                UpdateBrowserState();   // the browser may have moved to the background during a sign-in
            }
        }

        private async Task<BrowserSession> EnsureBrowserAsync()
        {
            if (_browser is not null) return _browser;
            var profile = string.IsNullOrWhiteSpace(txtProfile.Text) ? "default" : txtProfile.Text.Trim();
            Log("Launching Chrome… sign in to each site when asked; once signed in it moves to the background and the window can be closed.");
            _browser = await BrowserSession.LaunchAsync(BrowserEngine.Chrome, profileName: profile);
            UpdateBrowserState();
            return _browser;
        }

        private async Task CloseBrowserAsync()
        {
            var b = Interlocked.Exchange(ref _browser, null);
            if (b is not null) await b.DisposeAsync();
            _libPage = null;
            _libOnline = false;
            UpdateBrowserState();
        }

        private void UpdateBrowserState()
        {
            lblBrowserState.Text = _browser is null ? "Browser: closed" : _browser.IsHeadless ? "Browser: running in the background" : "Browser: open\nKeep it open until you're signed in";
            btnBrowserClose.Enabled = _browser is not null && !_busy;
        }

        private async void btnBrowserClose_Click(object? sender, EventArgs e)
        {
            await CloseBrowserAsync();
            Log("Browser closed.");
        }

        /// <summary>Logs a runner line and moves the progress bar when it is an "n/total" line.</summary>
        private void ExportLog(string message)
        {
            Log(message);
            if (ExportProgressLine.Match(message) is { Success: true } m)
            {
                Interlocked.Increment(ref _runReads);
                BeginInvoke(() =>
                {
                    progress.Maximum = Math.Max(1, int.Parse(m.Groups[2].Value));
                    progress.Value = Math.Min(int.Parse(m.Groups[1].Value), progress.Maximum);
                });
            }
        }

        private void btnExpBrowse_Click(object? sender, EventArgs e)
        {
            using var dlg = new FolderBrowserDialog { Description = "Choose the export folder", UseDescriptionForTitle = true, SelectedPath = txtExpOut.Text };
            if (dlg.ShowDialog(this) != DialogResult.OK) return;
            txtExpOut.Text = dlg.SelectedPath;
            SaveOutputDirectory();
        }

        private async void btnExpStart_Click(object? sender, EventArgs e)
        {
            var exporters = SelectedExporters();
            if (exporters.Count == 0) { Log("Pick at least one provider to export."); return; }
            if (txtExpOut.Text.Trim().Length == 0) { Log("Choose an output folder first."); return; }
            SaveOutputDirectory();

            await RunBusyAsync("Export", canStop: true, async ct =>
            {
                var writer = GetWriter();
                var limit = (int)numExpLimit.Value;
                var browser = await EnsureBrowserAsync();
                foreach (var exporter in exporters)
                {
                    ct.ThrowIfCancellationRequested();
                    if (InCooldown(exporter.Provider)) continue;
                    var options = OptionsFor(exporter.Provider, chkExpArchived.Checked, chkExpForce.Checked, limit > 0 ? limit : null);
                    var readsBefore = _runReads;
                    try
                    {
                        var r = await ChatExportRunner.RunAsync(browser, exporter, writer, options, ExportLog, ct);
                        Log($"[{exporter.Provider}] done: {r.Exported} exported, {r.Skipped} up to date, {r.Failed} failed (of {r.Listed}).");
                        if (_runReads > readsBefore) _exportSettings.MarkRun(exporter.Provider, DateTimeOffset.UtcNow);
                    }
                    catch (OperationCanceledException)
                    {
                        if (_runReads > readsBefore) _exportSettings.MarkRun(exporter.Provider, DateTimeOffset.UtcNow);
                        throw;
                    }
                    catch (Exception ex) when (!MigrationEngine.IsPageClosedError(ex)) { Log($"[{exporter.Provider}] export failed: {ex.Message}"); }
                }
                Log($"Export written to {writer.Root}");
            });
            InvalidateWriter();
        }

        private void btnExpStop_Click(object? sender, EventArgs e) => StopCurrent();
        private void btnLibStop_Click(object? sender, EventArgs e) => StopCurrent();

        private void StopCurrent()
        {
            btnExpStop.Enabled = btnLibStop.Enabled = false;
            Log("Stopping after the current chat…");
            _exportCts?.Cancel();
        }

        private void btnImportBrowse_Click(object? sender, EventArgs e)
        {
            using var dlg = new OpenFileDialog
            {
                Title = "Choose the provider's export download",
                Filter = "Official export (*.zip;*.json)|*.zip;*.json|All files (*.*)|*.*",
            };
            if (dlg.ShowDialog(this) == DialogResult.OK) txtImportPath.Text = dlg.FileName;
        }

        private async void btnImport_Click(object? sender, EventArgs e)
        {
            var provider = cmbImportProvider.SelectedItem as string;
            var path = txtImportPath.Text.Trim().Trim('"');
            if (provider is null || path.Length == 0 || txtExpOut.Text.Trim().Length == 0)
            {
                Log("Choose a provider, the export file/folder, and an output folder.");
                return;
            }

            await RunBusyAsync("Import", canStop: false, async _ =>
            {
                var writer = GetWriter();
                var force = chkExpForce.Checked;
                try
                {
                    var r = await Task.Run(() => OfficialExportImporter.ImportAsync(provider, path, writer, force, Log));
                    Log($"[{provider}] done: {r.Exported} imported, {r.Skipped} already up to date, {r.Failed} failed (of {r.Listed}).");
                    Log($"Export written to {writer.Root}");
                }
                catch (Exception ex) when (ex is FileNotFoundException or InvalidDataException or ArgumentException)
                {
                    Log($"Import failed: {ex.Message}");
                }
            });
            InvalidateWriter();
        }

        private async void btnConvert_Click(object? sender, EventArgs e)
        {
            if (txtExpOut.Text.Trim().Length == 0) { Log("Choose an output folder first."); return; }
            SaveOutputDirectory();
            var format = cmbConvertFormat.SelectedIndex switch
            {
                0 => "lmstudio",
                1 => "chatgpt",
                2 => "claudecode",
                _ => "all"
            };

            await RunBusyAsync("Convert", canStop: false, async _ =>
            {
                InvalidateWriter(); // pick up chats exported since the folder was last read
                var writer = GetWriter();
                await Task.Run(() => ChatConverters.Convert(format, writer, Log));
            });
        }
    }
}
