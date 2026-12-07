using HowdyRdp.Core.Models;
using HowdyRdp.Core.Storage;
using HowdyRdp.Core.Transfer;
using HowdyRdp.Core.Vault;

namespace HowdyRdp.Core.Tests;

/// <summary>バックアップの読み戻しで、グループのホスト・色・メモ・パスワードが戻るか。</summary>
public class ImportGroupedHostsTests
{
    /// <summary>32 文字以上のパスフレーズ (テスト用)。</summary>
    private const string LongPass = "correct-horse-battery-staple_example-only";

    /// <summary>
    /// グループのホストと、同じ接続先 (ホスト名・ポート・ユーザー名) でグループなしのホストがある一覧。
    /// 0.1.29 までは、空の一覧に取り込むと後のホストが先のホストを上書きしていた。
    /// </summary>
    private static (HostRepository Repo, HostEntry InGroup, HostEntry Loose, HostEntry Other, HostGroup Group) SeedWithTwins(TempDir dir)
    {
        var repo = new HostRepository(dir.Paths);
        var group = repo.AddGroup("main", "#E48E8B");
        var inGroup = new HostEntry { DisplayName = "jumpbox", HostName = "192.0.2.20", UserName = "user", GroupId = group.Id, Color = "#8BE4A1", Notes = "1 行目\r\n2 行目" };
        var loose = new HostEntry { DisplayName = "jumpbox (試験)", HostName = "192.0.2.20", UserName = "user" };
        var other = new HostEntry { DisplayName = "web", HostName = "web.example.invalid", Port = 3390, UserName = "user" };
        repo.Upsert(inGroup);
        repo.Upsert(loose);
        repo.Upsert(other);
        return (repo, inGroup, loose, other, group);
    }

    private static void AssertRestored(HostRepository target, HostEntry inGroup, HostEntry loose, HostEntry other)
    {
        Assert.Equal(3, target.All.Count);
        var g = target.Find(inGroup.Id)!;
        Assert.Equal("jumpbox", g.DisplayName);
        Assert.Equal("main", target.GroupOf(g)?.Name);
        Assert.Equal("#E48E8B", target.GroupOf(g)?.Color);
        Assert.Equal("#8BE4A1", g.Color);
        Assert.Equal("1 行目\r\n2 行目", g.Notes);
        Assert.Null(target.GroupOf(target.Find(loose.Id)!));
        Assert.Equal(3390, target.Find(other.Id)!.Port);
    }

    [Theory]
    [InlineData(ImportConflictMode.Overwrite)]
    [InlineData(ImportConflictMode.Skip)]
    [InlineData(ImportConflictMode.AddAsNew)]
    public async Task Passphrase_RestoresGroupedHosts_ColorsNotesAndPasswords_IntoAnEmptyList(ImportConflictMode mode)
    {
        using var dir = new TempDir();
        var (repo, inGroup, loose, other, _) = SeedWithTwins(dir);
        var vault = new BuiltInVault(dir.Paths, new FakeKeyProvider());
        await vault.SetPasswordAsync(inGroup.Id, "example-password-group");
        await vault.SetPasswordAsync(loose.Id, "example-password-loose");

        var doc = HostImporter.CreateExport(repo, null, null);
        doc.PasswordsForPassphrase = (await vault.ExportPlainAsync(repo.All.Select(h => h.Id))).ToDictionary(p => p.Key.ToString("D"), p => p.Value);
        var path = Path.Combine(dir.Path, "export.json");
        await HostExportFile.WriteAsync(path, doc, ExportProtection.Passphrase, LongPass);

        // 空の一覧 (「忘れたとき」で作り直したあとなど) に取り込む
        using var other2 = new TempDir();
        var target = new HostRepository(other2.Paths);
        var targetVault = new BuiltInVault(other2.Paths, new FakeKeyProvider());
        var opened = HostExportFile.DecryptWithPassphrase(HostExportFile.Read(path).Encrypted!, LongPass);
        Assert.Equal(0, HostImporter.Preview(target, opened).Conflicts);
        var result = HostImporter.Apply(target, opened, mode);
        Assert.Equal(3, result.Added);
        Assert.Equal(1, result.GroupsAdded);
        Assert.Equal(2, await targetVault.ImportPlainAsync(HostImporter.MapPlainPasswords(opened, result)));

        AssertRestored(target, inGroup, loose, other);
        AssertRestored(new HostRepository(other2.Paths), inGroup, loose, other);
        Assert.Equal("example-password-group", await targetVault.GetPasswordAsync(inGroup.Id));
        Assert.Equal("example-password-loose", await targetVault.GetPasswordAsync(loose.Id));
    }

    [Fact]
    public async Task Hello_RestoresGroupedHosts_AfterLosingHostsGroupsAndVault()
    {
        using var dir = new TempDir();
        var keys = new FakeKeyProvider();
        var (repo, inGroup, loose, other, group) = SeedWithTwins(dir);
        var vault = new BuiltInVault(dir.Paths, keys);
        await vault.SetPasswordAsync(inGroup.Id, "example-password-group");

        var path = Path.Combine(dir.Path, "export.json");
        await HostExportFile.WriteAsync(path, HostImporter.CreateExport(repo, vault.ExportEncrypted(repo.All.Select(h => h.Id)), null), ExportProtection.Hello, keyProvider: keys);

        foreach (var h in repo.All.ToList())
        {
            repo.Remove(h.Id);
        }

        repo.RemoveGroup(group.Id);
        File.Delete(dir.Paths.VaultFile);

        var doc = await HostExportFile.DecryptWithHelloAsync(HostExportFile.Read(path).Encrypted!, keys);
        var result = HostImporter.Apply(repo, doc, ImportConflictMode.Overwrite);
        var fresh = new BuiltInVault(dir.Paths, keys);
        Assert.Equal(1, await fresh.ImportEncryptedAsync(doc.Passwords!, result.PasswordMap));

        AssertRestored(repo, inGroup, loose, other);
        Assert.Equal("example-password-group", await fresh.GetPasswordAsync(inGroup.Id));
    }

    [Fact]
    public void Overwrite_IntoTheSameList_KeepsEachHostItsOwn()
    {
        using var dir = new TempDir();
        var (repo, inGroup, loose, other, _) = SeedWithTwins(dir);
        var doc = HostImporter.CreateExport(repo, null, null);

        // 一覧を変えてから戻す
        var changed = repo.Find(inGroup.Id)!.Clone();
        changed.GroupId = null;
        changed.Notes = null;
        repo.Upsert(changed);

        Assert.Equal(3, HostImporter.Preview(repo, doc).Conflicts);
        var result = HostImporter.Apply(repo, doc, ImportConflictMode.Overwrite);
        Assert.Equal(3, result.Replaced);
        AssertRestored(repo, inGroup, loose, other);
    }

    [Fact]
    public void TwinsInTheFile_DoNotBothTakeOneExistingHost()
    {
        using var dir = new TempDir();
        var (repo, inGroup, loose, other, _) = SeedWithTwins(dir);
        var doc = HostImporter.CreateExport(repo, null, null);

        // 別の PC の一覧に、同じ接続先のホストが 1 件だけある
        using var other2 = new TempDir();
        var target = new HostRepository(other2.Paths);
        var mine = new HostEntry { DisplayName = "my jumpbox", HostName = "192.0.2.20", UserName = "user" };
        target.Upsert(mine);

        var result = HostImporter.Apply(target, doc, ImportConflictMode.Overwrite);
        Assert.Equal(1, result.Replaced);
        Assert.Equal(2, result.Added);
        Assert.Equal(3, target.All.Count);
        Assert.Equal("jumpbox", target.Find(mine.Id)!.DisplayName);
        Assert.Contains(target.All, h => h.DisplayName == "jumpbox (試験)");
    }
}
