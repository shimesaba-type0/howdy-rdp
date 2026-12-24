using HowdyRdp.Core.Transfer;

namespace HowdyRdp.App.Forms;

/// <summary>
/// インポート (バックアップから戻す) の前の確認。ファイルの種類を見て、何が戻るかを出す。
/// ホスト一覧と設定のどちらを戻すか、重なったホストの扱い、パスワードを戻すかを選ぶ。
/// </summary>
internal sealed class ImportForm : Form
{
    private readonly CheckBox _hosts = new() { Text = "ホスト一覧 (グループ・ホスト) を戻す", AutoSize = true };
    private readonly CheckBox _settings = new() { Text = "設定を戻す", AutoSize = true };
    private readonly RadioButton _overwrite = new() { Text = "上書きする (ファイルの内容にする)", AutoSize = true, Checked = true };
    private readonly RadioButton _skip = new() { Text = "今のホストを残す (ファイルのほうは取り込まない)", AutoSize = true };
    private readonly RadioButton _addNew = new() { Text = "両方残す (別のホストとして足す)", AutoSize = true };
    private readonly CheckBox _passwords = new() { Text = "内蔵のパスワードも戻す", AutoSize = true };
    private readonly FlowLayoutPanel _modes = new() { AutoSize = true, FlowDirection = FlowDirection.TopDown, Margin = Padding.Empty, WrapContents = false };
    private readonly ImportPreview _preview;

    /// <param name="settingsNotes">設定を戻すときに知らせること (ログの保存先がこの PC にない、起動時のロックは戻さない、など)。</param>
    public ImportForm(ImportPreview preview, DateTimeOffset exportedAt, bool passwordsAreOpen = false, IReadOnlyList<string>? settingsNotes = null)
    {
        _preview = preview;
        Ui.SetupDialog(this, "バックアップから戻す (インポート)");

        _modes.Controls.Add(_overwrite);
        _modes.Controls.Add(_skip);
        _modes.Controls.Add(_addNew);

        _hosts.Visible = preview.HasHosts;
        _hosts.Checked = preview.HasHosts;
        _settings.Visible = preview.HasSettings;
        _settings.Checked = preview.HasSettings;
        _passwords.Checked = preview.Passwords > 0;
        _hosts.CheckedChanged += (_, _) => UpdateState();

        var kind = preview.Kind switch
        {
            BackupKind.All => "すべて",
            BackupKind.Settings => "設定だけ",
            _ => "ホスト一覧だけ",
        };
        var parts = new List<string>();
        if (preview.HasHosts)
        {
            parts.Add($"ホスト {preview.Hosts} 件、グループ {preview.Groups} 件、パスワード {preview.Passwords} 件");
        }

        if (preview.HasSettings)
        {
            parts.Add("設定");
        }

        var stack = Ui.Stack();
        stack.Controls.Add(new Label
        {
            Text = $"{exportedAt.ToLocalTime():yyyy/MM/dd HH:mm:ss} のバックアップ ({kind})\n戻るもの: {string.Join("、", parts)}",
            AutoSize = true,
            MaximumSize = new Size(440, 0),
        });

        if (preview.HasHosts)
        {
            stack.Controls.Add(Ui.Caption("ホスト一覧"));
            if (preview.HasSettings)
            {
                stack.Controls.Add(_hosts);
            }

            stack.Controls.Add(new Label { Text = $"すでにあるホストと重なったもの: {preview.Conflicts} 件", AutoSize = true });
            stack.Controls.Add(_modes);
            stack.Controls.Add(Ui.Note("同じホスト (同じ Id か、ホスト名・ポート・ユーザー名が同じ) を重なりとみなします。グループは同じ名前があればそれを使います。", 440));
            stack.Controls.Add(Ui.Caption("パスワード"));
            stack.Controls.Add(_passwords);
            stack.Controls.Add(Ui.Note(
                preview.Passwords == 0
                    ? "このファイルにはパスワードが入っていません。接続するときに入れます。"
                    : passwordsAreOpen
                        ? "パスフレーズのファイルなので、この PC でもパスワードごと戻せます。この PC の Windows Hello で暗号化し直して内蔵に保存します (Hello の確認は 1 回、内蔵をはじめて使うときは鍵を作る分も)。"
                        : "エクスポートしたときと同じ PC で、鍵を作り直していなければ戻せます (Windows Hello の確認が出ます)。戻せないときは、ホストだけ取り込み、パスワードは接続するときに入れ直します。",
                440));
        }

        if (preview.HasSettings)
        {
            stack.Controls.Add(Ui.Caption("設定"));
            if (preview.HasHosts)
            {
                stack.Controls.Add(_settings);
            }

            var notes = new List<string> { "Hello の確認の省略、接続の既定の設定、見た目、接続ログ、ロックの画面の設定を、ファイルの内容にします。ホスト一覧のウィンドウの位置と大きさは今のままです。" };
            notes.AddRange(settingsNotes ?? []);
            stack.Controls.Add(Ui.Note(string.Join("\n", notes), 440));
        }

        Controls.Add(stack);
        Controls.Add(Ui.DialogButtons(this, "戻す"));
        UpdateState();
    }

    public ImportConflictMode Mode => _skip.Checked ? ImportConflictMode.Skip : _addNew.Checked ? ImportConflictMode.AddAsNew : ImportConflictMode.Overwrite;

    /// <summary>ホスト一覧 (グループ・ホスト) を戻すか。</summary>
    public bool RestoreHosts => _preview.HasHosts && _hosts.Checked;

    /// <summary>設定を戻すか。</summary>
    public bool RestoreSettings => _preview.HasSettings && _settings.Checked;

    public bool RestorePasswords => RestoreHosts && _passwords.Enabled && _passwords.Checked;

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (DialogResult == DialogResult.OK && !RestoreHosts && !RestoreSettings)
        {
            Ui.Error(this, "戻すものを選んでください。");
            e.Cancel = true;
        }

        base.OnFormClosing(e);
    }

    private void UpdateState()
    {
        _modes.Enabled = _hosts.Checked && _preview.Conflicts > 0;
        _passwords.Enabled = _hosts.Checked && _preview.Passwords > 0;
    }
}
