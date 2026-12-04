using HowdyRdp.Core.Models;
using HowdyRdp.Core.Storage;

namespace HowdyRdp.Core.Tests;

public class ConnectionLogTests
{
    private static HostEntry Host() => new()
    {
        DisplayName = "検証用",
        HostName = "host.example.invalid",
        Port = 3390,
        UserName = @"EXAMPLE\user",
    };

    [Fact]
    public void Write_AppendsOneJsonLinePerEvent()
    {
        using var dir = new TempDir();
        var log = new ConnectionLog(dir.Paths, appVersion: "0.1.0-test");
        var host = Host();
        var id = Guid.NewGuid();

        var first = ConnectionLogEntry.For(ConnectionEvents.Connecting, host, id);
        log.Write(first);
        var end = ConnectionLogEntry.For(ConnectionEvents.Disconnected, host, id);
        end.Reason = 2;
        end.DurationSeconds = 125;
        log.Write(end);

        var path = log.FileFor(first);
        var lines = File.ReadAllLines(path);
        Assert.Equal(2, lines.Length);
        Assert.Contains("\"event\":\"connecting\"", lines[0]);
        Assert.Contains("検証用", lines[0]);

        var entries = ConnectionLog.Read(path);
        Assert.Equal(id, entries[1].ConnectionId);
        Assert.Equal(125, entries[1].DurationSeconds);
        Assert.Equal("0.1.0-test", entries[1].AppVersion);
        Assert.Equal(3390, entries[1].Port);
    }

    [Fact]
    public void Log_HasNoPasswordField()
    {
        using var dir = new TempDir();
        var log = new ConnectionLog(dir.Paths);
        var entry = ConnectionLogEntry.For(ConnectionEvents.Connected, Host(), Guid.NewGuid());
        log.Write(entry);

        var text = File.ReadAllText(log.FileFor(entry));
        Assert.DoesNotContain("password", text, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void DefaultFile_IsMonthlyInAppDataLogs()
    {
        using var dir = new TempDir();
        var log = new ConnectionLog(dir.Paths);
        var entry = ConnectionLogEntry.For(ConnectionEvents.Connected, Host());
        entry.Time = new DateTimeOffset(2026, 12, 4, 10, 0, 0, TimeSpan.FromHours(9));

        Assert.Equal(Path.Combine(dir.Paths.LogsDirectory, "connections-2026-12.jsonl"), log.FileFor(entry));
    }

    [Fact]
    public void FileName_UsesConnectionStartTime_ForEveryLineOfThatConnection()
    {
        using var dir = new TempDir();
        var custom = Path.Combine(dir.Path, "mylogs");
        var log = new ConnectionLog(dir.Paths, new LogSettings { Directory = custom, FileNameFormat = "&h-%Y-%m-%d_%H%M%S.jsonl" });
        var id = Guid.NewGuid();

        var start = ConnectionLogEntry.For(ConnectionEvents.Connecting, Host(), id);
        start.Time = new DateTimeOffset(2026, 12, 4, 23, 59, 58, TimeSpan.FromHours(9));
        var end = ConnectionLogEntry.For(ConnectionEvents.Closed, Host(), id);
        end.Time = new DateTimeOffset(2026, 12, 5, 0, 30, 0, TimeSpan.FromHours(9));
        log.Write(start);
        log.Write(end);

        var path = Path.Combine(custom, "host.example.invalid-2026-12-04_235958.jsonl");
        Assert.True(File.Exists(path));
        Assert.Equal(2, ConnectionLog.Read(path).Count);
    }

    [Fact]
    public void Disabled_WritesNothing()
    {
        using var dir = new TempDir();
        var log = new ConnectionLog(dir.Paths, new LogSettings { Enabled = false });
        log.Write(ConnectionLogEntry.For(ConnectionEvents.Connected, Host(), Guid.NewGuid()));

        Assert.False(Directory.Exists(dir.Paths.LogsDirectory));
    }

    [Theory]
    [InlineData("&u_%Y.jsonl", "EXAMPLE_user_2026.jsonl")]
    [InlineData("&n &p.log", "検証用 3390.log")]
    [InlineData("a:b*c?.jsonl", "a_b_c_.jsonl")]
    [InlineData("..\\..\\evil.jsonl", ".._.._evil.jsonl")]
    [InlineData("100%%&&x.log", "100%&x.log")]
    [InlineData("con.log", "_con.log")]
    [InlineData("%Q-&z.log", "%Q-&z.log")]
    public void Expand_ReplacesTokensAndUnsafeCharacters(string format, string expected)
    {
        var time = new DateTimeOffset(2026, 12, 4, 9, 5, 7, TimeSpan.FromHours(9));
        Assert.Equal(expected, LogFileName.Expand(format, time, "host.example.invalid", "検証用", @"EXAMPLE\user", 3390));
    }

    [Theory]
    [InlineData("connections-%Y-%m.jsonl", false)]
    [InlineData("&h-%Y-%m-%d_%H%M%S.log", true)]
    public void HasTimeOfDay_TellsPerConnectionFiles(string format, bool expected) =>
        Assert.Equal(expected, LogFileName.HasTimeOfDay(format));

    [Fact]
    public void Settings_NormalizeEmptyFormatToDefault()
    {
        var s = new LogSettings { FileNameFormat = "  " }.Normalize();
        Assert.Equal(LogSettings.DefaultFileNameFormat, s.FileNameFormat);
    }

    [Fact]
    public void HideTarget_WritesOnlyTheHostId()
    {
        using var dir = new TempDir();
        var log = new ConnectionLog(dir.Paths, new LogSettings { FileNameFormat = "&h_&n_&u_&p_%Y.jsonl" }) { HideTarget = true };
        var host = Host();
        var entry = ConnectionLogEntry.For(ConnectionEvents.Failed, host, Guid.NewGuid());
        entry.Message = "host.example.invalid (検証用) に EXAMPLE\\user でログオンできませんでした。";
        log.Write(entry);

        var path = Directory.GetFiles(dir.Paths.LogsDirectory).Single();
        var name = Path.GetFileName(path);
        var shortId = HostEntry.ShortIdOf(host.Id);
        Assert.Equal($"{shortId}_{shortId}_-_-_{DateTime.Now:yyyy}.jsonl", name);

        var text = File.ReadAllText(path);
        Assert.DoesNotContain("host.example.invalid", text);
        Assert.DoesNotContain("検証用", text);
        Assert.DoesNotContain("EXAMPLE", text);
        Assert.DoesNotContain("3390", text);
        Assert.Contains(host.Id.ToString("D"), text);

        var read = ConnectionLog.Read(path).Single();
        Assert.True(read.TargetHidden);
        Assert.Null(read.HostName);
        Assert.Null(read.Port);
        Assert.Contains("(伏せています)", read.Message);
        Assert.Equal(ConnectionEvents.Failed, read.Event);
    }

    [Fact]
    public void HideTarget_Off_KeepsTheTarget()
    {
        using var dir = new TempDir();
        var log = new ConnectionLog(dir.Paths);
        var entry = ConnectionLogEntry.For(ConnectionEvents.Connected, Host(), Guid.NewGuid());
        log.Write(entry);

        var read = ConnectionLog.Read(log.FileFor(entry)).Single();
        Assert.Null(read.TargetHidden);
        Assert.Equal("host.example.invalid", read.HostName);
    }
}
