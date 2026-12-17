using HowdyRdp.Core.Models;

namespace HowdyRdp.App.Rdp;

/// <summary>アプリを開いた結果。Code は <see cref="HowdyRdp.Core.RemoteApps.RemoteAppResults"/> の値。</summary>
internal sealed class RemoteAppResultEventArgs(RemoteAppEntry app, int code, string? reason) : EventArgs
{
    public RemoteAppEntry App { get; } = app;

    public int Code { get; } = code;

    /// <summary>開けなかった理由 (画面に出す文)。開けたときは null。</summary>
    public string? Reason { get; } = reason;
}

/// <summary>
/// アプリだけ接続のタブの中身。RDP コントロールの中は黒いままなので、その上に重ねて、
/// 接続の状態・開いたアプリ・「アプリを開く」「切断」を出す。
/// サインアウトは、接続先でその人のアプリが全部閉じるので、ボタンにはせず「アプリを開く」のメニューの下に置く。
/// </summary>
internal sealed class AppOnlyPanel : Panel
{
    private static readonly Color Muted = Color.FromArgb(0xB8, 0xBC, 0xC4);
    private static readonly Color ErrorColor = Color.FromArgb(0xFF, 0x9C, 0x8F);

    private readonly Label _title = new() { AutoSize = true, UseMnemonic = false, Text = "アプリだけ接続", Margin = new Padding(0, 0, 0, 8) };
    private readonly Label _status = new() { AutoSize = true, UseMnemonic = false, Margin = new Padding(0, 0, 0, 10) };
    private readonly Label _opened = new() { AutoSize = true, UseMnemonic = false, ForeColor = Muted, Margin = new Padding(0, 0, 0, 4) };
    private readonly Label _windows = new() { AutoSize = true, UseMnemonic = false, ForeColor = Muted, Visible = false, Margin = new Padding(0, 0, 0, 4) };
    private readonly Label _message = new() { AutoSize = true, UseMnemonic = false, Visible = false, Margin = new Padding(0, 6, 0, 6) };
    // 暗い背景の白い字を引き継ぐと、ボタンの字が薄くて読めない。ボタンはふつうの色にする
    private readonly Button _open = NewButton("アプリを開く ▾");
    private readonly Button _disconnect = NewButton("切断");
    private bool _canSignOut;
    private readonly ContextMenuStrip _menu = new();
    private Font? _titleFont;
    private readonly TableLayoutPanel _stack = new()
    {
        ColumnCount = 1,
        AutoSize = true,
        AutoSizeMode = AutoSizeMode.GrowAndShrink,
        Dock = DockStyle.Top,
        Padding = new Padding(20, 18, 20, 12),
    };

    public AppOnlyPanel()
    {
        Dock = DockStyle.Fill;
        AutoScroll = true;
        BackColor = Color.FromArgb(32, 32, 36);
        ForeColor = Color.White;

        var buttons = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 10, 0, 0) };
        buttons.Controls.Add(_open);
        buttons.Controls.Add(_disconnect);
        _open.Click += (_, _) => ShowMenu();
        _disconnect.Click += (_, _) => DisconnectRequested?.Invoke(this, EventArgs.Empty);

        _stack.Controls.Add(_title);
        _stack.Controls.Add(_status);
        _stack.Controls.Add(_opened);
        _stack.Controls.Add(_windows);
        _stack.Controls.Add(_message);
        _stack.Controls.Add(buttons);
        Controls.Add(_stack);
        Resize += (_, _) => FitWidth();
        SetOpened([]);
    }

    /// <summary>「アプリを開く」のメニューで選ばれた。</summary>
    public event EventHandler<RemoteAppEntry>? OpenRequested;

    /// <summary>メニューの「サインアウト…」が選ばれた (確認はまだ)。</summary>
    public event EventHandler? SignOutRequested;

    /// <summary>「切断」が押された (確認はまだ)。アプリは接続先で開いたまま残る。</summary>
    public event EventHandler? DisconnectRequested;

    /// <summary>メニューを開くときに、今のホストのアプリの一覧を取る。</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public Func<IReadOnlyList<RemoteAppEntry>>? AppsMenuOpening { get; set; }

    public void SetStatus(string text, bool connecting)
    {
        _status.Text = text;
        _status.ForeColor = connecting ? Muted : Color.White;
        FitWidth();
    }

    public void SetOpened(IReadOnlyList<string> apps) =>
        _opened.Text = apps.Count == 0 ? "まだアプリを開いていません。" : $"この接続で開いたアプリ: {string.Join("、", apps)}";

    /// <summary>手元に出ているアプリの窓の数。数えられないときは null (出さない)。</summary>
    public void SetWindowCount(int? count)
    {
        // 短い間隔で呼ばれるので、変わったときだけ出し直す
        var text = count is > 0 ? $"手元に出ているアプリの窓: {count} 個" : "";
        if (_windows.Text != text)
        {
            _windows.Text = text;
            _windows.Visible = text.Length > 0;
        }
    }

    /// <summary>最後の知らせ (開いた・開けなかった)。null なら消す。</summary>
    public void SetMessage(string? text, bool error)
    {
        _message.Visible = !string.IsNullOrEmpty(text);
        _message.Text = text ?? "";
        _message.ForeColor = error ? ErrorColor : Color.White;
        FitWidth();
    }

    /// <summary>メニューの「サインアウト…」を選べるか (接続先にサインインしたあと)。</summary>
    public void SetCanSignOut(bool can) => _canSignOut = can;

    private static Button NewButton(string text) => new()
    {
        Text = text,
        AutoSize = true,
        FlatStyle = FlatStyle.System,
        ForeColor = SystemColors.ControlText,
        BackColor = SystemColors.Control,
        UseVisualStyleBackColor = true,
        Margin = new Padding(0, 0, 8, 0),
    };

    protected override void OnFontChanged(EventArgs e)
    {
        base.OnFontChanged(e);
        UpdateTitleFont();
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        UpdateTitleFont();
        FitWidth();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _menu.Dispose();
            _titleFont?.Dispose();
        }

        base.Dispose(disposing);
    }

    private void UpdateTitleFont()
    {
        var old = _titleFont;
        _titleFont = new Font(Font.FontFamily, Font.SizeInPoints * 1.4f, FontStyle.Bold);
        _title.Font = _titleFont;
        old?.Dispose();
    }

    /// <summary>説明の文を、画面の幅で折り返す。</summary>
    private void FitWidth()
    {
        var width = Math.Max(LogicalToDeviceUnits(200), ClientSize.Width - _stack.Padding.Horizontal - LogicalToDeviceUnits(4));
        foreach (var label in new[] { _status, _opened, _windows, _message })
        {
            label.MaximumSize = new Size(width, 0);
        }
    }

    private void ShowMenu()
    {
        _menu.Items.Clear();
        var apps = AppsMenuOpening?.Invoke() ?? [];
        foreach (var app in apps)
        {
            var item = new ToolStripMenuItem(app.Title) { ToolTipText = app.CommandLine };
            var chosen = app;
            item.Click += (_, _) => OpenRequested?.Invoke(this, chosen);
            _menu.Items.Add(item);
        }

        if (apps.Count == 0)
        {
            _menu.Items.Add(new ToolStripMenuItem("アプリが登録されていません (ホストの編集で足せます)") { Enabled = false });
        }

        _menu.Items.Add(new ToolStripSeparator());
        var signOut = new ToolStripMenuItem("サインアウト… (接続先のアプリを全部閉じる)") { Enabled = _canSignOut };
        signOut.Click += (_, _) => SignOutRequested?.Invoke(this, EventArgs.Empty);
        _menu.Items.Add(signOut);

        _menu.Show(_open, new Point(0, _open.Height));
    }
}
