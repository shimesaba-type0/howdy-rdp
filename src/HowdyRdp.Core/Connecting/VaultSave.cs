using HowdyRdp.Core.Vault;

namespace HowdyRdp.Core.Connecting;

/// <summary>内蔵にパスワードを保存した結果。</summary>
public enum VaultSaveStatus
{
    /// <summary>Hello で確認して保存した。</summary>
    Saved,

    /// <summary>はじめての保存の説明でやめたので、鍵を作らず保存もしていない。</summary>
    Declined,

    /// <summary>Hello の確認がキャンセルされたので、保存していない。</summary>
    Cancelled,

    /// <summary>鍵の問題などで保存できなかった。</summary>
    Failed,
}

/// <summary>保存の結果と、画面に出す文。</summary>
public sealed record VaultSaveResult(VaultSaveStatus Status, string? Message = null)
{
    public bool Saved => Status == VaultSaveStatus.Saved;

    /// <summary>下の帯に出す文。出すものがなければ null。</summary>
    public string? StatusText => Status switch
    {
        VaultSaveStatus.Saved => "パスワードを暗号化して保存しました。",
        VaultSaveStatus.Cancelled => "本人確認がキャンセルされたので、保存していません。",
        _ => null,
    };

    /// <summary>エラーとして画面に出す文。出すものがなければ null。</summary>
    public string? ErrorText => Status == VaultSaveStatus.Failed ? Message : null;
}

/// <summary>
/// 内蔵にパスワードを保存する。保存と変更は、Hello の省略時間の中でも毎回 Hello で確認する (<see cref="BuiltInVault.SetPasswordAsync"/>)。
/// はじめての保存 (鍵がまだない) ときは、鍵を作る前に説明を出して、続けるか聞く。
/// </summary>
public static class VaultSave
{
    public static async Task<VaultSaveResult> SaveAsync(BuiltInVault vault, Guid hostId, string password, Func<bool> confirmFirstKey)
    {
        if (!vault.IsInitialized && !confirmFirstKey())
        {
            return new VaultSaveResult(VaultSaveStatus.Declined);
        }

        try
        {
            await vault.SetPasswordAsync(hostId, password).ConfigureAwait(true);
            return new VaultSaveResult(VaultSaveStatus.Saved);
        }
        catch (VaultKeyException ex) when (ex.Error == VaultKeyError.Cancelled)
        {
            return new VaultSaveResult(VaultSaveStatus.Cancelled);
        }
        catch (VaultKeyException ex)
        {
            return new VaultSaveResult(VaultSaveStatus.Failed, ex.Message);
        }
    }
}
