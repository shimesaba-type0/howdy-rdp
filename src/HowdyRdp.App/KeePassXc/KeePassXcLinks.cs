using System.Security.Cryptography;
using System.Text.Json;
using HowdyRdp.Core.KeePassXc;
using HowdyRdp.Core.Storage;

namespace HowdyRdp.App.KeePassXc;

/// <summary>
/// KeePassXC との関連付けを、Windows のユーザーごとの暗号化 (DPAPI) をかけて、ホスト一覧と同じファイルに置く。
/// DPAPI は、同じユーザーで動くほかのプログラムからは守れない。起動時のロックがオンなら、ホスト一覧と一緒に暗号化されるので、そこも守れる。
/// </summary>
internal sealed class KeePassXcLinks(HostRepository hosts) : IKeePassXcLinks
{
    private static readonly byte[] Purpose = "howdy-rdp-keepassxc-link-v1"u8.ToArray();

    public IReadOnlyList<KeePassXcAssociation> Load()
    {
        if (hosts.KeePassXcLink is not { Length: > 0 } sealedLinks)
        {
            return [];
        }

        byte[]? plain = null;
        try
        {
            plain = ProtectedData.Unprotect(sealedLinks, Purpose, DataProtectionScope.CurrentUser);
            var links = JsonSerializer.Deserialize<List<KeePassXcAssociation>>(plain) ?? [];
            return links.Where(l => !string.IsNullOrEmpty(l?.Id) && !string.IsNullOrEmpty(l.Key)).ToList();
        }
        catch (Exception ex) when (ex is CryptographicException or JsonException)
        {
            // 別の PC やユーザーからファイルを持ってきたとき。もう一度関連付ければよい
            return [];
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plain);
        }
    }

    public void Save(IReadOnlyList<KeePassXcAssociation> links)
    {
        var plain = JsonSerializer.SerializeToUtf8Bytes(links);
        try
        {
            hosts.SetKeePassXcLink(ProtectedData.Protect(plain, Purpose, DataProtectionScope.CurrentUser));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plain);
        }
    }
}
