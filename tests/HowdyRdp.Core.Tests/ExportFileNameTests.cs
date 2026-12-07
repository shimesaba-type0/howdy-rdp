using HowdyRdp.Core.Transfer;

namespace HowdyRdp.Core.Tests;

public class ExportFileNameTests
{
    [Theory]
    [InlineData(ExportProtection.None, "backup_howdy-rdp_hosts_2026-12-07_plain.json")]
    [InlineData(ExportProtection.Passphrase, "backup_howdy-rdp_hosts_2026-12-07_passphrase.json")]
    [InlineData(ExportProtection.Hello, "backup_howdy-rdp_hosts_2026-12-07_hello.json")]
    public void DefaultFileName_ShowsDateAndProtection(ExportProtection protection, string expected)
    {
        Assert.Equal(expected, HostExportFile.DefaultFileName(protection, new DateTime(2026, 12, 7, 23, 59, 0)));
    }
}
