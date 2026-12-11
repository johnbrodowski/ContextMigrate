using ContextMigrate.Core.Export;
using ContextMigrate.Core.Models;
using Microsoft.Playwright;

namespace ContextMigrate
{
    /// <summary>Chats page: load a provider's chat list, review chats (from disk, or one paced read), tick the
    /// ones to export. Chats read for review are written without being requested a second time.</summary>
    public partial class Form1
    {
        private readonly ComboBox cmbLibProvider = new();
        private readonly Button btnLibLoad = new();
        private readonly Button btnLibOffline = new();
        private readonly TextBox txtLibFilter = new();
        private readonly Label lblLibCount = new();
        private readonly SplitContainer splitLib = new();
        private readonly ListView lstLib = new();
        private readonly Label lblPrevTitle = new();
        private readonly RichTextBox rtbPreview = new();
        private readonly Button btnLibRead = new();
        private readonly Button btnLibNew = new();
        private readonly Button btnLibAll = new();
        private readonly Button btnLibNone = new();
        private readonly Button btnLibExport = new();
        private readonly Button btnLibStop = new();

        private readonly List<ChatSummary> _libChats = [];
        private readonly HashSet<string> _libTicked = [];
        private readonly Dictionary<string, ExportedChat> _libRead = [];
        private IChatExporter? _libExporter;
        private IPage? _libPage;
        private bool _libOnline;          // chat list came from the site (can read/export), not just from disk
        private bool _libPopulating;
        private DateTimeOffset _lastReadAt = DateTimeOffset.MinValue;

        private const int PreviewMessageCap = 300;

        private string LibProvider => cmbLibProvider.SelectedItem as string ?? "";

        private void InitLibraryPage()
        {
            foreach (var (c, n) in new (Control, string)[] { (cmbLibProvider, nameof(cmbLibProvider)), (btnLibLoad, nameof(btnLibLoad)), (btnLibOffline, nameof(btnLibOffline)),
                (txtLibFilter, nameof(txtLibFilter)), (lstLib, nameof(lstLib)), (rtbPreview, nameof(rtbPreview)), (btnLibRead, nameof(btnLibRead)),
                (btnLibNew, nameof(btnLibNew)), (btnLibAll, nameof(btnLibAll)), (btnLibNone, nameof(btnLibNone)), (btnLibExport, nameof(btnLibExport)), (btnLibStop, nameof(btnLibStop)) })
                c.Name = n;
            var tbl = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 5 };
            tbl.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            for (var i = 0; i < 5; i++) tbl.RowStyles.Add(i == 3 ? new RowStyle(SizeType.Percent, 100) : new RowStyle(SizeType.AutoSize));

            tbl.Controls.Add(new Label { Text = "Chats", AutoSize = true, Tag = "h1" }, 0, 0);
            tbl.Controls.Add(new Label
            {
                Text = "Load a provider's chat list, read the ones you care about, and tick which to export.",
                AutoSize = true, Tag = "muted"
            }, 0, 1);

            cmbLibProvider.DropDownStyle = ComboBoxStyle.DropDownList;
            cmbLibProvider.Width = 120;
            cmbLibProvider.Margin = new Padding(0, 2, 12, 0);
            foreach (var e in ChatExporters.All) cmbLibProvider.Items.Add(e.Provider);
            cmbLibProvider.SelectedIndex = 0;
            cmbLibProvider.SelectedIndexChanged += (_, _) => ResetLibrary();

            Setup(btnLibLoad, "Load chat list", 150, primary: true, margin: new Padding(0, 0, 10, 0), click: btnLibLoad_Click);
            Setup(btnLibOffline, "Show exported", 130, margin: new Padding(0, 0, 18, 0), click: (_, _) => ShowExported());
            txtLibFilter.Width = 210;
            txtLibFilter.PlaceholderText = "Filter titles…";
            txtLibFilter.Margin = new Padding(0, 3, 14, 0);
            txtLibFilter.TextChanged += (_, _) => PopulateLibrary();
            lblLibCount.AutoSize = true;
            lblLibCount.Tag = "muted";
            lblLibCount.Margin = new Padding(0, 7, 0, 0);

            var bar = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, Margin = new Padding(0, 14, 0, 8) };
            bar.Controls.AddRange([cmbLibProvider, btnLibLoad, btnLibOffline, txtLibFilter, lblLibCount]);
            tbl.Controls.Add(bar, 0, 2);

            lstLib.Dock = DockStyle.Fill;
            lstLib.View = View.Details;
            lstLib.CheckBoxes = true;
            lstLib.FullRowSelect = true;
            lstLib.HideSelection = false;
            lstLib.MultiSelect = false;
            lstLib.BorderStyle = BorderStyle.FixedSingle;
            lstLib.Columns.Add("Title", 290);
            lstLib.Columns.Add("Updated", 100);
            lstLib.Columns.Add("Status", 84);
            lstLib.SizeChanged += (_, _) => lstLib.Columns[0].Width = Math.Max(120, lstLib.ClientSize.Width - 100 - 84);   // Title takes the rest
            lstLib.ItemChecked += lstLib_ItemChecked;
            lstLib.SelectedIndexChanged += (_, _) => ShowPreview();
            lstLib.DoubleClick += (_, _) => { if (btnLibRead.Enabled) btnLibRead_Click(null, EventArgs.Empty); };

            var right = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, Padding = new Padding(10, 0, 0, 0) };
            right.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            right.RowStyles.Add(new RowStyle(SizeType.Absolute, 26));
            right.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            right.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            lblPrevTitle.Dock = DockStyle.Fill;
            lblPrevTitle.AutoEllipsis = true;
            lblPrevTitle.Tag = "h2";
            lblPrevTitle.Text = "Select a chat";
            rtbPreview.Dock = DockStyle.Fill;
            rtbPreview.ReadOnly = true;
            rtbPreview.BorderStyle = BorderStyle.FixedSingle;
            rtbPreview.BackColor = Color.White;
            rtbPreview.Margin = new Padding(0);
            Setup(btnLibRead, "Read this chat (one request)", 230, margin: new Padding(0, 8, 0, 0), click: btnLibRead_Click);
            btnLibRead.Enabled = false;
            right.Controls.Add(lblPrevTitle, 0, 0);
            right.Controls.Add(rtbPreview, 0, 1);
            right.Controls.Add(btnLibRead, 0, 2);

            splitLib.Dock = DockStyle.Fill;
            splitLib.SplitterWidth = 6;
            splitLib.Panel1.Controls.Add(lstLib);
            splitLib.Panel2.Controls.Add(right);
            splitLib.Margin = new Padding(0);
            var splitSet = false;
            splitLib.SizeChanged += (_, _) =>
            {
                if (splitSet || splitLib.Width < 700) return;
                splitSet = true;
                splitLib.Panel1MinSize = 300;     // set once the control has a real width (setting them earlier throws)
                splitLib.Panel2MinSize = 260;
                splitLib.SplitterDistance = (int)(splitLib.Width * 0.56);
            };
            tbl.Controls.Add(splitLib, 0, 3);

            Setup(btnLibNew, "Tick new && changed", 170, margin: new Padding(0, 0, 8, 0), click: (_, _) => TickWhere(c => StatusOf(c) is "new" or "changed"));
            Setup(btnLibAll, "Tick all shown", 130, margin: new Padding(0, 0, 8, 0), click: (_, _) => TickWhere(_ => true));
            Setup(btnLibNone, "Clear ticks", 110, margin: new Padding(0, 0, 40, 0), click: (_, _) => { _libTicked.Clear(); PopulateLibrary(); });
            Setup(btnLibExport, "Export ticked", 150, primary: true, margin: new Padding(0, 0, 8, 0), click: btnLibExport_Click);
            Setup(btnLibStop, "Stop", 90, margin: Padding.Empty, click: btnLibStop_Click);
            btnLibStop.Enabled = false;
            var actions = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, Margin = new Padding(0, 10, 0, 0) };
            actions.Controls.AddRange([btnLibNew, btnLibAll, btnLibNone, btnLibExport, btnLibStop]);
            tbl.Controls.Add(actions, 0, 4);

            pageLibrary.Controls.Add(tbl);
            StyleChildren(pageLibrary);
            ResetLibrary();
        }

        private static void Setup(Button b, string text, int width, bool primary = false, Padding? margin = null, EventHandler? click = null)
        {
            b.Text = text;
            b.Size = new Size(width, primary ? 38 : 34);
            b.Margin = margin ?? Padding.Empty;
            if (primary) b.Tag = "primary";
            if (click is not null) b.Click += click;
        }

        private void navLibrary_Click(object? sender, EventArgs e) => ShowPage(pageLibrary, navLibrary);

        /// <summary>Provider changed: forget the loaded list, ticks and previews (they belong to the old provider).</summary>
        private void ResetLibrary()
        {
            _libChats.Clear();
            _libTicked.Clear();
            _libRead.Clear();
            _libOnline = false;
            _libExporter = null;
            PopulateLibrary();
            ShowPreview();
        }

        private string StatusOf(ChatSummary c)
        {
            var w = GetWriter();
            if (w.IsUpToDate(LibProvider, c)) return "exported";
            if (_libRead.ContainsKey(c.Id)) return "read";
            return w.Has(LibProvider, c.Id) ? "changed" : "new";
        }

        private void PopulateLibrary()
        {
            var filter = txtLibFilter.Text.Trim();
            _libPopulating = true;
            lstLib.BeginUpdate();
            lstLib.Items.Clear();
            var shown = 0;
            foreach (var c in _libChats)
            {
                if (filter.Length > 0 && !c.Title.Contains(filter, StringComparison.OrdinalIgnoreCase)) continue;
                var status = StatusOf(c);
                var item = new ListViewItem(string.IsNullOrWhiteSpace(c.Title) ? "(untitled)" : c.Title)
                {
                    Tag = c,
                    Checked = _libTicked.Contains(c.Id),
                    UseItemStyleForSubItems = false,
                };
                item.SubItems.Add(c.UpdatedAt?.LocalDateTime.ToString("yyyy-MM-dd") ?? "");
                var sub = item.SubItems.Add(status);
                sub.ForeColor = status switch { "exported" => Muted, "read" => Accent, _ => Ink };
                lstLib.Items.Add(item);
                shown++;
            }
            lstLib.EndUpdate();
            _libPopulating = false;
            lblLibCount.Text = _libChats.Count == 0 ? "" : $"{shown} shown · {_libTicked.Count} ticked";
        }

        private void lstLib_ItemChecked(object? sender, ItemCheckedEventArgs e)
        {
            if (_libPopulating || e.Item.Tag is not ChatSummary c) return;
            if (e.Item.Checked) _libTicked.Add(c.Id); else _libTicked.Remove(c.Id);
            lblLibCount.Text = $"{lstLib.Items.Count} shown · {_libTicked.Count} ticked";
        }

        private void TickWhere(Func<ChatSummary, bool> pick)
        {
            foreach (ListViewItem item in lstLib.Items)
                if (item.Tag is ChatSummary c && pick(c)) _libTicked.Add(c.Id);
            PopulateLibrary();
        }

        /// <summary>Lists what is already on disk for this provider — no browser, no requests.</summary>
        private void ShowExported()
        {
            if (txtExpOut.Text.Trim().Length == 0) { Log("Choose an output folder first."); return; }
            InvalidateWriter();
            _libChats.Clear();
            _libTicked.Clear();
            _libOnline = false;
            foreach (var e in GetWriter().Entries(LibProvider))
                _libChats.Add(new ChatSummary(e.Id, e.Title, e.CreatedAt, e.UpdatedAt));
            PopulateLibrary();
            Log($"[{LibProvider}] {_libChats.Count} exported chats on disk (review only — load the chat list to export more).");
        }

        private async void btnLibLoad_Click(object? sender, EventArgs e)
        {
            var exporter = ChatExporters.Find(LibProvider);
            if (exporter is null) return;
            if (txtExpOut.Text.Trim().Length == 0) { Log("Choose an output folder on the Export page first."); return; }

            await RunBusyAsync("Load chat list", canStop: true, async ct =>
            {
                var browser = await EnsureBrowserAsync();
                var page = await ChatExportRunner.OpenProviderAsync(browser, exporter, Log, ct);
                var chats = await ChatListCache.ListAsync(page, exporter, GetWriter().Root, chkExpArchived.Checked,
                    full: chkExpForce.Checked, Log, ct);
                InvalidateWriter();
                _libExporter = exporter;
                _libPage = page;
                _libChats.Clear();
                _libChats.AddRange(chats);
                _libTicked.Clear();
                _libRead.Clear();
                _libOnline = true;
                PopulateLibrary();
                Log($"[{exporter.Provider}] {chats.Count} chats listed. Select one to review it, tick the ones to export.");
            });
            ShowPreview();
        }

        private ExportedChat? Resolve(ChatSummary c) =>
            _libRead.TryGetValue(c.Id, out var read) ? read : GetWriter().TryRead(LibProvider, c.Id);

        private ChatSummary? Selected() => lstLib.SelectedItems.Count > 0 ? lstLib.SelectedItems[0].Tag as ChatSummary : null;

        private bool CanReadSelected() =>
            _libOnline && Selected() is { } c && !_busy && StatusOf(c) is "new" or "changed";

        private void ShowPreview()
        {
            if (Selected() is not { } c)
            {
                lblPrevTitle.Text = "Select a chat";
                rtbPreview.Text = "";
                btnLibRead.Enabled = false;
                return;
            }

            lblPrevTitle.Text = string.IsNullOrWhiteSpace(c.Title) ? "(untitled)" : c.Title;
            if (Resolve(c) is { } chat)
            {
                RenderChat(chat);
            }
            else
            {
                rtbPreview.Text = _libOnline
                    ? "Not exported yet.\n\nClick “Read this chat” to load it here. That is one request, paced like an export. Nothing is saved until you export it."
                    : "Not on disk.";
            }
            btnLibRead.Enabled = CanReadSelected();
        }

        private void RenderChat(ExportedChat chat)
        {
            rtbPreview.SuspendLayout();
            rtbPreview.Clear();
            var bold = new Font(rtbPreview.Font, FontStyle.Bold);
            foreach (var m in chat.Messages.Take(PreviewMessageCap))
            {
                var user = m.Role == Role.User;
                rtbPreview.SelectionStart = rtbPreview.TextLength;
                rtbPreview.SelectionColor = user ? Accent : Ink;
                rtbPreview.SelectionFont = bold;
                rtbPreview.AppendText((user ? "You" : "Assistant") + (m.Timestamp is { } t ? "  ·  " + t.LocalDateTime.ToString("yyyy-MM-dd HH:mm") : "") + "\n");
                rtbPreview.SelectionStart = rtbPreview.TextLength;
                rtbPreview.SelectionColor = Ink;
                rtbPreview.SelectionFont = rtbPreview.Font;
                rtbPreview.AppendText(m.Content + "\n\n");
            }
            if (chat.Messages.Count > PreviewMessageCap)
                rtbPreview.AppendText($"… {chat.Messages.Count - PreviewMessageCap} more messages (all of them are in the exported file).");
            rtbPreview.SelectionStart = 0;
            rtbPreview.ScrollToCaret();
            rtbPreview.ResumeLayout();
        }

        private async void btnLibRead_Click(object? sender, EventArgs e)
        {
            if (!_libOnline || _libExporter is null || _libPage is null || Selected() is not { } c) return;
            var provider = _libExporter.Provider;
            if (InCooldown(provider)) return;
            var page = _libPage;
            var exporter = _libExporter;

            await RunBusyAsync("Read chat", canStop: true, async ct =>
            {
                var pace = _exportSettings.PaceFor(provider);
                // Reviewing is paced exactly like exporting: no back-to-back reads.
                if (DateTimeOffset.UtcNow - _lastReadAt < TimeSpan.FromMilliseconds(pace.PauseMs))
                {
                    Log($"[{provider}] pacing — a short wait before the next read…");
                    await ChatExportRunner.PauseBeforeReadAsync(pace.PauseMs, ct);
                }
                var chat = await ChatExportRunner.ReadChatAsync(page, exporter, c, ct);
                _lastReadAt = DateTimeOffset.UtcNow;
                _libRead[c.Id] = chat;
                Log($"[{provider}] read {chat.Messages.Count} messages: {c.Title}");
            });
            PopulateLibraryKeepingSelection(c.Id);
        }

        private void PopulateLibraryKeepingSelection(string id)
        {
            PopulateLibrary();
            foreach (ListViewItem item in lstLib.Items)
                if (item.Tag is ChatSummary c && c.Id == id) { item.Selected = true; item.EnsureVisible(); break; }
            ShowPreview();
        }

        private async void btnLibExport_Click(object? sender, EventArgs e)
        {
            if (!_libOnline || _libExporter is null || _libPage is null) { Log("Load the chat list first (it must come from the site to export)."); return; }
            var picked = _libChats.Where(c => _libTicked.Contains(c.Id)).ToList();
            if (picked.Count == 0) { Log("Tick at least one chat to export."); return; }
            var exporter = _libExporter;
            var page = _libPage;
            var provider = exporter.Provider;
            if (InCooldown(provider)) return;
            SaveOutputDirectory();

            await RunBusyAsync("Export", canStop: true, async ct =>
            {
                var writer = GetWriter();
                var force = chkExpForce.Checked;
                var options = OptionsFor(provider, archived: false, force, limit: null);
                var readsBefore = _runReads;
                try
                {
                    var r = await ChatExportRunner.ExportChatsAsync(page, exporter, writer, options, picked, ExportLog, ct, _libRead);
                    _lastReadAt = DateTimeOffset.UtcNow;
                    Log($"[{provider}] done: {r.Exported} exported, {r.Skipped} up to date, {r.Failed} failed (of {picked.Count} ticked).");
                    Log($"Export written to {writer.Root}");
                }
                finally
                {
                    // Chats written from an earlier review made no request; only real reads start the cool-down.
                    var cached = picked.Count(c => _libRead.ContainsKey(c.Id));
                    if (_runReads - readsBefore - cached > 0) _exportSettings.MarkRun(provider, DateTimeOffset.UtcNow);
                }
            });
            InvalidateWriter();
            _libTicked.RemoveWhere(id => GetWriter().Has(provider, id) && _libChats.Any(c => c.Id == id && GetWriter().IsUpToDate(provider, c)));
            PopulateLibrary();
            ShowPreview();
        }
    }
}
