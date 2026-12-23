using HowdyRdp.Core.Models;
using HowdyRdp.Core.Storage;

namespace HowdyRdp.Core.Tests;

public class RdpOptionsTests
{
    [Fact]
    public void Defaults_AreFullHd32Bit()
    {
        var o = new RdpOptions();
        Assert.Equal((1920, 1080, 32), (o.DesktopWidth, o.DesktopHeight, o.ColorDepth));
        Assert.True(o.RedirectClipboard);
        Assert.Equal(RdpConnectionType.AutoDetect, o.ConnectionType);
    }

    [Fact]
    public void Normalize_FixesOutOfRangeValues()
    {
        var o = new RdpOptions
        {
            DesktopWidth = 123,
            DesktopHeight = 45,
            ColorDepth = 8,
            AudioMode = (RdpAudioMode)9,
            ConnectionType = (RdpConnectionType)0,
        }.Normalize();

        Assert.Equal((1920, 1080, 32), (o.DesktopWidth, o.DesktopHeight, o.ColorDepth));
        Assert.Equal(RdpAudioMode.ThisComputer, o.AudioMode);
        Assert.Equal(RdpConnectionType.AutoDetect, o.ConnectionType);
    }

    [Fact]
    public void EffectiveRdp_UsesHostOverrideOrDefaults()
    {
        using var dir = new TempDir();
        var repo = new HostRepository(dir.Paths);
        var defaults = new RdpOptions { DesktopWidth = 1280, DesktopHeight = 720 };
        var plain = new HostEntry { HostName = "a.example.invalid" };
        var custom = new HostEntry { HostName = "b.example.invalid", Rdp = new RdpOptions { DesktopWidth = 2560, DesktopHeight = 1440 } };

        Assert.Equal(1280, repo.EffectiveRdpOf(plain, defaults).DesktopWidth);
        Assert.Equal(2560, repo.EffectiveRdpOf(custom, defaults).DesktopWidth);
    }

    [Fact]
    public void Clone_CopiesRdpOptions()
    {
        var host = new HostEntry { Rdp = new RdpOptions { ColorDepth = 16 } };
        var copy = host.Clone();
        copy.Rdp!.ColorDepth = 24;

        Assert.Equal(16, host.Rdp.ColorDepth);
        Assert.Equal(host.Id, copy.Id);
    }

    [Fact]
    public void EditedHost_KeepsIdAndOptionsAcrossSave()
    {
        using var dir = new TempDir();
        var repo = new HostRepository(dir.Paths);
        var host = new HostEntry { DisplayName = "旧名", HostName = "old.example.invalid" };
        repo.Upsert(host);

        var edited = host.Clone();
        edited.DisplayName = "新名";
        edited.HostName = "192.0.2.10";
        edited.Rdp = new RdpOptions { DesktopWidth = 1600, DesktopHeight = 900, RedirectDrives = true };
        repo.Upsert(edited);

        var loaded = new HostRepository(dir.Paths);
        Assert.Single(loaded.All);
        var h = loaded.Find(host.Id)!;
        Assert.Equal("新名", h.DisplayName);
        Assert.Equal("192.0.2.10", h.HostName);
        Assert.Equal(1600, h.Rdp!.DesktopWidth);
        Assert.True(h.Rdp.RedirectDrives);
    }

    [Fact]
    public void Settings_KeepDefaultRdpAndWindowPlacement()
    {
        using var dir = new TempDir();
        var repo = new SettingsRepository(dir.Paths);
        var s = repo.Current;
        s.DefaultRdp = new RdpOptions { DesktopWidth = 1366, DesktopHeight = 768, AudioMode = RdpAudioMode.DoNotPlay };
        s.MainWindow = new WindowPlacement { X = 10, Y = 20, Width = 800, Height = 500 };
        repo.Save(s);

        var loaded = new SettingsRepository(dir.Paths).Current;
        Assert.Equal(1366, loaded.DefaultRdp.DesktopWidth);
        Assert.Equal(RdpAudioMode.DoNotPlay, loaded.DefaultRdp.AudioMode);
        Assert.Equal(800, loaded.MainWindow!.Width);
    }

    [Fact]
    public void OldSettingsFile_GetsDefaultRdp()
    {
        using var dir = new TempDir();
        Directory.CreateDirectory(Path.GetDirectoryName(dir.Paths.SettingsFile)!);
        File.WriteAllText(dir.Paths.SettingsFile, """{ "HelloSkipMinutes": 5 }""");

        var loaded = new SettingsRepository(dir.Paths).Current;
        Assert.Equal(5, loaded.HelloSkipMinutes);
        Assert.Equal(1920, loaded.DefaultRdp.DesktopWidth);
    }
}
