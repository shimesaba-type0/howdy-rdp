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

        Assert.Equal(2, ConnectionLogQuery.Filter(records, [new(LogField.Address, LogMatch.Regex, @"^192\.0\.2\.\d+$")], true).Count);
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
        Assert.Empty(ConnectionLogQuery.Filter(records, [new(LogField.Address, LogMatch.Contains, "db01")], true));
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

    [Fact]
    public void TargetName_AndAddress_AreSeparateFields()
    {
        using var dir = new TempDir();
        var records = WriteAndRead(dir);

        // 接続先名は表示名だけ。アドレス (ホスト名) では引っかからない
        Assert.Empty(ConnectionLogQuery.Filter(records, [new(LogField.Target, LogMatch.Contains, "192.0.2")], true));
        Assert.Equal(2, ConnectionLogQuery.Filter(records, [new(LogField.Target, LogMatch.Equals, "web01")], true).Count);
        Assert.Equal(2, ConnectionLogQuery.Filter(records, [new(LogField.Address, LogMatch.Equals, "db01.example.invalid:3390")], true).Count);
    }

    [Fact]
    public void Describe_IsReadable_AndKeepsHiddenFieldsHidden()
    {
        using var dir = new TempDir();
        var records = WriteAndRead(dir, hideDb: true);

        var failed = records.Single(r => r.Entry.Event == ConnectionEvents.Failed);
        var rows = ConnectionLogQuery.Describe(failed).ToDictionary(r => r.Label, r => r.Value);
        Assert.Equal("失敗 (failed)", rows["出来事"]);
        Assert.Equal("(伏せています)", rows["接続先名"]);
        Assert.Equal("(伏せています)", rows["アドレス"]);
        Assert.Equal("(伏せています)", rows["ユーザー"]);
        Assert.StartsWith(HostEntry.ShortIdOf(Db.Id), rows["接続先ホスト ID"]);
        Assert.Equal("認証に失敗しました", rows["メッセージ"]);
        Assert.Equal("2026/12/01 10:00:00 (+09:00)", rows["日時"]);
        Assert.DoesNotContain("db01", ConnectionLogQuery.ToReadableText(failed).Replace(failed.FilePath, ""));

        var web = records.First(r => r.Entry.HostId == Web.Id);
        var webRows = ConnectionLogQuery.Describe(web).ToDictionary(r => r.Label, r => r.Value);
        Assert.Equal("web01", webRows["接続先名"]);
        Assert.Equal("192.0.2.10", webRows["アドレス"]);
        Assert.Equal("内蔵の保管庫", webRows["パスワードの取り出し元"]);
        Assert.False(webRows.ContainsKey("接続先を伏せた行"));
    }

    // ログビューアーが渡すのと同じ形 (表示名だけを返す)
    private static string? DisplayNameOf(Guid id, params HostEntry[] hosts) =>
        hosts.FirstOrDefault(h => h.Id == id)?.DisplayName;

    [Fact]
    public void HiddenRows_ShowAndFilterByCurrentDisplayName_ButKeepAddressAndUserHidden()
    {
        using var dir = new TempDir();
        var records = WriteAndRead(dir, hideDb: true);
        Func<Guid, string?> nameOf = id => DisplayNameOf(id, Web, Db);

        var byName = ConnectionLogQuery.Filter(records, [new(LogField.Target, LogMatch.Equals, "db01")], true, nameOf: nameOf);
        Assert.Equal(2, byName.Count);
        Assert.All(byName, r => Assert.True(r.Entry.TargetHidden));
        Assert.Equal(2, ConnectionLogQuery.Filter(records, [new(LogField.Any, LogMatch.Contains, "db01")], true, nameOf: nameOf).Count);

        // アドレスとユーザーは引かない
        Assert.Empty(ConnectionLogQuery.Filter(records, [new(LogField.Address, LogMatch.Contains, "db01")], true, nameOf: nameOf));
        Assert.Empty(ConnectionLogQuery.Filter(records, [new(LogField.Any, LogMatch.Contains, "db01.example")], true, nameOf: nameOf));
        Assert.Empty(ConnectionLogQuery.Filter(records, [new(LogField.UserName, LogMatch.Contains, "admin")], true, nameOf: nameOf));

        var failed = byName.Single(r => r.Entry.Event == ConnectionEvents.Failed);
        var rows = ConnectionLogQuery.Describe(failed, nameOf).ToDictionary(r => r.Label, r => r.Value);
        Assert.Equal("db01" + ConnectionLogQuery.LookedUpSuffix, rows["接続先名"]);
        Assert.Equal(ConnectionLogQuery.HiddenText, rows["アドレス"]);
        Assert.Equal(ConnectionLogQuery.HiddenText, rows["ユーザー"]);
        Assert.Equal("db01", ConnectionLogQuery.TargetNameOf(failed.Entry, nameOf, out var lookedUp));
        Assert.True(lookedUp);
        // ファイルの場所は除く (Windows の CI ではユーザー名 runneradmin がパスに入る)
        var text = ConnectionLogQuery.ToReadableText(failed, nameOf).Replace(failed.FilePath, "");
        Assert.Contains("接続先名: db01", text);
        Assert.DoesNotContain("db01.example", text);
        Assert.DoesNotContain("admin", text);

        // 名前を引いても、生ログ (ファイルの行) は変わらない
        Assert.All(byName, r => Assert.DoesNotContain("db01", r.RawLine));
    }

    [Fact]
    public void HiddenRows_StayHidden_WhenHostIsGoneOrHasNoDisplayName()
    {
        using var dir = new TempDir();
        var records = WriteAndRead(dir, hideDb: true);
        var failed = records.Single(r => r.Entry.Event == ConnectionEvents.Failed);

        // 消したホスト
        Assert.Equal(ConnectionLogQuery.HiddenText, ConnectionLogQuery.TargetNameOf(failed.Entry, id => DisplayNameOf(id, Web), out var gone));
        Assert.False(gone);

        // 表示名のないホスト (ホスト名を代わりに出さない)
        var noName = new HostEntry { Id = Db.Id, DisplayName = " ", HostName = Db.HostName };
        Assert.Equal(ConnectionLogQuery.HiddenText, ConnectionLogQuery.TargetNameOf(failed.Entry, id => DisplayNameOf(id, noName), out var blank));
        Assert.False(blank);
        Assert.Equal(ConnectionLogQuery.HiddenText, ConnectionLogQuery.Describe(failed, id => DisplayNameOf(id, noName)).Single(r => r.Label == "接続先名").Value);
    }

    [Fact]
    public void ShownRows_KeepLoggedName_AndAlsoMatchCurrentName()
    {
        using var dir = new TempDir();
        var records = WriteAndRead(dir);
        var renamed = new HostEntry { Id = Web.Id, DisplayName = "web01-new", HostName = Web.HostName };
        Func<Guid, string?> nameOf = id => DisplayNameOf(id, renamed, Db);

        var web = records.First(r => r.Entry.HostId == Web.Id);
        Assert.Equal("web01", ConnectionLogQuery.TargetNameOf(web.Entry, nameOf, out var lookedUp));
        Assert.False(lookedUp);
        Assert.Equal(2, ConnectionLogQuery.Filter(records, [new(LogField.Target, LogMatch.Equals, "web01-new")], true, nameOf: nameOf).Count);
    }

    [Fact]
    public void LogonFailure_HasJapaneseLabel()
    {
        Assert.Equal("パスワードかユーザー名が違う", ConnectionLogQuery.LogonFailureLabel("WrongCredentials"));
        Assert.Equal("Unknown", ConnectionLogQuery.LogonFailureLabel("Unknown"));
    }
}
