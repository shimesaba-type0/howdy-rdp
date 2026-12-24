using HowdyRdp.App.Rdp;
using HowdyRdp.Core.Models;

namespace HowdyRdp.App.Forms;

/// <summary>
/// RDP のセッションを開くウィンドウ。ホスト一覧とは別のウィンドウで、セッションはこの中にタブで並ぶ。
/// 最初の大きさは、リモートの画面がそのまま入る大きさ。全画面にはしない。
/// 上部は OS のタイトル バー (グループの色) と、ホストの色の細い線だけ。
/// キーを送る・タブの切り替えなどは、リモートの画面の上に重ねる「つまみ」と「バー」(<see cref="SessionOverlay"/>) に置く。
/// 左には接続先のツリー (<see cref="HostTreePane"/>) を、リモートの画面の横に並べる。
/// </summary>
internal sealed class SessionForm : Form
{
    /// <summary>見出しのないタブ (切り替えはバーで行う)。</summary>
    private readonly HeaderlessTabControl _tabs = new() { Dock = DockStyle.Fill };

    /// <summary>選んでいるタブのホストの色の細い線 (タイトル バーの下)。</summary>
    private readonly Panel _line = new() { Dock = DockStyle.Top, Height = 4 };

    /// <summary>左の接続先のツリー。リモートの画面の横に並ぶ (重ねない)。</summary>
    private readonly HostTreePane _tree;

    /// <summary>タブがひとつもないときに、リモートの画面の場所に出す案内。</summary>
    private readonly Label _emptyNote = new()
    {
        Dock = DockStyle.Fill,
        Visible = false,
        TextAlign = ContentAlignment.MiddleCenter,
        BackColor = Color.FromArgb(0xF4, 0xF5, 0xF7),
        ForeColor = Color.FromArgb(0x5F, 0x63, 0x68),
        Text = "左のツリーから接続先を選んでください (ダブルクリックで接続)",
        UseMnemonic = false,
    };
    private readonly ContextMenuStrip _tabMenu = new();
    private readonly ToolStripMenuItem _detachItem = new("別のウィンドウで開く");
    private readonly ToolStripMenuItem _backItem = new("メインのウィンドウに戻す");
    private readonly SessionWindows _windows;
    private readonly SessionOverlay _overlay;
    private bool _sized;

    // アプリだけ接続のタブに合わせて小さく決めたか (あとからデスクトップのタブが来たら、大きさを決め直す)
    private bool _sizedForAppOnly;

    // 接続せずに開いたときに、全体の既定の大きさで仮に決めたか (最初のタブが来たら、そのホストの設定の大きさで決め直す)
    private bool _sizedForEmpty;
    private bool _closeWithoutAsking;

    public SessionForm(SessionWindows windows)
    {
        _windows = windows;
        Text = $"{Ui.AppName} - セッション";
        Ui.SetAppIcon(this);
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None; // リモートの画面はピクセルで合わせる

        _overlay = new SessionOverlay(this, () => _tabs.RectangleToScreen(_tabs.ClientRectangle));
        _overlay.KeysMenu.Items.Add("Ctrl + Alt + Del", null, (_, _) => SendKeys("Ctrl + Alt + Del", RdpKeys.Ctrl, RdpKeys.Alt, RdpKeys.Delete));
        _overlay.KeysMenu.Items.Add("Ctrl + Shift + Esc (タスク マネージャー)", null, (_, _) => SendKeys("Ctrl + Shift + Esc", RdpKeys.Ctrl, RdpKeys.Shift, RdpKeys.Escape));
        _overlay.KeysMenu.Items.Add("Alt + Tab", null, (_, _) => SendKeys("Alt + Tab", RdpKeys.Alt, RdpKeys.Tab));
        _overlay.OtherMenuOpen = () => _tabMenu.Visible;
        _overlay.TabSelected += i => { if (i < _tabs.TabCount) _tabs.SelectedIndex = i; };
        _overlay.TabCloseRequested += i => { if (i < _tabs.TabCount) CloseTab(_tabs.TabPages[i]); };
        _overlay.TabMenuRequested += (i, point) =>
        {
            if (i < _tabs.TabCount)
            {
                _tabs.SelectedIndex = i;
                _tabMenu.Show(point);
            }
        };
        _overlay.DetachRequested += () => WithSelectedSession(_windows.Detach);
        _overlay.MoveBackRequested += () => WithSelectedSession(_windows.MoveToPrimary);

        _tabs.SelectedIndexChanged += (_, _) => RefreshAppearance();

        // ツリーを開け閉めすると、ウィンドウの大きさは同じままリモートの画面の場所が変わるので、つまみを置き直す
        _tabs.Resize += (_, _) => _overlay.Reposition();
        _tabs.LocationChanged += (_, _) => _overlay.Reposition();
        _tree = new HostTreePane(windows, () => SelectedSession?.Host.Id);
        UpdateLineHeight();
        DpiChanged += (_, _) => UpdateLineHeight();

        _detachItem.Click += (_, _) => WithSelectedSession(_windows.Detach);
        _backItem.Click += (_, _) => WithSelectedSession(_windows.MoveToPrimary);
        _tabMenu.Items.Add(_detachItem);
        _tabMenu.Items.Add(_backItem);
        _tabMenu.Items.Add(new ToolStripSeparator());
        _tabMenu.Items.Add("タブを閉じる", null, (_, _) => CloseTab(_tabs.SelectedTab));
        _tabMenu.Opening += (_, _) =>
        {
            // 1 つしかタブがないときは、切り離しても同じなので出さない
            _detachItem.Enabled = _tabs.TabCount > 1;
            _backItem.Visible = !_windows.IsPrimary(this);
        };
        // 後から足したものほど先に配置される: 細い線 (上) → ツリー (その下の左) → 残りにタブ (タブがなければ案内)
        Controls.Add(_emptyNote);
        Controls.Add(_tabs);
        Controls.Add(_tree);
        Controls.Add(_line);
    }

    public IEnumerable<RdpSessionControl> Sessions =>
        _tabs.TabPages.Cast<TabPage>().SelectMany(p => p.Controls.OfType<RdpSessionControl>());

    /// <summary>
    /// 接続せずに開いた (ホスト一覧の「セッションのウィンドウ」) ウィンドウか。
    /// そうなら、タブを全部閉じても閉じずに、空の形 (左のツリーと案内) に戻る。
    /// </summary>
    [System.ComponentModel.Browsable(false)]
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool KeepOpenWhenEmpty { get; set; }

    /// <summary>
    /// 接続せずに開くときの大きさ (全体の既定の大きさ)。仮の大きさなので、最初に接続したホストの設定
    /// (グループやホストだけの解像度) で決め直す。
    /// </summary>
    public void FitEmpty(Size remote)
    {
        FitTo(remote, null);
        _sizedForEmpty = true;
    }

    /// <summary>タブがひとつもないなら案内を出す (タブの場所に重ねる)。</summary>
    public void UpdateEmpty()
    {
        var empty = _tabs.TabCount == 0;
        _emptyNote.Visible = empty;
        _tabs.Visible = !empty;
    }

    /// <summary>タブがなくなったとき。接続せずに開いたウィンドウなら空の形に戻し、そうでなければ閉じる。</summary>
    private void OnLastTabClosed()
    {
        if (KeepOpenWhenEmpty)
        {
            UpdateEmpty();
            RefreshAppearance();
        }
        else
        {
            CloseAll();
        }
    }

    /// <summary>セッションをこのウィンドウの新しいタブに入れる。ほかのウィンドウにあったものはそこから移る。</summary>
    public void Adopt(RdpSessionControl session)
    {
        // RDP の部品は見えている入れ物の中で作る (隠れたタブに入れると作られないことがある)
        _emptyNote.Visible = false;
        _tabs.Visible = true;

        var page = new TabPage(session.TabTitle) { ToolTipText = $"{session.TabTitle} ({session.Host.HostName})" };
        _tabs.TabPages.Add(page);
        page.Controls.Add(session);
        _tabs.SelectedTab = page;
        RefreshAppearance();

        if (!_sized || _sizedForEmpty || (_sizedForAppOnly && !session.IsAppOnly))
        {
            _sizedForEmpty = false;
            _sizedForAppOnly = session.IsAppOnly;
            if (WindowState == FormWindowState.Normal)
            {
                FitTo(session.WindowContentSize, null);
            }
        }
    }

    /// <summary>タブの見出しを今の状態に合わせる (切断・再接続・ホスト名の変更)。</summary>
    public void RefreshSession(RdpSessionControl session, bool disconnected)
    {
        if (session.Parent is TabPage page)
        {
            page.Text = session.TabTitle + (disconnected ? " (切断)" : "");
            page.ToolTipText = $"{session.TabTitle} ({session.Host.HostName})";
        }

        UpdateTitle();
        UpdateOverlay();
    }

    public void ShowAndActivate()
    {
        if (!Visible)
        {
            Show();
        }

        if (WindowState == FormWindowState.Minimized)
        {
            WindowState = FormWindowState.Normal;
        }

        Activate();
    }

    public void SelectSession(RdpSessionControl session)
    {
        if (session.Parent is TabPage page)
        {
            _tabs.SelectedTab = page;
        }
    }

    /// <summary>確認なしで全セッションを閉じる (ホスト一覧で確認済みのとき)。</summary>
    public void CloseAll()
    {
        _closeWithoutAsking = true;
        Close();
    }

    /// <summary>中身のなくなったタブ (ほかのウィンドウへ移したもの) を消す。タブがなくなったらウィンドウも閉じる。</summary>
    public void RemoveEmptyTabs()
    {
        foreach (var page in _tabs.TabPages.Cast<TabPage>().Where(p => !p.Controls.OfType<RdpSessionControl>().Any()).ToList())
        {
            _tabs.TabPages.Remove(page);
            page.Dispose();
        }

        if (_tabs.TabCount == 0)
        {
            OnLastTabClosed();
        }
        else
        {
            UpdateTitle();
            UpdateOverlay();
        }
    }

    /// <summary>
    /// リモートの画面が等倍で入るようにウィンドウの大きさを決める。
    /// 画面の作業領域より大きくなるときは、作業領域に収まる大きさにする (そのときは縮小して表示)。
    /// near を渡すと、そのウィンドウから少しずらした位置に出す。
    /// </summary>
    public void FitTo(Size remote, Form? near)
    {
        _sized = true;
        var area = Screen.FromPoint(near is null ? Cursor.Position : near.Location).WorkingArea;

        // 上の細い線の高さと左のツリーの幅だけ足す (つまみとバーは画面の上に重ねるので、足さない)
        var client = new Size(remote.Width + _tree.CurrentWidth, remote.Height + _line.Height);
        var frame = SizeFromClientSize(client);

        var width = Math.Min(frame.Width, area.Width);
        var height = Math.Min(frame.Height, area.Height);
        var left = area.Left + ((area.Width - width) / 2);
        var top = area.Top + ((area.Height - height) / 2);
        if (near is not null)
        {
            left = Math.Clamp(near.Left + 40, area.Left, area.Right - width);
            top = Math.Clamp(near.Top + 40, area.Top, area.Bottom - height);
        }

        Bounds = new Rectangle(left, top, width, height);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        var active = Sessions.Count(s => s.IsConnected);
        if (!_closeWithoutAsking && e.CloseReason == CloseReason.UserClosing && active > 0
            && !Ui.Confirm(this, $"接続中のセッションが {active} 件あります。すべて切断してウィンドウを閉じますか?"))
        {
            e.Cancel = true;
            return;
        }

        base.OnFormClosing(e);
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _overlay.Dispose();

        // RDP コントロールを先に切断して手放してから、タブを破棄する
        foreach (var session in Sessions.ToList())
        {
            session.Shutdown();
        }

        foreach (var page in _tabs.TabPages.Cast<TabPage>().ToList())
        {
            page.Dispose();
        }

        base.OnFormClosed(e);
    }

    private RdpSessionControl? SelectedSession => _tabs.SelectedTab?.Controls.OfType<RdpSessionControl>().FirstOrDefault();

    private void UpdateTitle()
    {
        var current = _tabs.SelectedTab?.Text;
        var group = SelectedSession is { } session ? _windows.LookOf(session.Host).GroupName : null;
        var prefix = string.IsNullOrEmpty(group) ? "" : $"[{group}] ";
        Text = string.IsNullOrEmpty(current) ? $"{Ui.AppName} - セッション" : $"{prefix}{current} - {Ui.AppName}";
    }

    /// <summary>ウィンドウの外側 (タイトル バーと枠) の色。グループに色があればグループの色、なければホストの色。</summary>
    internal static string? OuterColorOf(HostLook look) =>
        Ui.ToColor(look.GroupColor) is not null ? look.GroupColor : look.Color;

    /// <summary>
    /// 選んでいるタブの色を出す。外側 (タイトル バーと枠) はグループの色、下の細い線とつまみ・バーはホストの色。
    /// グループの中にホストがある、と見て分かるようにする。
    /// </summary>
    public void RefreshAppearance()
    {
        var session = SelectedSession;
        var look = session is null ? HostLook.None : _windows.LookOf(session.Host);
        _line.BackColor = Ui.ToColor(look.Color) ?? Ui.ToColor(SessionOverlay.NoColor)!.Value;

        // 外側 (タイトル バーと枠) はグループの色。グループに色がなければホストの色
        WindowFrame.SetColor(this, OuterColorOf(look));
        UpdateTitle();
        UpdateOverlay();
        _tree.RefreshTree();
    }

    /// <summary>左のツリーを作り直す (ホスト・グループ・接続中が変わったとき)。</summary>
    public void RefreshTree() => _tree.RefreshTree();

    /// <summary>ほかのウィンドウで変えたツリーの開閉と幅に合わせる。</summary>
    public void ApplyTreeLayout(SessionTreeLayout layout, HostTreePane except)
    {
        if (!ReferenceEquals(_tree, except))
        {
            _tree.ApplyLayout(layout, save: false);
        }
    }

    /// <summary>つまみとバーの中身 (ホスト名・グループ・タブ) を今の状態に合わせる。</summary>
    private void UpdateOverlay()
    {
        var session = SelectedSession;
        var look = session is null ? HostLook.None : _windows.LookOf(session.Host);
        var tabs = _tabs.TabPages.Cast<TabPage>().Select((page, i) =>
        {
            var s = page.Controls.OfType<RdpSessionControl>().FirstOrDefault();
            return new OverlayTab(page.Text, s is null ? null : _windows.LookOf(s.Host).Color, i == _tabs.SelectedIndex);
        }).ToList();
        _overlay.Update(new OverlayModel(
            session?.TabTitle ?? "",
            look.Color,
            look.GroupName,
            look.GroupColor,
            tabs,
            CanDetach: _tabs.TabCount > 1,
            CanMoveBack: !_windows.IsPrimary(this)));
    }

    private void UpdateLineHeight() => _line.Height = Math.Max(2, (int)Math.Round(4 * DeviceDpi / 96f));

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        RefreshAppearance();
    }

    private void SendKeys(string name, params int[] scanCodes)
    {
        var session = _tabs.SelectedTab?.Controls.OfType<RdpSessionControl>().FirstOrDefault();
        if (session is null || !session.IsConnected)
        {
            return;
        }

        // メニューを閉じ終わってから送る (クリックの処理中はフォーカスがメニューに残っている)
        BeginInvoke(async () =>
        {
            if (!await session.SendKeysAsync(scanCodes) && !IsDisposed)
            {
                Ui.Error(this, $"{name} を送れませんでした。");
            }
        });
    }

    private void WithSelectedSession(Action<RdpSessionControl> action)
    {
        var session = _tabs.SelectedTab?.Controls.OfType<RdpSessionControl>().FirstOrDefault();
        if (session is not null)
        {
            action(session);
        }
    }

    /// <summary>このセッションのタブを閉じる (最後のタブならウィンドウも閉じる)。</summary>
    public void CloseSession(RdpSessionControl session, bool ask = true) =>
        CloseTab(_tabs.TabPages.Cast<TabPage>().FirstOrDefault(p => p.Controls.Contains(session)), ask);

    private void CloseTab(TabPage? page, bool ask = true)
    {
        if (page is null)
        {
            return;
        }

        var session = page.Controls.OfType<RdpSessionControl>().FirstOrDefault();
        var note = session is { IsAppOnly: true } ? "\n開いているアプリは、接続先で開いたまま残ります (次に接続したときに戻ってきます)。" : "";
        if (ask && session is { IsConnected: true } && !Ui.Confirm(this, $"「{page.Text}」を切断してタブを閉じますか?{note}"))
        {
            return;
        }

        // RDP コントロールを先に切断して手放してから、タブを破棄する
        session?.Shutdown();
        _tabs.TabPages.Remove(page);
        page.Dispose();

        if (_tabs.TabCount == 0)
        {
            OnLastTabClosed();
        }
        else
        {
            UpdateTitle();
            UpdateOverlay();
        }

        // 切断してあったタブを閉じたときは知らせが出ないので、ツリーの「セッション一覧」の数をここで合わせる
        _windows.RefreshTrees();
    }
}

/// <summary>
/// 見出しも枠もないタブ。タブの中身がそのまま全体に広がる (切り替えはバーで行う)。
/// TCM_ADJUSTRECT に答えないことで、見出しの分の場所を取らない。
/// </summary>
internal sealed class HeaderlessTabControl : TabControl
{
    private const int TcmAdjustRect = 0x1328;

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == TcmAdjustRect && !DesignMode)
        {
            m.Result = 1;
            return;
        }

        base.WndProc(ref m);
    }
}
