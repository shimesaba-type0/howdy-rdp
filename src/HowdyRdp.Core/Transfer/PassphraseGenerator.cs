using System.Security.Cryptography;

namespace HowdyRdp.Core.Transfer;

/// <summary>
/// バックアップ用のパスフレーズを作る。暗号用の乱数で、英大文字・英小文字・数字を選び、
/// 読みやすいように何文字かごとにアンダーバーで区切る (ハイフンと違い、ダブルクリックで全体を選べる)。
/// </summary>
public static class PassphraseGenerator
{
    public const string Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789";

    public const char Separator = '_';

    /// <summary>既定は 6 文字 × 6 組 (41 文字、約 214 bit)。</summary>
    public const int DefaultGroups = 6;

    public const int DefaultGroupLength = 6;

    public static string Generate(int groups = DefaultGroups, int groupLength = DefaultGroupLength)
    {
        if (groups < 1 || groupLength < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(groups));
        }

        var parts = new string[groups];
        for (var i = 0; i < groups; i++)
        {
            parts[i] = RandomNumberGenerator.GetString(Alphabet, groupLength);
        }

        var passphrase = string.Join(Separator, parts);
        if (HostExportFile.ValidatePassphrase(passphrase) is { } error)
        {
            throw new ArgumentException(error);
        }

        return passphrase;
    }

    /// <summary>ランダムに選んだ部分の強さ (bit)。区切りは数えない。</summary>
    public static double EntropyBits(int groups = DefaultGroups, int groupLength = DefaultGroupLength) =>
        groups * groupLength * Math.Log2(Alphabet.Length);
}
