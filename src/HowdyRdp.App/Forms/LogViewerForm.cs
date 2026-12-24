using System.Diagnostics;
using System.Globalization;
using System.Text;
using HowdyRdp.Core.Models;
using HowdyRdp.Core.Storage;

namespace HowdyRdp.App.Forms;

/// <summary>
/// 接続ログのビューアー。ログのフォルダーの行を表にし、検索・絞り込み (AND/OR、正規表現、期間) ができる。
/// 表示している行は、元の JSON Lines のままコピー・保存できる (AI に渡すときなど)。
/// 伏せた行 (起動時のロック中の行) は、接続先名だけホスト ID から今のホスト一覧の表示名を引いて出す。アドレスとユーザーは伏せたまま。
/// </summary>
internal sealed class LogViewerForm : Form
{
    private const int ConditionRows = 3;

    private static readonly (LogField Field, string Text)[] Fields =
    [
        (LogField.Any, "どこか"),
        (LogField.Target, "接続先名"),
        (LogField.Address, "アドレス"),
        (LogField.HostId, "接続先ホスト ID"),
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
    private readonly ListView _detail = new()
    {
        Dock = DockStyle.Fill,
        View = View.Details,
        FullRowSelect = true,
        HeaderStyle = ColumnHeaderStyle.None,
        MultiSelect = false,
    };
    private readonly SplitContainer _split = new() { Dock = DockStyle.Fill, Orientation = Orientation.Horizontal, FixedPanel = FixedPanel.Panel2 };
    private readonly Label _detailCaption = new() { AutoSize = true, Padding = new Padding(0, 6, 8, 0), Text = "行を選ぶと、ここに中身が出ます。" };
    private readonly Label _folder = new() { AutoSize = true, Padding = new Padding(0, 6, 8, 0) };
    private readonly DateTimePicker _from = new() { Format = DateTimePickerFormat.Short, ShowCheckBox = true, Checked = false, Width = 130 };
    private readonly DateTimePicker _to = new() { Format = DateTimePickerFormat.Short, ShowCheckBox = true, Checked = false, Width = 130 };
    private readonly RadioButton _all = new() { Text = "すべて満たす (AND)", AutoSize = true, Checked = true };
    private readonly RadioButton _any = new() { Text = "どれかを満たす (OR)", AutoSize = true };
    private readonly List<(ComboBox Field, ComboBox Match, TextBox Value)> _conditions = [];
    private readonly Label _count = new() { AutoSize = true, Padding = new Padding(0, 6, 8, 0) };
    private readonly Label _error = new() { AutoSize = true, UseMnemonic = false, ForeColor = Color.Firebrick, Padding = new Padding(0, 6, 0, 0) };
    private readonly System.Windows.Forms.Timer _debounce = new() { Interval = 300 };
    private string _directory;
    private readonly Func<Guid, string?>? _nameOf;
    private IReadOnlyList<ConnectionLogRecord> _records = [];
    private IReadOnlyList<ConnectionLogRecord> _shown = [];

    /// <param name="nameOf">
    /// ホスト ID から今の表示名を引く (伏せた行の接続先名に使う)。アドレスやホスト名は返さないこと。
    /// </param>
    public LogViewerForm(string directory, Func<Guid, string?>? nameOf = null)
    {
        _directory = directory;
        _nameOf = nameOf;
        Text = $"{Ui.AppName} - 接続ログ";
        Ui.SetAppIcon(this);
        Size = new Size(1150, 780);
        StartPosition = FormStartPosition.CenterParent;
        AutoScaleMode = AutoScaleMode.Dpi;
        Ui.ScaleAndFitOnLoad(this);
        Font = SystemFonts.MessageBoxFont;

        _list.Columns.Add("日時", 150);
        _list.Columns.Add("出来事", 130);
        _list.Columns.Add("接続先名", 170);
        _list.Columns.Add("アドレス", 160);
        _list.Columns.Add("ユーザー", 130);
        _list.Columns.Add("接続先ホスト ID", 110);
        _list.Columns.Add("接続時間", 80, HorizontalAlignment.Right);
        _list.Columns.Add("失敗の種類", 170);
        _list.Columns.Add("メッセージ", 300);
        _list.RetrieveVirtualItem += (_, e) => e.Item = ItemOf(_shown[e.ItemIndex]);
        _list.SelectedIndexChanged += (_, _) => ShowDetail();
        _list.VirtualItemsSelectionRangeChanged += (_, _) => ShowDetail();
        _list.ItemActivate += (_, _) => _detail.Focus();

        // 選んだ行の中身 (人が読む形)。生ログはボタンでコピーする
        _detail.Columns.Add("項目", 150);
        _detail.Columns.Add("値", 600);
        _detail.Resize += (_, _) => FitDetailColumn();
        var detailButtons = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, WrapContents = false, Padding = new Padding(0, 4, 0, 4) };
        var copyReadable = new Button { Text = "この行をコピー", AutoSize = true };
        copyReadable.Click += (_, _) => CopySelected(raw: false);
        var copyRaw = new Button { Text = "この行の生ログをコピー", AutoSize = true };
        copyRaw.Click += (_, _) => CopySelected(raw: true);
        detailButtons.Controls.Add(_detailCaption);
        detailButtons.Controls.Add(copyReadable);
        detailButtons.Controls.Add(copyRaw);
        _split.Panel1.Controls.Add(_list);
        _split.Panel2.Controls.Add(_detail);
        _split.Panel2.Controls.Add(detailButtons);
        _split.Panel2.Padding = new Padding(8, 0, 8, 0);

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
            field.SelectedIndex = i == 0 ? 0 : i == 1 ? 1 : 4;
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

        Controls.Add(_split);
        Controls.Add(bottom);
        Controls.Add(filter);
        Controls.Add(top);

        DpiChanged += (_, _) => BeginInvoke(FitDetailColumn);
        Shown += (_, _) =>
        {
            // 下の中身の欄は 11 行ぶんくらい。ただし、画面が低いときも、上の一覧が半分より小さくならないように
            var rowHeight = TextRenderer.MeasureText("あ", Font).Height + (int)(6 * DeviceDpi / 96f);
            _split.SplitterDistance = Math.Max(_split.Height / 2, _split.Height - (rowHeight * 11) - detailButtons.Height);
            FitDetailColumn();
            Reload();
        };
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _debounce.Dispose();
        base.OnFormClosed(e);
    }

    private ListViewItem ItemOf(ConnectionLogRecord record)
    {
        const string Hidden = ConnectionLogQuery.HiddenText;
        var e = record.Entry;
        var hidden = e.TargetHidden == true;
        var item = new ListViewItem(e.Time.LocalDateTime.ToString("yyyy/MM/dd HH:mm:ss", CultureInfo.CurrentCulture));
        item.SubItems.Add(ConnectionLogQuery.EventLabel(e.Event));
        item.SubItems.Add(ConnectionLogQuery.TargetNameOf(e, _nameOf, out _));
        item.SubItems.Add(hidden ? Hidden : ConnectionLogQuery.AddressOf(e));
        item.SubItems.Add(hidden ? Hidden : e.UserName ?? "");
        item.SubItems.Add(HostEntry.ShortIdOf(e.HostId));
        item.SubItems.Add(ConnectionLogQuery.DurationText(e));
        item.SubItems.Add(ConnectionLogQuery.LogonFailureLabel(e.LogonFailure));
        item.SubItems.Add((e.Message ?? "").ReplaceLineEndings(" "));
        item.ForeColor = e.Event switch
        {
            ConnectionEvents.Failed or ConnectionEvents.CredentialNotUsed or ConnectionEvents.AppFailed => Color.Firebrick,
            ConnectionEvents.Connected => Color.FromArgb(0x1B, 0x6E, 0x34),
            ConnectionEvents.ServerWarningShown => Color.FromArgb(0xA0, 0x52, 0x00),
            _ => SystemColors.WindowText,
        };
        return item;
    }

    private ConnectionLogRecord? Selected =>
        _list.SelectedIndices.Count > 0 && _list.SelectedIndices[0] < _shown.Count ? _shown[_list.SelectedIndices[0]] : null;

    private void ShowDetail()
    {
        _detail.BeginUpdate();
        try
        {
            _detail.Items.Clear();
            if (Selected is not { } record)
            {
                _detailCaption.Text = "行を選ぶと、ここに中身が出ます。";
                return;
            }

            _detailCaption.Text = $"{record.Entry.Time.LocalDateTime:yyyy/MM/dd HH:mm:ss} の行";
            foreach (var (label, value) in ConnectionLogQuery.Describe(record, _nameOf))
            {
                var item = new ListViewItem(label);
                item.SubItems.Add(value.ReplaceLineEndings("  "));
                if (value == ConnectionLogQuery.HiddenText)
                {
                    item.ForeColor = SystemColors.GrayText;
                }

                _detail.Items.Add(item);
            }
        }
        finally
        {
            _detail.EndUpdate();
        }
    }

    private void FitDetailColumn()
    {
        if (_detail.Columns.Count == 2)
        {
            _detail.Columns[1].Width = Math.Max(200, _detail.ClientSize.Width - _detail.Columns[0].Width - SystemInformation.VerticalScrollBarWidth);
        }
    }

    private void CopySelected(bool raw)
    {
        if (Selected is not { } record)
        {
            return;
        }

        Clipboard.SetText(raw ? record.RawLine.Trim() + Environment.NewLine : ConnectionLogQuery.ToReadableText(record, _nameOf));
        _error.Text = raw ? "選んだ行の生ログをコピーしました。" : "選んだ行をコピーしました。";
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
                _to.Checked ? _to.Value : null,
                _nameOf);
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
        ShowDetail();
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
