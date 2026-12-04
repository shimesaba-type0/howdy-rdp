using HowdyRdp.App.Rdp;
using HowdyRdp.Core.Models;

namespace HowdyRdp.App.Forms;

/// <summary>
/// RDP のセッションを開くウィンドウ。ホスト一覧とは別のウィンドウで、セッションはこの中にタブで並ぶ。
/// 最初の大きさは、リモートの画面 (1920×1080) がそのまま入る大きさ。全画面にはしない。
/// </summary>
internal sealed class SessionForm : Form
{
    private readonly TabControl _tabs = new() { Dock = DockStyle.Fill };
    private readonly ContextMenuStrip _tabMenu = new();
    private readonly Func<HostEntry, RdpSessionControl, Task> _reconnect;
    private bool _sized;
    private bool _closeWithoutAsking;

    public SessionForm(Func<HostEntry, RdpSessionControl, Task> reconnect)
    {
        _reconnect = reconnect;
        Text = $"{Ui.AppName} - セッション";
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None; // リモートの画面はピクセルで合わせる

        _tabs.MouseUp += OnTabsMouseUp;
        _tabs.SelectedIndexChanged += (_, _) => UpdateTitle();
        _tabMenu.Items.Add("タブを閉じる", null, (_, _) => CloseTab(_tabs.SelectedTab));
        Controls.Add(_tabs);
    }

    public IEnumerable<RdpSessionControl> Sessions =>
        _tabs.TabPages.Cast<TabPage>().SelectMany(p => p.Controls.OfType<RdpSessionControl>());

    /// <summary>新しいタブを作ってセッションを返す。接続は呼び出し側で始める。</summary>
    public RdpSessionControl AddSession(HostEntry host, Action<string> status)
    {
        var page = new TabPage(host.Title) { ToolTipText = host.HostName };
        var session = new RdpSessionControl(host);
        session.LoggedIn += (_, _) => status($"{host.Title} にログオンしました。");
        session.Disconnected += (_, message) =>
        {
            page.Text = host.Title + " (切断)";
            UpdateTitle();
            status($"{host.Title}: {message.Replace('\n', ' ')}");
        };
        session.ReconnectRequested += async (_, _) =>
        {
            page.Text = host.Title;
            UpdateTitle();
            await _reconnect(host, session);
        };
        page.Controls.Add(session);
        _tabs.TabPages.Add(page);
        _tabs.SelectedTab = page;

        if (!_sized)
        {
            FitToRemoteDesktop();
            _sized = true;
        }

        UpdateTitle();
        return session;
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

    /// <summary>確認なしで全セッションを閉じる (ホスト一覧で確認済みのとき)。</summary>
    public void CloseAll()
    {
        _closeWithoutAsking = true;
        Close();
    }

    public void SelectSession(RdpSessionControl session)
    {
        if (session.Parent is TabPage page)
        {
            _tabs.SelectedTab = page;
        }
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

    /// <summary>
    /// リモートの画面 (1920×1080) が等倍で入るようにウィンドウの大きさを決める。
    /// 画面の作業領域より大きくなるときは、作業領域に収まる大きさにする (そのときは縮小して表示)。
    /// </summary>
    private void FitToRemoteDesktop()
    {
        var area = Screen.FromPoint(Cursor.Position).WorkingArea;

        // タブの見出しの高さぶんを足す
        var tabHeader = _tabs.TabCount > 0 ? _tabs.GetTabRect(0).Height + 6 : 28;
        var client = new Size(RdpSessionControl.RemoteWidth + 4, RdpSessionControl.RemoteHeight + tabHeader + 4);
        var frame = SizeFromClientSize(client);

        var width = Math.Min(frame.Width, area.Width);
        var height = Math.Min(frame.Height, area.Height);
        Bounds = new Rectangle(
            area.Left + ((area.Width - width) / 2),
            area.Top + ((area.Height - height) / 2),
            width,
            height);
    }

    private void UpdateTitle()
    {
        var current = _tabs.SelectedTab?.Text;
        Text = string.IsNullOrEmpty(current) ? $"{Ui.AppName} - セッション" : $"{current} - {Ui.AppName}";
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
            Close();
        }
        else
        {
            UpdateTitle();
        }
    }
}
