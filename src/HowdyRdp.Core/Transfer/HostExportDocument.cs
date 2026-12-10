using HowdyRdp.Core.Models;
using HowdyRdp.Core.Vault;

namespace HowdyRdp.Core.Transfer;

/// <summary>
/// バックアップ (エクスポート) の中身。種類は <see cref="Kind"/> (すべて・ホスト一覧だけ・設定だけ)。
/// 平文のパスワードは、パスフレーズで暗号化するときの <see cref="PasswordsForPassphrase"/> にだけ入る。
/// Passwords は、内蔵に保存したパスワードを「この PC の Hello の鍵で暗号化したまま」入れたもの (任意)。
/// </summary>
public sealed class HostExportDocument
{
    public const string FormatName = "howdy-rdp-hosts";

    public string Format { get; set; } = FormatName;

    public int Version { get; set; } = 1;

    public DateTimeOffset ExportedAt { get; set; } = DateTimeOffset.Now;

    public string? AppVersion { get; set; }

    /// <summary>バックアップの種類。前の版のファイルにはないので、そのときはホスト一覧だけとみなす。</summary>
    public BackupKind? Kind { get; set; }

    /// <summary>設定 (種類がすべてか設定だけのとき)。</summary>
    public BackupSettings? Settings { get; set; }

    /// <summary>ホスト一覧 (グループ・ホスト・パスワード) が入っているか。</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool HasHosts => (Kind ?? BackupKind.Hosts) != BackupKind.Settings;

    /// <summary>設定が入っているか。</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool HasSettings => Settings is not null && (Kind ?? BackupKind.Hosts) != BackupKind.Hosts;

    public List<HostGroup> Groups { get; set; } = [];

    public List<HostEntry> Hosts { get; set; } = [];

    /// <summary>タグの色 (0.1.42 から)。古いファイルにはない。</summary>
    public List<TagColor>? TagColors { get; set; }

    /// <summary>内蔵のパスワード (この PC の Hello の鍵で暗号化したまま)。含めないときは null。</summary>
    public VaultDocument? Passwords { get; set; }

    /// <summary>
    /// 内蔵のパスワードの中身 (キーはホストの Id)。パスフレーズでファイル全体を暗号化するときだけ入れる。
    /// 暗号化しないファイルや Hello で暗号化するファイルには、書き出しの段階で入れられないようにしている。
    /// </summary>
    public Dictionary<string, string>? PasswordsForPassphrase { get; set; }
}
