using HowdyRdp.Core.Models;
using HowdyRdp.Core.Storage;
using HowdyRdp.Core.Transfer;

namespace HowdyRdp.Core.Tests;

/// <summary>グループの入れ子 (2 段まで) とタグ (0.1.42 から)。</summary>
public class NestedGroupsAndTagsTests
{
    [Fact]
    public void ChildGroup_UsesParentColor_AndShowsPath()
    {
        using var dir = new TempDir();
        var repo = new HostRepository(dir.Paths);
        var kyushu = repo.AddGroup("九州", "#C5DAF7");
        var hq = repo.AddGroup("本社", null, kyushu.Id);
        var dc = repo.AddGroup("データセンター", "#F7E6C5", kyushu.Id);
        var host = new HostEntry { HostName = "192.0.2.10", GroupId = hq.Id };
        repo.Upsert(host);

        var loaded = new HostRepository(dir.Paths);
        Assert.Equal(kyushu.Id, loaded.FindGroup(hq.Id)!.ParentId);
        Assert.Equal("#C5DAF7", loaded.ColorOfGroup(loaded.FindGroup(hq.Id)));
        Assert.Equal("#F7E6C5", loaded.ColorOfGroup(loaded.FindGroup(dc.Id)));
        Assert.Equal("九州 / 本社", loaded.PathOf(loaded.FindGroup(hq.Id)));
        Assert.Equal("九州", loaded.PathOf(loaded.FindGroup(kyushu.Id)));
        Assert.True(loaded.IsInGroup(loaded.All[0], kyushu.Id));
        Assert.True(loaded.IsInGroup(loaded.All[0], hq.Id));
        Assert.False(loaded.IsInGroup(loaded.All[0], dc.Id));
        Assert.Equal("#C5DAF7", loaded.ColorOf(loaded.All[0]));
    }

    [Fact]
    public void Nesting_StopsAtTwoLevels()
    {
        using var dir = new TempDir();
        var repo = new HostRepository(dir.Paths);
        var top = repo.AddGroup("top");
        var child = repo.AddGroup("child", null, top.Id);

        // 子の下には作れない (いちばん上の段に入る)
        var grandchild = repo.AddGroup("grandchild", null, child.Id);
        Assert.Null(grandchild.ParentId);

        // 子のあるグループは子にできない。自分の下にも入れない
        var other = repo.AddGroup("other");
        Assert.False(repo.SetParent(top.Id, other.Id));
        Assert.False(repo.SetParent(other.Id, other.Id));
        Assert.False(repo.SetParent(other.Id, child.Id));
        Assert.True(repo.SetParent(other.Id, top.Id));
        Assert.Equal([top.Id, child.Id, other.Id, grandchild.Id], repo.OrderedGroups.Select(g => g.Id));
        Assert.True(repo.SetParent(other.Id, null));
        Assert.Null(repo.FindGroup(other.Id)!.ParentId);
    }

    [Fact]
    public void BrokenNesting_IsRepairedOnLoad()
    {
        using var dir = new TempDir();
        var repo = new HostRepository(dir.Paths);
        var a = repo.AddGroup("a");
        var b = repo.AddGroup("b", null, a.Id);
        var c = repo.AddGroup("c");

        // 手で書き換えたような形: c → b → a (3 段) と、無い親
        repo.FindGroup(c.Id)!.ParentId = b.Id;
        var lost = repo.AddGroup("lost");
        repo.FindGroup(lost.Id)!.ParentId = Guid.NewGuid();
        repo.Save();

        var loaded = new HostRepository(dir.Paths);
        Assert.Equal(a.Id, loaded.FindGroup(b.Id)!.ParentId);
        Assert.Null(loaded.FindGroup(c.Id)!.ParentId);
        Assert.Null(loaded.FindGroup(lost.Id)!.ParentId);
    }

    [Fact]
    public void RemoveGroup_MovesHostsUp_AndChildrenToTop()
    {
        using var dir = new TempDir();
        var repo = new HostRepository(dir.Paths);
        var top = repo.AddGroup("top");
        var child = repo.AddGroup("child", null, top.Id);
        var inChild = new HostEntry { HostName = "a.example.invalid", GroupId = child.Id };
        var inTop = new HostEntry { HostName = "b.example.invalid", GroupId = top.Id };
        repo.Upsert(inChild);
        repo.Upsert(inTop);

        Assert.True(repo.RemoveGroup(child.Id));
        Assert.Equal(top.Id, repo.Find(inChild.Id)!.GroupId);

        var child2 = repo.AddGroup("child2", null, top.Id);
        Assert.True(repo.RemoveGroup(top.Id));
        Assert.Null(repo.Find(inTop.Id)!.GroupId);
        Assert.Null(repo.FindGroup(child2.Id)!.ParentId);
    }

    [Fact]
    public void MoveGroup_SwapsWithinSameParentOnly()
    {
        using var dir = new TempDir();
        var repo = new HostRepository(dir.Paths);
        var a = repo.AddGroup("a");
        var a1 = repo.AddGroup("a1", null, a.Id);
        var b = repo.AddGroup("b");
        var a2 = repo.AddGroup("a2", null, a.Id);

        repo.MoveGroup(a2.Id, -1);
        Assert.Equal(["a", "a2", "a1", "b"], repo.OrderedGroups.Select(g => g.Name));
        repo.MoveGroup(b.Id, -1);
        Assert.Equal(["b", "a", "a2", "a1"], repo.OrderedGroups.Select(g => g.Name));
        repo.MoveGroup(a1.Id, 1);
        Assert.Equal(["b", "a", "a2", "a1"], repo.OrderedGroups.Select(g => g.Name));
    }

    [Fact]
    public void Tags_AreParsedAndCleaned()
    {
        Assert.Equal(["本番", "AD", "証明書 3月まで", "監視"], HostTags.Parse(" 本番, AD、 証明書  3月まで ,,監視,ad "));
        Assert.Equal("本番, AD", HostTags.Format(["本番", "AD"]));
        Assert.Equal(HostTags.MaxLength, HostTags.Parse(new string('x', 50))[0].Length);
        Assert.Equal(HostTags.MaxCount, HostTags.Normalize(Enumerable.Range(0, 30).Select(i => $"t{i}")).Count);
    }

    [Fact]
    public void ColoredTags_ComeFirst_AtMostTwo_AndSetTheLineColor()
    {
        using var dir = new TempDir();
        var repo = new HostRepository(dir.Paths);
        repo.SetTagColor("本番", "#e48e8b");
        repo.SetTagColor("AD", "#CDB8EC");
        repo.SetTagColor("踏み台", "#F2C49B");
        var group = repo.AddGroup("九州", "#C5DAF7");
        var host = new HostEntry { HostName = "192.0.2.10", GroupId = group.Id, Tags = ["監視", "本番", "AD", "踏み台"] };
        var plain = new HostEntry { HostName = "192.0.2.11", GroupId = group.Id, Tags = ["監視"] };
        var own = new HostEntry { HostName = "192.0.2.12", Color = "#8BE4A1", Tags = ["本番"] };
        repo.Upsert(host);
        repo.Upsert(plain);
        repo.Upsert(own);

        var loaded = new HostRepository(dir.Paths);
        var tags = loaded.TagsOf(loaded.Find(host.Id)!);
        Assert.Equal(["本番", "AD", "踏み台", "監視"], tags.Select(t => t.Name));
        Assert.Equal(["#E48E8B", "#CDB8EC", null, null], tags.Select(t => t.Color));
        Assert.Equal("#E48E8B", loaded.LineColorOf(loaded.Find(host.Id)!));
        Assert.Equal("#E48E8B", loaded.ColorOf(loaded.Find(host.Id)!));
        Assert.Null(loaded.LineColorOf(loaded.Find(plain.Id)!));
        Assert.Equal("#C5DAF7", loaded.ColorOf(loaded.Find(plain.Id)!));
        Assert.Equal("#8BE4A1", loaded.LineColorOf(loaded.Find(own.Id)!));
        Assert.Equal(["AD", "本番", "監視", "踏み台"], loaded.AllTags.Order(StringComparer.Ordinal));

        loaded.SetTagColor("本番", null);
        Assert.Null(loaded.ColorOfTag("本番"));
        Assert.Equal("#CDB8EC", loaded.LineColorOf(loaded.Find(host.Id)!));
    }

    [Fact]
    public void Backup_RestoresNestingAndTags_IntoEmptyList()
    {
        using var source = new TempDir();
        var repo = new HostRepository(source.Paths);
        var kyushu = repo.AddGroup("九州", "#C5DAF7");
        var hq = repo.AddGroup("本社", null, kyushu.Id);
        repo.SetTagColor("本番", "#E48E8B");
        var host = new HostEntry { DisplayName = "ad-01", HostName = "192.0.2.10", GroupId = hq.Id, Tags = ["本番", "AD"] };
        repo.Upsert(host);

        var doc = HostImporter.CreateExport(repo, null, "test");
        // 子を先に並べても、親から取り込む
        doc.Groups.Reverse();

        using var target = new TempDir();
        var fresh = new HostRepository(target.Paths);
        var result = HostImporter.Apply(fresh, doc, ImportConflictMode.Overwrite);

        Assert.Equal(2, result.GroupsAdded);
        var restored = fresh.Find(host.Id)!;
        Assert.Equal("九州 / 本社", fresh.PathOf(fresh.GroupOf(restored)));
        Assert.Equal(["本番", "AD"], restored.Tags);
        Assert.Equal("#E48E8B", fresh.ColorOfTag("本番"));
    }

    [Fact]
    public void Import_MatchesChildGroupByNameUnderSameParent()
    {
        using var dir = new TempDir();
        var repo = new HostRepository(dir.Paths);
        var kyushu = repo.AddGroup("九州");
        var kanto = repo.AddGroup("関東");
        var kyushuHq = repo.AddGroup("本社", null, kyushu.Id);
        repo.AddGroup("本社", null, kanto.Id);

        // 別の PC で作った、同じ名前の「関東 / 本社」
        var otherKanto = new HostGroup { Name = "関東" };
        var otherHq = new HostGroup { Name = "本社", ParentId = otherKanto.Id };
        var doc = new HostExportDocument
        {
            Groups = [otherKanto, otherHq],
            Hosts = [new HostEntry { HostName = "192.0.2.30", GroupId = otherHq.Id }],
        };

        var result = HostImporter.Apply(repo, doc, ImportConflictMode.AddAsNew);
        Assert.Equal(0, result.GroupsAdded);
        var host = repo.All.Single();
        Assert.Equal("関東 / 本社", repo.PathOf(repo.GroupOf(host)));
        Assert.NotEqual(kyushuHq.Id, host.GroupId);
    }
}
