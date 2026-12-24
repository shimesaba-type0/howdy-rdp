using HowdyRdp.Core.Storage;

namespace HowdyRdp.Core.Models;

/// <summary>ツリーの 1 行が、グループの見出しかホストか。</summary>
public enum HostTreeRowKind
{
    Group = 0,
    Host = 1,
}

/// <summary>
/// ツリーの線の 1 列 (左から、深さ 0 の行の子をつなぐ列、深さ 1 の行の子をつなぐ列…)。
/// </summary>
public enum HostTreeGuide
{
    /// <summary>何も描かない。</summary>
    None = 0,

    /// <summary>上から下へ通るだけの線 (│)。上の段のグループに、まだ下に兄弟がある。</summary>
    Pass = 1,

    /// <summary>この行へ枝分かれして、下へも続く線 (├)。</summary>
    Tee = 2,

    /// <summary>この行で終わる線 (└)。最後の子。</summary>
    Elbow = 3,
}

/// <summary>
/// 接続中のウィンドウの左に出すツリーの 1 行。
/// <see cref="Guides"/> は左の列から順に、その行に描く線。長さは <see cref="Depth"/> と同じ。
/// </summary>
public sealed record HostTreeRow(
    HostTreeRowKind Kind,
    int Depth,
    IReadOnlyList<HostTreeGuide> Guides,
    HostGroup? Group,
    HostEntry? Host,
    bool ShowUser,
    bool HasChildren,
    bool Collapsed,
    bool InFavorites = false)
{
    /// <summary>「お気に入り」の開閉を覚えるときの鍵 (グループの Id と重ならない決まった値)。</summary>
    public static readonly Guid FavoritesKey = new("6b1f0c52-0d3e-4c1b-9a55-5fa7041e0001");

    /// <summary>いちばん上の「お気に入り」の見出し (お気に入りのホストがあるときだけ出る)。</summary>
    public bool IsFavorites => Kind == HostTreeRowKind.Group && InFavorites;

    /// <summary>「グループなし」の見出し (グループかお気に入りが 1 つ以上あるときだけ出る)。</summary>
    public bool IsUngrouped => Kind == HostTreeRowKind.Group && Group is null && !InFavorites;

    /// <summary>開閉を覚えるときの鍵。グループは Id、「お気に入り」は <see cref="FavoritesKey"/>、「グループなし」は <see cref="Guid.Empty"/>。ホストの行は null。</summary>
    public Guid? GroupKey => Kind != HostTreeRowKind.Group ? null : InFavorites ? FavoritesKey : Group?.Id ?? Guid.Empty;

    /// <summary>
    /// 同じ行か (作り直す前と後で、選んでいた行を探すため)。
    /// お気に入りのホストは「お気に入り」と元のグループの 2 か所に出るので、どちらの行かも見る。
    /// </summary>
    public bool IsSameRow(HostTreeRow other) =>
        Kind == other.Kind && InFavorites == other.InFavorites && GroupKey == other.GroupKey && Host?.Id == other.Host?.Id;
}

/// <summary>
/// ホスト一覧から、接続中のウィンドウの左に出すツリー (グループ 2 段とホスト) を作る。
/// お気に入りのホストがあれば、いちばん上に「お気に入り」としてまとめる (元のグループにもそのまま出す)。
/// その下の並びはホスト一覧と同じ: いちばん上の段のグループ (保存してある並び) の下に、そのグループのホスト (名前順)、
/// 続けて子のグループとそのホスト。最後に「グループなし」。ホストのないグループは出さない。
/// </summary>
public static class HostTree
{
    /// <param name="repo">ホスト一覧。</param>
    /// <param name="collapsed">たたんでいるグループ (<see cref="HostTreeRow.GroupKey"/>)。たたんだグループの中の行は出さない。</param>
    public static IReadOnlyList<HostTreeRow> Build(HostRepository repo, IReadOnlySet<Guid>? collapsed = null)
    {
        collapsed ??= new HashSet<Guid>();
        var all = repo.All;
        var sorted = all
            .OrderBy(h => h.Title, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(h => h.UserName, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

        // 木の形を先に作り (節と子)、あとで線を決める
        var roots = new List<Node>();
        var favorites = sorted.Where(h => h.Favorite).ToList();
        if (favorites.Count > 0)
        {
            var node = new Node(null, null);
            node.Children.AddRange(favorites.Select(h => new Node(null, h)));
            roots.Add(node);
        }

        foreach (var group in repo.OrderedGroups.Where(g => g.ParentId is null))
        {
            var node = new Node(group, null);
            node.Children.AddRange(sorted.Where(h => h.GroupId == group.Id).Select(h => new Node(null, h)));
            foreach (var child in repo.ChildrenOf(group.Id))
            {
                var hosts = sorted.Where(h => h.GroupId == child.Id).ToList();
                if (hosts.Count == 0)
                {
                    continue;
                }

                var childNode = new Node(child, null);
                childNode.Children.AddRange(hosts.Select(h => new Node(null, h)));
                node.Children.Add(childNode);
            }

            if (node.Children.Count > 0)
            {
                roots.Add(node);
            }
        }

        var loose = sorted.Where(h => repo.GroupOf(h) is null).Select(h => new Node(null, h)).ToList();
        if (loose.Count > 0)
        {
            // ホスト一覧と同じく、グループが 1 つでもあれば (中が空でも)「グループなし」の見出しを出す。
            // お気に入りがあるときも、その続きに見えないように出す
            if (repo.Groups.Count > 0 || favorites.Count > 0)
            {
                var ungrouped = new Node(null, null);
                ungrouped.Children.AddRange(loose);
                roots.Add(ungrouped);
            }
            else
            {
                // グループもお気に入りもなければ、見出しは出さずにホストだけ並べる
                roots.AddRange(loose);
            }
        }

        var rows = new List<HostTreeRow>();
        Walk(roots, [], rows, all, collapsed, favorites.Count > 0 ? roots[0] : null, inFavorites: false);
        return rows;
    }

    /// <summary>同じ接続先 (ホスト名・ポート) で、ユーザーなどが違うホストがほかにもあるか (ユーザー名を添えて見分ける)。</summary>
    /// <summary>同じ接続先 (ホスト名か IP アドレスとポート) かを見分けるかぎ。HasTwin と同じく大文字小文字は区別しない。</summary>
    public static string TargetKeyOf(HostEntry host) => $"{host.HostName.ToUpperInvariant()}:{host.Port}";

    /// <summary>ツリーでマウスを乗せたときの文。省略していない名前と、ユーザー名 (ドメインも) を 1 行ずつ。</summary>
    public static string TipOf(HostEntry host)
    {
        var user = host.UserName.Trim();
        return user.Length > 0 ? $"{host.Title}\n{user}" : host.Title;
    }

    public static bool HasTwin(HostEntry host, IReadOnlyList<HostEntry> all) =>
        all.Any(o => o.Id != host.Id && o.Port == host.Port && string.Equals(o.HostName, host.HostName, StringComparison.OrdinalIgnoreCase));

    /// <param name="ancestorsLast">上の段の節が、それぞれ最後の子かどうか (いちばん上の段から順に)。</param>
    /// <param name="favorites">「お気に入り」の節。なければ null。</param>
    /// <param name="inFavorites">「お気に入り」の中を並べているか。</param>
    private static void Walk(List<Node> nodes, List<bool> ancestorsLast, List<HostTreeRow> rows, IReadOnlyList<HostEntry> all, IReadOnlySet<Guid> collapsed, Node? favorites, bool inFavorites)
    {
        var depth = ancestorsLast.Count;
        for (var i = 0; i < nodes.Count; i++)
        {
            var node = nodes[i];
            var last = i == nodes.Count - 1;

            // 左の列: 上の段の節に下の兄弟があれば通る線。最後の列はこの行への枝
            var guides = new List<HostTreeGuide>(depth);
            for (var c = 0; c < depth - 1; c++)
            {
                guides.Add(ancestorsLast[c + 1] ? HostTreeGuide.None : HostTreeGuide.Pass);
            }

            if (depth > 0)
            {
                guides.Add(last ? HostTreeGuide.Elbow : HostTreeGuide.Tee);
            }

            if (node.Host is { } host)
            {
                rows.Add(new HostTreeRow(HostTreeRowKind.Host, depth, guides, null, host, HasTwin(host, all), false, false, inFavorites));
                continue;
            }

            var isFavorites = ReferenceEquals(node, favorites);
            var key = isFavorites ? HostTreeRow.FavoritesKey : node.Group?.Id ?? Guid.Empty;
            var isCollapsed = collapsed.Contains(key);
            rows.Add(new HostTreeRow(HostTreeRowKind.Group, depth, guides, node.Group, null, false, node.Children.Count > 0, isCollapsed, isFavorites));
            if (!isCollapsed)
            {
                Walk(node.Children, [.. ancestorsLast, last], rows, all, collapsed, favorites, isFavorites);
            }
        }
    }

    private sealed class Node(HostGroup? group, HostEntry? host)
    {
        public HostGroup? Group { get; } = group;

        public HostEntry? Host { get; } = host;

        public List<Node> Children { get; } = [];
    }
}
