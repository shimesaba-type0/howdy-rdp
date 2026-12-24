using HowdyRdp.Core.Models;
using HowdyRdp.Core.Storage;

namespace HowdyRdp.Core.Tests;

/// <summary>コマンド入力欄を出すショートカット (Issue #32)。</summary>
public class HotKeyTests
{
    [Theory]
    [InlineData("Ctrl+Shift+Space", "Ctrl+Shift+Space")]
    [InlineData("shift + ctrl + space", "Ctrl+Shift+Space")]
    [InlineData("Alt+Space", "Alt+Space")]
    [InlineData("Ctrl+Alt+k", "Ctrl+Alt+K")]
    [InlineData("Ctrl+F11", "Ctrl+F11")]
    [InlineData("Ctrl+Alt+G", "Ctrl+Alt+G")]
    [InlineData("shift+win+i", "Win+Shift+I")]
    [InlineData("Win+Ctrl+Alt+K", "Win+Ctrl+Alt+K")]
    public void Valid_RoundTrips(string text, string expected)
    {
        Assert.True(HotKey.TryParse(text, out var key));
        Assert.Equal(expected, key.ToString());
    }

    /// <summary>よく使うキーをふさがない。</summary>
    [Theory]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("Space")]
    [InlineData("Shift+Space")]
    [InlineData("Ctrl+C")]
    [InlineData("Alt+F4")]
    [InlineData("F5")]
    [InlineData("Ctrl+F12")]
    [InlineData("Win+Space")]
    [InlineData("Win+I")]
    [InlineData("Win+Shift+Space")]
    [InlineData("Win+Shift+S")]
    [InlineData("Win+Shift+1")]
    [InlineData("Win+Ctrl+D")]
    [InlineData("Win+Ctrl+F4")]
    [InlineData("Win+Alt+R")]
    [InlineData("Win+Ctrl+Shift+B")]
    [InlineData("Win+Ctrl+Alt+Shift+W")]
    [InlineData("Ctrl+F25")]
    [InlineData("Ctrl+Shift+")]
    [InlineData("Ctrl+Shift+あ")]
    public void Invalid_IsRejected(string? text) => Assert.False(HotKey.TryParse(text, out _));

    [Theory]
    [InlineData(null, "Ctrl+Alt+G")]
    [InlineData("", "")]
    [InlineData("Ctrl+C", "Ctrl+Alt+G")]
    [InlineData("i+win", "Ctrl+Alt+G")]
    [InlineData("alt+ctrl+k", "Ctrl+Alt+K")]
    [InlineData("Ctrl+Shift+Space", "Ctrl+Shift+Space")]
    public void Settings_KeepChoice_AndRepairBroken(string? saved, string inUse) =>
        Assert.Equal(inUse, new AppSettings { CommandHotKey = saved }.Normalize().CommandKeyInUse);

    /// <summary>1.1.0-dev.127 の設定ファイル。そのときの既定なら新しい既定に、選んだキーとオフはそのまま。</summary>
    [Theory]
    [InlineData("Ctrl+Shift+Space", "Ctrl+Alt+G")]
    [InlineData("Ctrl+Alt+K", "Ctrl+Alt+K")]
    [InlineData("", "")]
    public void Settings_FromFirstBuild(string saved, string inUse)
    {
        using var dir = new TempDir();
        Directory.CreateDirectory(Path.GetDirectoryName(dir.Paths.SettingsFile)!);
        File.WriteAllText(dir.Paths.SettingsFile, $"{{ \"CommandKey\": \"{saved}\" }}");
        var repo = new SettingsRepository(dir.Paths);
        Assert.Equal(inUse, repo.Current.CommandKeyInUse);

        // 書き直したあとは、最初の既定を自分で選んでも残る
        repo.Save(repo.Current);
        Assert.Equal(inUse, new SettingsRepository(dir.Paths).Current.CommandKeyInUse);
        repo.Current.CommandKeyInUse = "Ctrl+Shift+Space";
        repo.Save(repo.Current);
        Assert.Equal("Ctrl+Shift+Space", new SettingsRepository(dir.Paths).Current.CommandKeyInUse);
    }

    /// <summary>既定のままなら、キーを書き残さない (あとで既定を変えたときに、選んだものと間違えないように)。</summary>
    [Fact]
    public void Settings_DefaultIsNotStored()
    {
        var settings = new AppSettings { CommandKeyInUse = "Win+Shift+I" };
        settings.CommandKeyInUse = HotKey.DefaultText;
        Assert.Null(settings.Normalize().CommandHotKey);
    }
}
