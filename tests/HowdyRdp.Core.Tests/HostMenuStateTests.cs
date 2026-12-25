using HowdyRdp.Core.Models;

namespace HowdyRdp.Core.Tests;

/// <summary>ホストの右クリックメニュー (Issue #31) で、どの状態で何を選べるか。</summary>
public class HostMenuStateTests
{
    [Fact]
    public void NotConnected_OnlyConnects()
    {
        var state = new HostMenuState(DesktopActive: false, AppActive: false, AppSignedIn: false);

        Assert.Equal("接続", state.ConnectText);
        Assert.False(state.CanDisconnect);
        Assert.False(state.CanSignOut);
        Assert.NotNull(state.SignOutNote);
    }

    [Fact]
    public void Desktop_SwitchesAndDisconnects_ButCannotSignOut()
    {
        var state = new HostMenuState(DesktopActive: true, AppActive: false, AppSignedIn: false);

        Assert.Equal("このタブに切り替え", state.ConnectText);
        Assert.True(state.CanDisconnect);
        Assert.False(state.ChooseDisconnect);
        Assert.False(state.CanSignOut);
        Assert.Contains("スタート メニュー", state.SignOutNote);
    }

    /// <summary>つながっている接続を、途中で管理用セッションに変えることはできない。</summary>
    [Theory]
    [InlineData(false, false, true)]
    [InlineData(false, true, true)]
    [InlineData(true, false, false)]
    [InlineData(true, true, false)]
    public void AdminSession_NeedsNoDesktopConnection(bool desktop, bool app, bool can)
    {
        var state = new HostMenuState(desktop, app, AppSignedIn: app);

        Assert.Equal(can, state.CanConnectAdmin);
        Assert.Contains(can ? "接続先の管理者だけ" : "切断してから", state.AdminNote);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AppOnly_SignsOutOnlyAfterSignIn(bool signedIn)
    {
        var state = new HostMenuState(DesktopActive: false, AppActive: true, AppSignedIn: signedIn);

        Assert.Equal("デスクトップで接続", state.ConnectText);
        Assert.True(state.CanDisconnect);
        Assert.Equal(signedIn, state.CanSignOut);
        Assert.Equal(signedIn, state.SignOutNote is null);
    }

    [Fact]
    public void Both_AsksWhichToDisconnect()
    {
        var state = new HostMenuState(DesktopActive: true, AppActive: true, AppSignedIn: true);

        Assert.Equal("このタブに切り替え", state.ConnectText);
        Assert.True(state.ChooseDisconnect);
        Assert.True(state.CanSignOut);
    }

    [Fact]
    public void FavoriteText_FollowsTheStar()
    {
        Assert.Equal("お気に入りに入れる", HostMenuState.FavoriteText(false));
        Assert.Equal("お気に入りから外す", HostMenuState.FavoriteText(true));
    }
}
