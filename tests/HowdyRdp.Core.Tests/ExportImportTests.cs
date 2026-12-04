using System.Security.Cryptography;
using HowdyRdp.Core.Models;
using HowdyRdp.Core.Storage;
using HowdyRdp.Core.Transfer;
using HowdyRdp.Core.Vault;

namespace HowdyRdp.Core.Tests;

public class ExportImportTests
{
    private const string Secret = "example-password-1";

    /// <summary>32 文字以上のパスフレーズ。</summary>
    private const string LongPass = "correct-horse-battery-staple_example-only";

    private static (HostRepository Repo, HostEntry Host, HostGroup Group) Seed(TempDir dir)
    {
        var repo = new HostRepository(dir.Paths);
        var group = repo.AddGroup("本番", "#E53935");
        var host = new HostEntry
        {
            DisplayName = "検証用",
            HostName = "host.example.invalid",
            UserName = @"EXAMPLE\user",
            GroupId = group.Id,
            Color = "#1E88E5",
            Rdp = new RdpOptions { DesktopWidth = 1280, DesktopHeight = 720 },
        };
        repo.Upsert(host);
        return (repo, host, group);
    }

    [Fact]
    public async Task PlainExport_HasHostsGroupsColors_AndNoPassword()
    {
        using var dir = new TempDir();
        var (repo, host, _) = Seed(dir);
        var keys = new FakeKeyProvider();
        var vault = new BuiltInVault(dir.Paths, keys);
        await vault.SetPasswordAsync(host.Id, Secret);

        var path = Path.Combine(dir.Path, "export.json");
        var doc = HostImporter.CreateExport(repo, vault.ExportEncrypted(repo.All.Select(h => h.Id)), "test");
        await HostExportFile.WriteAsync(path, doc, ExportProtection.None);

        var text = File.ReadAllText(path);
        Assert.DoesNotContain(Secret, text);
        Assert.Contains("本番", text);
        Assert.Contains("#1E88E5", text);
        Assert.Contains("1280", text);

        var read = HostExportFile.Read(path);
        Assert.NotNull(read.Document);
        Assert.Single(read.Document.Hosts);
        Assert.Single(read.Document.Passwords!.Items);
    }

    [Fact]
    public async Task SamePc_RestoresPasswordsAfterLosingHostsAndVault()
    {
        using var dir = new TempDir();
        var (repo, host, _) = Seed(dir);
        var keys = new FakeKeyProvider();
        var vault = new BuiltInVault(dir.Paths, keys);
        await vault.SetPasswordAsync(host.Id, Secret);
        var doc = HostImporter.CreateExport(repo, vault.ExportEncrypted([host.Id]), null);

        // ホスト一覧と保管庫のファイルが消えた (Hello の鍵は残っている)
        File.Delete(dir.Paths.HostsFile);
        File.Delete(dir.Paths.VaultFile);
        var repo2 = new HostRepository(dir.Paths);
        var vault2 = new BuiltInVault(dir.Paths, keys);

        var result = HostImporter.Apply(repo2, doc, ImportConflictMode.Overwrite);
        var count = await vault2.ImportEncryptedAsync(doc.Passwords!, result.PasswordMap);

        Assert.Equal(1, result.Added);
        Assert.Equal(1, result.GroupsAdded);
        Assert.Equal(1, count);
        Assert.Equal(Secret, await vault2.GetPasswordAsync(host.Id));
        Assert.Equal("#E53935", repo2.ColorOf(new HostEntry { GroupId = repo2.Find(host.Id)!.GroupId }));
    }

    [Fact]
    public async Task AddAsNew_ReencryptsPasswordUnderTheNewId()
    {
        using var dir = new TempDir();
        var (repo, host, _) = Seed(dir);
        var vault = new BuiltInVault(dir.Paths, new FakeKeyProvider());
        await vault.SetPasswordAsync(host.Id, Secret);
        var doc = HostImporter.CreateExport(repo, vault.ExportEncrypted([host.Id]), null);

        var result = HostImporter.Apply(repo, doc, ImportConflictMode.AddAsNew);
        await vault.ImportEncryptedAsync(doc.Passwords!, result.PasswordMap);

        Assert.Equal(2, repo.All.Count);
        Assert.Single(repo.Groups); // 同じグループを使う
        var copy = repo.All.Single(h => h.Id != host.Id);
        Assert.Equal(Secret, await vault.GetPasswordAsync(copy.Id));
    }

    [Fact]
    public async Task Skip_KeepsExistingHost()
    {
        using var dir = new TempDir();
        var (repo, host, _) = Seed(dir);
        var doc = HostImporter.CreateExport(repo, null, null);
        var current = repo.Find(host.Id)!.Clone();
        current.DisplayName = "変えた名前";
        repo.Upsert(current);

        var result = HostImporter.Apply(repo, doc, ImportConflictMode.Skip);

        Assert.Equal(1, result.Skipped);
        Assert.Equal("変えた名前", repo.Find(host.Id)!.DisplayName);
        Assert.Empty(result.PasswordMap);
        await Task.CompletedTask;
    }

    [Fact]
    public void Conflict_IsFoundByHostPortAndUser_WhenIdsDiffer()
    {
        using var dir = new TempDir();
        var (repo, host, _) = Seed(dir);
        var other = host.Clone();
        other.Id = Guid.NewGuid();
        other.HostName = "HOST.example.invalid";

        Assert.Equal(host.Id, HostImporter.FindExisting(repo, other)!.Id);
        var doc = new HostExportDocument { Hosts = [other] };
        Assert.Equal(1, HostImporter.Preview(repo, doc).Conflicts);
    }

    [Fact]
    public async Task OtherPc_CannotOpenExportedPasswords()
    {
        using var dir = new TempDir();
        var (repo, host, _) = Seed(dir);
        var vault = new BuiltInVault(dir.Paths, new FakeKeyProvider());
        await vault.SetPasswordAsync(host.Id, Secret);
        var doc = HostImporter.CreateExport(repo, vault.ExportEncrypted([host.Id]), null);

        using var other = new TempDir();
        var otherKeys = new FakeKeyProvider();
        await otherKeys.CreateAsync();
        var otherRepo = new HostRepository(other.Paths);
        var otherVault = new BuiltInVault(other.Paths, otherKeys);
        var result = HostImporter.Apply(otherRepo, doc, ImportConflictMode.Overwrite);

        var ex = await Assert.ThrowsAsync<VaultKeyException>(() => otherVault.ImportEncryptedAsync(doc.Passwords!, result.PasswordMap));
        Assert.Equal(VaultKeyError.KeyMismatch, ex.Error);
        Assert.Single(otherRepo.All); // ホストは取り込めている
        Assert.False(otherVault.HasPassword(host.Id));
    }

    [Fact]
    public async Task Passphrase_RoundTrip_AndWrongPassphraseFails()
    {
        using var dir = new TempDir();
        var (repo, _, _) = Seed(dir);
        var path = Path.Combine(dir.Path, "export.json");
        await HostExportFile.WriteAsync(path, HostImporter.CreateExport(repo, null, null), ExportProtection.Passphrase, LongPass);

        var text = File.ReadAllText(path);
        Assert.DoesNotContain("host.example.invalid", text);
        Assert.Contains("PBKDF2-SHA256", text);

        var read = HostExportFile.Read(path);
        Assert.NotNull(read.Encrypted);
        var doc = HostExportFile.DecryptWithPassphrase(read.Encrypted, LongPass);
        Assert.Equal("host.example.invalid", doc.Hosts[0].HostName);
        Assert.ThrowsAny<CryptographicException>(() => HostExportFile.DecryptWithPassphrase(read.Encrypted, "wrong passphrase"));
    }

    [Fact]
    public async Task Passphrase_TamperedHeaderFails()
    {
        using var dir = new TempDir();
        var (repo, _, _) = Seed(dir);
        var env = HostExportFile.EncryptWithPassphrase(HostExportFile.Serialize(HostImporter.CreateExport(repo, null, null)), LongPass);
        env.Iterations = 100_000;

        Assert.ThrowsAny<CryptographicException>(() => HostExportFile.DecryptWithPassphrase(env, LongPass));
        await Task.CompletedTask;
    }

    [Fact]
    public void Passphrase_TooShortIsRejected() =>
        Assert.Throws<ArgumentException>(() => HostExportFile.EncryptWithPassphrase([1, 2, 3], "short but not 32 characters"));

    [Theory]
    [InlineData(31, false)]
    [InlineData(32, true)]
    [InlineData(128, true)]
    [InlineData(129, false)]
    public void Passphrase_LengthLimits(int length, bool ok) =>
        Assert.Equal(ok, HostExportFile.ValidatePassphrase(new string('a', length)) is null);

    [Theory]
    [InlineData("あ")]
    [InlineData("\u3000")]
    [InlineData("\U0001F600")]
    [InlineData("\t")]
    [InlineData("é")]
    [InlineData(" ")]
    [InlineData("!")]
    [InlineData(".")]
    [InlineData("~")]
    public void Passphrase_OnlyPrintableAsciiIsAllowed(string bad)
    {
        var pass = LongPass[..20] + bad + LongPass[20..];
        Assert.Equal(20, HostExportFile.FindInvalidPassphraseChar(pass));
        Assert.Contains("21 文字目", HostExportFile.ValidatePassphrase(pass));
        Assert.Throws<ArgumentException>(() => HostExportFile.EncryptWithPassphrase([1], pass));
    }

    [Fact]
    public void Passphrase_LettersDigitsHyphenUnderscoreAreAllowed() =>
        Assert.Null(HostExportFile.ValidatePassphrase("ABCDEFGHIJKLMNOPQRSTUVWXYZ-abcdefghijklmnopqrstuvwxyz_0123456789"));

    [Fact]
    public async Task PassphraseExport_CarriesPasswords_ToAnotherPc()
    {
        using var dir = new TempDir();
        var (repo, host, _) = Seed(dir);
        var vault = new BuiltInVault(dir.Paths, new FakeKeyProvider());
        await vault.SetPasswordAsync(host.Id, Secret);

        var plain = await vault.ExportPlainAsync([host.Id]);
        var doc = HostImporter.CreateExport(repo, null, null);
        doc.PasswordsForPassphrase = plain.ToDictionary(p => p.Key.ToString("D"), p => p.Value);
        var path = Path.Combine(dir.Path, "export.json");
        await HostExportFile.WriteAsync(path, doc, ExportProtection.Passphrase, LongPass);
        Assert.DoesNotContain(Secret, File.ReadAllText(path));

        // 別の PC (別の Hello の鍵) で開く
        using var other = new TempDir();
        var otherKeys = new FakeKeyProvider();
        var otherRepo = new HostRepository(other.Paths);
        var otherVault = new BuiltInVault(other.Paths, otherKeys);
        var opened = HostExportFile.DecryptWithPassphrase(HostExportFile.Read(path).Encrypted!, LongPass);
        var result = HostImporter.Apply(otherRepo, opened, ImportConflictMode.Overwrite);
        var count = await otherVault.ImportPlainAsync(HostImporter.MapPlainPasswords(opened, result));

        Assert.Equal(1, count);
        Assert.Equal(Secret, await otherVault.GetPasswordAsync(host.Id));
    }

    [Fact]
    public async Task PlainPasswords_AreRefusedOutsidePassphraseFiles()
    {
        using var dir = new TempDir();
        var doc = new HostExportDocument { PasswordsForPassphrase = new() { ["x"] = Secret } };
        var path = Path.Combine(dir.Path, "export.json");

        await Assert.ThrowsAsync<InvalidOperationException>(() => HostExportFile.WriteAsync(path, doc, ExportProtection.None));
        await Assert.ThrowsAsync<InvalidOperationException>(() => HostExportFile.WriteAsync(path, doc, ExportProtection.Hello, keyProvider: new FakeKeyProvider()));
        Assert.False(File.Exists(path));
    }

    [Fact]
    public async Task Hello_RoundTripOnSamePc_FailsAfterKeyReset()
    {
        using var dir = new TempDir();
        var (repo, _, _) = Seed(dir);
        var keys = new FakeKeyProvider();
        var path = Path.Combine(dir.Path, "export.json");
        await HostExportFile.WriteAsync(path, HostImporter.CreateExport(repo, null, null), ExportProtection.Hello, keyProvider: keys);

        var env = HostExportFile.Read(path).Encrypted!;
        var doc = await HostExportFile.DecryptWithHelloAsync(env, keys);
        Assert.Single(doc.Hosts);

        keys.ReplaceSecret();
        await Assert.ThrowsAnyAsync<CryptographicException>(() => HostExportFile.DecryptWithHelloAsync(env, keys));
    }

    [Fact]
    public void NotAnExport_IsRejected()
    {
        using var dir = new TempDir();
        var path = Path.Combine(dir.Path, "other.json");
        File.WriteAllText(path, """{"Format":"something-else"}""");

        Assert.Throws<InvalidDataException>(() => HostExportFile.Read(path));
    }
}

public class PassphraseGeneratorTests
{
    [Fact]
    public void Generated_IsValid_AndHasTheExpectedShape()
    {
        var pass = PassphraseGenerator.Generate();
        Assert.Null(HostExportFile.ValidatePassphrase(pass));
        Assert.Equal(41, pass.Length);
        Assert.Matches("^[A-Za-z0-9]{6}(_[A-Za-z0-9]{6}){5}$", pass);
        Assert.True(PassphraseGenerator.EntropyBits() > 200);
    }

    [Fact]
    public void Generated_DiffersEachTime_AndUsesTheWholeAlphabet()
    {
        var seen = new HashSet<char>();
        var all = new HashSet<string>();
        for (var i = 0; i < 200; i++)
        {
            var pass = PassphraseGenerator.Generate();
            Assert.True(all.Add(pass));
            seen.UnionWith(pass.Replace("_", ""));
        }

        Assert.Equal(PassphraseGenerator.Alphabet.Length, seen.Count);
    }

    [Fact]
    public void TooShortForTheRules_IsRefused() =>
        Assert.Throws<ArgumentException>(() => PassphraseGenerator.Generate(2, 4));
}
