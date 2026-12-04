using HowdyRdp.Core.Transfer;

namespace HowdyRdp.App.Forms;

/// <summary>インポートの前の確認。重なったホストの扱いと、パスワードを戻すかを選ぶ。</summary>
internal sealed class ImportForm : Form
{
    private readonly RadioButton _overwrite = new() { Text = "上書きする (ファイルの内容にする)", AutoSize = true, Checked = true };
    private readonly RadioButton _skip = new() { Text = "今のホストを残す (ファイルのほうは取り込まない)", AutoSize = true };
    private readonly RadioButton _addNew = new() { Text = "両方残す (別のホストとして足す)", AutoSize = true };
    private readonly CheckBox _passwords = new() { Text = "内蔵のパスワードも戻す", AutoSize = true };

    public ImportForm(ImportPreview preview, DateTimeOffset exportedAt)
    {
        Ui.SetupDialog(this, "ホスト一覧のインポート");

        var modes = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, Margin = Padding.Empty, WrapContents = false };
        modes.Controls.Add(_overwrite);
        modes.Controls.Add(_skip);
        modes.Controls.Add(_addNew);
        modes.Enabled = preview.Conflicts > 0;

        _passwords.Enabled = preview.Passwords > 0;
        _passwords.Checked = preview.Passwords > 0;

        var stack = Ui.Stack();
        stack.Controls.Add(new Label
        {
            Text = $"{exportedAt.ToLocalTime():yyyy/MM/dd HH:mm} のエクスポート: ホスト {preview.Hosts} 件、グループ {preview.Groups} 件、パスワード {preview.Passwords} 件",
            AutoSize = true,
        });
        stack.Controls.Add(Ui.Caption($"すでにあるホストと重なったもの: {preview.Conflicts} 件"));
        stack.Controls.Add(modes);
        stack.Controls.Add(Ui.Note("同じホスト (同じ Id か、ホスト名・ポート・ユーザー名が同じ) を重なりとみなします。グループは同じ名前があればそれを使います。", 440));
        stack.Controls.Add(Ui.Caption("パスワード"));
        stack.Controls.Add(_passwords);
        stack.Controls.Add(Ui.Note(
            preview.Passwords > 0
                ? "エクスポートしたときと同じ PC で、鍵を作り直していなければ戻せます (Windows Hello の確認が出ます)。戻せないときは、ホストだけ取り込み、パスワードは接続するときに入れ直します。"
                : "このファイルにはパスワードが入っていません。接続するときに入れます。",
            440));
        Controls.Add(stack);
        Controls.Add(Ui.DialogButtons(this, "インポート"));
    }

    public ImportConflictMode Mode => _skip.Checked ? ImportConflictMode.Skip : _addNew.Checked ? ImportConflictMode.AddAsNew : ImportConflictMode.Overwrite;

    public bool RestorePasswords => _passwords.Enabled && _passwords.Checked;
}
