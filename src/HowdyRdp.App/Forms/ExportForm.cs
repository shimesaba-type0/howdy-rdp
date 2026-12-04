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
    private readonly Label _passLength = new() { AutoSize = true, MaximumSize = new Size(440, 0), ForeColor = SystemColors.GrayText };
    private readonly Label _passwordNote = Ui.Note("", 440);
    private readonly int _passwordCount;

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

        _passwordCount = passwordCount;
        _passwords.CheckedChanged += (_, _) => UpdateState();
        _pass1.TextChanged += (_, _) => UpdateState();

        var stack = Ui.Stack();
        stack.Controls.Add(new Label { Text = $"ホスト {hostCount} 件、グループ {groupCount} 件 (色と、ホストごとの接続の設定も入ります)", AutoSize = true });
        stack.Controls.Add(Ui.Caption("ファイルの暗号化"));
        stack.Controls.Add(protection);
        stack.Controls.Add(Ui.Caption("パスワード"));
        stack.Controls.Add(_passwords);
        stack.Controls.Add(_passwordNote);
        stack.Controls.Add(Ui.Caption($"パスフレーズ ({HostExportFile.MinPassphraseLength} - {HostExportFile.MaxPassphraseLength} 文字。半角の英数字・記号・スペース)"));
        stack.Controls.Add(_pass1);
        stack.Controls.Add(_passLength);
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
            if (HostExportFile.ValidatePassphrase(_pass1.Text) is { } error)
            {
                Ui.Error(this, error);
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

    /// <summary>入れている途中のパスフレーズの文字数と、使えない文字があればその位置を、すぐ下に出す。</summary>
    private void ShowPassphraseState()
    {
        var text = _pass1.Text;
        var invalid = HostExportFile.FindInvalidPassphraseChar(text);
        if (invalid >= 0)
        {
            _passLength.ForeColor = Color.Firebrick;
            _passLength.Text = $"{invalid + 1} 文字目に使えない文字があります。全角や日本語、絵文字は使えません (半角の英数字・記号・スペースだけ)。";
        }
        else if (text.Length > 0 && (text.Length < HostExportFile.MinPassphraseLength || text.Length > HostExportFile.MaxPassphraseLength))
        {
            _passLength.ForeColor = Color.Firebrick;
            _passLength.Text = $"{text.Length} 文字 ({HostExportFile.MinPassphraseLength} - {HostExportFile.MaxPassphraseLength} 文字にしてください)";
        }
        else
        {
            _passLength.ForeColor = SystemColors.GrayText;
            _passLength.Text = $"{text.Length} 文字";
        }
    }

    private void UpdateState()
    {
        _pass1.Enabled = _pass2.Enabled = _passphrase.Checked;
        ShowPassphraseState();

        if (_passwordCount == 0)
        {
            _passwords.Text = "内蔵に保存したパスワードも入れる";
            _passwordNote.Text = "内蔵に保存したパスワードはありません。";
        }
        else if (_passphrase.Checked)
        {
            _passwords.Text = $"内蔵に保存したパスワード ({_passwordCount} 件) も入れる";
            _passwordNote.Text = "パスワードを Hello で復号し、パスフレーズで暗号化したファイルの中に入れます。別の PC でもパスワードごと戻せ、戻すときにその PC の Hello で暗号化し直します。" +
                "このファイルとパスフレーズがあれば、だれでも全部のパスワードを取り出せます。ファイルとパスフレーズは別々に、大切に保管してください。";
        }
        else
        {
            _passwords.Text = $"内蔵に保存したパスワード ({_passwordCount} 件) も入れる (暗号化したまま)";
            _passwordNote.Text = "この PC の Hello の鍵で暗号化したまま入れます。戻せるのはこの PC だけです (鍵を作り直したあとや、別の PC では戻せず、入れ直しになります)。平文のパスワードは入れません。";
        }
    }
}
