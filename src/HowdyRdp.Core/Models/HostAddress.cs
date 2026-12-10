using System.Globalization;
using System.Net;
using System.Net.Sockets;

namespace HowdyRdp.Core.Models;

/// <summary>接続先の入力を確かめた結果。Error が null なら使える。</summary>
public sealed record HostAddressResult(string Host, int? Port, string? Error)
{
    public bool IsValid => Error is null;
}

/// <summary>
/// 接続先 (ホスト名・IPv4・IPv6) の形を確かめる。値の範囲までは見ない (届くかどうかは接続してみるまで分からない)。
/// 「:ポート」つき (IPv6 は [::1]:3390 のように角かっこで囲む) も受け付け、ポートは分けて返す。
/// </summary>
public static class HostAddress
{
    public static HostAddressResult Parse(string? input)
    {
        // 日本語入力のままの全角 (「：３３９０」「１９２．１６８…」) も、半角にして受け付ける
        var text = (input ?? "").Normalize(System.Text.NormalizationForm.FormKC).Trim();
        if (text.Length == 0)
        {
            return Fail(text, "接続先を入れてください。");
        }

        if (text.Contains("://", StringComparison.Ordinal) || text.Any(char.IsWhiteSpace))
        {
            return Fail(text, "空白や「rdp://」などは入れず、ホスト名か IP アドレスだけを入れてください。");
        }

        // [IPv6] または [IPv6]:ポート
        if (text.StartsWith('['))
        {
            var close = text.IndexOf(']');
            if (close < 0)
            {
                return Fail(text, "IPv6 アドレスの「]」がありません。");
            }

            var inner = text[1..close];
            var rest = text[(close + 1)..];
            if (!IsIPv6(inner))
            {
                return Fail(text, "IPv6 アドレスの形が正しくありません。");
            }

            if (rest.Length == 0)
            {
                return new HostAddressResult(inner, null, null);
            }

            return rest.StartsWith(':') && TryPort(rest[1..], out var p6)
                ? new HostAddressResult(inner, p6, null)
                : Fail(text, "ポートは「]:3389」のように 1 - 65535 の数字で書いてください。");
        }

        // コロンが 2 つ以上なら、角かっこなしの IPv6 (ポートはつけられない)
        var colons = text.Count(c => c == ':');
        if (colons >= 2)
        {
            return IsIPv6(text)
                ? new HostAddressResult(text, null, null)
                : Fail(text, "IPv6 アドレスの形が正しくありません。ポートをつけるときは [IPv6]:3389 のように書いてください。");
        }

        int? port = null;
        if (colons == 1)
        {
            var at = text.IndexOf(':');
            if (!TryPort(text[(at + 1)..], out var p))
            {
                return Fail(text, "ポートは「:3389」のように 1 - 65535 の数字で書いてください。");
            }

            port = p;
            text = text[..at];
        }

        if (LooksLikeIPv4(text))
        {
            return IsIPv4(text)
                ? new HostAddressResult(text, port, null)
                : Fail(text, "IPv4 アドレスの形が正しくありません (192.168.0.10 のように、0 - 255 の数字を 4 つ)。");
        }

        return IsHostName(text)
            ? new HostAddressResult(text, port, null)
            : Fail(text, "ホスト名の形が正しくありません。使えるのは英数字と「-」「_」「.」で、「.」で区切った各部分は 63 文字までです。");
    }

    private static HostAddressResult Fail(string text, string error) => new(text, null, error);

    private static bool TryPort(string text, out int port) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out port) && port is >= 1 and <= 65535;

    private static bool IsIPv6(string text) =>
        text.Contains(':') && IPAddress.TryParse(text, out var ip) && ip.AddressFamily == AddressFamily.InterNetworkV6;

    /// <summary>数字と「.」だけなら IPv4 のつもりと見なす (「192.168.1」のような書き間違いをホスト名として通さない)。</summary>
    private static bool LooksLikeIPv4(string text) => text.All(c => char.IsAsciiDigit(c) || c == '.');

    private static bool IsIPv4(string text)
    {
        var parts = text.Split('.');
        return parts.Length == 4 && parts.All(p =>
            p.Length is >= 1 and <= 3 &&
            int.TryParse(p, NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n <= 255);
    }

    private static bool IsHostName(string text)
    {
        var name = text.EndsWith('.') ? text[..^1] : text;
        if (name.Length is 0 or > 253)
        {
            return false;
        }

        return name.Split('.').All(label =>
            label.Length is >= 1 and <= 63 &&
            label[0] != '-' && label[^1] != '-' &&
            label.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_'));
    }
}
