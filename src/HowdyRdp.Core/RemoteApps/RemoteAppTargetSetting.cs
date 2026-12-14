using System.Text;

namespace HowdyRdp.Core.RemoteApps;

/// <summary>
/// 接続される側の PC に一度だけ入れる設定。
/// Windows 11 Pro は、許可リスト (TSAppAllowList) に載っていないアプリをアプリだけ接続で開くのを断る。
/// howdy-rdp はアプリごとの登録をせず、許可リストを使わない設定 (fDisabledAllowList = 1) を 1 つ入れるだけにする。
/// デスクトップ全体で接続できる人は、もともとどのアプリでも動かせるので、守りは変わらない。
/// 戻すときは値を消す (消すと、Windows の既定の「許可リストを使う」に戻る)。
/// </summary>
public static class RemoteAppTargetSetting
{
    /// <summary>レジストリのキー (.reg の書き方)。</summary>
    public const string KeyPath = @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Terminal Server\TSAppAllowList";

    /// <summary>レジストリのキー (reg コマンドの書き方)。</summary>
    public const string ShortKeyPath = @"HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Terminal Server\TSAppAllowList";

    public const string ValueName = "fDisabledAllowList";

    /// <summary>入れる .reg のファイル名。</summary>
    public const string EnableFileName = "howdy-rdp-app-only-on.reg";

    /// <summary>戻す .reg のファイル名。</summary>
    public const string DisableFileName = "howdy-rdp-app-only-off.reg";

    /// <summary>管理者のターミナルで入れるコマンド。</summary>
    public const string EnableCommand = $"reg add \"{ShortKeyPath}\" /v {ValueName} /t REG_DWORD /d 1 /f";

    /// <summary>管理者のターミナルで戻すコマンド。</summary>
    public const string DisableCommand = $"reg delete \"{ShortKeyPath}\" /v {ValueName} /f";

    /// <summary>入れる .reg の中身 (改行は CRLF)。</summary>
    public static string EnableRegText() => Crlf(
        "Windows Registry Editor Version 5.00",
        "",
        "; howdy-rdp: アプリだけ接続を受け付ける設定 (接続される側の PC に入れる)",
        "; 許可リスト (TSAppAllowList) を使わず、どのアプリでもアプリだけ接続で開けるようにします。",
        "; デスクトップ全体で接続できる人は、もともとどのアプリでも動かせるので、守りは変わりません。",
        $"; 元に戻すときは {DisableFileName} を入れます。",
        "",
        $"[{KeyPath}]",
        $"\"{ValueName}\"=dword:00000001",
        "");

    /// <summary>戻す .reg の中身 (値を消す。改行は CRLF)。</summary>
    public static string DisableRegText() => Crlf(
        "Windows Registry Editor Version 5.00",
        "",
        $"; howdy-rdp: {EnableFileName} で入れた設定を消して、Windows の既定 (許可リストを使う) に戻します。",
        "",
        $"[{KeyPath}]",
        $"\"{ValueName}\"=-",
        "");

    /// <summary>.reg ファイルに書くバイト列。日本語が入るので UTF-16LE (BOM つき) にする (レジストリ エディターの決まり)。</summary>
    public static byte[] ToRegFileBytes(string text)
    {
        var encoding = new UnicodeEncoding(bigEndian: false, byteOrderMark: true);
        return [.. encoding.GetPreamble(), .. encoding.GetBytes(text)];
    }

    private static string Crlf(params string[] lines) => string.Join("\r\n", lines);
}
