using HowdyRdp.Core.Transfer;

namespace HowdyRdp.App.Forms;

/// <summary>エクスポート (バックアップ) の方法を選ぶ。</summary>
internal sealed class ExportForm : Form
{
    private readonly CheckBox _passwords = new() { Text = "内蔵に保存したパスワードも入れる (暗号化したまま)", AutoSize = true };
    private readonly RadioButton _plain = new() { Text = "暗号化しない (中身を読める JSON)", AutoSize = true, Checked = true };
    private readonly RadioButton _passphrase = new() { Text = "パスフレーズで暗号化する (別の PC でも開ける)", AutoSize = true };
    private readonly RadioButton _hello = new() { Text = "Windows Hello で暗号化する (この PC でしか開けない)", AutoSize = true };
    private readonly TextBox _pass1 = new() { Width = 300, UseSystemPasswordChar = true };
    private readonly TextBox _pass2 = new() { Width = 300, UseSystemPasswordChar = true };

    public ExportForm(int hostCount, int groupCount, int passwordCount)
    {
        Ui.SetupDialog(this, "ホスト一覧のエクスポート");

        _passwords.Enabled = passwordCount > 0;
        var protection = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, Margin = Padding.Empty, WrapContents = false };
        protection.Controls.Add(_plain);
        protection.Controls.Add(_passphrase);
        protection.Controls.Add(_hello);
        foreach (var radio in new[] { _plain, _passphrase, _hello })
        {
            radio.CheckedChanged += (_, _) => UpdateState();
        }

        var stack = Ui.Stack();
        stack.Controls.Add(new Label { Text = $"ホスト {hostCount} 件、グループ {groupCount} 件 (色と、ホストごとの接続の設定も入ります)", AutoSize = true });
        stack.Controls.Add(Ui.Caption("パスワード"));
        stack.Controls.Add(_passwords);
        stack.Controls.Add(Ui.Note(
            passwordCount > 0
                ? $"内蔵に保存したパスワード ({passwordCount} 件) を、この PC の Hello の鍵で暗号化したまま入れます。戻せるのはこの PC だけです (鍵を作り直したあとや、別の PC では戻せず、入れ直しになります)。平文のパスワードは入れません。"
                : "内蔵に保存したパスワードはありません。",
            440));
        stack.Controls.Add(Ui.Caption("ファイルの暗号化"));
        stack.Controls.Add(protection);
        stack.Controls.Add(Ui.Caption($"パスフレーズ ({HostExportFile.MinPassphraseLength} 文字以上)"));
        stack.Controls.Add(_pass1);
        stack.Controls.Add(Ui.Caption("パスフレーズ (確認)"));
        stack.Controls.Add(_pass2);
        stack.Controls.Add(Ui.Note("パスフレーズを忘れると開けません。パスワード マネージャーに控えておいてください。ホスト名やユーザー名を人に見られたくないときは、暗号化してください。", 440));
        Controls.Add(stack);
        Controls.Add(Ui.DialogButtons(this, "エクスポート…"));
        UpdateState();
    }

    public bool IncludePasswords => _passwords.Enabled && _passwords.Checked;

    public ExportProtection Protection => _passphrase.Checked ? ExportProtection.Passphrase : _hello.Checked ? ExportProtection.Hello : ExportProtection.None;

    public string Passphrase => _pass1.Text;

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (DialogResult == DialogResult.OK && Protection == ExportProtection.Passphrase)
        {
            if (_pass1.Text.Length < HostExportFile.MinPassphraseLength)
            {
                Ui.Error(this, $"パスフレーズは {HostExportFile.MinPassphraseLength} 文字以上にしてください。");
                e.Cancel = true;
            }
            else if (_pass1.Text != _pass2.Text)
            {
                Ui.Error(this, "パスフレーズが確認と一致しません。");
                e.Cancel = true;
            }
        }

        base.OnFormClosing(e);
    }

    private void UpdateState() => _pass1.Enabled = _pass2.Enabled = _passphrase.Checked;
}
