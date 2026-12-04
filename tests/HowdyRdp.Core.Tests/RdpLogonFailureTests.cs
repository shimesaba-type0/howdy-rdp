using HowdyRdp.Core.Models;

namespace HowdyRdp.Core.Tests;

public class RdpLogonFailureTests
{
    [Theory]
    [InlineData(2055, RdpLogonFailure.WrongCredentials)]
    [InlineData(2567, RdpLogonFailure.WrongCredentials)]
    [InlineData(3335, RdpLogonFailure.LockedOut)]
    [InlineData(3847, RdpLogonFailure.PasswordExpired)]
    [InlineData(4615, RdpLogonFailure.PasswordExpired)]
    [InlineData(2823, RdpLogonFailure.AccountUnusable)]
    [InlineData(1, RdpLogonFailure.None)]
    [InlineData(264, RdpLogonFailure.None)]
    [InlineData(516, RdpLogonFailure.None)]
    public void Classify(int reason, RdpLogonFailure expected) =>
        Assert.Equal(expected, RdpLogonFailures.Classify(reason));

    [Fact]
    public void Describe_NamesTheCodeAndWarnsAboutLockout()
    {
        var text = RdpLogonFailures.Describe(RdpLogonFailure.WrongCredentials, 2055);
        Assert.Contains("2055", text);
        Assert.Contains("ロック", text);
        Assert.Equal("", RdpLogonFailures.Describe(RdpLogonFailure.None, 1));
    }
}
