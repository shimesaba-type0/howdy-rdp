using HowdyRdp.Core.Models;

namespace HowdyRdp.Core.Tests;

/// <summary>コマンド入力欄を出すショートカット (Issue #32)。</summary>
public class HotKeyTests
{
    [Theory]
    [InlineData("Ctrl+Shift+Space", "Ctrl+Shift+Space")]
    [InlineData("shift + ctrl + space", "Ctrl+Shift+Space")]
    [InlineData("Alt+Space", "Alt+Space")]
    [InlineData("Ctrl+Alt+k", "Ctrl+Alt+K")]
    [InlineData("Ctrl+F12", "Ctrl+F12")]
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
    [InlineData("Win+Space")]
    [InlineData("Ctrl+F25")]
    [InlineData("Ctrl+Shift+")]
    [InlineData("Ctrl+Shift+あ")]
    public void Invalid_IsRejected(string? text) => Assert.False(HotKey.TryParse(text, out _));

    [Fact]
    public void Settings_KeepOff_AndRepairBroken()
    {
        Assert.Equal(HotKey.DefaultText, new AppSettings().Normalize().CommandKey);
        Assert.Equal("", new AppSettings { CommandKey = "" }.Normalize().CommandKey);
        Assert.Equal(HotKey.DefaultText, new AppSettings { CommandKey = "Ctrl+C" }.Normalize().CommandKey);
        Assert.Equal("Ctrl+Alt+K", new AppSettings { CommandKey = "alt+ctrl+k" }.Normalize().CommandKey);
    }
}
