using HowdyRdp.App.Rdp;
using HowdyRdp.Core.Models;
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
    private readonly ConnectionLog _log;
    private readonly Func<HostEntry, HostLook> _look;

    /// <param name="reconnect">そのタブで再接続する (パスワードは取り出し直す)。</param>
    /// <param name="editHost">ホストの設定を編集する (ログオンに失敗したとき)。</param>
    public SessionWindows(Func<HostEntry, RdpSessionControl, Task> reconnect, Func<HostEntry, IWin32Window, Task<bool>> editHost, Action<string> status, ConnectionLog log, Func<HostEntry, HostLook>? look = null)
    {
        _reconnect = reconnect;
        _editHost = editHost;
        _status = status;
        _log = log;
        _look = look ?? (_ => HostLook.None);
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
    }

    /// <summary>接続の状態が変わった (接続を始めた・ログオンした・切断した・閉じた)。ホスト一覧の「接続中」を合わせ直すため。</summary>
    public event EventHandler? SessionsChanged;

    public IEnumerable<RdpSessionControl> Sessions =>
        _forms.Where(f => !f.IsDisposed).SelectMany(f => f.Sessions).ToList();

    /// <summary>メインのウィンドウ。閉じられたら、次に古いウィンドウがメインになる。</summary>
    public SessionForm? Primary => _forms.FirstOrDefault(f => !f.IsDisposed);

    public bool IsPrimary(SessionForm form) => ReferenceEquals(Primary, form);

    public SessionForm GetOrCreatePrimary() => Primary ?? Create();

    /// <summary>新しいセッションを作る。どのウィンドウに入っても動くよう、イベントはここでつなぐ。</summary>
    public RdpSessionControl NewSession(HostEntry host, RdpOptions options)
    {
        var session = new RdpSessionControl(host, options);
        session.Connecting += (_, _) =>
        {
            _log.Write(ConnectionLogEntry.For(ConnectionEvents.Connecting, session.Host, session.ConnectionId));
            SessionsChanged?.Invoke(this, EventArgs.Empty);
        };
        session.Reached += (_, _) =>
            _log.Write(ConnectionLogEntry.For(ConnectionEvents.Reached, session.Host, session.ConnectionId));
        session.ServerWarningShown += (_, _) =>
        {
            _status($"{session.Host.Title}: 接続先の確認の画面が出ています。");
            _log.Write(ConnectionLogEntry.For(ConnectionEvents.ServerWarningShown, session.Host, session.ConnectionId));
        };
        session.ServerWarningClosed += (_, _) =>
            _log.Write(ConnectionLogEntry.For(ConnectionEvents.ServerWarningClosed, session.Host, session.ConnectionId));
        session.LoggedIn += (_, _) =>
        {
            FormOf(session)?.RefreshSession(session, disconnected: false);
            _status($"{session.Host.Title} にログオンしました。");
            _log.Write(ConnectionLogEntry.For(ConnectionEvents.Connected, session.Host, session.ConnectionId));
            SessionsChanged?.Invoke(this, EventArgs.Empty);
        };
        session.Disconnected += (_, message) =>
        {
            FormOf(session)?.RefreshSession(session, disconnected: true);
            _status($"{session.Host.Title}: {message.Replace('\n', ' ')}");
            var entry = ConnectionLogEntry.For(
                session.LoggedInAt is null ? ConnectionEvents.Failed : ConnectionEvents.Disconnected,
                session.Host,
                session.ConnectionId);
            entry.Reason = session.LastDisconnectReason;
            if (session.LastExtendedReason != 0)
            {
                entry.ExtendedReason = session.LastExtendedReason;
            }
            if (session.LastLogonFailure != RdpLogonFailure.None)
            {
                entry.LogonFailure = session.LastLogonFailure.ToString();
            }

            entry.Message = message.Replace('\n', ' ');
            entry.DurationSeconds = DurationOf(session);
            _log.Write(entry);
            SessionsChanged?.Invoke(this, EventArgs.Empty);
        };
        session.Closed += (_, _) =>
        {
            var entry = ConnectionLogEntry.For(ConnectionEvents.Closed, session.Host, session.ConnectionId);
            entry.Message = session.LoggedInAt is null ? "接続の途中でタブやウィンドウを閉じました。" : "タブやウィンドウを閉じて切断しました。";
            entry.DurationSeconds = DurationOf(session);
            _log.Write(entry);
            SessionsChanged?.Invoke(this, EventArgs.Empty);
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
    /// </summary>
    public RdpSessionControl? FindSession(Guid hostId)
    {
        var sessions = Sessions.Where(s => !s.IsDisposed && s.Host.Id == hostId).ToList();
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

    /// <summary>タブを新しいウィンドウへ切り離す。接続はそのまま (つなぎ直さない)。</summary>
    public void Detach(RdpSessionControl session)
    {
        var source = FormOf(session);
        var target = Create();
        target.FitTo(session.DesktopSize, source);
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

    private static long? DurationOf(RdpSessionControl session) =>
        session.LoggedInAt is { } at ? (long)(DateTimeOffset.Now - at).TotalSeconds : null;

    private static SessionForm? FormOf(RdpSessionControl session) =>
        session.IsDisposed ? null : session.FindForm() as SessionForm;
}
