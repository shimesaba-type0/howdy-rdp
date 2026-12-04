using HowdyRdp.Core.Models;
using HowdyRdp.Core.Vault;

namespace HowdyRdp.Core.Transfer;

/// <summary>
/// ホスト一覧のエクスポート (バックアップ) の中身。平文のパスワードは持たない。
/// Passwords は、内蔵に保存したパスワードを「この PC の Hello の鍵で暗号化したまま」入れたもの (任意)。
/// </summary>
public sealed class HostExportDocument
{
    public const string FormatName = "howdy-rdp-hosts";

    public string Format { get; set; } = FormatName;

    public int Version { get; set; } = 1;

    public DateTimeOffset ExportedAt { get; set; } = DateTimeOffset.Now;

    public string? AppVersion { get; set; }

    public List<HostGroup> Groups { get; set; } = [];

    public List<HostEntry> Hosts { get; set; } = [];

    /// <summary>内蔵のパスワード (この PC の Hello の鍵で暗号化したまま)。含めないときは null。</summary>
    public VaultDocument? Passwords { get; set; }

    /// <summary>
    /// 内蔵のパスワードの中身 (キーはホストの Id)。パスフレーズでファイル全体を暗号化するときだけ入れる。
    /// 暗号化しないファイルや Hello で暗号化するファイルには、書き出しの段階で入れられないようにしている。
    /// </summary>
    public Dictionary<string, string>? PasswordsForPassphrase { get; set; }
}
