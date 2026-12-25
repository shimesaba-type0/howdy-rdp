using HowdyRdp.Core.Models;
using HowdyRdp.Core.Storage;

namespace HowdyRdp.Core.Connecting;

/// <summary>切断したときのセッションの様子 (RDP コントロールから写した値)。</summary>
public sealed record SessionEnd(
    HostEntry Host,
    Guid ConnectionId,
    DateTimeOffset? LoggedInAt,
    int Reason,
    int ExtendedReason,
    RdpLogonFailure LogonFailure);

/// <summary>
/// 1 回の接続の途中経過をログに書く (接続を始めた → 到達 → 接続先の確認の警告 → ログオン → 切断・閉じた)。
/// ログオンする前に切れたら「失敗」、ログオンしたあとなら「切断」として書く。パスワードは扱わない。
/// </summary>
public sealed class SessionLog
{
    /// <summary>ログオンする前にタブやウィンドウを閉じたときの文。</summary>
    public const string ClosedBeforeLogonMessage = "接続の途中でタブやウィンドウを閉じました。";

    /// <summary>ログオンしたあとにタブやウィンドウを閉じたときの文。</summary>
    public const string ClosedAfterLogonMessage = "タブやウィンドウを閉じて切断しました。";

    private readonly ConnectionLog _log;
    private readonly Func<DateTimeOffset> _now;

    public SessionLog(ConnectionLog log, Func<DateTimeOffset>? now = null)
    {
        _log = log;
        _now = now ?? (() => DateTimeOffset.Now);
    }

    /// <summary>アプリだけ接続の「接続を始めた」の行に書く文。</summary>
    public const string AppOnlyMessage = "アプリだけ接続";

    /// <summary>管理用セッションでの接続の「接続を始めた」の行に書く文。</summary>
    public const string AdminMessage = "管理用セッション";

    /// <summary>接続を始めた。アプリだけ接続か管理用セッションなら、メッセージにそう書く (ふつうの接続と見分けるため)。</summary>
    public void Connecting(HostEntry host, Guid connectionId, bool appOnly = false, bool admin = false)
    {
        var entry = ConnectionLogEntry.For(ConnectionEvents.Connecting, host, connectionId);
        if (appOnly)
        {
            entry.Message = AppOnlyMessage;
        }
        else if (admin)
        {
            entry.Message = AdminMessage;
        }

        _log.Write(entry);
    }

    /// <summary>アプリだけ接続で、アプリを開いた。名前だけを書く (パスと引数は書かない)。</summary>
    public void AppStarted(HostEntry host, Guid connectionId, string appTitle)
    {
        var entry = ConnectionLogEntry.For(ConnectionEvents.AppStarted, host, connectionId);
        entry.Message = $"アプリ: {OneLine(appTitle)}";
        _log.Write(entry);
    }

    /// <summary>アプリだけ接続で、接続先がアプリを開けなかった。名前と理由とコードを書く。</summary>
    public void AppFailed(HostEntry host, Guid connectionId, string appTitle, int code, string reason)
    {
        var entry = ConnectionLogEntry.For(ConnectionEvents.AppFailed, host, connectionId);
        entry.Reason = code;
        entry.Message = $"アプリ: {OneLine(appTitle)} / {OneLine(reason)}";
        _log.Write(entry);
    }

    public void Reached(HostEntry host, Guid connectionId) => Write(ConnectionEvents.Reached, host, connectionId);

    public void ServerWarningShown(HostEntry host, Guid connectionId) => Write(ConnectionEvents.ServerWarningShown, host, connectionId);

    public void ServerWarningClosed(HostEntry host, Guid connectionId) => Write(ConnectionEvents.ServerWarningClosed, host, connectionId);

    public void Connected(HostEntry host, Guid connectionId) => Write(ConnectionEvents.Connected, host, connectionId);

    /// <summary>切断した。ログオン前なら失敗、ログオン後なら切断として、理由のコードと秒数をつけて書く。</summary>
    public void Disconnected(SessionEnd end, string message)
    {
        var entry = ConnectionLogEntry.For(
            end.LoggedInAt is null ? ConnectionEvents.Failed : ConnectionEvents.Disconnected,
            end.Host,
            end.ConnectionId);
        entry.Reason = end.Reason;
        if (end.ExtendedReason != 0)
        {
            entry.ExtendedReason = end.ExtendedReason;
        }

        if (end.LogonFailure != RdpLogonFailure.None)
        {
            entry.LogonFailure = end.LogonFailure.ToString();
        }

        entry.Message = OneLine(message);
        entry.DurationSeconds = DurationSince(end.LoggedInAt);
        _log.Write(entry);
    }

    /// <summary>タブやウィンドウを閉じた。</summary>
    public void Closed(HostEntry host, Guid connectionId, DateTimeOffset? loggedInAt)
    {
        var entry = ConnectionLogEntry.For(ConnectionEvents.Closed, host, connectionId);
        entry.Message = loggedInAt is null ? ClosedBeforeLogonMessage : ClosedAfterLogonMessage;
        entry.DurationSeconds = DurationSince(loggedInAt);
        _log.Write(entry);
    }

    /// <summary>ログの 1 行に入れるので、改行は空白にする。</summary>
    public static string OneLine(string message) => message.Replace('\n', ' ');

    private void Write(string evt, HostEntry host, Guid connectionId) =>
        _log.Write(ConnectionLogEntry.For(evt, host, connectionId));

    private long? DurationSince(DateTimeOffset? loggedInAt) =>
        loggedInAt is { } at ? (long)(_now() - at).TotalSeconds : null;
}
