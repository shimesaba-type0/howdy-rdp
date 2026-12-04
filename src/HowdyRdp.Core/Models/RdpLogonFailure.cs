namespace HowdyRdp.Core.Models;

/// <summary>ログオンの失敗の種類 (RDP コントロールの切断理由のコードから)。</summary>
public enum RdpLogonFailure
{
    /// <summary>ログオンの失敗ではない (つながらない、相手が切断した など)。</summary>
    None,

    /// <summary>パスワードかユーザー名が違う。</summary>
    WrongCredentials,

    /// <summary>アカウントがロックされている。</summary>
    LockedOut,

    /// <summary>パスワードの期限切れ、または次のログオンで変更が必要。</summary>
    PasswordExpired,

    /// <summary>アカウントが無効、期限切れ、ログオンの制限。</summary>
    AccountUnusable,
}

public static class RdpLogonFailures
{
    /// <summary>
    /// 切断理由のコードを分ける。NLA (CredSSP) でログオンに失敗したときのコード
    /// (disconnectReasonSslErr…) を見る。
    /// </summary>
    public static RdpLogonFailure Classify(int reason) => reason switch
    {
        0x807 => RdpLogonFailure.WrongCredentials,   // 2055: ログオンの失敗 (パスワードかユーザー名が違う)
        0xA07 => RdpLogonFailure.WrongCredentials,   // 2567: そのユーザーがいない
        0xD07 => RdpLogonFailure.LockedOut,          // 3335
        0xF07 => RdpLogonFailure.PasswordExpired,    // 3847
        0x1207 => RdpLogonFailure.PasswordExpired,   // 4615: 次のログオンで変更が必要
        0xB07 => RdpLogonFailure.AccountUnusable,    // 2823: 無効
        0xC07 => RdpLogonFailure.AccountUnusable,    // 3079: ログオンの制限
        0xE07 => RdpLogonFailure.AccountUnusable,    // 3591: アカウントの期限切れ
        _ => RdpLogonFailure.None,
    };

    /// <summary>セッションの画面に出す説明。</summary>
    public static string Describe(RdpLogonFailure failure, int reason) => failure switch
    {
        RdpLogonFailure.WrongCredentials =>
            $"このパスワードではログオンできませんでした (理由コード {reason})。\n" +
            "パスワードかユーザー名が違うようです。「パスワードを入れ直す」で正しいパスワードを入れると、内蔵に保存し直して接続します。\n" +
            "続けて間違えると、接続先のアカウントがロックされることがあります。",
        RdpLogonFailure.LockedOut =>
            $"接続先のアカウントがロックされています (理由コード {reason})。\n" +
            "ロックが解けるまで待つか、管理者に解除してもらってから接続してください。",
        RdpLogonFailure.PasswordExpired =>
            $"接続先のパスワードの期限が切れているか、変更が必要です (理由コード {reason})。\n" +
            "howdy-rdp からは変えられません。ほかの方法でパスワードを変えてから、「パスワードを入れ直す」で新しいパスワードを入れてください。",
        RdpLogonFailure.AccountUnusable =>
            $"接続先のアカウントが使えない状態です (無効、期限切れ、ログオンの制限など。理由コード {reason})。\n" +
            "接続先の管理者に確かめてください。",
        _ => "",
    };
}
