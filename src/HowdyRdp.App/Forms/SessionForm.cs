using HowdyRdp.App.Rdp;

namespace HowdyRdp.App.Forms;

/// <summary>
/// RDP のセッションを開くウィンドウ。ホスト一覧とは別のウィンドウで、セッションはこの中にタブで並ぶ。
/// 最初の大きさは、リモートの画面がそのまま入る大きさ。全画面にはしない。
/// </summary>
internal sealed class SessionForm : Form
{
    /// <summary>タブの幅 (Chromium の標準のタブくらい)。</summary>
    private const int TabWidth = 240;

    private readonly TabControl _tabs = new()
    {
        Dock = DockStyle.Fill,
        SizeMode = TabSizeMode.Fixed,
        DrawMode = TabDrawMode.OwnerDrawFixed,
        ShowToolTips = true,
    };
    private readonly ToolStrip _toolbar = new() { GripStyle = ToolStripGripStyle.Hidden, Padding = new Padding(4, 2, 4, 2) };

    /// <summary>選んでいるタブのホストの色の帯 (ツールバーの下)。画面の上には重ねない。</summary>
    private readonly Label _band = new()
    {
        Dock = DockStyle.Top,
        AutoSize = false,
        TextAlign = ContentAlignment.MiddleLeft,
        Padding = new Padding(8, 0, 0, 0),
        Visible = false,
        UseMnemonic = false,
    };
    /// <summary>帯の左に出す、グループの名前と色 (ホストの色とグループの色が違うとき)。</summary>
    private readonly Label _bandGroup = new()
    {
        Dock = DockStyle.Left,
        AutoSize = false,
        TextAlign = ContentAlignment.MiddleCenter,
        Visible = false,
        UseMnemonic = false,
    };
    private readonly ContextMenuStrip _tabMenu = new();
    private readonly ToolStripMenuItem _detachItem = new("別のウィンドウで開く");
    private readonly ToolStripMenuItem _backItem = new("メインのウィンドウに戻す");
    private readonly SessionWindows _windows;
    private bool _sized;
    private bool _closeWithoutAsking;

    public SessionForm(SessionWindows windows)
    {
        _windows = windows;
        Text = $"{Ui.AppName} - セッション";
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None; // リモートの画面はピクセルで合わせる

        _tabs.MouseUp += OnTabsMouseUp;
        _tabs.DrawItem += OnDrawTab;
        UpdateTabSize();
        DpiChanged += (_, _) => UpdateTabSize();

        var keys = new ToolStripDropDownButton("キーを送る");
        keys.DropDownItems.Add("Ctrl + Alt + Del", null, (_, _) => SendKeys("Ctrl + Alt + Del", RdpKeys.Ctrl, RdpKeys.Alt, RdpKeys.Delete));
        keys.DropDownItems.Add("Ctrl + Shift + Esc (タスク マネージャー)", null, (_, _) => SendKeys("Ctrl + Shift + Esc", RdpKeys.Ctrl, RdpKeys.Shift, RdpKeys.Escape));
        keys.DropDownItems.Add("Alt + Tab", null, (_, _) => SendKeys("Alt + Tab", RdpKeys.Alt, RdpKeys.Tab));
        _toolbar.Items.Add(keys);
        _tabs.SelectedIndexChanged += (_, _) => RefreshAppearance();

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
        _band.Font = new Font(Font, FontStyle.Bold);
        _bandGroup.Font = _band.Font;
        _band.Controls.Add(_bandGroup);
        Controls.Add(_tabs);
        Controls.Add(_band);
        Controls.Add(_toolbar);
    }

    public IEnumerable<RdpSessionControl> Sessions =>
        _tabs.TabPages.Cast<TabPage>().SelectMany(p => p.Controls.OfType<RdpSessionControl>());

    /// <summary>セッションをこのウィンドウの新しいタブに入れる。ほかのウィンドウにあったものはそこから移る。</summary>
    public void Adopt(RdpSessionControl session)
    {
        var page = new TabPage(session.Host.Title) { ToolTipText = $"{session.Host.Title} ({session.Host.HostName})" };
        _tabs.TabPages.Add(page);
        page.Controls.Add(session);
        _tabs.SelectedTab = page;
        RefreshAppearance();

        if (!_sized)
        {
            FitTo(session.DesktopSize, null);
        }
    }

    /// <summary>タブの見出しを今の状態に合わせる (切断・再接続・ホスト名の変更)。</summary>
    public void RefreshSession(RdpSessionControl session, bool disconnected)
    {
        if (session.Parent is TabPage page)
        {
            page.Text = session.Host.Title + (disconnected ? " (切断)" : "");
            page.ToolTipText = $"{session.Host.Title} ({session.Host.HostName})";
        }

        UpdateTitle();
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
            CloseAll();
        }
        else
        {
            UpdateTitle();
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

        // タブの見出しとツールバーの高さぶんを足す
        var tabHeader = _tabs.ItemSize.Height + 6;
        var toolbar = _toolbar.PreferredSize.Height + (_band.Visible ? _band.Height : 0);
        var client = new Size(remote.Width + 4, remote.Height + tabHeader + toolbar + 4);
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
        // RDP コントロールを先に切断・破棄してから、タブを破棄する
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

    /// <summary>
    /// 選んでいるタブのホストの色を、帯・タイトル バー・ウィンドウの枠に出す。タブの色は描くときに付ける。
    /// 取り違え防止のためのもので、リモートの画面の上には何も重ねない。
    /// </summary>
    public void RefreshAppearance()
    {
        var session = SelectedSession;
        var look = session is null ? HostLook.None : _windows.LookOf(session.Host);
        var color = Ui.ToColor(look.Color);
        var wasVisible = _band.Visible;
        if (color is { } c && session is not null)
        {
            _band.BackColor = c;
            _band.ForeColor = Ui.TextOn(look.Color);
            _band.Height = TextRenderer.MeasureText("あ", _band.Font).Height + (int)(8 * DeviceDpi / 96f);
            // グループの色とホストの色が違えば、左にグループ (場所など)、右にホスト (本番・開発など) を分けて出す
            var split = !string.IsNullOrEmpty(look.GroupName) && Ui.ToColor(look.GroupColor) is not null && look.GroupColor != look.Color;
            if (split)
            {
                _bandGroup.BackColor = Ui.ToColor(look.GroupColor)!.Value;
                _bandGroup.ForeColor = Ui.TextOn(look.GroupColor);
                _bandGroup.Text = look.GroupName;
                _bandGroup.Width = TextRenderer.MeasureText(look.GroupName, _band.Font).Width + (int)(24 * DeviceDpi / 96f);
                _band.Padding = new Padding(_bandGroup.Width + (int)(8 * DeviceDpi / 96f), 0, 0, 0);
                _band.Text = session.Host.Title;
            }
            else
            {
                _band.Padding = new Padding((int)(8 * DeviceDpi / 96f), 0, 0, 0);
                _band.Text = string.IsNullOrEmpty(look.GroupName)
                    ? session.Host.Title
                    : $"{look.GroupName}  |  {session.Host.Title}";
            }

            _bandGroup.Visible = split;
            _band.Visible = true;
        }
        else
        {
            _band.Visible = false;
        }

        // 帯の出し入れでリモートの画面が小さくならないよう、ウィンドウの高さで吸収する
        if (_sized && wasVisible != _band.Visible && WindowState == FormWindowState.Normal)
        {
            Height += _band.Visible ? _band.Height : -_band.Height;
        }

        WindowFrame.SetColor(this, look.Color);
        UpdateTitle();
        _tabs.Invalidate();
    }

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

    private void UpdateTabSize()
    {
        var scale = DeviceDpi / 96f;
        var height = TextRenderer.MeasureText("あ", _tabs.Font).Height + (int)(10 * scale);
        _tabs.ItemSize = new Size((int)(TabWidth * scale), height);
    }

    /// <summary>タブの見出し。長い名前は「…」で切る。</summary>
    private void OnDrawTab(object? sender, DrawItemEventArgs e)
    {
        if (e.Index < 0 || e.Index >= _tabs.TabCount)
        {
            return;
        }

        var page = _tabs.TabPages[e.Index];
        var bounds = e.Bounds;

        // ホストの色があれば、タブの上に色の線、選んでいるタブは薄く塗る
        var session = page.Controls.OfType<RdpSessionControl>().FirstOrDefault();
        var hex = session is null ? null : _windows.LookOf(session.Host).Color;
        if (Ui.ToColor(hex) is { } color)
        {
            var bar = Math.Max(3, (int)(4 * DeviceDpi / 96f));
            if (e.Index == _tabs.SelectedIndex)
            {
                using var tint = new SolidBrush(Color.FromArgb(48, color));
                e.Graphics.FillRectangle(tint, bounds);
            }

            using var brush = new SolidBrush(color);
            e.Graphics.FillRectangle(brush, bounds.X, bounds.Y, bounds.Width, bar);
        }

        bounds.Inflate(-6, 0);
        var font = e.Index == _tabs.SelectedIndex ? new Font(_tabs.Font, FontStyle.Bold) : _tabs.Font;
        try
        {
            TextRenderer.DrawText(
                e.Graphics,
                page.Text,
                font,
                bounds,
                SystemColors.ControlText,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }
        finally
        {
            if (!ReferenceEquals(font, _tabs.Font))
            {
                font.Dispose();
            }
        }
    }

    private void WithSelectedSession(Action<RdpSessionControl> action)
    {
        var session = _tabs.SelectedTab?.Controls.OfType<RdpSessionControl>().FirstOrDefault();
        if (session is not null)
        {
            action(session);
        }
    }

    private void OnTabsMouseUp(object? sender, MouseEventArgs e)
    {
        for (var i = 0; i < _tabs.TabCount; i++)
        {
            if (!_tabs.GetTabRect(i).Contains(e.Location))
            {
                continue;
            }

            if (e.Button == MouseButtons.Middle)
            {
                CloseTab(_tabs.TabPages[i]);
            }
            else if (e.Button == MouseButtons.Right)
            {
                _tabs.SelectedIndex = i;
                _tabMenu.Show(_tabs, e.Location);
            }

            return;
        }
    }

    /// <summary>このセッションのタブを閉じる (最後のタブならウィンドウも閉じる)。</summary>
    public void CloseSession(RdpSessionControl session) =>
        CloseTab(_tabs.TabPages.Cast<TabPage>().FirstOrDefault(p => p.Controls.Contains(session)));

    private void CloseTab(TabPage? page)
    {
        if (page is null)
        {
            return;
        }

        var session = page.Controls.OfType<RdpSessionControl>().FirstOrDefault();
        if (session is { IsConnected: true } && !Ui.Confirm(this, $"「{page.Text}」を切断してタブを閉じますか?"))
        {
            return;
        }

        // RDP コントロールを先に切断・破棄してから、タブを破棄する
        session?.Shutdown();
        _tabs.TabPages.Remove(page);
        page.Dispose();

        if (_tabs.TabCount == 0)
        {
            CloseAll();
        }
        else
        {
            UpdateTitle();
        }
    }
}
