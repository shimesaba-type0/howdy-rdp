using HowdyRdp.App.Rdp;
using HowdyRdp.Core.Connecting;
using HowdyRdp.Core.Models;
using HowdyRdp.Core.RemoteApps;
using HowdyRdp.Core.Storage;

namespace HowdyRdp.App.Forms;

/// <summary>
/// セッションのウィンドウ (<see cref="SessionForm"/>) をまとめて管理する。
/// 新しい接続は「メインのウィンドウ」(いちばん最初に開いたもの) にタブで開く。
/// タブは別のウィンドウへ切り離したり、メインのウィンドウへ戻したりできる。
/// </summary>
internal sealed class SessionWindows
{
    private readonly List<SessionForm> _forms = [];
    private readonly Func<HostEntry, RdpSessionControl, Task> _reconnect;
    private readonly Func<HostEntry, IWin32Window, Task<bool>> _editHost;
    private readonly Action<string> _status;
    private readonly SessionLog _log;
    private readonly Func<HostEntry, HostLook> _look;

    /// <summary>
    /// アプリだけ接続で出たリモートのアプリの窓を、数えて色の枠を付けるためのタイマー。
    /// 枠は窓に合わせて動かすので、短い間隔で見る。
    /// </summary>
    private readonly System.Windows.Forms.Timer _appWindowTimer = new() { Interval = 200 };

    /// <summary>リモートのアプリの窓と、それに重ねた色の枠。</summary>
    private readonly Dictionary<IntPtr, AppWindowFrame> _appFrames = [];

    /// <summary>アプリの窓が動いたらすぐ枠を合わせるための知らせ (アプリだけ接続があるあいだだけ)。</summary>
    private AppWindowEvents? _appWindowEvents;

    /// <param name="reconnect">そのタブで再接続する (パスワードは取り出し直す)。</param>
    /// <param name="editHost">ホストの設定を編集する (ログオンに失敗したとき)。</param>
    public SessionWindows(Func<HostEntry, RdpSessionControl, Task> reconnect, Func<HostEntry, IWin32Window, Task<bool>> editHost, Action<string> status, ConnectionLog log, Func<HostEntry, HostLook>? look = null)
    {
        _reconnect = reconnect;
        _editHost = editHost;
        _status = status;
        _log = new SessionLog(log);
        _look = look ?? (_ => HostLook.None);
        _appWindowTimer.Tick += (_, _) => TrackAppWindows();
    }

    /// <summary>接続中のウィンドウの左のツリーの中身と操作 (ホスト一覧が渡す)。null ならツリーは空。</summary>
    public SessionTreeSource? Tree { get; set; }

    /// <summary>ツリーでたたんでいるグループ。すべてのウィンドウのツリーで同じ (アプリを閉じると忘れる)。</summary>
    public HashSet<Guid> TreeCollapsed { get; } = [];

    /// <summary>すべてのウィンドウのツリーを作り直す (ホスト・グループ・接続中が変わったとき)。</summary>
    public void RefreshTrees()
    {
        foreach (var form in _forms.Where(f => !f.IsDisposed).ToList())
        {
            form.RefreshTree();
        }
    }

    /// <summary>ツリーの開閉と幅を、ほかのウィンドウにも合わせる (全体で 1 つ)。</summary>
    public void ApplyTreeLayout(SessionTreeLayout layout, HostTreePane except)
    {
        foreach (var form in _forms.Where(f => !f.IsDisposed).ToList())
        {
            form.ApplyTreeLayout(layout, except);
        }
    }

    /// <summary>ホストの色とグループ名 (ホスト一覧の今の状態)。</summary>
    public HostLook LookOf(HostEntry host) => _look(host);

    /// <summary>グループや色が変わったので、開いているウィンドウの色を合わせ直す。</summary>
    public void RefreshAppearance()
    {
        foreach (var form in _forms.Where(f => !f.IsDisposed).ToList())
        {
            form.RefreshAppearance();
        }

        // アプリの窓の枠の色も合わせ直す
        TrackAppWindows();
    }

    /// <summary>接続の状態が変わった (接続を始めた・ログオンした・切断した・閉じた)。ホスト一覧の「接続中」を合わせ直すため。</summary>
    public event EventHandler? SessionsChanged;

    public IEnumerable<RdpSessionControl> Sessions =>
        _forms.Where(f => !f.IsDisposed).SelectMany(f => f.Sessions).ToList();

    /// <summary>メインのウィンドウ。閉じられたら、次に古いウィンドウがメインになる。</summary>
    public SessionForm? Primary => _forms.FirstOrDefault(f => !f.IsDisposed);

    public bool IsPrimary(SessionForm form) => ReferenceEquals(Primary, form);

    public SessionForm GetOrCreatePrimary() => Primary ?? Create();

    /// <summary>
    /// 接続せずに、セッションのウィンドウだけを開く (左のツリーから接続する)。
    /// メインのウィンドウがもうあれば、前に出すだけ。新しく開いたウィンドウは、タブを全部閉じても閉じない。
    /// </summary>
    /// <param name="remote">最初のリモートの画面の大きさ (全体の既定の大きさ)。ウィンドウはこれにツリーの幅を足した大きさで開く。</param>
    public void OpenEmpty(Size remote)
    {
        if (Primary is { } primary)
        {
            primary.ShowAndActivate();
            return;
        }

        var form = Create();
        form.KeepOpenWhenEmpty = true;
        form.FitEmpty(remote);
        form.UpdateEmpty();
        form.ShowAndActivate();
    }

    /// <summary>新しいセッションを作る。どのウィンドウに入っても動くよう、イベントはここでつなぐ。</summary>
    public RdpSessionControl NewSession(HostEntry host, RdpOptions options, bool appOnly = false)
    {
        var session = new RdpSessionControl(host, options, appOnly);
        session.Connecting += (_, _) =>
        {
            _log.Connecting(session.Host, session.ConnectionId, session.IsAppOnly);
            SessionsChanged?.Invoke(this, EventArgs.Empty);
            UpdateAppWindowTimer();
        };
        session.AppResult += (_, e) =>
        {
            // 開いたままのアプリを戻すためのものは、アプリを開いたのではないのでログに残さない
            if (RemoteAppPresets.IsResume(e.App))
            {
                return;
            }

            if (e.Code == RemoteAppResults.Ok)
            {
                _log.AppStarted(session.Host, session.ConnectionId, e.App.Title);
                _status($"{session.Host.Title}: {e.App.Title} を開きました。");
            }
            else
            {
                _log.AppFailed(session.Host, session.ConnectionId, e.App.Title, e.Code, e.Reason ?? "");
                _status($"{session.Host.Title}: {e.App.Title} を開けませんでした。");
            }
        };
        session.Reached += (_, _) =>
            _log.Reached(session.Host, session.ConnectionId);
        session.ServerWarningShown += (_, _) =>
        {
            _status($"{session.Host.Title}: 接続先の確認の画面が出ています。");
            _log.ServerWarningShown(session.Host, session.ConnectionId);
        };
        session.ServerWarningClosed += (_, _) =>
            _log.ServerWarningClosed(session.Host, session.ConnectionId);
        session.LoggedIn += (_, _) =>
        {
            FormOf(session)?.RefreshSession(session, disconnected: false);
            _status($"{session.Host.Title} にログオンしました。");
            _log.Connected(session.Host, session.ConnectionId);
            SessionsChanged?.Invoke(this, EventArgs.Empty);
        };
        session.Disconnected += (_, message) =>
        {
            FormOf(session)?.RefreshSession(session, disconnected: true);
            _status($"{session.Host.Title}: {SessionLog.OneLine(message)}");
            _log.Disconnected(
                new SessionEnd(session.Host, session.ConnectionId, session.LoggedInAt, session.LastDisconnectReason, session.LastExtendedReason, session.LastLogonFailure),
                message);
            SessionsChanged?.Invoke(this, EventArgs.Empty);
            UpdateAppWindowTimer();
        };
        session.Closed += (_, _) =>
        {
            _log.Closed(session.Host, session.ConnectionId, session.LoggedInAt);
            SessionsChanged?.Invoke(this, EventArgs.Empty);
            UpdateAppWindowTimer();
        };
        session.ReconnectRequested += async (_, _) =>
        {
            FormOf(session)?.RefreshSession(session, disconnected: false);
            await _reconnect(session.Host, session);
        };
        session.CloseRequested += (_, _) => FormOf(session)?.CloseSession(session);
        session.EditHostRequested += async (_, _) =>
        {
            var form = FormOf(session);
            if (await _editHost(session.Host, (IWin32Window?)form ?? session) && !session.IsDisposed)
            {
                session.ShowHostEdited();
                form?.RefreshAppearance();
            }
        };
        return session;
    }

    /// <summary>
    /// このホストのタブ。接続中 (接続を始めてから切断するまで) のものを先に、なければ切断したまま開いているもの。どちらもなければ null。
    /// デスクトップの接続とアプリだけ接続は別のタブなので、appOnly で分ける。
    /// </summary>
    public RdpSessionControl? FindSession(Guid hostId, bool appOnly = false)
    {
        var sessions = Sessions.Where(s => !s.IsDisposed && s.Host.Id == hostId && s.IsAppOnly == appOnly).ToList();
        return sessions.FirstOrDefault(s => s.IsActive) ?? sessions.FirstOrDefault();
    }

    /// <summary>そのタブを前に出す (ウィンドウを前に出して、タブを選ぶ)。</summary>
    public void Activate(RdpSessionControl session)
    {
        if (FormOf(session) is { } form)
        {
            form.SelectSession(session);
            form.ShowAndActivate();
        }
    }

    /// <summary>そのタブが、メインではないウィンドウにあるか。</summary>
    public bool IsDetached(RdpSessionControl session) => FormOf(session) is { } form && !IsPrimary(form);

    /// <summary>別のウィンドウに出せるか (同じウィンドウに 1 つしかなければ、出しても同じ)。</summary>
    public static bool CanDetach(RdpSessionControl session) => FormOf(session) is { } form && form.Sessions.Count() > 1;

    /// <summary>
    /// そのタブを切断して閉じる。ask なら、接続中のときはどのタブか見えるように前に出してから確かめる。
    /// コマンドで名前を打って切断するときは、対象がもう見えているので確かめない。
    /// </summary>
    public void Close(RdpSessionControl session, bool ask = true)
    {
        if (!ask)
        {
            Trail.Mark("閉じる");
            FormOf(session)?.CloseSession(session, ask: false);
            Trail.Mark("閉じる 済");
            return;
        }

        if (session.IsConnected)
        {
            Activate(session);
        }

        FormOf(session)?.CloseSession(session);
    }

    /// <summary>タブを新しいウィンドウへ切り離す。接続はそのまま (つなぎ直さない)。</summary>
    public void Detach(RdpSessionControl session)
    {
        var source = FormOf(session);
        var target = Create();
        target.FitTo(session.WindowContentSize, source);
        target.ShowAndActivate();
        target.Adopt(session);
        source?.RemoveEmptyTabs();
    }

    /// <summary>切り離したタブをメインのウィンドウへ戻す。</summary>
    public void MoveToPrimary(RdpSessionControl session)
    {
        var source = FormOf(session);
        var primary = Primary;
        if (primary is null || ReferenceEquals(primary, source))
        {
            return;
        }

        primary.ShowAndActivate();
        primary.Adopt(session);
        source?.RemoveEmptyTabs();
    }

    /// <summary>確認なしで、すべてのセッションのウィンドウを閉じる (ホスト一覧で確認済みのとき)。</summary>
    public void CloseAll()
    {
        foreach (var form in _forms.ToList())
        {
            form.CloseAll();
        }
    }

    /// <summary>アプリだけ接続が 1 本でもあれば、アプリの窓を見に行く。なければ止める。</summary>
    private void UpdateAppWindowTimer()
    {
        var any = Sessions.Any(s => s.IsAppOnly && s.IsActive);
        if (any && !_appWindowTimer.Enabled)
        {
            _appWindowTimer.Start();
            _appWindowEvents ??= new AppWindowEvents(hwnd =>
            {
                if (_appFrames.TryGetValue(hwnd, out var frame))
                {
                    frame.Follow();
                }
            });
        }
        else if (!any)
        {
            _appWindowTimer.Stop();
            _appWindowEvents?.Dispose();
            _appWindowEvents = null;
            ClearAppFrames();
        }
    }

    /// <summary>
    /// リモートのアプリの窓を数えて、ホストの色の枠を重ねる。
    /// どの接続の窓かは分からないので、アプリだけ接続が 1 本のときだけ、その接続のものとして扱う。
    /// 2 本以上のときは、数も色も出さない (違うホストの色を付けてしまわないため)。
    /// </summary>
    private void TrackAppWindows()
    {
        var appSessions = Sessions.Where(s => s.IsAppOnly && s.IsActive).ToList();
        if (appSessions.Count == 0)
        {
            return;
        }

        if (appSessions.Count > 1)
        {
            foreach (var s in appSessions)
            {
                s.ShowAppWindowCount(null);
            }

            ClearAppFrames();
            return;
        }

        var session = appSessions[0];
        var windows = RemoteAppWindows.Find();
        session.ShowAppWindowCount(windows.Count);

        // 閉じた窓の枠は捨てる (同じ値が別の窓に使われることがあるため)
        foreach (var gone in _appFrames.Keys.Except(windows).ToList())
        {
            Trail.Mark("枠: 捨てる");
            _appFrames[gone].Dispose();
            Trail.Mark("枠: 捨てる 済");
            _appFrames.Remove(gone);
        }

        if (Ui.ToColor(SessionForm.OuterColorOf(_look(session.Host))) is not { } color)
        {
            ClearAppFrames();
            return;
        }

        foreach (var hwnd in windows)
        {
            if (!_appFrames.TryGetValue(hwnd, out var frame))
            {
                frame = new AppWindowFrame(hwnd, color);
                _appFrames[hwnd] = frame;
            }

            frame.SetColor(color);
            frame.Follow();
        }
    }

    private void ClearAppFrames()
    {
        foreach (var frame in _appFrames.Values)
        {
            Trail.Mark("枠: 全部捨てる");
            frame.Dispose();
            Trail.Mark("枠: 全部捨てる 済");
        }

        _appFrames.Clear();
    }

    private SessionForm Create()
    {
        var form = new SessionForm(this);
        form.FormClosed += (_, _) =>
        {
            _forms.Remove(form);

            // メインのウィンドウが変わることがあるので、バーの「メインのウィンドウに戻す」を合わせ直す
            RefreshAppearance();
        };
        _forms.Add(form);
        return form;
    }

    private static SessionForm? FormOf(RdpSessionControl session) =>
        session.IsDisposed ? null : session.FindForm() as SessionForm;
}
