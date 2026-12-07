using HowdyRdp.Core.Models;

namespace HowdyRdp.Core.Tests;

public class HostAddressTests
{
    [Theory]
    [InlineData("192.0.2.10", "192.0.2.10", null)]
    [InlineData("192.0.2.10:3390", "192.0.2.10", 3390)]
    [InlineData("pc01", "pc01", null)]
    [InlineData("pc01:3389", "pc01", 3389)]
    [InlineData("server-01.example.invalid", "server-01.example.invalid", null)]
    [InlineData("server-01.example.invalid.", "server-01.example.invalid.", null)]
    [InlineData("old_pc.example.invalid", "old_pc.example.invalid", null)]
    [InlineData("2001:db8::10", "2001:db8::10", null)]
    [InlineData("::1", "::1", null)]
    [InlineData("[2001:db8::10]", "2001:db8::10", null)]
    [InlineData("[2001:db8::10]:3390", "2001:db8::10", 3390)]
    [InlineData("  pc01  ", "pc01", null)]
    [InlineData("１９２．０．２．１０：３３９０", "192.0.2.10", 3390)]
    [InlineData("pc01：3390", "pc01", 3390)]
    public void Valid(string input, string host, int? port)
    {
        var r = HostAddress.Parse(input);
        Assert.True(r.IsValid, r.Error);
        Assert.Equal(host, r.Host);
        Assert.Equal(port, r.Port);
    }

    [Theory]
    [InlineData("")]
    [InlineData("rdp://pc01")]
    [InlineData("pc 01")]
    [InlineData("192.168.1")]
    [InlineData("192.168.1.256")]
    [InlineData("1.2.3.4.5")]
    [InlineData("pc01:0")]
    [InlineData("pc01:65536")]
    [InlineData("pc01:abc")]
    [InlineData("pc01:")]
    [InlineData("-pc01")]
    [InlineData("pc01-.example.invalid")]
    [InlineData("pc..example.invalid")]
    [InlineData("サーバー")]
    [InlineData("pc!01")]
    [InlineData("2001:db8::zz")]
    [InlineData("[2001:db8::10")]
    [InlineData("[2001:db8::10]3390")]
    [InlineData("[pc01]")]
    public void Invalid(string input) =>
        Assert.False(HostAddress.Parse(input).IsValid);

    [Fact]
    public void LongLabelIsRejected() =>
        Assert.False(HostAddress.Parse(new string('a', 64) + ".example.invalid").IsValid);
}
