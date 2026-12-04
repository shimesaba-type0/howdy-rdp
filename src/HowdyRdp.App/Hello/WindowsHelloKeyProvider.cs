using System.Runtime.InteropServices;
using HowdyRdp.Core.Vault;
using Windows.Security.Credentials;
using Windows.Security.Cryptography;

namespace HowdyRdp.App.Hello;

/// <summary>
/// Windows Hello (KeyCredentialManager) で内蔵保管庫の鍵の元になる署名を作る。
/// 秘密鍵は TPM の中に作られ、外には出ない。署名のたびに Hello の確認が出る。
/// </summary>
internal sealed class WindowsHelloKeyProvider : IVaultKeyProvider
{
    /// <summary>パスワードの保管庫の鍵の名前。ユーザーごと・PC ごとに 1 つ。</summary>
    public const string VaultKeyName = "howdy-rdp-vault-v1";

    /// <summary>
    /// 起動時のロック (ホスト一覧の暗号化) の鍵の名前。保管庫とは別の鍵にして、
    /// 「鍵を作り直す」(保管庫) でホスト一覧が開けなくなることがないようにする。
    /// </summary>
    public const string HostListKeyName = "howdy-rdp-hosts-v1";

    private readonly string _keyName;

    public WindowsHelloKeyProvider(string keyName = VaultKeyName)
    {
        _keyName = keyName;
    }

    public async Task<VaultKeyStatus> GetStatusAsync()
    {
        if (!await KeyCredentialManager.IsSupportedAsync())
        {
            return VaultKeyStatus.Unsupported;
        }

        var result = await KeyCredentialManager.OpenAsync(_keyName);
        return result.Status switch
        {
            KeyCredentialStatus.Success => VaultKeyStatus.Ready,
            KeyCredentialStatus.NotFound => VaultKeyStatus.Missing,
            _ => VaultKeyStatus.Unsupported,
        };
    }

    public async Task CreateAsync()
    {
        using var _ = HelloDialogFocus.Start();
        var result = await KeyCredentialManager.RequestCreateAsync(_keyName, KeyCredentialCreationOption.ReplaceExisting);
        ThrowIfFailed(result.Status, "鍵を作れませんでした");
    }

    public async Task<byte[]> SignAsync(byte[] data)
    {
        var open = await KeyCredentialManager.OpenAsync(_keyName);
        ThrowIfFailed(open.Status, "鍵を開けませんでした");

        using var _ = HelloDialogFocus.Start();
        var signed = await open.Credential.RequestSignAsync(CryptographicBuffer.CreateFromByteArray(data));
        ThrowIfFailed(signed.Status, "Windows Hello の確認ができませんでした");

        CryptographicBuffer.CopyToByteArray(signed.Result, out var signature);
        return signature;
    }

    public async Task DeleteAsync()
    {
        try
        {
            await KeyCredentialManager.DeleteAsync(_keyName);
        }
        catch (Exception ex) when (ex is COMException or FileNotFoundException)
        {
            // 鍵がもともとない場合は何もしない
        }
    }

    private static void ThrowIfFailed(KeyCredentialStatus status, string what)
    {
        switch (status)
        {
            case KeyCredentialStatus.Success:
                return;
            case KeyCredentialStatus.UserCanceled:
                throw new VaultKeyException(VaultKeyError.Cancelled, "本人確認がキャンセルされました。");
            case KeyCredentialStatus.NotFound:
                throw new VaultKeyException(VaultKeyError.KeyMissing, "このPCの鍵が見つかりません。");
            case KeyCredentialStatus.UserPrefersPassword:
                throw new VaultKeyException(VaultKeyError.Cancelled, "本人確認がキャンセルされました。");
            case KeyCredentialStatus.SecurityDeviceLocked:
                throw new VaultKeyException(VaultKeyError.Other, $"{what}: セキュリティデバイス (TPM) がロックされています。しばらく待ってからやり直してください。");
            default:
                throw new VaultKeyException(VaultKeyError.Other, $"{what} ({status})。");
        }
    }
}
