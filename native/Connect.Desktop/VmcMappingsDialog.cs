using System.Globalization;

namespace StandRig.Connect.Desktop;

internal sealed partial class MainWindow
{
    private void EditVmcMappings()
    {
        using var dialog = new Form
        {
            Text = "VMC出力の割り当て", ClientSize = new Size(740, 360), MinimumSize = new Size(610, 300),
            StartPosition = FormStartPosition.CenterParent, ShowInTaskbar = false, MaximizeBox = false, MinimizeBox = false
        };
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4, Padding = new Padding(12) };
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        var help = new Label
        {
            Dock = DockStyle.Fill, AutoSize = true, MaximumSize = new Size(690, 0),
            Text = "VMCの出力名とモデルのパラメーターIDを入力します。受信中の出力名と、開いているモデルのIDを入力候補に表示します。"
        };
        var grid = new DataGridView
        {
            Dock = DockStyle.Fill, AllowUserToAddRows = false, AllowUserToDeleteRows = false, RowHeadersVisible = false,
            SelectionMode = DataGridViewSelectionMode.FullRowSelect, MultiSelect = false,
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill, AccessibleName = "VMC出力の割り当て一覧"
        };
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "outputName", HeaderText = "VMC出力名", FillWeight = 32, MaxInputLength = 128 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "parameterId", HeaderText = "モデルのパラメーターID", FillWeight = 40, MaxInputLength = 256 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "scale", HeaderText = "倍率", FillWeight = 13 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "offset", HeaderText = "オフセット", FillWeight = 15 });
        foreach (DataGridViewColumn column in grid.Columns) column.SortMode = DataGridViewColumnSortMode.NotSortable;

        grid.EditingControlShowing += (_, args) =>
        {
            if (args.Control is not TextBox entry) return;
            entry.AutoCompleteMode = AutoCompleteMode.None;
            entry.AutoCompleteSource = AutoCompleteSource.None;
            string[] candidates = grid.CurrentCell?.ColumnIndex switch
            {
                0 => GetVmcOutputNames(),
                1 => parameterControl.Snapshot().Parameters.Select(p => p.Id).Order(StringComparer.Ordinal).ToArray(),
                _ => []
            };
            if (candidates.Length == 0) return;
            var source = new AutoCompleteStringCollection();
            source.AddRange(candidates);
            entry.AutoCompleteCustomSource = source;
            entry.AutoCompleteSource = AutoCompleteSource.CustomSource;
            entry.AutoCompleteMode = AutoCompleteMode.SuggestAppend;
        };

        var add = new Button { Text = "追加", AutoSize = true };
        var remove = new Button { Text = "選択行を削除", AutoSize = true };
        var reload = new Button { Text = "保存済みを読み直す", AutoSize = true };
        var save = new Button { Text = "保存して反映", AutoSize = true };
        var close = new Button { Text = "閉じる", AutoSize = true, DialogResult = DialogResult.Cancel };
        var buttons = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill };
        buttons.Controls.AddRange(new Control[] { add, remove, reload, save, close });
        var status = new Label { Dock = DockStyle.Fill, AutoSize = true, MaximumSize = new Size(690, 0) };
        string revision = "";

        void LoadRows()
        {
            grid.CancelEdit();
            grid.Rows.Clear();
            var current = vmcMappings.Snapshot;
            revision = current.Revision;
            foreach (var row in current.Mappings)
                grid.Rows.Add(row.OutputName, row.ParameterId, row.Scale.ToString("G", CultureInfo.InvariantCulture),
                    row.Offset.ToString("G", CultureInfo.InvariantCulture));
            status.Text = vmcMappings.LoadError is string error ? "設定を読み込めませんでした。 " + error
                : $"{current.Mappings.Count} 件。変更を反映するには保存してください。";
        }

        add.Click += (_, _) =>
        {
            if (grid.Rows.Count >= VmcMappingStore.MaxMappings)
            {
                status.Text = $"割り当ては最大 {VmcMappingStore.MaxMappings} 件です。";
                return;
            }
            grid.EndEdit();
            grid.CurrentCell = grid.Rows[grid.Rows.Add("", "", "1", "0")].Cells[0];
            grid.Focus();
            grid.BeginEdit(true);
        };
        remove.Click += (_, _) =>
        {
            if (grid.CurrentRow is not {} row) return;
            grid.CancelEdit();
            grid.Rows.Remove(row);
            status.Text = "削除を反映するには保存してください。";
        };
        reload.Click += (_, _) => LoadRows();
        save.Click += (_, _) =>
        {
            try
            {
                if (!grid.EndEdit()) return;
                var next = new List<VmcOutputMapping>();
                foreach (DataGridViewRow row in grid.Rows)
                {
                    string TextAt(int column) => (Convert.ToString(row.Cells[column].Value) ?? "").Trim();
                    if (!double.TryParse(TextAt(2), NumberStyles.Float, CultureInfo.InvariantCulture, out double scale) ||
                        !double.TryParse(TextAt(3), NumberStyles.Float, CultureInfo.InvariantCulture, out double offset))
                        throw new ArgumentException($"{row.Index + 1} 行目の倍率・オフセットに数値を入力してください。");
                    next.Add(new(TextAt(0), TextAt(1), scale, offset));
                }
                var saved = vmcMappings.Replace(revision, next);
                revision = saved.Revision;
                status.Text = $"{saved.Mappings.Count} 件を保存しました。";
            }
            catch (ParameterSessionException)
            {
                status.Text = "APIから設定が更新されました。「保存済みを読み直す」で最新の設定を確認してください。";
            }
            catch (Exception e) when (e is ArgumentException or IOException or UnauthorizedAccessException)
            {
                status.Text = "保存できませんでした。 " + e.Message;
            }
        };
        layout.Controls.Add(help, 0, 0);
        layout.Controls.Add(grid, 0, 1);
        layout.Controls.Add(buttons, 0, 2);
        layout.Controls.Add(status, 0, 3);
        dialog.Controls.Add(layout);
        dialog.CancelButton = close;
        LoadRows();
        dialog.ShowDialog(this);
    }
}
