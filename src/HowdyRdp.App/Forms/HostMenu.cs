using HowdyRdp.App.Rdp;
using HowdyRdp.Core.Models;

namespace HowdyRdp.App.Forms;

/// <summary>
/// ホストの右クリックメニューの、ツリーとホスト一覧で同じ部分
/// (接続・管理用セッションで接続・アプリだけ接続・切断・サインアウト・お気に入り)。どの状態で何を選べるかは <see cref="HostMenuState"/>。
/// </summary>
internal static class HostMenu
{
    /// <param name="items">足す先のメニュー。</param>
    /// <param name="host">右クリックしたホスト。</param>
    /// <param name="windows">開いているセッション。</param>
    /// <param name="bold">1 つ目の項目 (ダブルクリックと同じ動き) の太字。</param>
    /// <param name="connect">接続する。アプリを渡すとそのアプリを、true だけならアプリを選ばずにアプリだけ接続。</param>
    /// <param name="connectAdmin">管理用セッションで接続する。</param>
    /// <param name="setFavorite">お気に入りに入れる・外す。</param>
    /// <param name="later">
    /// メニューの処理が終わってから動かす。切断は、最後のタブだとウィンドウごと (ツリーも) 閉じるので、クリックの中では行わない。
    /// </param>
    public static void AddItems(
        ToolStripItemCollection items,
        HostEntry host,
        SessionWindows windows,
        Font bold,
        Action<RemoteAppEntry?, bool> connect,
        Action connectAdmin,
        Action<bool> setFavorite,
        Action<Action> later)
    {
        var desktop = ActiveSession(windows, host, appOnly: false);
        var app = ActiveSession(windows, host, appOnly: true);
        var state = new HostMenuState(desktop is not null, app is not null, app is { IsConnected: true });

        items.Add(new ToolStripMenuItem(state.ConnectText, null, (_, _) => connect(null, false)) { Font = bold });
        items.Add(new ToolStripMenuItem(HostMenuState.AdminText, null, (_, _) => connectAdmin())
        {
            Enabled = state.CanConnectAdmin,
            ToolTipText = state.AdminNote,
        });
        if (host.Apps.Count > 0)
        {
            items.Add(AppsItem(host, connect));
        }

        items.Add(DisconnectItem(state, host, windows, later));
        items.Add(new ToolStripMenuItem("サインアウト…", null, (_, _) => later(() => SignOut(windows, host)))
        {
            Enabled = state.CanSignOut,
            ToolTipText = state.SignOutNote ?? "接続先で開いているアプリを全部閉じて、接続を終わります。",
        });
        items.Add(new ToolStripSeparator());
        items.Add(new ToolStripMenuItem(HostMenuState.FavoriteText(host.Favorite), StarIcon.ForMenu(host.Favorite), (_, _) => setFavorite(!host.Favorite)));
    }

    /// <summary>メニューのいちばん下に足す「セッション一覧…」。コマンドの list session と同じものを出す。</summary>
    public static void AddSessionsItem(ToolStripItemCollection items, SessionWindows windows, Action showSessions)
    {
        items.Add(new ToolStripSeparator());
        items.Add(new ToolStripMenuItem($"セッション一覧 ({windows.Sessions.Count()})…", null, (_, _) => showSessions()));
    }

    private static ToolStripMenuItem AppsItem(HostEntry host, Action<RemoteAppEntry?, bool> connect)
    {
        var apps = new ToolStripMenuItem("アプリだけ接続");
        apps.DropDownItems.Add(new ToolStripMenuItem("アプリを選ばずに接続", null, (_, _) => connect(null, true))
        {
            ToolTipText = "接続先で開いたままのアプリの窓が戻ってきます。新しいアプリは開きません。",
        });
        apps.DropDownItems.Add(new ToolStripSeparator());
        foreach (var app in host.Apps)
        {
            var chosen = app;
            apps.DropDownItems.Add(new ToolStripMenuItem(app.Title.Replace("&", "&&"), null, (_, _) => connect(chosen, true)) { ToolTipText = app.CommandLine });
        }

        return apps;
    }

    private static ToolStripMenuItem DisconnectItem(HostMenuState state, HostEntry host, SessionWindows windows, Action<Action> later)
    {
        if (!state.ChooseDisconnect)
        {
            return new ToolStripMenuItem("切断", null, (_, _) => later(() => Disconnect(windows, host, appOnly: !state.DesktopActive)))
            {
                Enabled = state.CanDisconnect,
            };
        }

        var item = new ToolStripMenuItem("切断");
        item.DropDownItems.Add(new ToolStripMenuItem("デスクトップ", null, (_, _) => later(() => Disconnect(windows, host, appOnly: false))));
        item.DropDownItems.Add(new ToolStripMenuItem("アプリだけ接続", null, (_, _) => later(() => Disconnect(windows, host, appOnly: true))));
        return item;
    }

    // メニューを開いている間に切断していることがあるので、選んだときに探し直す
    private static void Disconnect(SessionWindows windows, HostEntry host, bool appOnly)
    {
        if (ActiveSession(windows, host, appOnly) is { } session)
        {
            windows.Close(session);
        }
    }

    private static void SignOut(SessionWindows windows, HostEntry host)
    {
        if (ActiveSession(windows, host, appOnly: true) is { } session)
        {
            // 確かめの画面はセッションのウィンドウに出るので、先に前へ出す
            windows.Activate(session);
            session.SignOut();
        }
    }

    private static RdpSessionControl? ActiveSession(SessionWindows windows, HostEntry host, bool appOnly) =>
        windows.FindSession(host.Id, appOnly) is { IsActive: true } session ? session : null;
}
