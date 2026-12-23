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
    bool Collapsed)
{
    /// <summary>「グループなし」の見出し (グループが 1 つ以上あるときだけ出る)。</summary>
    public bool IsUngrouped => Kind == HostTreeRowKind.Group && Group is null;

    /// <summary>開閉を覚えるときの鍵。グループは Id、「グループなし」は <see cref="Guid.Empty"/>。ホストの行は null。</summary>
    public Guid? GroupKey => Kind == HostTreeRowKind.Group ? Group?.Id ?? Guid.Empty : null;
}

/// <summary>
/// ホスト一覧から、接続中のウィンドウの左に出すツリー (グループ 2 段とホスト) を作る。
/// 並びはホスト一覧と同じ: いちばん上の段のグループ (保存してある並び) の下に、そのグループのホスト (名前順)、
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
            // ホスト一覧と同じく、グループが 1 つでもあれば (中が空でも)「グループなし」の見出しを出す
            if (repo.Groups.Count > 0)
            {
                var ungrouped = new Node(null, null);
                ungrouped.Children.AddRange(loose);
                roots.Add(ungrouped);
            }
            else
            {
                // グループがひとつもなければ、見出しは出さずにホストだけ並べる
                roots.AddRange(loose);
            }
        }

        var rows = new List<HostTreeRow>();
        Walk(roots, [], rows, all, collapsed);
        return rows;
    }

    /// <summary>同じ接続先 (ホスト名・ポート) で、ユーザーなどが違うホストがほかにもあるか (ユーザー名を添えて見分ける)。</summary>
    public static bool HasTwin(HostEntry host, IReadOnlyList<HostEntry> all) =>
        all.Any(o => o.Id != host.Id && o.Port == host.Port && string.Equals(o.HostName, host.HostName, StringComparison.OrdinalIgnoreCase));

    /// <param name="ancestorsLast">上の段の節が、それぞれ最後の子かどうか (いちばん上の段から順に)。</param>
    private static void Walk(List<Node> nodes, List<bool> ancestorsLast, List<HostTreeRow> rows, IReadOnlyList<HostEntry> all, IReadOnlySet<Guid> collapsed)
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
                rows.Add(new HostTreeRow(HostTreeRowKind.Host, depth, guides, null, host, HasTwin(host, all), false, false));
                continue;
            }

            var key = node.Group?.Id ?? Guid.Empty;
            var isCollapsed = collapsed.Contains(key);
            rows.Add(new HostTreeRow(HostTreeRowKind.Group, depth, guides, node.Group, null, false, node.Children.Count > 0, isCollapsed));
            if (!isCollapsed)
            {
                Walk(node.Children, [.. ancestorsLast, last], rows, all, collapsed);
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
