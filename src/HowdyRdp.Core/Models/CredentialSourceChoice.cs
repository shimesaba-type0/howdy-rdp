namespace HowdyRdp.Core.Models;

/// <summary>
/// 実際に使うパスワードの保管先と、その出どころ。ホスト → 子のグループ → 親のグループ → 全体の既定 とたどって、
/// 最初に自分で決めているところ (接続の設定の <see cref="RdpSource"/> と同じ順)。
/// </summary>
/// <param name="Kind">使う保管先。</param>
/// <param name="From">どこで決めたか。</param>
/// <param name="Group">グループで決めていれば、そのグループ。</param>
public sealed record CredentialSourceChoice(CredentialSourceKind Kind, RdpSourceKind From, HostGroup? Group = null)
{
    /// <summary>画面に出す出どころ。</summary>
    public string Describe() => From switch
    {
        RdpSourceKind.Group => $"グループ「{Group?.Name}」の設定",
        RdpSourceKind.Host => "このホストだけの設定",
        _ => "全体の既定",
    };
}
