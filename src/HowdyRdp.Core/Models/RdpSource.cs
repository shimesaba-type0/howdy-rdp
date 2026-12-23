namespace HowdyRdp.Core.Models;

/// <summary>接続設定をどこから取るか。</summary>
public enum RdpSourceKind
{
    /// <summary>設定画面の既定値 (全体の既定値)。</summary>
    Defaults = 0,

    /// <summary>グループの設定 (そのグループだけの設定)。</summary>
    Group = 1,

    /// <summary>このホストだけの設定。</summary>
    Host = 2,
}

/// <summary>
/// 実際に使う接続設定の出どころ。ホスト → 子のグループ → 親のグループ → 全体の既定値 とたどって、
/// 最初に自分の設定を持つところ。
/// </summary>
/// <param name="Kind">どこの設定か。</param>
/// <param name="Group">グループの設定なら、そのグループ。</param>
/// <param name="Options">ホストかグループの設定。全体の既定値なら null。</param>
public sealed record RdpSource(RdpSourceKind Kind, HostGroup? Group, RdpOptions? Options)
{
    public static RdpSource Defaults { get; } = new(RdpSourceKind.Defaults, null, null);

    /// <summary>実際に使う設定。全体の既定値なら <paramref name="defaults"/>。いつも写しを返す。</summary>
    public RdpOptions OptionsOr(RdpOptions defaults) => (Options ?? defaults).Clone().Normalize();

    /// <summary>画面に出す出どころ (「全体の既定値」「グループ「本社」の設定」「このホストだけの設定」)。</summary>
    public string Describe() => Kind switch
    {
        RdpSourceKind.Group => $"グループ「{Group?.Name}」の設定",
        RdpSourceKind.Host => "このホストだけの設定",
        _ => "全体の既定値",
    };
}
