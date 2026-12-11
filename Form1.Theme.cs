namespace ContextMigrate
{
    /// <summary>Look and feel: flat palette, sidebar navigation and page switching. The layout itself lives in the
    /// designer; controls opt into a style through their <c>Tag</c> (nav, primary, h1, h2, muted, brand).</summary>
    public partial class Form1
    {
        private static readonly Color Surface = Color.FromArgb(246, 247, 250);
        private static readonly Color Ink = Color.FromArgb(31, 36, 48);
        private static readonly Color Muted = Color.FromArgb(104, 112, 130);
        private static readonly Color Line = Color.FromArgb(208, 213, 224);
        private static readonly Color Accent = Color.FromArgb(37, 99, 235);
        private static readonly Color AccentHover = Color.FromArgb(29, 78, 196);
        private static readonly Color Disabled = Color.FromArgb(176, 184, 202);
        private static readonly Color SidebarBg = Color.FromArgb(24, 29, 41);
        private static readonly Color SidebarHover = Color.FromArgb(38, 45, 62);
        private static readonly Color SidebarText = Color.FromArgb(188, 197, 217);
        private static readonly Color LogBg = Color.FromArgb(18, 21, 30);
        private static readonly Color LogInk = Color.FromArgb(212, 218, 232);

        private Panel[] Pages => [pageExport, pageLibrary, pageMigrate, pageSettings, pageChat];
        private Button[] NavButtons => [navExport, navLibrary, navMigrate, navSettings, navChat];

        private void ApplyTheme()
        {
            Font = new Font("Segoe UI", 9.5F);
            BackColor = Surface;
            ForeColor = Ink;

            pnlSidebar.BackColor = SidebarBg;
            pnlMain.BackColor = Surface;
            pnlBrowser.BackColor = SidebarBg;
            foreach (var page in Pages) page.BackColor = Surface;

            progress.BackColor = Surface;
            pnlLog.BackColor = LogBg;
            txtLog.BackColor = LogBg;
            txtLog.ForeColor = LogInk;
            txtLog.Font = new Font("Cascadia Mono", 9F);
            txtLog.Margin = Padding.Empty;

            StyleChildren(this);
            ShowPage(pageExport, navExport);
        }

        private void StyleChildren(Control parent)
        {
            foreach (Control c in parent.Controls)
            {
                var tag = c.Tag as string;
                switch (c)
                {
                    case Button b when tag == "nav": StyleNav(b); break;
                    case Button b when tag == "navaction": StyleNavAction(b); break;
                    case Button b: StyleButton(b, primary: tag == "primary"); break;
                    case TextBox t when t == txtLog: break;
                    case TextBox t: t.BorderStyle = BorderStyle.FixedSingle; t.BackColor = Color.White; t.ForeColor = Ink; break;
                    case ComboBox cb: cb.FlatStyle = FlatStyle.Flat; cb.BackColor = Color.White; cb.ForeColor = Ink; break;
                    case NumericUpDown n: n.BorderStyle = BorderStyle.FixedSingle; n.BackColor = Color.White; break;
                    case CheckBox ck: ck.ForeColor = Ink; ck.FlatStyle = FlatStyle.Standard; break;
                    case Label l: StyleLabel(l, tag); break;
                }
                if (c.HasChildren) StyleChildren(c);
            }
        }

        private void StyleLabel(Label l, string? tag)
        {
            l.Margin = new Padding(0, l.Margin.Top, l.Margin.Right, l.Margin.Bottom);   // align with the left content edge
            switch (tag)
            {
                case "brand": l.ForeColor = Color.White; l.Font = new Font("Segoe UI Semibold", 13.5F); break;
                case "brandsub": l.ForeColor = SidebarText; l.Font = new Font("Segoe UI", 8.5F); break;
                case "h1": l.ForeColor = Ink; l.Font = new Font("Segoe UI Semibold", 17F); break;
                case "h2": l.ForeColor = Ink; l.Font = new Font("Segoe UI Semibold", 9.5F); break;
                case "muted": l.ForeColor = Muted; break;
                default: l.ForeColor = Ink; break;
            }
        }

        private static void StyleNav(Button b)
        {
            b.FlatStyle = FlatStyle.Flat;
            b.FlatAppearance.BorderSize = 0;
            b.FlatAppearance.MouseOverBackColor = SidebarHover;
            b.FlatAppearance.MouseDownBackColor = SidebarHover;
            b.BackColor = SidebarBg;
            b.ForeColor = SidebarText;
            b.Font = new Font("Segoe UI", 10F);
            b.TextAlign = ContentAlignment.MiddleLeft;
            b.Padding = new Padding(20, 0, 0, 0);
            b.Cursor = Cursors.Hand;
            b.UseVisualStyleBackColor = false;
        }

        private static void StyleNavAction(Button b)
        {
            b.FlatStyle = FlatStyle.Flat;
            b.FlatAppearance.BorderColor = SidebarHover;
            b.FlatAppearance.MouseOverBackColor = SidebarHover;
            b.BackColor = SidebarBg;
            b.ForeColor = SidebarText;
            b.Cursor = Cursors.Hand;
            b.UseVisualStyleBackColor = false;
            void Paint() => b.ForeColor = b.Enabled ? SidebarText : Color.FromArgb(96, 104, 124);
            Paint();
            b.EnabledChanged += (_, _) => Paint();
        }

        private static void StyleButton(Button b, bool primary)
        {
            b.FlatStyle = FlatStyle.Flat;
            b.Cursor = Cursors.Hand;
            b.UseVisualStyleBackColor = false;
            b.Font = new Font("Segoe UI Semibold", 9.5F);
            b.FlatAppearance.BorderSize = 1;
            void Paint()
            {
                if (primary)
                {
                    b.BackColor = b.Enabled ? Accent : Disabled;
                    b.ForeColor = Color.White;
                    b.FlatAppearance.BorderColor = b.Enabled ? Accent : Disabled;
                    b.FlatAppearance.MouseOverBackColor = AccentHover;
                }
                else
                {
                    b.BackColor = Color.White;
                    b.ForeColor = b.Enabled ? Ink : Disabled;
                    b.FlatAppearance.BorderColor = Line;
                    b.FlatAppearance.MouseOverBackColor = Surface;
                }
            }
            Paint();
            b.EnabledChanged += (_, _) => Paint();
        }

        private void ShowPage(Panel page, Button nav)
        {
            foreach (var p in Pages) p.Visible = p == page;
            foreach (var n in NavButtons)
            {
                var active = n == nav;
                n.BackColor = active ? SidebarHover : SidebarBg;
                n.ForeColor = active ? Color.White : SidebarText;
            }
        }

        private void navExport_Click(object? sender, EventArgs e) => ShowPage(pageExport, navExport);
        private void navMigrate_Click(object? sender, EventArgs e) => ShowPage(pageMigrate, navMigrate);
        private void navSettings_Click(object? sender, EventArgs e) => ShowPage(pageSettings, navSettings);
        private void navChat_Click(object? sender, EventArgs e) => ShowPage(pageChat, navChat);

        /// <summary>The Test chat page is a debug aid, hidden unless explicitly enabled in Settings.</summary>
        private void chkShowChat_CheckedChanged(object? sender, EventArgs e)
        {
            navChat.Visible = chkShowChat.Checked;
            if (!chkShowChat.Checked && pageChat.Visible) ShowPage(pageSettings, navSettings);
        }
    }
}
