using ContextMigrate.Core.Export;

namespace ContextMigrate
{
    /// <summary>Settings → Export pace: one row per provider with the pause between chats, a per-run cap and the
    /// cool-down before the next run. Values persist in <see cref="ExportSettings"/>.</summary>
    public partial class Form1
    {
        private readonly ExportSettings _exportSettings = ExportSettings.Load();
        private bool _paceLoading;

        private void InitPaceSettings()
        {
            tblPace.SuspendLayout();
            tblPace.ColumnCount = 4;
            tblPace.RowCount = ChatExporters.All.Count + 1;
            tblPace.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 110));
            for (var c = 0; c < 3; c++) tblPace.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 190));

            string[] heads = ["", "Pause between chats (s)", "Max chats per run", "Cool-down (min)"];
            for (var c = 0; c < heads.Length; c++)
                tblPace.Controls.Add(new Label { Text = heads[c], AutoSize = true, Tag = "muted", Margin = new Padding(0, 0, 8, 6) }, c, 0);

            var row = 1;
            _paceLoading = true;
            foreach (var exporter in ChatExporters.All)
            {
                var provider = exporter.Provider;
                var pace = _exportSettings.PaceFor(provider);
                var pause = Num(2, 600, pace.PauseMs / 1000);
                var max = Num(0, 5000, pace.MaxChatsPerRun);
                var cool = Num(0, 1440, pace.CooldownMinutes);
                tblPace.Controls.Add(new Label { Text = provider switch { "chatgpt" => "ChatGPT", "deepseek" => "DeepSeek", "aistudio" => "AI Studio", _ =>char.ToUpper(provider[0]) + provider[1..] }, AutoSize = true, Margin = new Padding(0, 6, 8, 0) }, 0, row);
                tblPace.Controls.Add(pause, 1, row);
                tblPace.Controls.Add(max, 2, row);
                tblPace.Controls.Add(cool, 3, row);
                void Save(object? s, EventArgs e)
                {
                    if (_paceLoading) return;
                    _exportSettings.Pace[provider] = new ProviderPace((int)pause.Value * 1000, (int)max.Value, (int)cool.Value);
                    _exportSettings.Save();
                }
                pause.ValueChanged += Save;
                max.ValueChanged += Save;
                cool.ValueChanged += Save;
                row++;
            }
            _paceLoading = false;
            tblPace.ResumeLayout(true);
        }

        private static NumericUpDown Num(int min, int max, int value) => new()
        {
            Minimum = min,
            Maximum = max,
            Value = Math.Clamp(value, min, max),
            Width = 80,
            Margin = new Padding(0, 2, 8, 6),
        };
    }
}
