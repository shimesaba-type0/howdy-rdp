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
        var log = new ConnectionLog(dir.Paths, "0.1.0-test");
        var host = Host();
        var id = Guid.NewGuid();

        log.Write(ConnectionLogEntry.For(ConnectionEvents.Connecting, host, id));
        var end = ConnectionLogEntry.For(ConnectionEvents.Disconnected, host, id);
        end.Reason = 2;
        end.DurationSeconds = 125;
        log.Write(end);

        var lines = File.ReadAllLines(log.FileFor(DateTimeOffset.Now));
        Assert.Equal(2, lines.Length);
        Assert.Contains("\"event\":\"connecting\"", lines[0]);
        Assert.Contains("検証用", lines[0]);

        var entries = log.Read(DateTimeOffset.Now);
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
        log.Write(ConnectionLogEntry.For(ConnectionEvents.Connected, Host(), Guid.NewGuid()));

        var text = File.ReadAllText(log.FileFor(DateTimeOffset.Now));
        Assert.DoesNotContain("password", text, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Files_AreSplitByMonth()
    {
        using var dir = new TempDir();
        var log = new ConnectionLog(dir.Paths);

        Assert.EndsWith("connections-2026-12.jsonl", log.FileFor(new DateTimeOffset(2026, 12, 4, 10, 0, 0, TimeSpan.FromHours(9))));
    }
}
