using HowdyRdp.Core.Models;
using HowdyRdp.Core.Storage;
using HowdyRdp.Core.Vault;

namespace HowdyRdp.Core.Tests;

public class HostListLockTests
{
    // テスト用の値 (本物ではない)
    private const string Master = "example-master_password-for-tests-only";

    private static HostEntry Sample() => new()
    {
        DisplayName = "検証用",
        HostName = "192.0.2.10",
        UserName = @"EXAMPLE\user",
        Notes = "メモ 1 行目\n2 行目",
    };

    [Fact]
    public void Unlocked_ByDefault_AndFileIsPlain()
    {
        using var dir = new TempDir();
        using var repo = new HostRepository(dir.Paths);
        repo.Upsert(Sample());

        Assert.Equal(HostListLockKind.None, repo.Lock);
        Assert.Equal(HostListLockKind.None, HostListLock.Detect(dir.Paths.HostsFile));
        Assert.Contains("192.0.2.10", File.ReadAllText(dir.Paths.HostsFile));
    }

    [Fact]
    public void MasterPassword_EncryptsWholeList_AndReopens()
    {
        using var dir = new TempDir();
        var host = Sample();
        using (var repo = new HostRepository(dir.Paths))
        {
            var group = repo.AddGroup("本番グループ");
            host.GroupId = group.Id;
            repo.Upsert(host);
            repo.SetLock(HostListLock.CreateWithPassword(Master));
        }

        var text = File.ReadAllText(dir.Paths.HostsFile);
        Assert.DoesNotContain("192.0.2.10", text);
        Assert.DoesNotContain("検証用", text);
        Assert.DoesNotContain("本番グループ", text);
        Assert.DoesNotContain("EXAMPLE", text);
        Assert.DoesNotContain("メモ", text);
        Assert.Equal(HostListLockKind.MasterPassword, HostListLock.Detect(dir.Paths.HostsFile));

        Assert.Throws<HostListUnlockException>(() => new HostRepository(dir.Paths));

        var header = HostListLock.ReadHeader(dir.Paths.HostsFile)!;
        using var reopened = new HostRepository(dir.Paths, HostListLock.UnlockWithPassword(header, Master));
        var loaded = reopened.Find(host.Id)!;
        Assert.Equal("192.0.2.10", loaded.HostName);
        Assert.Equal("メモ 1 行目\r\n2 行目", loaded.Notes);
        Assert.Equal("本番グループ", reopened.GroupOf(loaded)!.Name);
        Assert.Equal(HostListLockKind.MasterPassword, reopened.Lock);
    }

    [Fact]
    public void WrongMasterPassword_IsRejected()
    {
        using var dir = new TempDir();
        using (var repo = new HostRepository(dir.Paths))
        {
            repo.Upsert(Sample());
            repo.SetLock(HostListLock.CreateWithPassword(Master));
        }

        var header = HostListLock.ReadHeader(dir.Paths.HostsFile)!;
        var ex = Assert.Throws<HostListUnlockException>(
            () => new HostRepository(dir.Paths, HostListLock.UnlockWithPassword(header, Master + "x")));
        Assert.Contains("マスターパスワードが違います", ex.Message);
    }

    [Fact]
    public void ChangesAfterUnlock_StayEncrypted()
    {
        using var dir = new TempDir();
        using (var repo = new HostRepository(dir.Paths))
        {
            repo.SetLock(HostListLock.CreateWithPassword(Master));
            repo.Upsert(Sample());
        }

        Assert.DoesNotContain("192.0.2.10", File.ReadAllText(dir.Paths.HostsFile));
        var header = HostListLock.ReadHeader(dir.Paths.HostsFile)!;
        using var reopened = new HostRepository(dir.Paths, HostListLock.UnlockWithPassword(header, Master));
        Assert.Single(reopened.All);
    }

    [Fact]
    public async Task Hello_EncryptsAndReopens_AndKeyChangeIsRejected()
    {
        using var dir = new TempDir();
        var keys = new FakeKeyProvider();
        using (var repo = new HostRepository(dir.Paths))
        {
            repo.Upsert(Sample());
            repo.SetLock(await HostListLock.CreateWithHelloAsync(keys));
        }

        Assert.Equal(1, keys.CreateCount);
        Assert.DoesNotContain("192.0.2.10", File.ReadAllText(dir.Paths.HostsFile));
        Assert.Equal(HostListLockKind.WindowsHello, HostListLock.Detect(dir.Paths.HostsFile));

        var header = HostListLock.ReadHeader(dir.Paths.HostsFile)!;
        using (var reopened = new HostRepository(dir.Paths, await HostListLock.UnlockWithHelloAsync(header, keys)))
        {
            Assert.Single(reopened.All);
        }

        keys.ReplaceSecret();
        var key = await HostListLock.UnlockWithHelloAsync(header, keys);
        Assert.Throws<HostListUnlockException>(() => new HostRepository(dir.Paths, key));
    }

    [Fact]
    public async Task Hello_LockedList_CannotBeOpenedWithPassword()
    {
        using var dir = new TempDir();
        using (var repo = new HostRepository(dir.Paths))
        {
            repo.SetLock(await HostListLock.CreateWithHelloAsync(new FakeKeyProvider()));
        }

        var header = HostListLock.ReadHeader(dir.Paths.HostsFile)!;
        Assert.Throws<HostListUnlockException>(() => HostListLock.UnlockWithPassword(header, Master));
    }

    [Fact]
    public void TurningLockOff_WritesPlainAgain()
    {
        using var dir = new TempDir();
        using (var repo = new HostRepository(dir.Paths))
        {
            repo.Upsert(Sample());
            repo.SetLock(HostListLock.CreateWithPassword(Master));
            repo.SetLock(null);
            Assert.Equal(HostListLockKind.None, repo.Lock);
        }

        Assert.Equal(HostListLockKind.None, HostListLock.Detect(dir.Paths.HostsFile));
        using var reopened = new HostRepository(dir.Paths);
        Assert.Equal("192.0.2.10", reopened.All.Single().HostName);
    }

    [Fact]
    public async Task SwitchingFromPasswordToHello_ReencryptsWithTheNewKey()
    {
        using var dir = new TempDir();
        var keys = new FakeKeyProvider();
        using (var repo = new HostRepository(dir.Paths))
        {
            repo.Upsert(Sample());
            repo.SetLock(HostListLock.CreateWithPassword(Master));
            repo.SetLock(await HostListLock.CreateWithHelloAsync(keys));
        }

        var header = HostListLock.ReadHeader(dir.Paths.HostsFile)!;
        Assert.Equal(HostListLockKind.WindowsHello, header.Lock);
        using var reopened = new HostRepository(dir.Paths, await HostListLock.UnlockWithHelloAsync(header, keys));
        Assert.Single(reopened.All);
    }

    [Theory]
    [InlineData("short")]
    [InlineData("has space in the master password 1234567890")]
    [InlineData("パスワードパスワードパスワードパスワードパスワードパスワードパスワード")]
    public void MasterPassword_FollowsThePassphraseRules(string bad)
    {
        Assert.NotNull(HostListLock.ValidateMasterPassword(bad));
        Assert.Throws<ArgumentException>(() => HostListLock.CreateWithPassword(bad));
    }

    [Fact]
    public void MasterPassword_RuleMessage_SaysMasterPassword()
    {
        Assert.Contains("マスターパスワード", HostListLock.ValidateMasterPassword("short"));
        Assert.Null(HostListLock.ValidateMasterPassword(Master));
    }

    [Fact]
    public void Notes_AreKeptAndTrimmed()
    {
        using var dir = new TempDir();
        using var repo = new HostRepository(dir.Paths);
        var host = new HostEntry { HostName = "host.example.invalid", Notes = new string('a', HostEntry.MaxNotesLength + 10) + "\n" };
        repo.Upsert(host);
        Assert.Equal(HostEntry.MaxNotesLength, repo.Find(host.Id)!.Notes.Length);

        var plain = new HostEntry { HostName = "host2.example.invalid", Notes = "1\r2\n3\r\n" };
        repo.Upsert(plain);
        using var reopened = new HostRepository(dir.Paths);
        Assert.Equal("1\r\n2\r\n3", reopened.Find(plain.Id)!.Notes);
    }

    [Fact]
    public async Task ConfirmCurrentLock_ChecksPasswordOrHello()
    {
        using var dir = new TempDir();
        using var repo = new HostRepository(dir.Paths);
        Assert.True(await repo.ConfirmCurrentLockAsync(null, null));

        repo.SetLock(HostListLock.CreateWithPassword(Master));
        Assert.True(await repo.ConfirmCurrentLockAsync(Master, null));
        Assert.False(await repo.ConfirmCurrentLockAsync(Master + "x", null));
        Assert.False(await repo.ConfirmCurrentLockAsync(null, null));

        var keys = new FakeKeyProvider();
        repo.SetLock(await HostListLock.CreateWithHelloAsync(keys));
        Assert.True(await repo.ConfirmCurrentLockAsync(null, keys));
        keys.ReplaceSecret();
        Assert.False(await repo.ConfirmCurrentLockAsync(null, keys));
    }
}
