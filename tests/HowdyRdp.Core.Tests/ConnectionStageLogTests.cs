using HowdyRdp.Core.Models;
using HowdyRdp.Core.Storage;

namespace HowdyRdp.Core.Tests;

/// <summary>接続の途中経過 (到達・接続先の確認の警告) と拡張理由コードのログ。</summary>
public class ConnectionStageLogTests
{
    // テスト用の値 (本物ではない)
    private static HostEntry Host() => new()
    {
        DisplayName = "検証用",
        HostName = "host.example.invalid",
        UserName = "user",
    };

    [Fact]
    public void Stages_AndExtendedReason_AreWrittenAndReadable()
    {
        using var dir = new TempDir();
        var log = new ConnectionLog(dir.Paths, appVersion: "test");
        var id = Guid.NewGuid();
        var host = Host();

        log.Write(ConnectionLogEntry.For(ConnectionEvents.Connecting, host, id));
        log.Write(ConnectionLogEntry.For(ConnectionEvents.Reached, host, id));
        log.Write(ConnectionLogEntry.For(ConnectionEvents.ServerWarningShown, host, id));
        var failed = ConnectionLogEntry.For(ConnectionEvents.Failed, host, id);
        failed.Reason = 2308;
        failed.ExtendedReason = 7;
        log.Write(failed);

        var lines = File.ReadAllLines(log.FileFor(failed));
        Assert.Contains("\"event\":\"reached\"", lines[1]);
        Assert.Contains("\"event\":\"server_warning_shown\"", lines[2]);
        Assert.Contains("\"extendedReason\":7", lines[3]);
        Assert.DoesNotContain("extendedReason", lines[0]);

        var records = ConnectionLogQuery.ReadDirectory(log.Directory, out _);
        Assert.Equal("接続先に到達", ConnectionLogQuery.EventLabel(records[1].Entry.Event));
        Assert.Equal("接続先の確認の警告", ConnectionLogQuery.EventLabel(records[2].Entry.Event));
        Assert.Equal("警告を閉じた", ConnectionLogQuery.EventLabel(ConnectionEvents.ServerWarningClosed));
        Assert.Contains(("拡張理由コード", "7"), ConnectionLogQuery.Describe(records[3]));
    }

    [Fact]
    public void Stages_HideTarget_WhileLocked()
    {
        using var dir = new TempDir();
        var log = new ConnectionLog(dir.Paths) { HideTarget = true };
        var entry = ConnectionLogEntry.For(ConnectionEvents.ServerWarningShown, Host(), Guid.NewGuid());
        log.Write(entry);

        var line = File.ReadAllText(log.FileFor(entry));
        Assert.DoesNotContain("host.example.invalid", line);
        Assert.DoesNotContain("検証用", line);
        Assert.Contains("\"targetHidden\":true", line);
    }
}
