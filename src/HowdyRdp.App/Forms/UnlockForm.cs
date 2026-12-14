using HowdyRdp.Core.Storage;
using HowdyRdp.Core.Vault;

namespace HowdyRdp.App.Forms;

/// <summary>
/// 起動時のロック。暗号化したホスト一覧を、Windows Hello かマスターパスワードで開く。
/// 開けたら <see cref="Repository"/>。開けないときは、ロックしたファイルを別名で残して空の一覧で始めることもできる。
/// </summary>
internal sealed class UnlockForm : Form
{
    private readonly AppPaths _paths;
    private readonly LockedHostFile _header;
    private readonly IVaultKeyProvider _hello;
    private readonly TextBox _password = new() { Width = 320, UseSystemPasswordChar = true };
    private readonly CheckBox _show = new() { Text = "表示する", AutoSize = true };
    private readonly Button _open = new() { Text = "開く", AutoSize = true };
    private readonly Button _helloButton = new() { Text = "Windows Hello", AutoSize = true };
    private readonly CheckBox _preferHello = new() { Text = "Windows Hello を優先する (この画面で Hello を自動で出す)", AutoSize = true };
    private readonly bool _hasPassword;
    private readonly bool _hasHello;
    private readonly Label _error = new() { AutoSize = true, UseMnemonic = false, MaximumSize = new Size(420, 0), ForeColor = Color.Firebrick };
    private bool _busy;

    public UnlockForm(AppPaths paths, LockedHostFile header, IVaultKeyProvider hello, bool preferHello = false, Action<bool>? preferHelloChanged = null)
    {
        _paths = paths;
        _header = header;
        _hello = hello;
        Ui.SetupDialog(this, $"{Ui.AppName} - ホスト一覧を開く");
        ShowInTaskbar = true;
        StartPosition = FormStartPosition.CenterScreen;

        _hasPassword = HostListLock.UsesPassword(header.Lock);
        _hasHello = HostListLock.UsesHello(header.Lock);
        var stack = Ui.Stack();
        stack.Controls.Add(new Label
        {
            Text = (_hasHello, _hasPassword) switch
            {
                (true, true) => "ホスト一覧はロックされています。マスターパスワードを入れるか、「Windows Hello」を押してください。",
                (false, true) => "ホスト一覧はロックされています。マスターパスワードを入れてください。",
                _ => "ホスト一覧はロックされています。Windows Hello で開きます。",
            },
            AutoSize = true,
            MaximumSize = new Size(420, 0),
        });

        _helloButton.Click += async (_, _) => await OpenAsync(useHello: true);
        if (_hasPassword)
        {
            // KeePassXC と同じく、マスターパスワードの欄の横に Hello のボタン。Hello は押したときだけ出す
            stack.Controls.Add(Ui.Caption("マスターパスワード"));
            var row = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty };
            _password.Margin = new Padding(0, 4, 6, 0);
            row.Controls.Add(_password);
            row.Controls.Add(_open);
            if (_hasHello)
            {
                row.Controls.Add(_helloButton);
            }

            stack.Controls.Add(row);
            stack.Controls.Add(_show);
            if (_hasHello)
            {
                _preferHello.Checked = preferHello;
                _preferHello.CheckedChanged += (_, _) => preferHelloChanged?.Invoke(_preferHello.Checked);
                stack.Controls.Add(_preferHello);
            }

            _show.CheckedChanged += (_, _) => _password.UseSystemPasswordChar = !_show.Checked;
            _password.TextChanged += (_, _) => _error.Text = "";
            _open.Click += async (_, _) => await OpenAsync(useHello: false);
            AcceptButton = _open;
        }
        else
        {
            _helloButton.Margin = new Padding(0, 8, 0, 4);
            stack.Controls.Add(_helloButton);
        }

        stack.Controls.Add(_error);

        var forgot = new LinkLabel
        {
            Text = (_hasHello, _hasPassword) switch
            {
                (true, true) => "どちらでも開けないとき",
                (false, true) => "マスターパスワードを忘れたとき",
                _ => "Windows Hello で開けないとき",
            },
            AutoSize = true,
            Margin = new Padding(0, 10, 0, 0),
        };
        forgot.LinkClicked += (_, _) => StartEmpty();
        stack.Controls.Add(forgot);

        Controls.Add(stack);
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Padding = new Padding(8) };
        var quit = new Button { Text = "終了", AutoSize = true, DialogResult = DialogResult.Cancel };
        buttons.Controls.Add(quit);
        CancelButton = quit;
        Controls.Add(buttons);

        Shown += async (_, _) =>
        {
            if (_hasPassword)
            {
                _password.Focus();
            }

            // Hello だけのとき、または「Windows Hello を優先する」のときは、すぐ出す (キャンセルしたらパスワードかボタンで)。
            // そうでなければ、マスターパスワードを打つ邪魔にならないよう、横のボタンを押したときだけ
            if (!_hasPassword || (_hasHello && _preferHello.Checked))
            {
                await OpenAsync(useHello: true);
            }
        };
    }

    /// <summary>開いたホスト一覧。開けなかったら null。</summary>
    public HostRepository? Repository { get; private set; }

    /// <summary>ロックしたファイルを別名で残して、空の一覧で始めたか。</summary>
    public bool StartedEmpty { get; private set; }

    /// <summary>別名で残したファイルのパス (<see cref="StartedEmpty"/> のとき)。</summary>
    public string? SetAsidePath { get; private set; }

    private async Task OpenAsync(bool useHello)
    {
        if (_busy)
        {
            return;
        }

        _busy = true;
        _open.Enabled = _helloButton.Enabled = false;
        UseWaitCursor = true;
        _error.Text = "";
        HostListKey? key = null;
        try
        {
            if (!useHello)
            {
                var password = _password.Text;
                if (password.Length == 0)
                {
                    _error.Text = "マスターパスワードを入れてください。";
                    return;
                }

                // PBKDF2 は 0.5 秒ほどかかるので、画面を止めない
                key = await Task.Run(() => HostListLock.UnlockWithPassword(_header, password));
            }
            else
            {
                key = await HostListLock.UnlockWithHelloAsync(_header, _hello);
            }

            Repository = new HostRepository(_paths, key);
            key = null;
            DialogResult = DialogResult.OK;
        }
        catch (HostListUnlockException ex)
        {
            _error.Text = ex.Message;
            if (_hasPassword)
            {
                _password.SelectAll();
                _password.Focus();
            }
        }
        catch (VaultKeyException ex) when (ex.Error == VaultKeyError.Cancelled)
        {
            _error.Text = _hasPassword
                ? "本人確認がキャンセルされました。マスターパスワードでも開けます。"
                : "本人確認がキャンセルされました。「Windows Hello」でもう一度確認できます。";
        }
        catch (VaultKeyException ex)
        {
            _error.Text = ex.Error != VaultKeyError.KeyMissing ? ex.Message
                : _hasPassword ? "この PC に、ホスト一覧を開く Windows Hello の鍵がありません (Windows の再インストールや PIN のリセットで消えた可能性があります)。マスターパスワードで開いてください。"
                : "この PC に、ホスト一覧を開く Windows Hello の鍵がありません (Windows の再インストールや PIN のリセットで消えた可能性があります)。下の「開けないとき」から、バックアップで戻してください。";
        }
        finally
        {
            key?.Dispose();
            UseWaitCursor = false;
            _open.Enabled = _helloButton.Enabled = true;
            _busy = false;
            if (DialogResult != DialogResult.OK && _hasPassword && useHello)
            {
                _password.Focus();
            }
        }
    }

    private void StartEmpty()
    {
        var what = (_hasHello, _hasPassword) switch
        {
            (true, true) => "マスターパスワードとこの PC の Windows Hello の鍵のどちらか",
            (false, true) => "マスターパスワード",
            _ => "この PC の Windows Hello の鍵",
        };
        if (!Ui.Confirm(
                this,
                $"{what}がないと、ロックしたホスト一覧はだれにも開けません (作った人でも、復元の方法はありません)。\n\n" +
                "戻すには、エクスポートしたバックアップを使います:\n" +
                "1. ロックしたホスト一覧を別の名前で残し、空の一覧で起動します。\n" +
                "2. 「バックアップ」→「インポート」で、バックアップのファイルを読み込みます。\n\n" +
                "内蔵に保存したパスワードは、そのまま残ります (Hello の鍵が同じなら、戻したホストで使えます)。\n" +
                "あとで思い出したときのために、ロックしたファイルは消しません。\n\n" +
                "空の一覧で起動しますか?",
                MessageBoxIcon.Warning))
        {
            return;
        }

        try
        {
            var aside = Path.Combine(
                Path.GetDirectoryName(_paths.HostsFile)!,
                $"hosts-locked-{DateTime.Now:yyyyMMdd-HHmmss}.json");
            File.Move(_paths.HostsFile, aside);
            SetAsidePath = aside;
            Repository = new HostRepository(_paths);
            StartedEmpty = true;
            DialogResult = DialogResult.OK;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Ui.Error(this, $"ロックしたホスト一覧を別の名前にできませんでした。\n{ex.Message}");
        }
    }
}
