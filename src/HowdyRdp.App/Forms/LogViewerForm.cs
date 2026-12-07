using System.Diagnostics;
using System.Globalization;
using System.Text;
using HowdyRdp.Core.Models;
using HowdyRdp.Core.Storage;

namespace HowdyRdp.App.Forms;

/// <summary>
/// 接続ログのビューアー。ログのフォルダーの行を表にし、検索・絞り込み (AND/OR、正規表現、期間) ができる。
/// 表示している行は、元の JSON Lines のままコピー・保存できる (AI に渡すときなど)。
/// 伏せた行 (起動時のロック中の行) は、ファイルにあるとおりに出す。接続先を引いて足すことはしない。
/// </summary>
internal sealed class LogViewerForm : Form
{
    private const int ConditionRows = 3;

    private static readonly (LogField Field, string Text)[] Fields =
    [
        (LogField.Any, "どこか"),
        (LogField.Target, "接続先"),
        (LogField.HostId, "ホスト ID"),
        (LogField.Event, "出来事"),
        (LogField.UserName, "ユーザー"),
        (LogField.LogonFailure, "失敗の種類"),
        (LogField.Message, "メッセージ"),
        (LogField.ConnectionId, "接続 ID"),
    ];

    private static readonly (LogMatch Match, string Text)[] Matches =
    [
        (LogMatch.Contains, "を含む"),
        (LogMatch.NotContains, "を含まない"),
        (LogMatch.Equals, "と一致"),
        (LogMatch.Regex, "に一致 (正規表現)"),
    ];

    private readonly ListView _list = new()
    {
        Dock = DockStyle.Fill,
        View = View.Details,
        FullRowSelect = true,
        VirtualMode = true,
        HideSelection = false,
    };
    private readonly Label _folder = new() { AutoSize = true, Padding = new Padding(0, 6, 8, 0) };
    private readonly DateTimePicker _from = new() { Format = DateTimePickerFormat.Short, ShowCheckBox = true, Checked = false, Width = 130 };
    private readonly DateTimePicker _to = new() { Format = DateTimePickerFormat.Short, ShowCheckBox = true, Checked = false, Width = 130 };
    private readonly RadioButton _all = new() { Text = "すべて満たす (AND)", AutoSize = true, Checked = true };
    private readonly RadioButton _any = new() { Text = "どれかを満たす (OR)", AutoSize = true };
    private readonly List<(ComboBox Field, ComboBox Match, TextBox Value)> _conditions = [];
    private readonly Label _count = new() { AutoSize = true, Padding = new Padding(0, 6, 8, 0) };
    private readonly Label _error = new() { AutoSize = true, ForeColor = Color.Firebrick, Padding = new Padding(0, 6, 0, 0) };
    private readonly System.Windows.Forms.Timer _debounce = new() { Interval = 300 };
    private string _directory;
    private IReadOnlyList<ConnectionLogRecord> _records = [];
    private IReadOnlyList<ConnectionLogRecord> _shown = [];

    public LogViewerForm(string directory)
    {
        _directory = directory;
        Text = $"{Ui.AppName} - 接続ログ";
        Size = new Size(1100, 640);
        StartPosition = FormStartPosition.CenterParent;
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = SystemFonts.MessageBoxFont;
        ShowIcon = false;

        _list.Columns.Add("日時", 150);
        _list.Columns.Add("出来事", 130);
        _list.Columns.Add("接続先", 220);
        _list.Columns.Add("ユーザー", 140);
        _list.Columns.Add("ホスト ID", 80);
        _list.Columns.Add("時間", 70, HorizontalAlignment.Right);
        _list.Columns.Add("失敗の種類", 120);
        _list.Columns.Add("メッセージ", 300);
        _list.RetrieveVirtualItem += (_, e) => e.Item = ItemOf(_shown[e.ItemIndex]);
        _list.ItemActivate += (_, _) => ShowRaw();

        // 上: フォルダー
        var top = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, WrapContents = false, Padding = new Padding(8, 8, 8, 0) };
        var choose = new Button { Text = "フォルダーを選ぶ…", AutoSize = true };
        choose.Click += (_, _) => ChooseFolder();
        var reload = new Button { Text = "読み直す", AutoSize = true };
        reload.Click += (_, _) => Reload();
        top.Controls.Add(new Label { Text = "フォルダー:", AutoSize = true, Padding = new Padding(0, 6, 4, 0) });
        top.Controls.Add(_folder);
        top.Controls.Add(choose);
        top.Controls.Add(reload);

        // 絞り込み
        var filter = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 2, Padding = new Padding(8, 4, 8, 4) };
        var period = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty };
        period.Controls.Add(_from);
        period.Controls.Add(new Label { Text = "から", AutoSize = true, Padding = new Padding(4, 6, 8, 0) });
        period.Controls.Add(_to);
        period.Controls.Add(new Label { Text = "まで (チェックした日だけ使う)", AutoSize = true, Padding = new Padding(4, 6, 16, 0) });
        period.Controls.Add(_all);
        period.Controls.Add(_any);
        filter.Controls.Add(new Label { Text = "期間", AutoSize = true, Padding = new Padding(0, 6, 8, 0) }, 0, 0);
        filter.Controls.Add(period, 1, 0);
        for (var i = 0; i < ConditionRows; i++)
        {
            var field = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 120 };
            field.Items.AddRange(Fields.Select(f => (object)f.Text).ToArray());
            field.SelectedIndex = i == 0 ? 0 : i == 1 ? 1 : 3;
            var match = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 160 };
            match.Items.AddRange(Matches.Select(m => (object)m.Text).ToArray());
            match.SelectedIndex = 0;
            var value = new TextBox { Width = 320, PlaceholderText = i == 0 ? "検索する文字 (空なら使わない)" : "" };
            field.SelectedIndexChanged += (_, _) => Changed();
            match.SelectedIndexChanged += (_, _) => Changed();
            value.TextChanged += (_, _) => Changed();
            _conditions.Add((field, match, value));

            var row = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty };
            row.Controls.Add(field);
            row.Controls.Add(match);
            row.Controls.Add(value);
            filter.Controls.Add(new Label { Text = $"条件 {i + 1}", AutoSize = true, Padding = new Padding(0, 6, 8, 0) }, 0, i + 1);
            filter.Controls.Add(row, 1, i + 1);
        }

        var clear = new Button { Text = "条件を消す", AutoSize = true };
        clear.Click += (_, _) => ClearConditions();
        filter.Controls.Add(clear, 1, ConditionRows + 1);

        _from.ValueChanged += (_, _) => Changed();
        _to.ValueChanged += (_, _) => Changed();
        _all.CheckedChanged += (_, _) => Changed();
        _debounce.Tick += (_, _) =>
        {
            _debounce.Stop();
            ApplyFilter();
        };

        // 下: 件数と、生ログの書き出し
        var bottom = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, WrapContents = false, Padding = new Padding(8) };
        var copy = new Button { Text = "表示中の行をコピー (生ログ)", AutoSize = true };
        copy.Click += (_, _) => CopyShown();
        var save = new Button { Text = "表示中の行をテキストで保存して開く…", AutoSize = true };
        save.Click += (_, _) => SaveShown();
        var close = new Button { Text = "閉じる", AutoSize = true, DialogResult = DialogResult.Cancel };
        bottom.Controls.Add(_count);
        bottom.Controls.Add(copy);
        bottom.Controls.Add(save);
        bottom.Controls.Add(close);
        bottom.Controls.Add(_error);
        CancelButton = close;

        Controls.Add(_list);
        Controls.Add(bottom);
        Controls.Add(filter);
        Controls.Add(top);

        Shown += (_, _) => Reload();
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _debounce.Dispose();
        base.OnFormClosed(e);
    }

    private static ListViewItem ItemOf(ConnectionLogRecord record)
    {
        var e = record.Entry;
        var target = e.TargetHidden == true
            ? "(伏せています)"
            : string.Join("  ", new[] { e.Host, e.HostName is null ? null : e.Port is null or 3389 ? e.HostName : $"{e.HostName}:{e.Port}" }
                .Where(s => !string.IsNullOrEmpty(s)).Distinct());
        var item = new ListViewItem(e.Time.LocalDateTime.ToString("yyyy/MM/dd HH:mm:ss", CultureInfo.CurrentCulture));
        item.SubItems.Add(ConnectionLogQuery.EventLabel(e.Event));
        item.SubItems.Add(target);
        item.SubItems.Add(e.TargetHidden == true ? "(伏せています)" : e.UserName ?? "");
        item.SubItems.Add(HostEntry.ShortIdOf(e.HostId));
        item.SubItems.Add(e.DurationSeconds is { } s ? TimeSpan.FromSeconds(s).ToString(s >= 86400 ? @"d\.hh\:mm\:ss" : @"hh\:mm\:ss", CultureInfo.InvariantCulture) : "");
        item.SubItems.Add(e.LogonFailure ?? "");
        item.SubItems.Add((e.Message ?? "").ReplaceLineEndings(" "));
        if (e.Event is ConnectionEvents.Failed or ConnectionEvents.CredentialNotUsed)
        {
            item.ForeColor = Color.Firebrick;
        }

        return item;
    }

    private void Reload()
    {
        UseWaitCursor = true;
        try
        {
            _folder.Text = _directory;
            _records = ConnectionLogQuery.ReadDirectory(_directory, out var skipped);
            _error.Text = skipped > 0 ? $"読めなかったファイルが {skipped} 個あります。" : "";
            ApplyFilter();
        }
        finally
        {
            UseWaitCursor = false;
        }
    }

    private void Changed()
    {
        _debounce.Stop();
        _debounce.Start();
    }

    private void ApplyFilter()
    {
        var conditions = _conditions
            .Select(c => new LogCondition(Fields[c.Field.SelectedIndex].Field, Matches[c.Match.SelectedIndex].Match, c.Value.Text))
            .ToList();
        try
        {
            _shown = ConnectionLogQuery.Filter(
                _records,
                conditions,
                _all.Checked,
                _from.Checked ? _from.Value : null,
                _to.Checked ? _to.Value : null);
            if (!_error.Text.StartsWith("読めなかった", StringComparison.Ordinal))
            {
                _error.Text = "";
            }
        }
        catch (ArgumentException ex)
        {
            _error.Text = ex.Message.ReplaceLineEndings(" ");
            return;
        }

        _list.VirtualListSize = 0;
        _list.VirtualListSize = _shown.Count;
        _count.Text = $"{_records.Count} 件中 {_shown.Count} 件";
        if (_shown.Count > 0)
        {
            _list.EnsureVisible(_shown.Count - 1);
        }
    }

    private void ClearConditions()
    {
        foreach (var c in _conditions)
        {
            c.Value.Text = "";
        }

        _from.Checked = false;
        _to.Checked = false;
        ApplyFilter();
    }

    private void ChooseFolder()
    {
        using var dialog = new FolderBrowserDialog { InitialDirectory = _directory, Description = "接続ログのフォルダー" };
        if (dialog.ShowDialog(this) == DialogResult.OK)
        {
            _directory = dialog.SelectedPath;
            Reload();
        }
    }

    private void ShowRaw()
    {
        if (_list.SelectedIndices.Count == 0)
        {
            return;
        }

        var record = _shown[_list.SelectedIndices[0]];
        Ui.Info(this, $"{record.FilePath}\n\n{record.RawLine.Trim()}");
    }

    private void CopyShown()
    {
        if (_shown.Count == 0)
        {
            return;
        }

        Clipboard.SetText(ConnectionLogQuery.ToRawText(_shown));
        _error.Text = $"{_shown.Count} 行をコピーしました。";
    }

    private void SaveShown()
    {
        if (_shown.Count == 0)
        {
            return;
        }

        using var dialog = new SaveFileDialog
        {
            Title = "表示中の行を保存",
            Filter = "テキスト (*.txt)|*.txt|JSON Lines (*.jsonl)|*.jsonl|すべてのファイル (*.*)|*.*",
            FileName = $"howdy-rdp-log-{DateTime.Now:yyyyMMdd-HHmmss}.txt",
            OverwritePrompt = true,
        };
        if (dialog.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }

        try
        {
            File.WriteAllText(dialog.FileName, ConnectionLogQuery.ToRawText(_shown), new UTF8Encoding(false));
            Process.Start(new ProcessStartInfo(dialog.FileName) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            Ui.Error(this, $"保存できませんでした。\n{ex.Message}");
        }
    }
}
