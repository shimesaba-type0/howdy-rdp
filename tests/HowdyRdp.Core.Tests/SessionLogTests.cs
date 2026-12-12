using HowdyRdp.Core.Connecting;
using HowdyRdp.Core.Models;
using HowdyRdp.Core.Storage;

namespace HowdyRdp.Core.Tests;

/// <summary>1 回の接続の途中経過のログ (失敗と切断の分け方、理由、秒数、閉じたときの文)。</summary>
public class SessionLogTests
{
    private static readonly DateTimeOffset LoggedIn = new(2026, 12, 12, 10, 0, 0, TimeSpan.FromHours(9));

    private sealed class Setup : IDisposable
    {
        private readonly TempDir _dir = new();

        public Setup(bool hideTarget = false)
        {
            Log = new ConnectionLog(_dir.Paths) { HideTarget = hideTarget };
            Sessions = new SessionLog(Log, () => Now);
        }

        public ConnectionLog Log { get; }

        public SessionLog Sessions { get; }

        public DateTimeOffset Now { get; set; } = LoggedIn.AddMinutes(90);

        public HostEntry Host { get; } = new() { DisplayName = "検証用", HostName = "host.example.invalid", UserName = "user" };

        public Guid Id { get; } = Guid.NewGuid();

        public IReadOnlyList<ConnectionLogEntry> Rows() =>
            Directory.Exists(Log.Directory) ? Directory.GetFiles(Log.Directory).SelectMany(ConnectionLog.Read).ToList() : [];

        public void Dispose() => _dir.Dispose();
    }

    [Fact]
    public void Stages_are_written_in_order_with_the_same_connection_id()
    {
        using var s = new Setup();

        s.Sessions.Connecting(s.Host, s.Id);
        s.Sessions.Reached(s.Host, s.Id);
        s.Sessions.ServerWarningShown(s.Host, s.Id);
        s.Sessions.ServerWarningClosed(s.Host, s.Id);
        s.Sessions.Connected(s.Host, s.Id);

        var rows = s.Rows();
        Assert.Equal(
            [ConnectionEvents.Connecting, ConnectionEvents.Reached, ConnectionEvents.ServerWarningShown, ConnectionEvents.ServerWarningClosed, ConnectionEvents.Connected],
            rows.Select(r => r.Event));
        Assert.All(rows, r => Assert.Equal(s.Id, r.ConnectionId));
        Assert.All(rows, r => Assert.Equal("検証用", r.Host));
    }

    [Fact]
    public void Disconnect_before_logon_is_failed_with_logon_failure_and_no_duration()
    {
        using var s = new Setup();

        s.Sessions.Disconnected(new SessionEnd(s.Host, s.Id, null, 2055, 0, RdpLogonFailure.WrongCredentials), "ログオンできませんでした。\nパスワードを確かめてください。");

        var row = Assert.Single(s.Rows());
        Assert.Equal(ConnectionEvents.Failed, row.Event);
        Assert.Equal(2055, row.Reason);
        Assert.Null(row.ExtendedReason);
        Assert.Equal("WrongCredentials", row.LogonFailure);
        Assert.Equal("ログオンできませんでした。 パスワードを確かめてください。", row.Message);
        Assert.Null(row.DurationSeconds);
    }

    [Fact]
    public void Disconnect_after_logon_is_disconnected_with_extended_reason_and_duration()
    {
        using var s = new Setup();

        s.Sessions.Disconnected(new SessionEnd(s.Host, s.Id, LoggedIn, 3, 7, RdpLogonFailure.None), "接続先から切断されました。");

        var row = Assert.Single(s.Rows());
        Assert.Equal(ConnectionEvents.Disconnected, row.Event);
        Assert.Equal(3, row.Reason);
        Assert.Equal(7, row.ExtendedReason);
        Assert.Null(row.LogonFailure);
        Assert.Equal(90 * 60, row.DurationSeconds);
    }

    [Fact]
    public void Closed_before_logon_says_so_without_duration()
    {
        using var s = new Setup();

        s.Sessions.Closed(s.Host, s.Id, null);

        var row = Assert.Single(s.Rows());
        Assert.Equal(ConnectionEvents.Closed, row.Event);
        Assert.Equal(SessionLog.ClosedBeforeLogonMessage, row.Message);
        Assert.Null(row.DurationSeconds);
    }

    [Fact]
    public void Closed_after_logon_says_so_with_duration()
    {
        using var s = new Setup();

        s.Sessions.Closed(s.Host, s.Id, LoggedIn);

        var row = Assert.Single(s.Rows());
        Assert.Equal(SessionLog.ClosedAfterLogonMessage, row.Message);
        Assert.Equal(90 * 60, row.DurationSeconds);
    }

    [Fact]
    public void While_locked_rows_hide_the_target()
    {
        using var s = new Setup(hideTarget: true);

        s.Sessions.Connecting(s.Host, s.Id);
        s.Sessions.Disconnected(new SessionEnd(s.Host, s.Id, null, 2055, 0, RdpLogonFailure.WrongCredentials), "x");

        var text = string.Join("\n", Directory.GetFiles(s.Log.Directory).Select(File.ReadAllText));
        Assert.DoesNotContain("host.example.invalid", text);
        Assert.DoesNotContain("\"userName\"", text);
        Assert.All(s.Rows(), r => Assert.True(r.TargetHidden));
    }
}
