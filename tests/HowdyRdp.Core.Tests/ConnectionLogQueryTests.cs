using HowdyRdp.Core.Models;
using HowdyRdp.Core.Storage;

namespace HowdyRdp.Core.Tests;

public class ConnectionLogQueryTests
{
    // テスト用の値 (本物ではない)
    private static readonly HostEntry Web = new() { DisplayName = "web01", HostName = "192.0.2.10", UserName = @"EXAMPLE\user" };
    private static readonly HostEntry Db = new() { DisplayName = "db01", HostName = "db01.example.invalid", Port = 3390, UserName = "admin" };

    private static List<ConnectionLogRecord> WriteAndRead(TempDir dir, bool hideDb = false)
    {
        var log = new ConnectionLog(dir.Paths, appVersion: "test");
        void Write(string evt, HostEntry host, DateTimeOffset time, string? message = null)
        {
            var entry = ConnectionLogEntry.For(evt, host);
            entry.Time = time;
            entry.Message = message;
            log.HideTarget = hideDb && host == Db;
            log.Write(entry);
        }

        var day1 = new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.FromHours(9));
        Write(ConnectionEvents.Connected, Web, day1);
        Write(ConnectionEvents.Failed, Db, day1.AddHours(1), "認証に失敗しました");
        Write(ConnectionEvents.Connected, Db, day1.AddDays(2));
        Write(ConnectionEvents.Disconnected, Web, day1.AddDays(3));

        // 接続ログでない行は飛ばす
        File.AppendAllText(Path.Combine(log.Directory, "notes.txt"), "not a log line\n{broken\n");
        return ConnectionLogQuery.ReadDirectory(log.Directory, out _).ToList();
    }

    [Fact]
    public void ReadsAllFiles_OldestFirst()
    {
        using var dir = new TempDir();
        var records = WriteAndRead(dir);
        Assert.Equal(4, records.Count);
        Assert.True(records.Zip(records.Skip(1)).All(p => p.First.Entry.Time <= p.Second.Entry.Time));
        Assert.All(records, r => Assert.StartsWith("{", r.RawLine));
    }

    [Fact]
    public void And_Or_AndDateRange()
    {
        using var dir = new TempDir();
        var records = WriteAndRead(dir);

        var and = ConnectionLogQuery.Filter(records, [new(LogField.Target, LogMatch.Contains, "db01"), new(LogField.Event, LogMatch.Equals, "connected")], matchAll: true);
        Assert.Single(and);

        var or = ConnectionLogQuery.Filter(records, [new(LogField.Event, LogMatch.Equals, "失敗"), new(LogField.Event, LogMatch.Equals, "切断")], matchAll: false);
        Assert.Equal(2, or.Count);

        var dated = ConnectionLogQuery.Filter(records, [], true, new DateTime(2026, 12, 1), new DateTime(2026, 12, 1));
        Assert.Equal(2, dated.Count);

        var not = ConnectionLogQuery.Filter(records, [new(LogField.Target, LogMatch.NotContains, "web")], true);
        Assert.Equal(2, not.Count);

        // 値が空の条件は使わない
        Assert.Equal(4, ConnectionLogQuery.Filter(records, [new(LogField.Any, LogMatch.Contains, "  ")], true).Count);
    }

    [Fact]
    public void Regex_AndAnyField()
    {
        using var dir = new TempDir();
        var records = WriteAndRead(dir);

        Assert.Equal(2, ConnectionLogQuery.Filter(records, [new(LogField.Target, LogMatch.Regex, @"^192\.0\.2\.\d+$")], true).Count);
        Assert.Single(ConnectionLogQuery.Filter(records, [new(LogField.Any, LogMatch.Contains, "認証に失敗")], true));
        Assert.Equal(2, ConnectionLogQuery.Filter(records, [new(LogField.Any, LogMatch.Contains, "3390")], true).Count);

        var ex = Assert.Throws<ArgumentException>(() => ConnectionLogQuery.Filter(records, [new(LogField.Any, LogMatch.Regex, "(")], true));
        Assert.Contains("正規表現", ex.Message);
    }

    [Fact]
    public void HiddenRows_AreFoundByShortId_NotByTarget()
    {
        using var dir = new TempDir();
        var records = WriteAndRead(dir, hideDb: true);

        Assert.Empty(ConnectionLogQuery.Filter(records, [new(LogField.Target, LogMatch.Contains, "db01")], true));
        Assert.Empty(ConnectionLogQuery.Filter(records, [new(LogField.Any, LogMatch.Contains, "db01.example")], true));
        var byId = ConnectionLogQuery.Filter(records, [new(LogField.HostId, LogMatch.Equals, HostEntry.ShortIdOf(Db.Id))], true);
        Assert.Equal(2, byId.Count);
        Assert.All(byId, r => Assert.True(r.Entry.TargetHidden));
    }

    [Fact]
    public void RawText_IsTheOriginalLines()
    {
        using var dir = new TempDir();
        var records = WriteAndRead(dir);
        var shown = ConnectionLogQuery.Filter(records, [new(LogField.Event, LogMatch.Equals, "connected")], true);
        var text = ConnectionLogQuery.ToRawText(shown);
        var lines = text.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(2, lines.Length);
        Assert.All(lines, l => Assert.True(ConnectionLogQuery.TryParse(l, out _)));
    }
}
