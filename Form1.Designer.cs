namespace ContextMigrate
{
    partial class Form1
    {
        /// <summary>
        ///  Required designer variable.
        /// </summary>
        private System.ComponentModel.IContainer components = null;

        /// <summary>
        ///  Clean up any resources being used.
        /// </summary>
        /// <param name="disposing">true if managed resources should be disposed; otherwise, false.</param>
        protected override void Dispose(bool disposing)
        {
            if (disposing && (components != null))
            {
                components.Dispose();
            }
            base.Dispose(disposing);
        }

        #region Windows Form Designer generated code

        /// <summary>
        ///  Required method for Designer support - do not modify
        ///  the contents of this method with the code editor.
        /// </summary>
        private void InitializeComponent()
        {
            pnlSidebar = new Panel();
            lblBrand = new Label();
            lblBrandSub = new Label();
            navExport = new Button();
            navLibrary = new Button();
            pnlBrowser = new Panel();
            lblBrowserState = new Label();
            btnBrowserClose = new Button();
            pageLibrary = new Panel();
            lblPaceTitle = new Label();
            lblPaceHint = new Label();
            tblPace = new TableLayoutPanel();
            navMigrate = new Button();
            navSettings = new Button();
            navChat = new Button();
            pnlMain = new Panel();
            pnlPages = new Panel();
            pnlLog = new Panel();
            progress = new ProgressBar();
            txtLog = new TextBox();
            // Export page
            pageExport = new Panel();
            tblExport = new TableLayoutPanel();
            lblExportTitle = new Label();
            lblExportSub = new Label();
            lblExpProviders = new Label();
            flowExpProviders = new FlowLayoutPanel();
            chkExpClaude = new CheckBox();
            chkExpChatGpt = new CheckBox();
            chkExpGemini = new CheckBox();
            chkExpGrok = new CheckBox();
            chkExpDeepSeek = new CheckBox();
            chkExpAiStudio = new CheckBox();
            chkExpCopilot = new CheckBox();
            chkExpPerplexity = new CheckBox();
            lblExpOut = new Label();
            tblExpOut = new TableLayoutPanel();
            txtExpOut = new TextBox();
            btnExpBrowse = new Button();
            lblExpOptions = new Label();
            flowExpOptions = new FlowLayoutPanel();
            chkExpArchived = new CheckBox();
            chkExpForce = new CheckBox();
            lblExpLimit = new Label();
            numExpLimit = new NumericUpDown();
            flowExpButtons = new FlowLayoutPanel();
            btnExpStart = new Button();
            btnExpStop = new Button();
            lblExpHint = new Label();
            lblImportTitle = new Label();
            tblImport = new TableLayoutPanel();
            cmbImportProvider = new ComboBox();
            txtImportPath = new TextBox();
            btnImportBrowse = new Button();
            btnImport = new Button();
            lblImportHint = new Label();
            lblConvertTitle = new Label();
            tblConvert = new TableLayoutPanel();
            cmbConvertFormat = new ComboBox();
            btnConvert = new Button();
            lblConvertHint = new Label();
            // Migrate page
            pageMigrate = new Panel();
            tblMigrate = new TableLayoutPanel();
            lblMigTitle = new Label();
            lblMigSub = new Label();
            tblMigPick = new TableLayoutPanel();
            lblSource = new Label();
            lblDestination = new Label();
            lblEngine = new Label();
            cmbSource = new ComboBox();
            cmbDestination = new ComboBox();
            cmbEngine = new ComboBox();
            flowMigButtons = new FlowLayoutPanel();
            btnMigrate = new Button();
            btnCapture = new Button();
            lblPreamble = new Label();
            txtPreamble = new TextBox();
            lblTrailing = new Label();
            txtTrailing = new TextBox();
            // Settings page
            pageSettings = new Panel();
            tblSettings = new TableLayoutPanel();
            lblSetTitle = new Label();
            lblSetSub = new Label();
            lblProfile = new Label();
            txtProfile = new TextBox();
            lblSetOptions = new Label();
            chkDryRun = new CheckBox();
            chkReplay = new CheckBox();
            chkCaptureNet = new CheckBox();
            btnUpdateBrowsers = new Button();
            lblSetDev = new Label();
            chkShowChat = new CheckBox();
            lblShowChatHint = new Label();
            // Test chat page
            pageChat = new Panel();
            tblChat = new TableLayoutPanel();
            lblChatTitle = new Label();
            flowChatTop = new FlowLayoutPanel();
            lblChatProvider = new Label();
            cmbChatProvider = new ComboBox();
            lblChatModel = new Label();
            txtChatModel = new TextBox();
            btnChatOpen = new Button();
            flowChatSession = new FlowLayoutPanel();
            lblChatSession = new Label();
            cmbChatSession = new ComboBox();
            btnChatAddSession = new Button();
            chkChatUseProxy = new CheckBox();
            lblChatAnon = new Label();
            cmbChatAnon = new ComboBox();
            btnChatChangeProxy = new Button();
            txtChatLog = new TextBox();
            tblChatInput = new TableLayoutPanel();
            txtChatInput = new TextBox();
            btnChatSend = new Button();
            ((System.ComponentModel.ISupportInitialize)numExpLimit).BeginInit();
            pnlSidebar.SuspendLayout();
            pnlMain.SuspendLayout();
            pnlPages.SuspendLayout();
            pnlLog.SuspendLayout();
            pageExport.SuspendLayout();
            tblExport.SuspendLayout();
            flowExpProviders.SuspendLayout();
            tblExpOut.SuspendLayout();
            flowExpOptions.SuspendLayout();
            flowExpButtons.SuspendLayout();
            tblImport.SuspendLayout();
            tblConvert.SuspendLayout();
            pageMigrate.SuspendLayout();
            tblMigrate.SuspendLayout();
            tblMigPick.SuspendLayout();
            flowMigButtons.SuspendLayout();
            pageSettings.SuspendLayout();
            tblSettings.SuspendLayout();
            pageChat.SuspendLayout();
            tblChat.SuspendLayout();
            flowChatTop.SuspendLayout();
            flowChatSession.SuspendLayout();
            tblChatInput.SuspendLayout();
            SuspendLayout();
            //
            // pnlSidebar
            //
            pnlSidebar.Controls.Add(pnlBrowser);
            pnlSidebar.Controls.Add(navChat);
            pnlSidebar.Controls.Add(navSettings);
            pnlSidebar.Controls.Add(navMigrate);
            pnlSidebar.Controls.Add(navLibrary);
            pnlSidebar.Controls.Add(navExport);
            pnlSidebar.Controls.Add(lblBrandSub);
            pnlSidebar.Controls.Add(lblBrand);
            pnlSidebar.Dock = DockStyle.Left;
            pnlSidebar.Name = "pnlSidebar";
            pnlSidebar.Size = new Size(200, 690);
            pnlSidebar.TabIndex = 1;
            //
            // lblBrand
            //
            lblBrand.Dock = DockStyle.Top;
            lblBrand.Name = "lblBrand";
            lblBrand.Padding = new Padding(20, 22, 0, 0);
            lblBrand.Size = new Size(200, 56);
            lblBrand.Tag = "brand";
            lblBrand.Text = "ContextMigrate";
            //
            // lblBrandSub
            //
            lblBrandSub.Dock = DockStyle.Top;
            lblBrandSub.Name = "lblBrandSub";
            lblBrandSub.Padding = new Padding(20, 0, 0, 0);
            lblBrandSub.Size = new Size(200, 40);
            lblBrandSub.Tag = "brandsub";
            lblBrandSub.Text = "Chat export && migration";
            //
            // navExport
            //
            navExport.Dock = DockStyle.Top;
            navExport.Name = "navExport";
            navExport.Size = new Size(200, 44);
            navExport.TabIndex = 0;
            navExport.Tag = "nav";
            navExport.Text = "Export";
            navExport.Click += navExport_Click;
            //
            // navLibrary
            //
            navLibrary.Dock = DockStyle.Top;
            navLibrary.Name = "navLibrary";
            navLibrary.Size = new Size(200, 44);
            navLibrary.TabIndex = 4;
            navLibrary.Tag = "nav";
            navLibrary.Text = "Chats";
            navLibrary.Click += navLibrary_Click;
            //
            // pnlBrowser
            //
            pnlBrowser.Controls.Add(lblBrowserState);
            pnlBrowser.Controls.Add(btnBrowserClose);
            pnlBrowser.Dock = DockStyle.Bottom;
            pnlBrowser.Name = "pnlBrowser";
            pnlBrowser.Padding = new Padding(20, 6, 16, 14);
            pnlBrowser.Size = new Size(200, 84);
            //
            // lblBrowserState
            //
            lblBrowserState.Dock = DockStyle.Fill;
            lblBrowserState.Name = "lblBrowserState";
            lblBrowserState.Tag = "brandsub";
            lblBrowserState.Text = "Browser: closed";
            lblBrowserState.TextAlign = ContentAlignment.MiddleLeft;
            //
            // btnBrowserClose
            //
            btnBrowserClose.Dock = DockStyle.Bottom;
            btnBrowserClose.Enabled = false;
            btnBrowserClose.Name = "btnBrowserClose";
            btnBrowserClose.Size = new Size(164, 32);
            btnBrowserClose.Tag = "navaction";
            btnBrowserClose.Text = "Close browser";
            btnBrowserClose.Click += btnBrowserClose_Click;
            //
            // navMigrate
            //
            navMigrate.Dock = DockStyle.Top;
            navMigrate.Name = "navMigrate";
            navMigrate.Size = new Size(200, 44);
            navMigrate.TabIndex = 1;
            navMigrate.Tag = "nav";
            navMigrate.Text = "Migrate (experimental)";
            navMigrate.Click += navMigrate_Click;
            //
            // navSettings
            //
            navSettings.Dock = DockStyle.Top;
            navSettings.Name = "navSettings";
            navSettings.Size = new Size(200, 44);
            navSettings.TabIndex = 2;
            navSettings.Tag = "nav";
            navSettings.Text = "Settings";
            navSettings.Click += navSettings_Click;
            //
            // navChat
            //
            navChat.Dock = DockStyle.Top;
            navChat.Name = "navChat";
            navChat.Size = new Size(200, 44);
            navChat.TabIndex = 3;
            navChat.Tag = "nav";
            navChat.Text = "Test chat";
            navChat.Visible = false;
            navChat.Click += navChat_Click;
            //
            // pnlMain
            //
            pnlMain.Controls.Add(pnlPages);
            pnlMain.Controls.Add(progress);
            pnlMain.Controls.Add(pnlLog);
            pnlMain.Dock = DockStyle.Fill;
            pnlMain.Name = "pnlMain";
            pnlMain.TabIndex = 0;
            //
            // pnlPages
            //
            pnlPages.Controls.Add(pageExport);
            pnlPages.Controls.Add(pageLibrary);
            pnlPages.Controls.Add(pageMigrate);
            pnlPages.Controls.Add(pageSettings);
            pnlPages.Controls.Add(pageChat);
            pnlPages.Dock = DockStyle.Fill;
            pnlPages.Name = "pnlPages";
            pnlPages.TabIndex = 0;
            //
            // pnlLog
            //
            pnlLog.Controls.Add(txtLog);
            pnlLog.Dock = DockStyle.Bottom;
            pnlLog.Name = "pnlLog";
            pnlLog.Padding = new Padding(14, 8, 14, 8);
            pnlLog.Size = new Size(760, 104);
            pnlLog.TabIndex = 1;
            //
            // progress
            //
            progress.Dock = DockStyle.Bottom;
            progress.Name = "progress";
            progress.Size = new Size(760, 6);
            progress.Style = ProgressBarStyle.Continuous;
            progress.TabIndex = 0;
            //
            // txtLog
            //
            txtLog.BorderStyle = BorderStyle.None;
            txtLog.Dock = DockStyle.Fill;
            txtLog.Multiline = true;
            txtLog.Name = "txtLog";
            txtLog.ReadOnly = true;
            txtLog.ScrollBars = ScrollBars.Vertical;
            txtLog.TabIndex = 1;
            //
            // pageExport
            //
            pageExport.Controls.Add(tblExport);
            pageExport.Dock = DockStyle.Fill;
            pageExport.Name = "pageExport";
            pageExport.Padding = new Padding(28, 14, 28, 8);
            pageExport.AutoScroll = true;
            //
            // tblExport
            //
            tblExport.AutoSize = true;
            tblExport.ColumnCount = 1;
            tblExport.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            tblExport.Controls.Add(lblExportTitle, 0, 0);
            tblExport.Controls.Add(lblExportSub, 0, 1);
            tblExport.Controls.Add(lblExpProviders, 0, 2);
            tblExport.Controls.Add(flowExpProviders, 0, 3);
            tblExport.Controls.Add(lblExpOut, 0, 4);
            tblExport.Controls.Add(tblExpOut, 0, 5);
            tblExport.Controls.Add(lblExpOptions, 0, 6);
            tblExport.Controls.Add(flowExpOptions, 0, 7);
            tblExport.Controls.Add(flowExpButtons, 0, 8);
            tblExport.Controls.Add(lblExpHint, 0, 9);
            tblExport.Controls.Add(lblImportTitle, 0, 10);
            tblExport.Controls.Add(tblImport, 0, 11);
            tblExport.Controls.Add(lblImportHint, 0, 12);
            tblExport.Controls.Add(lblConvertTitle, 0, 13);
            tblExport.Controls.Add(tblConvert, 0, 14);
            tblExport.Controls.Add(lblConvertHint, 0, 15);
            tblExport.Dock = DockStyle.Top;
            tblExport.Name = "tblExport";
            tblExport.RowCount = 16;
            for (var i = 0; i < 16; i++) tblExport.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            //
            // lblExportTitle
            //
            lblExportTitle.AutoSize = true;
            lblExportTitle.Name = "lblExportTitle";
            lblExportTitle.Tag = "h1";
            lblExportTitle.Text = "Export chats";
            //
            // lblExportSub
            //
            lblExportSub.AutoSize = true;
            lblExportSub.Name = "lblExportSub";
            lblExportSub.Tag = "muted";
            lblExportSub.Text = "Reads each chat from the signed-in site, slowly, and saves JSON you can load into your own search or RAG.";
            //
            // lblExpProviders
            //
            lblExpProviders.AutoSize = true;
            lblExpProviders.Margin = new Padding(0, 10, 0, 3);
            lblExpProviders.Name = "lblExpProviders";
            lblExpProviders.Tag = "h2";
            lblExpProviders.Text = "Providers";
            //
            // flowExpProviders
            //
            flowExpProviders.AutoSize = true;
            flowExpProviders.Controls.Add(chkExpClaude);
            flowExpProviders.Controls.Add(chkExpChatGpt);
            flowExpProviders.Controls.Add(chkExpGemini);
            flowExpProviders.Controls.Add(chkExpGrok);
            flowExpProviders.Controls.Add(chkExpDeepSeek);
            flowExpProviders.Controls.Add(chkExpAiStudio);
            flowExpProviders.Controls.Add(chkExpCopilot);
            flowExpProviders.Controls.Add(chkExpPerplexity);
            flowExpProviders.Dock = DockStyle.Fill;
            flowExpProviders.Margin = new Padding(0);
            flowExpProviders.Name = "flowExpProviders";
            //
            // chkExpClaude
            //
            chkExpClaude.AutoSize = true;
            chkExpClaude.Checked = true;
            chkExpClaude.CheckState = CheckState.Checked;
            chkExpClaude.Margin = new Padding(0, 0, 8, 0);
            chkExpClaude.Name = "chkExpClaude";
            chkExpClaude.Text = "Claude";
            //
            // chkExpChatGpt
            //
            chkExpChatGpt.AutoSize = true;
            chkExpChatGpt.Margin = new Padding(0, 0, 8, 0);
            chkExpChatGpt.Name = "chkExpChatGpt";
            chkExpChatGpt.Text = "ChatGPT";
            //
            // chkExpGemini
            //
            chkExpGemini.AutoSize = true;
            chkExpGemini.Checked = true;
            chkExpGemini.CheckState = CheckState.Checked;
            chkExpGemini.Margin = new Padding(0, 0, 8, 0);
            chkExpGemini.Name = "chkExpGemini";
            chkExpGemini.Text = "Gemini";
            //
            // chkExpGrok
            //
            chkExpGrok.AutoSize = true;
            chkExpGrok.Checked = true;
            chkExpGrok.CheckState = CheckState.Checked;
            chkExpGrok.Margin = new Padding(0, 0, 8, 0);
            chkExpGrok.Name = "chkExpGrok";
            chkExpGrok.Text = "Grok";
            //
            // chkExpDeepSeek
            //
            chkExpDeepSeek.AutoSize = true;
            chkExpDeepSeek.Margin = new Padding(0, 0, 8, 0);
            chkExpDeepSeek.Name = "chkExpDeepSeek";
            chkExpDeepSeek.Text = "DeepSeek";
            //
            // chkExpAiStudio
            //
            chkExpAiStudio.AutoSize = true;
            chkExpAiStudio.Margin = new Padding(0, 0, 8, 0);
            chkExpAiStudio.Name = "chkExpAiStudio";
            chkExpAiStudio.Text = "AI Studio";
            //
            // chkExpCopilot
            //
            chkExpCopilot.AutoSize = true;
            chkExpCopilot.Margin = new Padding(0, 0, 8, 0);
            chkExpCopilot.Name = "chkExpCopilot";
            chkExpCopilot.Text = "Copilot";
            //
            // chkExpPerplexity
            //
            chkExpPerplexity.AutoSize = true;
            chkExpPerplexity.Margin = new Padding(0, 0, 8, 0);
            chkExpPerplexity.Name = "chkExpPerplexity";
            chkExpPerplexity.Text = "Perplexity";
            //
            // lblExpOut
            //
            lblExpOut.AutoSize = true;
            lblExpOut.Margin = new Padding(0, 10, 0, 3);
            lblExpOut.Name = "lblExpOut";
            lblExpOut.Tag = "h2";
            lblExpOut.Text = "Output folder";
            //
            // tblExpOut
            //
            tblExpOut.AutoSize = true;
            tblExpOut.ColumnCount = 2;
            tblExpOut.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            tblExpOut.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            tblExpOut.Controls.Add(txtExpOut, 0, 0);
            tblExpOut.Controls.Add(btnExpBrowse, 1, 0);
            tblExpOut.Dock = DockStyle.Fill;
            tblExpOut.Margin = new Padding(0);
            tblExpOut.Name = "tblExpOut";
            tblExpOut.RowCount = 1;
            tblExpOut.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            //
            // txtExpOut
            //
            txtExpOut.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            txtExpOut.Margin = new Padding(0, 0, 8, 0);
            txtExpOut.Name = "txtExpOut";
            //
            // btnExpBrowse
            //
            btnExpBrowse.Margin = new Padding(0);
            btnExpBrowse.Name = "btnExpBrowse";
            btnExpBrowse.Size = new Size(96, 32);
            btnExpBrowse.Text = "Browse…";
            btnExpBrowse.Click += btnExpBrowse_Click;
            //
            // lblExpOptions
            //
            lblExpOptions.AutoSize = true;
            lblExpOptions.Margin = new Padding(0, 10, 0, 3);
            lblExpOptions.Name = "lblExpOptions";
            lblExpOptions.Tag = "h2";
            lblExpOptions.Text = "Options";
            //
            // flowExpOptions
            //
            flowExpOptions.AutoSize = true;
            flowExpOptions.Controls.Add(chkExpArchived);
            flowExpOptions.Controls.Add(chkExpForce);
            flowExpOptions.Controls.Add(lblExpLimit);
            flowExpOptions.Controls.Add(numExpLimit);
            flowExpOptions.Dock = DockStyle.Fill;
            flowExpOptions.Margin = new Padding(0);
            flowExpOptions.Name = "flowExpOptions";
            //
            // chkExpArchived
            //
            chkExpArchived.AutoSize = true;
            chkExpArchived.Margin = new Padding(0, 4, 18, 0);
            chkExpArchived.Name = "chkExpArchived";
            chkExpArchived.Text = "Include archived";
            //
            // chkExpForce
            //
            chkExpForce.AutoSize = true;
            chkExpForce.Margin = new Padding(0, 4, 24, 0);
            chkExpForce.Name = "chkExpForce";
            chkExpForce.Text = "Re-read everything";
            //
            // lblExpLimit
            //
            lblExpLimit.AutoSize = true;
            lblExpLimit.Margin = new Padding(0, 6, 6, 0);
            lblExpLimit.Name = "lblExpLimit";
            lblExpLimit.Tag = "muted";
            lblExpLimit.Text = "Limit (0 = all)";
            //
            // numExpLimit
            //
            numExpLimit.Margin = new Padding(0, 2, 24, 0);
            numExpLimit.Maximum = new decimal(new int[] { 100000, 0, 0, 0 });
            numExpLimit.Name = "numExpLimit";
            numExpLimit.Size = new Size(72, 25);
            //
            // flowExpButtons
            //
            flowExpButtons.AutoSize = true;
            flowExpButtons.Controls.Add(btnExpStart);
            flowExpButtons.Controls.Add(btnExpStop);
            flowExpButtons.Dock = DockStyle.Fill;
            flowExpButtons.Margin = new Padding(0, 12, 0, 0);
            flowExpButtons.Name = "flowExpButtons";
            //
            // btnExpStart
            //
            btnExpStart.Margin = new Padding(0, 0, 10, 0);
            btnExpStart.Name = "btnExpStart";
            btnExpStart.Size = new Size(170, 32);
            btnExpStart.Tag = "primary";
            btnExpStart.Text = "Start export";
            btnExpStart.Click += btnExpStart_Click;
            //
            // btnExpStop
            //
            btnExpStop.Enabled = false;
            btnExpStop.Margin = new Padding(0);
            btnExpStop.Name = "btnExpStop";
            btnExpStop.Size = new Size(100, 32);
            btnExpStop.Text = "Stop";
            btnExpStop.Click += btnExpStop_Click;
            //
            // lblExpHint
            //
            lblExpHint.Dock = DockStyle.Fill;
            lblExpHint.Margin = new Padding(0, 6, 0, 0);
            lblExpHint.Name = "lblExpHint";
            lblExpHint.Size = new Size(700, 38);
            lblExpHint.Tag = "muted";
            lblExpHint.Text = "Sign in to each site in the Chrome window when asked, and keep it open until the export ends. Unchanged chats are skipped. Pace and caps: Settings → Export pace.";
            //
            // lblImportTitle
            //
            lblImportTitle.AutoSize = true;
            lblImportTitle.Margin = new Padding(0, 12, 0, 3);
            lblImportTitle.Name = "lblImportTitle";
            lblImportTitle.Tag = "h2";
            lblImportTitle.Text = "Import an official export";
            //
            // tblImport
            //
            tblImport.AutoSize = true;
            tblImport.ColumnCount = 4;
            tblImport.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            tblImport.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            tblImport.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            tblImport.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            tblImport.Controls.Add(cmbImportProvider, 0, 0);
            tblImport.Controls.Add(txtImportPath, 1, 0);
            tblImport.Controls.Add(btnImportBrowse, 2, 0);
            tblImport.Controls.Add(btnImport, 3, 0);
            tblImport.Dock = DockStyle.Fill;
            tblImport.Margin = new Padding(0);
            tblImport.Name = "tblImport";
            tblImport.RowCount = 1;
            tblImport.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            //
            // cmbImportProvider
            //
            cmbImportProvider.Anchor = AnchorStyles.Left;
            cmbImportProvider.DropDownStyle = ComboBoxStyle.DropDownList;
            cmbImportProvider.Margin = new Padding(0, 0, 8, 0);
            cmbImportProvider.Name = "cmbImportProvider";
            cmbImportProvider.Size = new Size(110, 25);
            //
            // txtImportPath
            //
            txtImportPath.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            txtImportPath.Margin = new Padding(0, 0, 8, 0);
            txtImportPath.Name = "txtImportPath";
            txtImportPath.PlaceholderText = "Downloaded .zip, extracted folder, or conversations.json";
            //
            // btnImportBrowse
            //
            btnImportBrowse.Margin = new Padding(0, 0, 8, 0);
            btnImportBrowse.Name = "btnImportBrowse";
            btnImportBrowse.Size = new Size(96, 32);
            btnImportBrowse.Text = "Browse…";
            btnImportBrowse.Click += btnImportBrowse_Click;
            //
            // btnImport
            //
            btnImport.Margin = new Padding(0);
            btnImport.Name = "btnImport";
            btnImport.Size = new Size(96, 32);
            btnImport.Text = "Import";
            btnImport.Click += btnImport_Click;
            //
            // lblImportHint
            //
            lblImportHint.Dock = DockStyle.Fill;
            lblImportHint.Margin = new Padding(0, 4, 0, 0);
            lblImportHint.Name = "lblImportHint";
            lblImportHint.Size = new Size(700, 36);
            lblImportHint.Tag = "muted";
            lblImportHint.Text = "No browser needed: request your data from the provider (Settings → Data controls → Export data), then pick the file here.";
            //
            // lblConvertTitle
            //
            lblConvertTitle.AutoSize = true;
            lblConvertTitle.Margin = new Padding(0, 12, 0, 3);
            lblConvertTitle.Name = "lblConvertTitle";
            lblConvertTitle.Tag = "h2";
            lblConvertTitle.Text = "Convert for other apps";
            //
            // tblConvert
            //
            tblConvert.AutoSize = true;
            tblConvert.ColumnCount = 3;
            tblConvert.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            tblConvert.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            tblConvert.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            tblConvert.Controls.Add(cmbConvertFormat, 0, 0);
            tblConvert.Controls.Add(btnConvert, 1, 0);
            tblConvert.Dock = DockStyle.Fill;
            tblConvert.Margin = new Padding(0);
            tblConvert.Name = "tblConvert";
            tblConvert.RowCount = 1;
            tblConvert.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            //
            // cmbConvertFormat
            //
            cmbConvertFormat.Anchor = AnchorStyles.Left;
            cmbConvertFormat.DropDownStyle = ComboBoxStyle.DropDownList;
            cmbConvertFormat.Margin = new Padding(0, 0, 8, 0);
            cmbConvertFormat.Name = "cmbConvertFormat";
            cmbConvertFormat.Size = new Size(160, 25);
            //
            // btnConvert
            //
            btnConvert.Margin = new Padding(0);
            btnConvert.Name = "btnConvert";
            btnConvert.Size = new Size(96, 32);
            btnConvert.Text = "Convert";
            btnConvert.Click += btnConvert_Click;
            //
            // lblConvertHint
            //
            lblConvertHint.Dock = DockStyle.Fill;
            lblConvertHint.Margin = new Padding(0, 4, 0, 0);
            lblConvertHint.Name = "lblConvertHint";
            lblConvertHint.Size = new Size(700, 38);
            lblConvertHint.Tag = "muted";
            lblConvertHint.Text = "Saved to _converted in the output folder. LM Studio: copy into its conversations folder. ChatGPT format: LibreChat or Open WebUI. Claude Code: claude --resume <path> (Codex can import these too).";
            //
            // pageLibrary
            //
            pageLibrary.Dock = DockStyle.Fill;
            pageLibrary.Name = "pageLibrary";
            pageLibrary.Padding = new Padding(28, 24, 28, 12);
            pageLibrary.Visible = false;
            //
            // pageMigrate
            //
            pageMigrate.Controls.Add(tblMigrate);
            pageMigrate.Dock = DockStyle.Fill;
            pageMigrate.Name = "pageMigrate";
            pageMigrate.Padding = new Padding(28, 24, 28, 12);
            pageMigrate.Visible = false;
            //
            // tblMigrate
            //
            tblMigrate.ColumnCount = 1;
            tblMigrate.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            tblMigrate.Controls.Add(lblMigTitle, 0, 0);
            tblMigrate.Controls.Add(lblMigSub, 0, 1);
            tblMigrate.Controls.Add(tblMigPick, 0, 2);
            tblMigrate.Controls.Add(flowMigButtons, 0, 3);
            tblMigrate.Controls.Add(lblPreamble, 0, 4);
            tblMigrate.Controls.Add(txtPreamble, 0, 5);
            tblMigrate.Controls.Add(lblTrailing, 0, 6);
            tblMigrate.Controls.Add(txtTrailing, 0, 7);
            tblMigrate.Dock = DockStyle.Fill;
            tblMigrate.Name = "tblMigrate";
            tblMigrate.RowCount = 8;
            tblMigrate.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            tblMigrate.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            tblMigrate.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            tblMigrate.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            tblMigrate.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            tblMigrate.RowStyles.Add(new RowStyle(SizeType.Percent, 50F));
            tblMigrate.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            tblMigrate.RowStyles.Add(new RowStyle(SizeType.Percent, 50F));
            //
            // lblMigTitle
            //
            lblMigTitle.AutoSize = true;
            lblMigTitle.Name = "lblMigTitle";
            lblMigTitle.Tag = "h1";
            lblMigTitle.Text = "Migrate a conversation (experimental)";
            //
            // lblMigSub
            //
            lblMigSub.AutoSize = true;
            lblMigSub.Name = "lblMigSub";
            lblMigSub.Tag = "muted";
            lblMigSub.Text = "Click Migrate to open both sites, line up the chats, then click again to run.\n"
                + "Experimental: most providers keep chat context on their servers, so history can't be rebuilt there.\n"
                + "Only DuckDuckGo works as expected, because the whole conversation is sent with each message.";
            //
            // tblMigPick
            //
            tblMigPick.AutoSize = true;
            tblMigPick.ColumnCount = 3;
            tblMigPick.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.33F));
            tblMigPick.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.33F));
            tblMigPick.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.34F));
            tblMigPick.Controls.Add(lblSource, 0, 0);
            tblMigPick.Controls.Add(lblDestination, 1, 0);
            tblMigPick.Controls.Add(lblEngine, 2, 0);
            tblMigPick.Controls.Add(cmbSource, 0, 1);
            tblMigPick.Controls.Add(cmbDestination, 1, 1);
            tblMigPick.Controls.Add(cmbEngine, 2, 1);
            tblMigPick.Dock = DockStyle.Fill;
            tblMigPick.Margin = new Padding(0, 18, 0, 0);
            tblMigPick.Name = "tblMigPick";
            tblMigPick.RowCount = 2;
            tblMigPick.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            tblMigPick.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            //
            // lblSource
            //
            lblSource.AutoSize = true;
            lblSource.Margin = new Padding(0, 0, 0, 4);
            lblSource.Name = "lblSource";
            lblSource.Tag = "h2";
            lblSource.Text = "Source";
            //
            // lblDestination
            //
            lblDestination.AutoSize = true;
            lblDestination.Margin = new Padding(0, 0, 0, 4);
            lblDestination.Name = "lblDestination";
            lblDestination.Tag = "h2";
            lblDestination.Text = "Destination";
            //
            // lblEngine
            //
            lblEngine.AutoSize = true;
            lblEngine.Margin = new Padding(0, 0, 0, 4);
            lblEngine.Name = "lblEngine";
            lblEngine.Tag = "h2";
            lblEngine.Text = "Browser engine";
            //
            // cmbSource
            //
            cmbSource.Dock = DockStyle.Fill;
            cmbSource.DropDownStyle = ComboBoxStyle.DropDownList;
            cmbSource.Margin = new Padding(0, 0, 14, 0);
            cmbSource.Name = "cmbSource";
            //
            // cmbDestination
            //
            cmbDestination.Dock = DockStyle.Fill;
            cmbDestination.DropDownStyle = ComboBoxStyle.DropDownList;
            cmbDestination.Margin = new Padding(0, 0, 14, 0);
            cmbDestination.Name = "cmbDestination";
            //
            // cmbEngine
            //
            cmbEngine.Dock = DockStyle.Fill;
            cmbEngine.DropDownStyle = ComboBoxStyle.DropDownList;
            cmbEngine.Margin = new Padding(0);
            cmbEngine.Name = "cmbEngine";
            //
            // flowMigButtons
            //
            flowMigButtons.AutoSize = true;
            flowMigButtons.Controls.Add(btnMigrate);
            flowMigButtons.Controls.Add(btnCapture);
            flowMigButtons.Dock = DockStyle.Fill;
            flowMigButtons.Margin = new Padding(0, 18, 0, 0);
            flowMigButtons.Name = "flowMigButtons";
            //
            // btnMigrate
            //
            btnMigrate.Margin = new Padding(0, 0, 10, 0);
            btnMigrate.Name = "btnMigrate";
            btnMigrate.Size = new Size(190, 38);
            btnMigrate.Tag = "primary";
            btnMigrate.Text = "Migrate";
            btnMigrate.Click += btnMigrate_Click;
            //
            // btnCapture
            //
            btnCapture.Margin = new Padding(0);
            btnCapture.Name = "btnCapture";
            btnCapture.Size = new Size(230, 38);
            btnCapture.Text = "Capture DOM (open source)";
            btnCapture.Click += btnCapture_Click;
            //
            // lblPreamble
            //
            lblPreamble.AutoSize = true;
            lblPreamble.Margin = new Padding(0, 18, 0, 4);
            lblPreamble.Name = "lblPreamble";
            lblPreamble.Tag = "h2";
            lblPreamble.Text = "Preamble (sent first)";
            //
            // txtPreamble
            //
            txtPreamble.Dock = DockStyle.Fill;
            txtPreamble.Margin = new Padding(0);
            txtPreamble.Multiline = true;
            txtPreamble.Name = "txtPreamble";
            txtPreamble.ScrollBars = ScrollBars.Vertical;
            //
            // lblTrailing
            //
            lblTrailing.AutoSize = true;
            lblTrailing.Margin = new Padding(0, 12, 0, 4);
            lblTrailing.Name = "lblTrailing";
            lblTrailing.Tag = "h2";
            lblTrailing.Text = "Trailing prompt (left in the box, unsent)";
            //
            // txtTrailing
            //
            txtTrailing.Dock = DockStyle.Fill;
            txtTrailing.Margin = new Padding(0);
            txtTrailing.Multiline = true;
            txtTrailing.Name = "txtTrailing";
            txtTrailing.ScrollBars = ScrollBars.Vertical;
            //
            // pageSettings
            //
            pageSettings.Controls.Add(tblSettings);
            pageSettings.Dock = DockStyle.Fill;
            pageSettings.Name = "pageSettings";
            pageSettings.Padding = new Padding(28, 24, 28, 12);
            pageSettings.Visible = false;
            pageSettings.AutoScroll = true;
            //
            // tblSettings
            //
            tblSettings.AutoSize = true;
            tblSettings.ColumnCount = 1;
            tblSettings.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            tblSettings.Controls.Add(lblSetTitle, 0, 0);
            tblSettings.Controls.Add(lblSetSub, 0, 1);
            tblSettings.Controls.Add(lblProfile, 0, 2);
            tblSettings.Controls.Add(txtProfile, 0, 3);
            tblSettings.Controls.Add(lblSetOptions, 0, 4);
            tblSettings.Controls.Add(chkDryRun, 0, 5);
            tblSettings.Controls.Add(chkReplay, 0, 6);
            tblSettings.Controls.Add(chkCaptureNet, 0, 7);
            tblSettings.Controls.Add(btnUpdateBrowsers, 0, 8);
            tblSettings.Controls.Add(lblPaceTitle, 0, 9);
            tblSettings.Controls.Add(tblPace, 0, 10);
            tblSettings.Controls.Add(lblPaceHint, 0, 11);
            tblSettings.Controls.Add(lblSetDev, 0, 12);
            tblSettings.Controls.Add(chkShowChat, 0, 13);
            tblSettings.Controls.Add(lblShowChatHint, 0, 14);
            tblSettings.Dock = DockStyle.Top;
            tblSettings.Name = "tblSettings";
            tblSettings.RowCount = 15;
            for (var i = 0; i < 15; i++) tblSettings.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            //
            // lblSetTitle
            //
            lblSetTitle.AutoSize = true;
            lblSetTitle.Name = "lblSetTitle";
            lblSetTitle.Tag = "h1";
            lblSetTitle.Text = "Settings";
            //
            // lblSetSub
            //
            lblSetSub.AutoSize = true;
            lblSetSub.Name = "lblSetSub";
            lblSetSub.Tag = "muted";
            lblSetSub.Text = "Shared by Export and Migrate.";
            //
            // lblProfile
            //
            lblProfile.AutoSize = true;
            lblProfile.Margin = new Padding(0, 20, 0, 6);
            lblProfile.Name = "lblProfile";
            lblProfile.Tag = "h2";
            lblProfile.Text = "Login profile";
            //
            // txtProfile
            //
            txtProfile.Anchor = AnchorStyles.Left;
            txtProfile.Margin = new Padding(0);
            txtProfile.Name = "txtProfile";
            txtProfile.Size = new Size(260, 25);
            txtProfile.Text = "default";
            //
            // lblSetOptions
            //
            lblSetOptions.AutoSize = true;
            lblSetOptions.Margin = new Padding(0, 22, 0, 6);
            lblSetOptions.Name = "lblSetOptions";
            lblSetOptions.Tag = "h2";
            lblSetOptions.Text = "Migration options";
            //
            // chkDryRun
            //
            chkDryRun.AutoSize = true;
            chkDryRun.Margin = new Padding(0, 0, 0, 8);
            chkDryRun.Name = "chkDryRun";
            chkDryRun.Text = "Dry run (read + save only)";
            //
            // chkReplay
            //
            chkReplay.AutoSize = true;
            chkReplay.Margin = new Padding(0, 0, 0, 8);
            chkReplay.Name = "chkReplay";
            chkReplay.Text = "Replay turns (destination answers each)";
            //
            // chkCaptureNet
            //
            chkCaptureNet.AutoSize = true;
            chkCaptureNet.Margin = new Padding(0, 0, 0, 8);
            chkCaptureNet.Name = "chkCaptureNet";
            chkCaptureNet.Text = "Capture network traffic (write network.jsonl)";
            //
            // btnUpdateBrowsers
            //
            btnUpdateBrowsers.Anchor = AnchorStyles.Left;
            btnUpdateBrowsers.Margin = new Padding(0, 10, 0, 0);
            btnUpdateBrowsers.Name = "btnUpdateBrowsers";
            btnUpdateBrowsers.Size = new Size(220, 36);
            btnUpdateBrowsers.Text = "Update Browsers (latest)";
            btnUpdateBrowsers.Click += btnUpdateBrowsers_Click;
            //
            // lblPaceTitle
            //
            lblPaceTitle.AutoSize = true;
            lblPaceTitle.Margin = new Padding(0, 28, 0, 6);
            lblPaceTitle.Name = "lblPaceTitle";
            lblPaceTitle.Tag = "h2";
            lblPaceTitle.Text = "Export pace";
            //
            // tblPace
            //
            tblPace.AutoSize = true;
            tblPace.Dock = DockStyle.Fill;
            tblPace.Margin = new Padding(0);
            tblPace.Name = "tblPace";
            //
            // lblPaceHint
            //
            lblPaceHint.AutoSize = true;
            lblPaceHint.Margin = new Padding(0, 8, 0, 0);
            lblPaceHint.Name = "lblPaceHint";
            lblPaceHint.Tag = "muted";
            lblPaceHint.Text = "Pause is the average gap between chats (it drifts and jitters, never below half). A cap stops a run after that many chats; the cool-down must pass before that provider is exported again.";
            //
            // lblSetDev
            //
            lblSetDev.AutoSize = true;
            lblSetDev.Margin = new Padding(0, 28, 0, 6);
            lblSetDev.Name = "lblSetDev";
            lblSetDev.Tag = "h2";
            lblSetDev.Text = "Developer";
            //
            // chkShowChat
            //
            chkShowChat.AutoSize = true;
            chkShowChat.Margin = new Padding(0, 0, 0, 4);
            chkShowChat.Name = "chkShowChat";
            chkShowChat.Text = "Show the Test chat page (debug / development)";
            chkShowChat.CheckedChanged += chkShowChat_CheckedChanged;
            //
            // lblShowChatHint
            //
            lblShowChatHint.AutoSize = true;
            lblShowChatHint.Name = "lblShowChatHint";
            lblShowChatHint.Tag = "muted";
            lblShowChatHint.Text = "Off by default. Adds a page for trying the browser-free chat clients; not needed for exporting.";
            //
            // pageChat
            //
            pageChat.Controls.Add(tblChat);
            pageChat.Dock = DockStyle.Fill;
            pageChat.Name = "pageChat";
            pageChat.Padding = new Padding(28, 24, 28, 12);
            pageChat.Visible = false;
            //
            // tblChat
            //
            tblChat.ColumnCount = 1;
            tblChat.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            tblChat.Controls.Add(lblChatTitle, 0, 0);
            tblChat.Controls.Add(flowChatTop, 0, 1);
            tblChat.Controls.Add(flowChatSession, 0, 2);
            tblChat.Controls.Add(txtChatLog, 0, 3);
            tblChat.Controls.Add(tblChatInput, 0, 4);
            tblChat.Dock = DockStyle.Fill;
            tblChat.Name = "tblChat";
            tblChat.RowCount = 5;
            tblChat.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            tblChat.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            tblChat.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            tblChat.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            tblChat.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            //
            // lblChatTitle
            //
            lblChatTitle.AutoSize = true;
            lblChatTitle.Name = "lblChatTitle";
            lblChatTitle.Tag = "h1";
            lblChatTitle.Text = "Test chat";
            //
            // flowChatTop
            //
            flowChatTop.AutoSize = true;
            flowChatTop.Controls.Add(lblChatProvider);
            flowChatTop.Controls.Add(cmbChatProvider);
            flowChatTop.Controls.Add(lblChatModel);
            flowChatTop.Controls.Add(txtChatModel);
            flowChatTop.Controls.Add(btnChatOpen);
            flowChatTop.Dock = DockStyle.Fill;
            flowChatTop.Margin = new Padding(0, 14, 0, 0);
            flowChatTop.Name = "flowChatTop";
            //
            // lblChatProvider
            //
            lblChatProvider.AutoSize = true;
            lblChatProvider.Margin = new Padding(0, 6, 6, 0);
            lblChatProvider.Name = "lblChatProvider";
            lblChatProvider.Tag = "muted";
            lblChatProvider.Text = "Provider";
            //
            // cmbChatProvider
            //
            cmbChatProvider.DropDownStyle = ComboBoxStyle.DropDownList;
            cmbChatProvider.Margin = new Padding(0, 2, 18, 0);
            cmbChatProvider.Name = "cmbChatProvider";
            cmbChatProvider.Size = new Size(150, 25);
            //
            // lblChatModel
            //
            lblChatModel.AutoSize = true;
            lblChatModel.Margin = new Padding(0, 6, 6, 0);
            lblChatModel.Name = "lblChatModel";
            lblChatModel.Tag = "muted";
            lblChatModel.Text = "Model";
            //
            // txtChatModel
            //
            txtChatModel.Margin = new Padding(0, 2, 18, 0);
            txtChatModel.Name = "txtChatModel";
            txtChatModel.Size = new Size(190, 25);
            txtChatModel.Text = "tinfoil/gpt-oss-120b";
            //
            // btnChatOpen
            //
            btnChatOpen.Margin = new Padding(0);
            btnChatOpen.Name = "btnChatOpen";
            btnChatOpen.Size = new Size(190, 32);
            btnChatOpen.Tag = "primary";
            btnChatOpen.Text = "Connect (browser-free)";
            btnChatOpen.Click += btnChatOpen_Click;
            //
            // flowChatSession
            //
            flowChatSession.AutoSize = true;
            flowChatSession.Controls.Add(lblChatSession);
            flowChatSession.Controls.Add(cmbChatSession);
            flowChatSession.Controls.Add(btnChatAddSession);
            flowChatSession.Controls.Add(chkChatUseProxy);
            flowChatSession.Controls.Add(lblChatAnon);
            flowChatSession.Controls.Add(cmbChatAnon);
            flowChatSession.Controls.Add(btnChatChangeProxy);
            flowChatSession.Dock = DockStyle.Fill;
            flowChatSession.Margin = new Padding(0, 8, 0, 8);
            flowChatSession.Name = "flowChatSession";
            //
            // lblChatSession
            //
            lblChatSession.AutoSize = true;
            lblChatSession.Margin = new Padding(0, 6, 6, 0);
            lblChatSession.Name = "lblChatSession";
            lblChatSession.Tag = "muted";
            lblChatSession.Text = "Session";
            //
            // cmbChatSession
            //
            cmbChatSession.DropDownStyle = ComboBoxStyle.DropDown;
            cmbChatSession.Margin = new Padding(0, 2, 12, 0);
            cmbChatSession.Name = "cmbChatSession";
            cmbChatSession.Size = new Size(230, 25);
            //
            // btnChatAddSession
            //
            btnChatAddSession.Margin = new Padding(0);
            btnChatAddSession.Name = "btnChatAddSession";
            btnChatAddSession.Size = new Size(190, 32);
            btnChatAddSession.Text = "Log in && save session…";
            btnChatAddSession.Click += btnChatAddSession_Click;
            //
            // chkChatUseProxy
            //
            chkChatUseProxy.AutoSize = true;
            chkChatUseProxy.Margin = new Padding(0, 6, 18, 0);
            chkChatUseProxy.Name = "chkChatUseProxy";
            chkChatUseProxy.Text = "Use proxy (ProxyPool)";
            //
            // lblChatAnon
            //
            lblChatAnon.AutoSize = true;
            lblChatAnon.Margin = new Padding(0, 6, 6, 0);
            lblChatAnon.Name = "lblChatAnon";
            lblChatAnon.Tag = "muted";
            lblChatAnon.Text = "Anonymity";
            lblChatAnon.Visible = false;
            //
            // cmbChatAnon
            //
            cmbChatAnon.DropDownStyle = ComboBoxStyle.DropDownList;
            cmbChatAnon.Items.AddRange(new object[] { "Mixed", "Anon", "Non-anon" });
            cmbChatAnon.Margin = new Padding(0, 2, 12, 0);
            cmbChatAnon.Name = "cmbChatAnon";
            cmbChatAnon.Size = new Size(120, 25);
            cmbChatAnon.Visible = false;
            //
            // btnChatChangeProxy
            //
            btnChatChangeProxy.Margin = new Padding(0);
            btnChatChangeProxy.Name = "btnChatChangeProxy";
            btnChatChangeProxy.Size = new Size(130, 32);
            btnChatChangeProxy.Text = "Change proxy";
            btnChatChangeProxy.Visible = false;
            btnChatChangeProxy.Click += btnChatChangeProxy_Click;
            //
            // txtChatLog
            //
            txtChatLog.Dock = DockStyle.Fill;
            txtChatLog.Margin = new Padding(0);
            txtChatLog.Multiline = true;
            txtChatLog.Name = "txtChatLog";
            txtChatLog.ReadOnly = true;
            txtChatLog.ScrollBars = ScrollBars.Vertical;
            //
            // tblChatInput
            //
            tblChatInput.AutoSize = true;
            tblChatInput.ColumnCount = 2;
            tblChatInput.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            tblChatInput.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            tblChatInput.Controls.Add(txtChatInput, 0, 0);
            tblChatInput.Controls.Add(btnChatSend, 1, 0);
            tblChatInput.Dock = DockStyle.Fill;
            tblChatInput.Margin = new Padding(0, 10, 0, 0);
            tblChatInput.Name = "tblChatInput";
            tblChatInput.RowCount = 1;
            tblChatInput.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            //
            // txtChatInput
            //
            txtChatInput.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            txtChatInput.Margin = new Padding(0, 0, 8, 0);
            txtChatInput.Name = "txtChatInput";
            txtChatInput.KeyDown += txtChatInput_KeyDown;
            //
            // btnChatSend
            //
            btnChatSend.Margin = new Padding(0);
            btnChatSend.Name = "btnChatSend";
            btnChatSend.Size = new Size(94, 32);
            btnChatSend.Tag = "primary";
            btnChatSend.Text = "Send";
            btnChatSend.Click += btnChatSend_Click;
            //
            // Form1
            //
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            ClientSize = new Size(1000, 690);
            Controls.Add(pnlMain);
            Controls.Add(pnlSidebar);
            MinimumSize = new Size(900, 620);
            Name = "Form1";
            StartPosition = FormStartPosition.CenterScreen;
            Text = "ContextMigrate";
            ((System.ComponentModel.ISupportInitialize)numExpLimit).EndInit();
            pnlSidebar.ResumeLayout(false);
            pnlMain.ResumeLayout(false);
            pnlPages.ResumeLayout(false);
            pnlLog.ResumeLayout(false);
            pnlLog.PerformLayout();
            pageExport.ResumeLayout(false);
            pageExport.PerformLayout();
            tblExport.ResumeLayout(false);
            tblExport.PerformLayout();
            flowExpProviders.ResumeLayout(false);
            flowExpProviders.PerformLayout();
            tblExpOut.ResumeLayout(false);
            tblExpOut.PerformLayout();
            flowExpOptions.ResumeLayout(false);
            flowExpOptions.PerformLayout();
            flowExpButtons.ResumeLayout(false);
            tblImport.ResumeLayout(false);
            tblImport.PerformLayout();
            tblConvert.ResumeLayout(false);
            tblConvert.PerformLayout();
            pageMigrate.ResumeLayout(false);
            tblMigrate.ResumeLayout(false);
            tblMigrate.PerformLayout();
            tblMigPick.ResumeLayout(false);
            tblMigPick.PerformLayout();
            flowMigButtons.ResumeLayout(false);
            pageSettings.ResumeLayout(false);
            pageSettings.PerformLayout();
            tblSettings.ResumeLayout(false);
            tblSettings.PerformLayout();
            pageChat.ResumeLayout(false);
            tblChat.ResumeLayout(false);
            tblChat.PerformLayout();
            flowChatTop.ResumeLayout(false);
            flowChatTop.PerformLayout();
            flowChatSession.ResumeLayout(false);
            flowChatSession.PerformLayout();
            tblChatInput.ResumeLayout(false);
            tblChatInput.PerformLayout();
            ResumeLayout(false);
        }

        #endregion

        private Panel pnlSidebar;
        private Label lblBrand;
        private Label lblBrandSub;
        private Button navExport;
        private Button navLibrary;
        private Panel pnlBrowser;
        private Label lblBrowserState;
        private Button btnBrowserClose;
        private Panel pageLibrary;
        private Label lblPaceTitle;
        private Label lblPaceHint;
        private TableLayoutPanel tblPace;
        private Button navMigrate;
        private Button navSettings;
        private Button navChat;
        private Panel pnlMain;
        private Panel pnlPages;
        private Panel pnlLog;
        private ProgressBar progress;
        private TextBox txtLog;

        private Panel pageExport;
        private TableLayoutPanel tblExport;
        private Label lblExportTitle;
        private Label lblExportSub;
        private Label lblExpProviders;
        private FlowLayoutPanel flowExpProviders;
        private CheckBox chkExpClaude;
        private CheckBox chkExpChatGpt;
        private CheckBox chkExpGemini;
        private CheckBox chkExpGrok;
        private CheckBox chkExpDeepSeek;
        private CheckBox chkExpAiStudio;
        private CheckBox chkExpCopilot;
        private CheckBox chkExpPerplexity;
        private Label lblExpOut;
        private TableLayoutPanel tblExpOut;
        private TextBox txtExpOut;
        private Button btnExpBrowse;
        private Label lblExpOptions;
        private FlowLayoutPanel flowExpOptions;
        private CheckBox chkExpArchived;
        private CheckBox chkExpForce;
        private Label lblExpLimit;
        private NumericUpDown numExpLimit;
        private FlowLayoutPanel flowExpButtons;
        private Button btnExpStart;
        private Button btnExpStop;
        private Label lblExpHint;
        private Label lblImportTitle;
        private TableLayoutPanel tblImport;
        private ComboBox cmbImportProvider;
        private TextBox txtImportPath;
        private Button btnImportBrowse;
        private Button btnImport;
        private Label lblImportHint;
        private Label lblConvertTitle;
        private TableLayoutPanel tblConvert;
        private ComboBox cmbConvertFormat;
        private Button btnConvert;
        private Label lblConvertHint;

        private Panel pageMigrate;
        private TableLayoutPanel tblMigrate;
        private Label lblMigTitle;
        private Label lblMigSub;
        private TableLayoutPanel tblMigPick;
        private Label lblSource;
        private Label lblDestination;
        private Label lblEngine;
        private ComboBox cmbSource;
        private ComboBox cmbDestination;
        private ComboBox cmbEngine;
        private FlowLayoutPanel flowMigButtons;
        private Button btnMigrate;
        private Button btnCapture;
        private Label lblPreamble;
        private TextBox txtPreamble;
        private Label lblTrailing;
        private TextBox txtTrailing;

        private Panel pageSettings;
        private TableLayoutPanel tblSettings;
        private Label lblSetTitle;
        private Label lblSetSub;
        private Label lblProfile;
        private TextBox txtProfile;
        private Label lblSetOptions;
        private CheckBox chkDryRun;
        private CheckBox chkReplay;
        private CheckBox chkCaptureNet;
        private Button btnUpdateBrowsers;
        private Label lblSetDev;
        private CheckBox chkShowChat;
        private Label lblShowChatHint;

        private Panel pageChat;
        private TableLayoutPanel tblChat;
        private Label lblChatTitle;
        private FlowLayoutPanel flowChatTop;
        private Label lblChatProvider;
        private ComboBox cmbChatProvider;
        private Label lblChatModel;
        private TextBox txtChatModel;
        private Button btnChatOpen;
        private FlowLayoutPanel flowChatSession;
        private Label lblChatSession;
        private ComboBox cmbChatSession;
        private Button btnChatAddSession;
        private CheckBox chkChatUseProxy;
        private Label lblChatAnon;
        private ComboBox cmbChatAnon;
        private Button btnChatChangeProxy;
        private TextBox txtChatLog;
        private TableLayoutPanel tblChatInput;
        private TextBox txtChatInput;
        private Button btnChatSend;
    }
}
