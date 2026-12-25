using HowdyRdp.Core.Credentials;
using HowdyRdp.Core.KeePassXc;
using HowdyRdp.Core.Models;

namespace HowdyRdp.Core.Tests;

/// <summary>KeePassXC からの取り出し (関連付け → 確認 → エントリを選ぶ)。相手は <see cref="FakeKeePassXc"/>。</summary>
public class KeePassXcCredentialSourceTests
{
    private const string Url = "rdp://web-01.example.invalid";

    private sealed class Prompts : IKeePassXcPrompts
    {
        public List<string> Shown { get; } = [];

        public Func<IReadOnlyList<KeePassXcLogin>, KeePassXcChoice?> Choice { get; set; } = _ => null;

        public IReadOnlyList<KeePassXcLogin>? Offered { get; private set; }

        public Action<KeePassXcWait, Action>? Waiting { get; set; }

        public IDisposable ShowWaiting(HostEntry host, KeePassXcWait wait, Action cancel)
        {
            Shown.Add($"{wait}");
            Waiting?.Invoke(wait, cancel);
            return new Closing(() => Shown.Add($"-{wait}"));
        }

        public KeePassXcChoice? Choose(HostEntry host, IReadOnlyList<KeePassXcLogin> logins)
        {
            Offered = logins;
            return Choice(logins);
        }

        private sealed class Closing(Action close) : IDisposable
        {
            public void Dispose() => close();
        }
    }

    private sealed class Setup
    {
        public Setup()
        {
            Source = new KeePassXcCredentialSource(Links, Server.OpenAsync, TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(5)) { Prompts = Prompts };
        }

        public FakeKeePassXc Server { get; } = new();

        public FakeLinks Links { get; } = new();

        public Prompts Prompts { get; } = new();

        public KeePassXcCredentialSource Source { get; }

        public HostEntry Host { get; } = new() { DisplayName = "web-01", HostName = "web-01.example.invalid", UserName = "admin" };

        public Task<CredentialResult> GetAsync() => Source.GetPasswordAsync(Host);
    }

    [Fact]
    public async Task FirstTime_Associates_AndRemembersTheLink()
    {
        var s = new Setup();
        s.Server.Add(Url, "admin", "p\"w\\日本語😀");

        var first = await s.GetAsync();
        var second = await s.GetAsync();

        Assert.Equal(CredentialStatus.Ok, first.Status);
        Assert.Equal("p\"w\\日本語😀", first.Password);
        Assert.Equal("p\"w\\日本語😀", second.Password);
        Assert.Single(s.Server.Links);
        Assert.Single(s.Links.Saved);
        Assert.Equal(["Associate", "-Associate", "Allow", "-Allow", "Allow", "-Allow"], s.Prompts.Shown);
        Assert.Contains($"get-logins {Url}:3389", s.Server.Requests);
    }

    [Fact]
    public async Task LinkRemovedInKeePassXc_AsksAgain_AndKeepsOtherLinks()
    {
        var s = new Setup();
        s.Server.Add(Url, "admin", "pw");
        s.Links.Saved = [new KeePassXcAssociation("別のデータベース", "key")];

        Assert.Equal("pw", (await s.GetAsync()).Password);

        Assert.Equal(2, s.Links.Saved.Count);
        Assert.Equal("別のデータベース", s.Links.Saved[1].Id);
    }

    [Fact]
    public async Task Links_DoNotGrowForever()
    {
        var s = new Setup();
        s.Server.Add(Url, "admin", "pw");
        for (var i = 0; i < 20; i++)
        {
            await s.GetAsync();
            s.Server.Links.Clear();
        }

        Assert.Equal(8, s.Links.Saved.Count);
    }

    [Fact]
    public async Task Locked_WaitsUntilUnlocked_ThenContinues()
    {
        var s = new Setup();
        s.Server.Add(Url, "admin", "pw");
        s.Server.Locked = true;
        s.Prompts.Waiting = (wait, cancel) =>
        {
            if (wait == KeePassXcWait.Unlock)
            {
                _ = Task.Run(s.Server.UnlockAsync);
            }
        };

        Assert.Equal("pw", (await s.GetAsync()).Password);
        Assert.Equal("get-databasehash unlock", s.Server.Requests[1]);
        Assert.Equal(["Unlock", "-Unlock", "Associate"], s.Prompts.Shown.Take(3));
    }

    [Fact]
    public async Task NeverUnlocked_SaysSo()
    {
        var s = new Setup();
        s.Server.Locked = true;
        var source = new KeePassXcCredentialSource(s.Links, s.Server.OpenAsync, TimeSpan.FromSeconds(5), TimeSpan.FromMilliseconds(200));

        var result = await source.GetPasswordAsync(s.Host);

        Assert.Equal(CredentialStatus.Unavailable, result.Status);
        Assert.Contains("ロックが解除されなかった", result.Message);
    }

    [Fact]
    public async Task CancelledWhileWaiting_Stops()
    {
        var s = new Setup();
        s.Server.Add(Url, "admin", "pw");
        s.Server.AnswerAfter = new TaskCompletionSource().Task;
        s.Prompts.Waiting = (wait, cancel) =>
        {
            if (wait == KeePassXcWait.Allow)
            {
                cancel();
            }
        };

        var result = await s.GetAsync();

        Assert.Equal(CredentialStatus.Cancelled, result.Status);
        Assert.Null(result.Password);
        Assert.Equal("-Allow", s.Prompts.Shown[^1]);
    }

    [Fact]
    public async Task NoAnswer_TimesOut()
    {
        var s = new Setup();
        s.Server.Add(Url, "admin", "pw");
        s.Server.AnswerAfter = new TaskCompletionSource().Task;
        var source = new KeePassXcCredentialSource(s.Links, s.Server.OpenAsync, TimeSpan.FromSeconds(5), TimeSpan.FromMilliseconds(500));

        var result = await source.GetPasswordAsync(s.Host);

        Assert.Equal(CredentialStatus.Failed, result.Status);
        Assert.Contains("返事がありません", result.Message);
    }

    [Fact]
    public async Task NotRunning_TellsHowToTurnItOn()
    {
        var s = new Setup();
        s.Server.Running = false;

        var result = await s.GetAsync();

        Assert.Equal(CredentialStatus.Unavailable, result.Status);
        Assert.Contains("ブラウザー統合", result.Message);
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task Denied_IsCancelled_AndGivesNothing(bool associate, bool access)
    {
        var s = new Setup();
        s.Server.Add(Url, "admin", "pw");
        s.Server.AllowAssociate = associate;
        s.Server.AllowAccess = access;

        var result = await s.GetAsync();

        Assert.Equal(CredentialStatus.Cancelled, result.Status);
        Assert.Null(result.Password);
        Assert.Contains("許可されなかった", result.Message);
    }

    [Fact]
    public async Task ReplyWithAnotherNonce_IsRejected()
    {
        var s = new Setup();
        s.Server.Add(Url, "admin", "pw");
        s.Server.WrongNonce = true;

        Assert.Equal(CredentialStatus.Failed, (await s.GetAsync()).Status);
    }

    [Fact]
    public async Task NoEntry_ShowsTheUrl_ButTheLogDoesNot()
    {
        var s = new Setup();

        var result = await s.GetAsync();

        Assert.Equal(CredentialStatus.NotFound, result.Status);
        Assert.Contains(Url, result.Message);
        Assert.DoesNotContain("web-01", result.LogMessage);
    }

    [Fact]
    public async Task OtherUsersEntry_IsNotUsed()
    {
        var s = new Setup();
        s.Server.Add(Url, "someone", "pw");

        var result = await s.GetAsync();

        Assert.Equal(CredentialStatus.NotFound, result.Status);
        Assert.Null(result.Password);
        Assert.Contains("「someone」", result.Message);
        Assert.DoesNotContain("someone", result.LogMessage);
        Assert.DoesNotContain("admin", result.LogMessage);
    }

    [Theory]
    [InlineData("admin", "admin,ADMIN2,EXAMPLE\\admin", "admin")]
    [InlineData("ADMIN", "admin,EXAMPLE\\admin", "admin")]
    [InlineData("admin", "EXAMPLE\\admin,other", "EXAMPLE\\admin")]
    [InlineData("EXAMPLE\\admin", "admin,other", "admin")]
    [InlineData("EXAMPLE\\admin", "admin@example.invalid,other", "admin@example.invalid")]
    [InlineData("EXAMPLE\\admin", "OTHER\\admin", "")]
    [InlineData("admin@example.invalid", "OTHER\\admin,example\\admin", "example\\admin")]
    [InlineData("EXAMPLE\\admin", "admin@partner.invalid,other", "?admin@partner.invalid")]
    [InlineData("admin@a.invalid", "admin@b.invalid", "")]
    [InlineData(".\\admin", "admin", "admin")]
    [InlineData("admin", "other,(空)", "(空)")]
    [InlineData("", "a,b", "a,b")]
    public void MatchUser_PicksTheClosest(string wanted, string entries, string expected)
    {
        var logins = entries.Split(',').Select(u => new KeePassXcLogin(u, u == "(空)" ? "" : u, "pw", "", "")).ToList();

        var (found, sure) = KeePassXcCredentialSource.MatchUser(logins, wanted);

        // 「?」は、だまって使わず、選んでもらうもの
        Assert.Equal(expected, (sure || found.Count == 0 ? "" : "?") + string.Join(",", found.Select(l => l.Title)));
    }

    [Fact]
    public async Task Several_AreAsked_AndTheChoiceIsRemembered()
    {
        var s = new Setup();
        s.Host.UserName = "";
        s.Server.Add(Url, "taro", "pw-1", "一般", "id-1");
        s.Server.Add(Url, "admin", "pw-2", "管理者", "id-2");
        s.Prompts.Choice = logins => new KeePassXcChoice(logins[1], Remember: true);

        var chosen = await s.GetAsync();
        s.Host.KeePassXcEntry = chosen.EntryToRemember;
        s.Prompts.Choice = _ => throw new InvalidOperationException("もう聞かないはず");
        var again = await s.GetAsync();

        Assert.Equal(("pw-2", "admin", "id-2"), (chosen.Password, chosen.UserName, chosen.EntryToRemember));
        Assert.Equal(("pw-2", "admin", null), (again.Password, again.UserName, again.EntryToRemember));
    }

    /// <summary>選んでおいたエントリがなくなったら、残りが 1 つでも、だまって別の人のものを使わない。</summary>
    [Fact]
    public async Task RememberedEntryGone_AsksEvenForOne()
    {
        var s = new Setup();
        s.Host.UserName = "";
        s.Host.KeePassXcEntry = "gone";
        s.Server.Add(Url, "taro", "pw", uuid: "id-1");

        Assert.Equal(CredentialStatus.Cancelled, (await s.GetAsync()).Status);
        Assert.Single(s.Prompts.Offered!);
        s.Prompts.Choice = logins => new KeePassXcChoice(logins[0], Remember: true);
        Assert.Equal("id-1", (await s.GetAsync()).EntryToRemember);
    }

    [Fact]
    public async Task UnsureDomain_AsksEvenForOne()
    {
        var s = new Setup();
        s.Host.UserName = @"EXAMPLE\admin";
        s.Server.Add(Url, "admin@partner.invalid", "pw");

        Assert.Equal(CredentialStatus.Cancelled, (await s.GetAsync()).Status);
        Assert.Single(s.Prompts.Offered!);
    }

    /// <summary>KeePassXC が固まって、送ったものを読まないとき。</summary>
    [Fact]
    public async Task FrozenWhileSending_TimesOut()
    {
        var s = new Setup();
        var source = new KeePassXcCredentialSource(s.Links, _ => Task.FromResult<Stream>(new NeverWrites()), TimeSpan.FromMilliseconds(200), TimeSpan.FromSeconds(5));

        var result = await source.GetPasswordAsync(s.Host).WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(CredentialStatus.Failed, result.Status);
        Assert.Contains("返事がありません", result.Message);
    }

    private sealed class NeverWrites : MemoryStream
    {
        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default) =>
            await Task.Delay(Timeout.Infinite, cancellationToken);
    }

    [Fact]
    public async Task Several_NotChosen_IsCancelled()
    {
        var s = new Setup();
        s.Server.Add(Url, "admin", "pw-1");
        s.Server.Add(Url, "admin", "pw-2");

        Assert.Equal(CredentialStatus.Cancelled, (await s.GetAsync()).Status);
        Assert.Equal(2, s.Prompts.Offered!.Count);
    }

    [Fact]
    public async Task SameEntryTwice_IsNotAsked()
    {
        var s = new Setup();
        s.Server.Add(Url, "admin", "pw");
        s.Server.Add(Url, "admin", "pw");

        Assert.Equal("pw", (await s.GetAsync()).Password);
        Assert.Null(s.Prompts.Offered);
    }

    [Fact]
    public async Task EmptyPassword_IsNotUsed()
    {
        var s = new Setup();
        s.Server.Add(Url, "admin", "");

        Assert.Equal(CredentialStatus.NotFound, (await s.GetAsync()).Status);
    }

    [Theory]
    [InlineData("server01", 3389, "rdp://server01:3389")]
    [InlineData("192.0.2.1", 3390, "rdp://192.0.2.1:3390")]
    [InlineData("2001:db8::5", 3389, "rdp://[2001:db8::5]:3389")]
    [InlineData("[2001:db8::5]", 3389, "rdp://[2001:db8::5]:3389")]
    public void Url_HasThePort(string host, int port, string expected) =>
        Assert.Equal(expected, KeePassXcCredentialSource.UrlFor(new HostEntry { HostName = host, Port = port }));

    [Fact]
    public void Secrets_AreNotInToString()
    {
        Assert.DoesNotContain("secret", new KeePassXcAssociation("id", "secret").ToString());
        Assert.DoesNotContain("secret", new KeePassXcLogin("t", "u", "secret", "g", "id").ToString());
        Assert.DoesNotContain("secret", CredentialResult.Success("secret").ToString());
        Assert.DoesNotContain("secret", new KeePassXcChoice(new KeePassXcLogin("t", "u", "secret", "g", "id"), true).ToString());
    }
}
