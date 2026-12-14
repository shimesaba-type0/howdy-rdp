using HowdyRdp.Core.Models;
using HowdyRdp.Core.RemoteApps;

namespace HowdyRdp.App.Forms;

/// <summary>
/// ホストの「アプリだけ接続」で開くアプリの一覧 (ホストの編集から開く)。
/// 「OK」で一覧を返し、ホストの「保存」で保存する。
/// </summary>
internal sealed class RemoteAppsForm : Form
{
    private readonly ListBox _list = new() { Width = 440, Height = 160, IntegralHeight = false, HorizontalScrollbar = true };
    private readonly Button _add = new() { Text = "追加…", AutoSize = true };
    private readonly Button _edit = new() { Text = "編集…", AutoSize = true };
    private readonly Button _remove = new() { Text = "削除", AutoSize = true };
    private readonly Button _up = new() { Text = "上へ", AutoSize = true };
    private readonly Button _down = new() { Text = "下へ", AutoSize = true };
    private readonly List<RemoteAppEntry> _apps;

    public RemoteAppsForm(string hostTitle, IEnumerable<RemoteAppEntry> apps)
    {
        _apps = [.. apps.Select(a => a.Clone())];
        Ui.SetupDialog(this, $"アプリだけ接続 - {hostTitle}");

        var layout = Ui.Stack();
        layout.Controls.Add(Ui.Note(
            "アプリだけ接続では、接続先のアプリが、手元のデスクトップに普通の窓で出ます (リモートのデスクトップは出ません)。" +
            "ここに登録したアプリは、ホスト一覧の右の詳細と、右クリックの「アプリだけ接続」から開けます。", 440));
        layout.Controls.Add(Ui.Caption($"開くアプリ (上から順に並びます。{RemoteAppEntry.MaxPerHost} 個まで)"));
        layout.Controls.Add(_list);

        var buttons = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty };
        buttons.Controls.AddRange([_add, _edit, _remove, new Label { Width = 12 }, _up, _down]);
        layout.Controls.Add(buttons);

        layout.Controls.Add(Ui.Caption("接続先の PC に一度だけ入れる設定"));
        layout.Controls.Add(Ui.Note("接続先の PC にこの設定が入っていないと、Windows がアプリだけ接続を断ります。", 440));
        var target = new Button { Text = "接続先に入れる設定…", AutoSize = true };
        target.Click += (_, _) =>
        {
            using var form = new TargetSettingForm();
            form.ShowDialog(this);
        };
        layout.Controls.Add(target);

        Controls.Add(layout);
        Controls.Add(Ui.DialogButtons(this, "OK"));

        _add.Click += (_, _) => AddApp();
        _edit.Click += (_, _) => EditApp();
        _remove.Click += (_, _) => RemoveApp();
        _up.Click += (_, _) => MoveSelected(-1);
        _down.Click += (_, _) => MoveSelected(1);
        _list.DoubleClick += (_, _) => EditApp();
        _list.SelectedIndexChanged += (_, _) => UpdateButtons();
        _list.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Delete)
            {
                RemoveApp();
            }
        };
        RefreshList(_apps.Count > 0 ? 0 : -1);
    }

    /// <summary>編集した一覧。</summary>
    public IReadOnlyList<RemoteAppEntry> Apps => _apps;

    private void AddApp()
    {
        if (_apps.Count >= RemoteAppEntry.MaxPerHost)
        {
            return;
        }

        using var form = new RemoteAppEditForm(null);
        if (form.ShowDialog(this) == DialogResult.OK)
        {
            _apps.Add(form.App);
            RefreshList(_apps.Count - 1);
        }
    }

    private void EditApp()
    {
        var index = _list.SelectedIndex;
        if (index < 0 || index >= _apps.Count)
        {
            return;
        }

        using var form = new RemoteAppEditForm(_apps[index]);
        if (form.ShowDialog(this) == DialogResult.OK)
        {
            _apps[index] = form.App;
            RefreshList(index);
        }
    }

    private void RemoveApp()
    {
        var index = _list.SelectedIndex;
        if (index < 0 || index >= _apps.Count)
        {
            return;
        }

        _apps.RemoveAt(index);
        RefreshList(Math.Min(index, _apps.Count - 1));
    }

    private void MoveSelected(int delta)
    {
        var index = _list.SelectedIndex;
        var target = index + delta;
        if (index < 0 || target < 0 || target >= _apps.Count)
        {
            return;
        }

        (_apps[index], _apps[target]) = (_apps[target], _apps[index]);
        RefreshList(target);
    }

    private void RefreshList(int select)
    {
        _list.BeginUpdate();
        _list.Items.Clear();
        foreach (var app in _apps)
        {
            _list.Items.Add(app.Title == app.CommandLine ? app.Title : $"{app.Title}    {app.CommandLine}");
        }

        if (_apps.Count == 0)
        {
            _list.Items.Add("(まだありません。「追加…」で足します)");
        }

        _list.EndUpdate();
        _list.SelectedIndex = select >= 0 && select < _apps.Count ? select : -1;
        UpdateButtons();
    }

    private void UpdateButtons()
    {
        var index = _apps.Count == 0 ? -1 : _list.SelectedIndex;
        _add.Enabled = _apps.Count < RemoteAppEntry.MaxPerHost;
        _edit.Enabled = _remove.Enabled = index >= 0;
        _up.Enabled = index > 0;
        _down.Enabled = index >= 0 && index < _apps.Count - 1;
    }
}

/// <summary>アプリだけ接続で開くアプリ 1 つの追加・編集。追加のときは、Windows に入っているアプリから選べる。</summary>
internal sealed class RemoteAppEditForm : Form
{
    private readonly ComboBox _preset = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 360 };
    private readonly TextBox _name = new() { Width = 360, MaxLength = RemoteAppEntry.MaxNameLength, PlaceholderText = "空ならファイル名 (例: mmc.exe)" };
    private readonly TextBox _path = new() { Width = 440, MaxLength = RemoteAppEntry.MaxPathLength, PlaceholderText = @"例: C:\Windows\System32\mmc.exe" };
    private readonly TextBox _args = new() { Width = 440, MaxLength = RemoteAppEntry.MaxArgumentsLength, PlaceholderText = "例: eventvwr.msc (なくてもよい)" };
    private readonly Label _error = new() { AutoSize = true, MaximumSize = new Size(440, 0), ForeColor = Color.Firebrick, Visible = false, UseMnemonic = false };
    private readonly Guid _id;

    public RemoteAppEditForm(RemoteAppEntry? existing)
    {
        _id = existing?.Id ?? Guid.NewGuid();
        Ui.SetupDialog(this, existing is null ? "アプリの追加" : "アプリの編集");

        var layout = Ui.Stack();
        if (existing is null)
        {
            layout.Controls.Add(Ui.Caption("Windows に入っているアプリから選ぶ (選ぶと下の欄に入ります)"));
            _preset.Items.Add("(選ばずに自分で入れる)");
            foreach (var preset in RemoteAppPresets.All)
            {
                _preset.Items.Add(new PresetItem(preset));
            }

            _preset.SelectedIndex = 0;
            _preset.SelectedIndexChanged += (_, _) =>
            {
                if (_preset.SelectedItem is PresetItem item)
                {
                    _name.Text = item.App.Name;
                    _path.Text = item.App.Path;
                    _args.Text = item.App.Arguments;
                }
            };
            layout.Controls.Add(_preset);
        }

        layout.Controls.Add(Ui.Caption("名前 (ボタンとメニューに出ます)"));
        layout.Controls.Add(_name);
        layout.Controls.Add(Ui.Caption("接続先の PC での、アプリのパス (C:\\ から始まる形)"));
        layout.Controls.Add(_path);
        layout.Controls.Add(Ui.Caption("引数"));
        layout.Controls.Add(_args);
        layout.Controls.Add(_error);
        layout.Controls.Add(Ui.Note(
            "パスは接続先の PC のものです (手元の PC のものではありません)。" +
            "エクスプローラー (explorer.exe) は、タスク バーごとデスクトップが出てしまうので、おすすめしません。", 440));

        Controls.Add(layout);
        Controls.Add(Ui.DialogButtons(this, "OK"));

        _name.Text = existing?.Name ?? "";
        _path.Text = existing?.Path ?? "";
        _args.Text = existing?.Arguments ?? "";
    }

    /// <summary>入力されたアプリ (OK のとき)。</summary>
    public RemoteAppEntry App { get; private set; } = new();

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (DialogResult == DialogResult.OK)
        {
            var error = RemoteAppEntry.Validate(_name.Text, _path.Text, _args.Text);
            if (error is not null)
            {
                _error.Text = error;
                _error.Visible = true;
                e.Cancel = true;
            }
            else
            {
                var app = new RemoteAppEntry { Id = _id, Name = _name.Text, Path = _path.Text, Arguments = _args.Text };
                app.Normalize();
                App = app;
            }
        }

        base.OnFormClosing(e);
    }

    private sealed record PresetItem(RemoteAppEntry App)
    {
        public override string ToString() => App.Name;
    }
}

/// <summary>
/// 接続される側の PC に一度だけ入れる設定 (アプリだけ接続を受け付ける)。
/// .reg を保存するか、管理者のターミナルで実行するコマンドを写す。戻す方法も同じ画面に出す。
/// </summary>
internal sealed class TargetSettingForm : Form
{
    public TargetSettingForm()
    {
        Ui.SetupDialog(this, "接続先に入れる設定 (アプリだけ接続)");

        var layout = Ui.Stack();
        layout.Controls.Add(Ui.Note(
            "アプリだけ接続を使うには、接続される側の PC (Windows 11 Pro など) に、設定を一度だけ入れます。\n" +
            "Windows は、登録したアプリしかアプリだけ接続で開かせません。howdy-rdp はアプリごとに登録せず、" +
            "この登録の仕組み (許可リスト) を使わない設定を 1 つ入れます。" +
            "デスクトップ全体で接続できる人は、もともとどのアプリでも動かせるので、守りは変わりません。", 480));

        layout.Controls.Add(Ui.Caption("入れ方 (どちらか)"));
        layout.Controls.Add(Ui.Note(
            $"1. 下のボタンで {RemoteAppTargetSetting.EnableFileName} を保存し、接続先の PC に持っていってダブルクリックで取り込む (管理者の確認が出ます)。\n" +
            "2. 接続先の PC で、管理者として開いたターミナルで、下のコマンドを実行する。", 480));
        layout.Controls.Add(SaveButton("入れる .reg を保存…", RemoteAppTargetSetting.EnableFileName, RemoteAppTargetSetting.EnableRegText()));
        layout.Controls.Add(CommandRow(RemoteAppTargetSetting.EnableCommand));

        layout.Controls.Add(Ui.Caption("元に戻すとき"));
        layout.Controls.Add(Ui.Note($"{RemoteAppTargetSetting.DisableFileName} を取り込むか、下のコマンドを実行します。Windows の既定 (許可リストを使う) に戻ります。", 480));
        layout.Controls.Add(SaveButton("戻す .reg を保存…", RemoteAppTargetSetting.DisableFileName, RemoteAppTargetSetting.DisableRegText()));
        layout.Controls.Add(CommandRow(RemoteAppTargetSetting.DisableCommand));

        Controls.Add(layout);
        var close = new Button { Text = "閉じる", DialogResult = DialogResult.Cancel, AutoSize = true, MinimumSize = new Size(88, 0) };
        CancelButton = close;
        var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, Dock = DockStyle.Bottom, AutoSize = true, Padding = new Padding(8) };
        buttons.Controls.Add(close);
        Controls.Add(buttons);
    }

    private Button SaveButton(string text, string fileName, string content)
    {
        var button = new Button { Text = text, AutoSize = true, Margin = new Padding(0, 4, 0, 4) };
        button.Click += (_, _) =>
        {
            using var dialog = new SaveFileDialog
            {
                FileName = fileName,
                Filter = "登録ファイル (*.reg)|*.reg",
                DefaultExt = "reg",
                OverwritePrompt = true,
            };
            if (dialog.ShowDialog(this) != DialogResult.OK)
            {
                return;
            }

            try
            {
                File.WriteAllBytes(dialog.FileName, RemoteAppTargetSetting.ToRegFileBytes(content));
                Ui.Info(this, $"保存しました。\n{dialog.FileName}\n接続先の PC に持っていって、ダブルクリックで取り込んでください。");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Ui.Error(this, $"保存できませんでした。\n{ex.Message}");
            }
        };
        return button;
    }

    private static FlowLayoutPanel CommandRow(string command)
    {
        var box = new TextBox
        {
            Text = command,
            ReadOnly = true,
            Width = 400,
            Font = new Font(FontFamily.GenericMonospace, SystemFonts.MessageBoxFont!.SizeInPoints),
            Margin = new Padding(0, 4, 6, 4),
        };
        var copy = new Button { Text = "コピー", AutoSize = true };
        copy.Click += (_, _) =>
        {
            try
            {
                Clipboard.SetText(command);
            }
            catch (System.Runtime.InteropServices.ExternalException)
            {
                // クリップボードを使えないときは何もしない (欄から選んで写せる)
            }
        };
        var row = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty };
        row.Controls.Add(box);
        row.Controls.Add(copy);
        return row;
    }
}
