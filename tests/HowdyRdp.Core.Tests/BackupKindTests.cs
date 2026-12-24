using System.Text;
using HowdyRdp.Core.Models;
using HowdyRdp.Core.Storage;
using HowdyRdp.Core.Transfer;
using HowdyRdp.Core.Vault;

namespace HowdyRdp.Core.Tests;

/// <summary>バックアップの 3 種類 (すべて・ホスト一覧だけ・設定だけ)。</summary>
public class BackupKindTests
{
    private const string LongPass = "correct-horse-battery-staple_example-only";

    private static AppSettings SampleSettings() => new()
    {
        HelloSkipMinutes = 5,
        DefaultRdp = new RdpOptions { DesktopWidth = 1600, DesktopHeight = 900, RedirectClipboard = false },
        Log = new LogSettings { Enabled = true, Directory = @"D:\example-logs", FileNameFormat = "&h-%Y-%m.jsonl" },
        PreferHelloAtUnlock = true,
        CommandHotKey = "Ctrl+Alt+K",
        MainGlass = GlassMode.Off,
        MainWindow = new WindowPlacement { X = 10, Y = 20, Width = 800, Height = 600 },
    };

    private static HostRepository Seed(TempDir dir)
    {
        var repo = new HostRepository(dir.Paths);
        var group = repo.AddGroup("main", "#E48E8B");
        repo.Upsert(new HostEntry { DisplayName = "jumpbox", HostName = "192.0.2.20", UserName = "user", GroupId = group.Id });
        return repo;
    }

    [Fact]
    public void All_HasHostsAndSettings_WithoutWindowPlacement()
    {
        using var dir = new TempDir();
        var repo = Seed(dir);
        var doc = HostImporter.CreateBackup(BackupKind.All, repo, null, BackupSettings.From(SampleSettings(), HostListLockKind.MasterPassword), null);

        Assert.True(doc.HasHosts);
        Assert.True(doc.HasSettings);
        Assert.Single(doc.Hosts);
        Assert.Single(doc.Groups);
        Assert.Equal(5, doc.Settings!.HelloSkipMinutes);
        Assert.Equal(HostListLockKind.MasterPassword, doc.Settings.StartupLock);

        var json = Encoding.UTF8.GetString(HostExportFile.Serialize(doc));
        Assert.DoesNotContain("MainWindow", json);
        Assert.Contains("\"Kind\": \"All\"", json);
    }

    [Fact]
    public void Settings_HasNoHostsGroupsOrPasswords()
    {
        using var dir = new TempDir();
        var repo = Seed(dir);
        var passwords = new VaultDocument();
        var doc = HostImporter.CreateBackup(BackupKind.Settings, repo, passwords, BackupSettings.From(SampleSettings(), HostListLockKind.None), null);

        Assert.False(doc.HasHosts);
        Assert.True(doc.HasSettings);
        Assert.Empty(doc.Hosts);
        Assert.Empty(doc.Groups);
        Assert.Null(doc.Passwords);

        var preview = HostImporter.Preview(repo, doc);
        Assert.False(preview.HasHosts);
        Assert.True(preview.HasSettings);
        Assert.Equal(0, preview.Hosts);
    }

    [Fact]
    public void Hosts_HasNoSettings()
    {
        using var dir = new TempDir();
        var repo = Seed(dir);
        var doc = HostImporter.CreateBackup(BackupKind.Hosts, repo, null, BackupSettings.From(SampleSettings(), HostListLockKind.None), null);

        Assert.True(doc.HasHosts);
        Assert.False(doc.HasSettings);
        Assert.Null(doc.Settings);
    }

    [Fact]
    public void OldFile_WithoutKind_IsHostsOnly()
    {
        using var dir = new TempDir();
        var repo = Seed(dir);
        var doc = HostImporter.CreateExport(repo, null, null);
        doc.Kind = null;
        var path = Path.Combine(dir.Path, "old.json");
        File.WriteAllBytes(path, HostExportFile.Serialize(doc));

        var read = HostExportFile.Read(path).Document!;
        Assert.True(read.HasHosts);
        Assert.False(read.HasSettings);
    }

    [Fact]
    public async Task All_RoundTripsThroughPassphraseFile_AndRestoresSettings()
    {
        using var dir = new TempDir();
        var repo = Seed(dir);
        var doc = HostImporter.CreateBackup(BackupKind.All, repo, null, BackupSettings.From(SampleSettings(), HostListLockKind.None), null);
        var path = Path.Combine(dir.Path, "all.json");
        await HostExportFile.WriteAsync(path, doc, ExportProtection.Passphrase, LongPass);

        var opened = HostExportFile.DecryptWithPassphrase(HostExportFile.Read(path).Encrypted!, LongPass);
        Assert.Equal(BackupKind.All, opened.Kind);

        var target = new AppSettings { MainWindow = new WindowPlacement { X = 1, Y = 2, Width = 3, Height = 4 } };
        opened.Settings!.ApplyTo(target, _ => true);
        Assert.Equal(5, target.HelloSkipMinutes);
        Assert.Equal(1600, target.DefaultRdp.DesktopWidth);
        Assert.False(target.DefaultRdp.RedirectClipboard);
        Assert.Equal(@"D:\example-logs", target.Log.Directory);
        Assert.Equal("&h-%Y-%m.jsonl", target.Log.FileNameFormat);
        Assert.True(target.PreferHelloAtUnlock);
        Assert.Equal("Ctrl+Alt+K", target.CommandKeyInUse);
        Assert.Equal(GlassMode.Off, target.MainGlass);
        Assert.Equal(1, target.MainWindow!.X); // ウィンドウの位置はこの PC のまま
    }

    /// <summary>試しに作った版が書いた「全面」は、読めないことにせず帯だけにする。ほかの設定もそのまま読める。</summary>
    [Theory]
    [InlineData("\"Full\"", GlassMode.Bands)]
    [InlineData("\"Off\"", GlassMode.Off)]
    [InlineData("\"Bands\"", GlassMode.Bands)]
    [InlineData("null", GlassMode.Bands)]
    [InlineData("7", GlassMode.Bands)]
    [InlineData("{ \"a\": [1] }", GlassMode.Bands)]
    public void Glass_UnknownLookInTheSettingsFile_OpensAsBands(string written, GlassMode expected)
    {
        using var dir = new TempDir();
        Directory.CreateDirectory(Path.GetDirectoryName(dir.Paths.SettingsFile)!);
        File.WriteAllText(dir.Paths.SettingsFile, $$"""{ "HelloSkipMinutes": 5, "MainGlass": {{written}} }""");
        var repo = new SettingsRepository(dir.Paths);
        Assert.Equal(5, repo.Current.HelloSkipMinutes);
        Assert.Equal(expected, repo.Current.MainGlass);

        repo.Save(repo.Current);
        Assert.Contains($"\"MainGlass\": \"{expected}\"", File.ReadAllText(dir.Paths.SettingsFile));
        Assert.Equal(expected, new SettingsRepository(dir.Paths).Current.MainGlass);
    }

    [Fact]
    public void Glass_UnknownLookInABackup_RestoresAsBands()
    {
        using var dir = new TempDir();
        var doc = HostImporter.CreateBackup(BackupKind.Settings, Seed(dir), null, BackupSettings.From(SampleSettings(), HostListLockKind.None), null);
        var json = Encoding.UTF8.GetString(HostExportFile.Serialize(doc));
        Assert.Contains("\"MainGlass\": \"Off\"", json);
        var path = Path.Combine(dir.Path, "full.json");
        File.WriteAllText(path, json.Replace("\"MainGlass\": \"Off\"", "\"MainGlass\": \"Full\""));

        var target = new AppSettings { MainGlass = GlassMode.Off };
        HostExportFile.Read(path).Document!.Settings!.ApplyTo(target, _ => true);
        Assert.Equal(GlassMode.Bands, target.MainGlass);
        Assert.Equal(5, target.HelloSkipMinutes);
    }

    /// <summary>すりガラスの項目がない古いバックアップでは、今の見た目のまま。設定ファイルに項目がなければ、帯だけ。</summary>
    [Fact]
    public void OldFilesWithoutGlass_KeepTheCurrentLook_OrUseTheBands()
    {
        var target = new AppSettings { MainGlass = GlassMode.Off };
        new BackupSettings().ApplyTo(target, _ => true);
        Assert.Equal(GlassMode.Off, target.MainGlass);

        Assert.Equal(GlassMode.Bands, new AppSettings().MainGlass);
        Assert.Equal(GlassMode.Bands, new AppSettings { MainGlass = (GlassMode)99 }.Normalize().MainGlass);
    }

    /// <summary>ショートカットの項目がない古いバックアップでは、今のキーのままにする。</summary>
    [Fact]
    public void OldBackupWithoutCommandKey_KeepsCurrentKey()
    {
        var target = new AppSettings { CommandHotKey = "Ctrl+Alt+K" };
        new BackupSettings().ApplyTo(target, _ => true);
        Assert.Equal("Ctrl+Alt+K", target.CommandKeyInUse);

        // 1.1.0-dev.127 は、選んでいなくても既定のキーを書いていた
        new BackupSettings { CommandKey = "Ctrl+Shift+Space" }.ApplyTo(target, _ => true);
        Assert.Equal("Ctrl+Alt+K", target.CommandKeyInUse);
        new BackupSettings { CommandKey = "Ctrl+Alt+J" }.ApplyTo(target, _ => true);
        Assert.Equal("Ctrl+Alt+J", target.CommandKeyInUse);
    }

    /// <summary>既定のキーのまま取ったバックアップを戻すと、既定のキーになる。</summary>
    [Fact]
    public void BackupWithDefaultCommandKey_RestoresDefault()
    {
        var target = new AppSettings { CommandHotKey = "" };
        BackupSettings.From(new AppSettings(), HostListLockKind.None).ApplyTo(target, _ => true);
        Assert.Equal("Ctrl+Alt+G", target.CommandKeyInUse);
        Assert.Null(target.CommandHotKey);
    }

    [Fact]
    public void MissingLogFolder_KeepsCurrentFolder_AndSaysSo()
    {
        var backup = BackupSettings.From(SampleSettings(), HostListLockKind.None);
        var target = new AppSettings { Log = new LogSettings { Directory = @"C:\current-logs" } };

        var notes = backup.Notes(HostListLockKind.None, _ => false);
        backup.ApplyTo(target, _ => false);

        Assert.Contains(notes, n => n.Contains(@"D:\example-logs", StringComparison.Ordinal));
        Assert.Equal(@"C:\current-logs", target.Log.Directory);
        Assert.Equal("&h-%Y-%m.jsonl", target.Log.FileNameFormat);
    }

    [Fact]
    public void StartupLock_IsNotRestored_ButMentioned()
    {
        var backup = BackupSettings.From(new AppSettings(), HostListLockKind.WindowsHello);

        Assert.Contains(backup.Notes(HostListLockKind.None, _ => true), n => n.Contains("起動時のロック", StringComparison.Ordinal));
        Assert.Empty(backup.Notes(HostListLockKind.WindowsHello, _ => true));
    }

    [Fact]
    public void DefaultLogFolder_IsNeverMissing()
    {
        var backup = BackupSettings.From(new AppSettings(), HostListLockKind.None);
        Assert.Empty(backup.Notes(HostListLockKind.None, _ => false));
    }
}
