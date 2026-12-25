using HowdyRdp.Core.Connecting;
using HowdyRdp.Core.Credentials;
using HowdyRdp.Core.Models;
using HowdyRdp.Core.Storage;
using HowdyRdp.Core.Vault;

namespace HowdyRdp.Core.Tests;

/// <summary>接続の準備 (パスワードの取り出し → 保存がなければ入力 → 使わなかった理由のログ)。</summary>
public class ConnectFlowTests
{
    private sealed class Prompts : IConnectPrompts
    {
        public PasswordAnswer? Answer { get; set; }

        public bool FirstKeyOk { get; set; } = true;

        public int AskCount { get; private set; }

        public int FirstKeyCount { get; private set; }

        public PasswordAnswer? AskPassword(HostEntry host)
        {
            AskCount++;
            return Answer;
        }

        public bool ConfirmFirstKey()
        {
            FirstKeyCount++;
            return FirstKeyOk;
        }
    }

    private sealed class Setup : IDisposable
    {
        private readonly TempDir _dir = new();

        public Setup()
        {
            Keys = new FakeKeyProvider();
            Vault = new BuiltInVault(_dir.Paths, Keys);
            Hosts = new HostRepository(_dir.Paths);
            Log = new ConnectionLog(_dir.Paths);
            Flow = new ConnectFlow(
                Hosts,
                new CredentialSourceRegistry([new BuiltInCredentialSource(Vault), new KeePassXcCredentialSource(new FakeLinks(), new FakeKeePassXc { Running = false }.OpenAsync)]),
                Vault,
                Log,
                () => Now);
            Host = new HostEntry { DisplayName = "web-01", HostName = "web-01.example.invalid", UserName = "admin" };
            Hosts.Upsert(Host);
        }

        public FakeKeyProvider Keys { get; }

        public BuiltInVault Vault { get; }

        public HostRepository Hosts { get; }

        public ConnectionLog Log { get; }

        public ConnectFlow Flow { get; }

        public HostEntry Host { get; }

        public DateTimeOffset Now { get; set; } = new(2026, 12, 12, 10, 0, 0, TimeSpan.FromHours(9));

        public IReadOnlyList<ConnectionLogEntry> LogRows()
        {
            var files = Directory.Exists(Log.Directory) ? Directory.GetFiles(Log.Directory) : [];
            return files.SelectMany(ConnectionLog.Read).ToList();
        }

        public void Dispose()
        {
            Hosts.Dispose();
            _dir.Dispose();
        }
    }

    [Fact]
    public async Task Saved_ReturnsPassword_AndWritesNoLog()
    {
        using var s = new Setup();
        await s.Vault.SetPasswordAsync(s.Host.Id, "secret");
        var prompts = new Prompts();

        var prep = await s.Flow.PrepareAsync(s.Host, prompts);

        Assert.True(prep.IsReady);
        Assert.Equal("secret", prep.Password);
        Assert.Null(prep.Save);
        Assert.Equal(0, prompts.AskCount);
        Assert.Empty(s.LogRows());
    }

    [Fact]
    public async Task NotSaved_AsksPassword_AndConnectsWithoutSaving()
    {
        using var s = new Setup();
        var prompts = new Prompts { Answer = new PasswordAnswer("typed", SaveToVault: false) };

        var prep = await s.Flow.PrepareAsync(s.Host, prompts);

        Assert.True(prep.IsReady);
        Assert.Equal("typed", prep.Password);
        Assert.Null(prep.Save);
        Assert.False(s.Vault.HasPassword(s.Host.Id));
        Assert.Equal(0, s.Keys.SignCount);
    }

    [Fact]
    public async Task NotSaved_SaveChosen_FirstTime_ExplainsThenSavesWithHello()
    {
        using var s = new Setup();
        var prompts = new Prompts { Answer = new PasswordAnswer("typed", SaveToVault: true) };

        var prep = await s.Flow.PrepareAsync(s.Host, prompts);

        Assert.True(prep.IsReady);
        Assert.Equal(1, prompts.FirstKeyCount);
        Assert.Equal(VaultSaveStatus.Saved, prep.Save!.Status);
        Assert.Equal(1, s.Keys.CreateCount);
        Assert.Equal("typed", await s.Vault.GetPasswordAsync(s.Host.Id));
    }

    [Fact]
    public async Task NotSaved_FirstKeyDeclined_StillConnects()
    {
        using var s = new Setup();
        var prompts = new Prompts { Answer = new PasswordAnswer("typed", SaveToVault: true), FirstKeyOk = false };

        var prep = await s.Flow.PrepareAsync(s.Host, prompts);

        Assert.True(prep.IsReady);
        Assert.Equal("typed", prep.Password);
        Assert.Equal(VaultSaveStatus.Declined, prep.Save!.Status);
        Assert.Null(prep.Save.StatusText);
        Assert.Null(prep.Save.ErrorText);
        Assert.Equal(0, s.Keys.CreateCount);
        Assert.False(s.Vault.IsInitialized);
    }

    [Fact]
    public async Task NotSaved_SaveHelloCancelled_StillConnects()
    {
        using var s = new Setup();
        var other = new HostEntry { DisplayName = "web-02", HostName = "web-02.example.invalid" };
        s.Hosts.Upsert(other);
        await s.Vault.SetPasswordAsync(other.Id, "x"); // 鍵はもうある
        s.Keys.CancelNext = true;
        var prompts = new Prompts { Answer = new PasswordAnswer("typed", SaveToVault: true) };

        var prep = await s.Flow.PrepareAsync(s.Host, prompts);

        Assert.True(prep.IsReady);
        Assert.Equal(0, prompts.FirstKeyCount);
        Assert.Equal(VaultSaveStatus.Cancelled, prep.Save!.Status);
        Assert.Equal("本人確認がキャンセルされたので、保存していません。", prep.Save.StatusText);
        Assert.False(s.Vault.HasPassword(s.Host.Id));
    }

    [Fact]
    public async Task SaveInsideSkipTime_StillAsksHello()
    {
        using var s = new Setup();
        s.Vault.SkipDuration = TimeSpan.FromMinutes(5);
        var other = new HostEntry { DisplayName = "web-02", HostName = "web-02.example.invalid" };
        s.Hosts.Upsert(other);
        await s.Vault.SetPasswordAsync(other.Id, "x");
        await s.Vault.GetPasswordAsync(other.Id); // 省略時間に入る
        var before = s.Keys.SignCount;

        var prep = await s.Flow.PrepareAsync(s.Host, new Prompts { Answer = new PasswordAnswer("typed", SaveToVault: true) });

        Assert.Equal(VaultSaveStatus.Saved, prep.Save!.Status);
        Assert.Equal(before + 1, s.Keys.SignCount);
    }

    [Fact]
    public async Task InputCancelled_LogsCredentialNotUsed()
    {
        using var s = new Setup();

        var prep = await s.Flow.PrepareAsync(s.Host, new Prompts { Answer = null });

        Assert.Equal(ConnectPreparationStatus.InputCancelled, prep.Status);
        Assert.Null(prep.Password);
        Assert.Null(prep.StatusText);
        var row = Assert.Single(s.LogRows());
        Assert.Equal(ConnectionEvents.CredentialNotUsed, row.Event);
        Assert.Equal("パスワードの入力をキャンセルしました。", row.Message);
        Assert.Equal(s.Host.Id, row.HostId);
    }

    [Fact]
    public async Task HelloCancelled_LogsAndTellsStatus()
    {
        using var s = new Setup();
        await s.Vault.SetPasswordAsync(s.Host.Id, "secret");
        s.Keys.CancelNext = true;

        var prep = await s.Flow.PrepareAsync(s.Host, new Prompts());

        Assert.Equal(ConnectPreparationStatus.HelloCancelled, prep.Status);
        Assert.Null(prep.Password);
        Assert.Equal("本人確認がキャンセルされました。パスワードは取り出していません。", prep.StatusText);
        var row = Assert.Single(s.LogRows());
        Assert.Equal("本人確認がキャンセルされました。", row.Message);
    }

    [Fact]
    public async Task KeyMissing_FailsWithMessage_AndLogs()
    {
        using var s = new Setup();
        await s.Vault.SetPasswordAsync(s.Host.Id, "secret");
        await s.Keys.DeleteAsync();

        var prep = await s.Flow.PrepareAsync(s.Host, new Prompts());

        Assert.Equal(ConnectPreparationStatus.Failed, prep.Status);
        Assert.Contains("鍵が見つかりません", prep.Message);
        var row = Assert.Single(s.LogRows());
        Assert.Equal(prep.Message, row.Message);
    }

    [Fact]
    public async Task OtherSource_NotFound_DoesNotAskPassword()
    {
        using var s = new Setup();
        s.Host.Source = CredentialSourceKind.KeePassXc;
        s.Hosts.Upsert(s.Host);
        var prompts = new Prompts { Answer = new PasswordAnswer("typed", false) };

        var prep = await s.Flow.PrepareAsync(s.Host, prompts);

        Assert.Equal(ConnectPreparationStatus.Failed, prep.Status);
        Assert.Equal(0, prompts.AskCount);
        Assert.Single(s.LogRows());
    }

    [Fact]
    public async Task UsesEditedHost()
    {
        using var s = new Setup();
        var stale = new HostEntry { Id = s.Host.Id, DisplayName = "old", HostName = "old.example.invalid" };
        s.Host.HostName = "new.example.invalid";
        s.Hosts.Upsert(s.Host);

        var prep = await s.Flow.PrepareAsync(stale, new Prompts { Answer = new PasswordAnswer("typed", false) });

        Assert.Equal("new.example.invalid", prep.Host.HostName);
    }

    [Fact]
    public void MarkConnecting_SavesLastConnected()
    {
        using var s = new Setup();

        s.Flow.MarkConnecting(s.Host);

        Assert.Equal(s.Now, s.Hosts.Find(s.Host.Id)!.LastConnected);
    }

    [Fact]
    public async Task ForgetPassword_ClearsIt()
    {
        using var s = new Setup();
        var prep = await s.Flow.PrepareAsync(s.Host, new Prompts { Answer = new PasswordAnswer("typed", false) });

        prep.ForgetPassword();

        Assert.Null(prep.Password);
    }
}
