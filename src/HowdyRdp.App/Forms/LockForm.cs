using HowdyRdp.Core.Storage;
using HowdyRdp.Core.Transfer;

namespace HowdyRdp.App.Forms;

/// <summary>起動時のロック (ホスト一覧の暗号化) を選ぶ。切り替えそのものは呼び出し側 (MainForm) がする。</summary>
internal sealed class LockForm : Form
{
    private readonly RadioButton _none = new() { Text = "ロックしない (ホスト一覧は暗号化しない)", AutoSize = true };
    private readonly RadioButton _both = new() { Text = "Windows Hello でも、マスターパスワードでも開ける (おすすめ)", AutoSize = true };
    private readonly RadioButton _hello = new() { Text = "Windows Hello だけで開く", AutoSize = true };
    private readonly RadioButton _password = new() { Text = "マスターパスワードだけで開く", AutoSize = true };
    private readonly TextBox _pass1 = new() { Width = 300, UseSystemPasswordChar = true };
    private readonly TextBox _pass2 = new() { Width = 300, UseSystemPasswordChar = true };
    private readonly Label _passLength = new() { AutoSize = true, MaximumSize = new Size(460, 0), ForeColor = SystemColors.GrayText };
    private readonly Button _generate = new() { Text = "自動で作る", AutoSize = true };
    private readonly Button _copy = new() { Text = "コピー", AutoSize = true };
    private readonly CheckBox _show = new() { Text = "マスターパスワードを表示する", AutoSize = true };
    private readonly Label _passCaption = Ui.Caption("");
    private readonly CheckBox _preferHello = new() { Text = "Windows Hello を優先する (起動時に Hello を自動で出す。キャンセルするとマスターパスワード)", AutoSize = true, Margin = new Padding(20, 2, 0, 4) };
    private readonly bool _currentPreferHello;
    private readonly HostListLockKind _current;

    public LockForm(HostListLockKind current, bool preferHello = false)
    {
        _current = current;
        _currentPreferHello = preferHello;
        _preferHello.Checked = preferHello;
        Ui.SetupDialog(this, "起動時のロック");

        _none.Checked = current == HostListLockKind.None;
        _both.Checked = current == HostListLockKind.HelloOrMasterPassword;
        _hello.Checked = current == HostListLockKind.WindowsHello;
        _password.Checked = current == HostListLockKind.MasterPassword;
        var choices = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, Margin = Padding.Empty, WrapContents = false };
        choices.Controls.Add(_none);
        choices.Controls.Add(_both);
        choices.Controls.Add(_preferHello);
        choices.Controls.Add(_hello);
        choices.Controls.Add(_password);
        foreach (var radio in new[] { _none, _both, _hello, _password })
        {
            radio.CheckedChanged += (_, _) => UpdateState();
        }

        _pass1.TextChanged += (_, _) => UpdateState();
        _generate.Click += (_, _) => Generate();
        _copy.Click += (_, _) => Ui.CopySecret(_pass1.Text);
        _show.CheckedChanged += (_, _) => _pass1.UseSystemPasswordChar = _pass2.UseSystemPasswordChar = !_show.Checked;
        var passRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty };
        _pass1.Margin = new Padding(0, 4, 6, 0);
        passRow.Controls.Add(_pass1);
        passRow.Controls.Add(_generate);
        passRow.Controls.Add(_copy);

        var stack = Ui.Stack();
        stack.Controls.Add(Ui.Note(
            "ロックすると、ホスト一覧 (ホスト名・IP アドレス・ユーザー名・グループ・色・メモ) をまるごと暗号化し、起動のたびに Windows Hello かマスターパスワードで開きます。" +
            "両方にしておくと、ふだんは Hello で開き、Hello が使えないときはマスターパスワードで開けます。" +
            "PC を乗っ取られても、ツールを起動しただけでは接続先の一覧を見られません。接続ごとのパスワードは今までどおり、接続のたびに Hello で確認します。",
            460));
        stack.Controls.Add(Ui.Caption("起動時のロック"));
        stack.Controls.Add(choices);
        stack.Controls.Add(_passCaption);
        stack.Controls.Add(passRow);
        stack.Controls.Add(_passLength);
        stack.Controls.Add(_show);
        stack.Controls.Add(Ui.Caption("マスターパスワード (確認)"));
        stack.Controls.Add(_pass2);
        stack.Controls.Add(Ui.Note(
            $"マスターパスワードの決まりは、バックアップのパスフレーズと同じです ({HostExportFile.MinPassphraseLength} - {HostExportFile.MaxPassphraseLength} 文字、半角の英字・数字と - _)。" +
            "自分で決めて入れてください。思いつかないときは「自動で作る」も使えます。コピーは Windows のクリップボード履歴に残らず、1 分で消えます。",
            460));
        stack.Controls.Add(Ui.Caption("忘れたとき"));
        stack.Controls.Add(new Label
        {
            Text = "選んだ開け方がすべて使えなくなると (マスターパスワードを忘れた、Windows の再インストールや Hello・PIN のリセットで Hello の鍵が消えた)、ロックしたホスト一覧はだれにも開けません。" +
                "戻せるのは、エクスポートしたバックアップからだけです。ロックしたら、バックアップを取っておいてください。",
            AutoSize = true,
            MaximumSize = new Size(460, 0),
            ForeColor = Color.Firebrick,
            Margin = new Padding(0, 4, 0, 4),
        });
        stack.Controls.Add(Ui.Note(
            "Windows Hello のロックは、パスワードの保管庫とは別の鍵を使います (設定の「鍵を作り直す」をしても、ホスト一覧は開けます)。" +
            "ロック中の接続ログには、接続先 (ホスト名・アドレス・ユーザー名) を書かず、ホスト ID だけを残します。ロックする前に書いたログはそのまま残ります。",
            460));
        Controls.Add(stack);
        Controls.Add(Ui.DialogButtons(this, "OK"));
        UpdateState();
    }

    public HostListLockKind Selected =>
        _both.Checked ? HostListLockKind.HelloOrMasterPassword
        : _hello.Checked ? HostListLockKind.WindowsHello
        : _password.Checked ? HostListLockKind.MasterPassword
        : HostListLockKind.None;

    /// <summary>新しいマスターパスワード。今のマスターパスワードのままにするときは空。</summary>
    public string NewPassword => HostListLock.UsesPassword(Selected) ? _pass1.Text : "";

    /// <summary>何かを変えるか (同じ種類で、マスターパスワードも変えないなら false)。</summary>
    public bool HasChange => Selected != _current || NewPassword.Length > 0;

    /// <summary>「Windows Hello を優先する」。両方で開けるときだけ意味がある。</summary>
    public bool PreferHello => _preferHello.Checked;

    /// <summary>「Windows Hello を優先する」だけを変えたか。</summary>
    public bool PreferHelloChanged => PreferHello != _currentPreferHello;

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (DialogResult == DialogResult.OK && HostListLock.UsesPassword(Selected)
            && (!HostListLock.UsesPassword(_current) || _pass1.TextLength > 0 || _pass2.TextLength > 0))
        {
            if (HostListLock.ValidateMasterPassword(_pass1.Text) is { } error)
            {
                Ui.Error(this, error);
                e.Cancel = true;
            }
            else if (_pass1.Text != _pass2.Text)
            {
                Ui.Error(this, "マスターパスワードが確認と一致しません。");
                e.Cancel = true;
            }
        }

        base.OnFormClosing(e);
    }

    private void Generate()
    {
        if (_pass1.TextLength > 0 && !Ui.Confirm(this, "入れたマスターパスワードを、自動で作ったものに置き換えますか?"))
        {
            return;
        }

        var generated = PassphraseGenerator.Generate();
        _pass1.Text = generated;
        _pass2.Text = generated;
        _show.Checked = true;
        _pass1.Focus();
        _pass1.SelectAll();
    }

    private void UpdateState()
    {
        var on = HostListLock.UsesPassword(Selected);
        _preferHello.Enabled = _both.Checked;
        _pass1.Enabled = _pass2.Enabled = _generate.Enabled = _show.Enabled = on;
        _copy.Enabled = on && _pass1.TextLength > 0;
        _passCaption.Text = HostListLock.UsesPassword(_current)
            ? "新しいマスターパスワード (変えないときは空のまま)"
            : "マスターパスワード";
        Ui.ShowPassphraseState(_passLength, _pass1.Text);
    }
}
