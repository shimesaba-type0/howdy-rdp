using HowdyRdp.Core.Transfer;

namespace HowdyRdp.Core.Tests;

public class ExportFileNameTests
{
    [Theory]
    [InlineData(BackupKind.All, ExportProtection.None, "backup_howdy-rdp_all_2026-12-07-09-05-03_plain.json")]
    [InlineData(BackupKind.Hosts, ExportProtection.Passphrase, "backup_howdy-rdp_hosts_2026-12-07-09-05-03_passphrase.json")]
    [InlineData(BackupKind.Settings, ExportProtection.Hello, "backup_howdy-rdp_settings_2026-12-07-09-05-03_hello.json")]
    public void DefaultFileName_ShowsKindTimeAndProtection(BackupKind kind, ExportProtection protection, string expected)
    {
        Assert.Equal(expected, HostExportFile.DefaultFileName(kind, protection, new DateTime(2026, 12, 7, 9, 5, 3)));
    }
}
