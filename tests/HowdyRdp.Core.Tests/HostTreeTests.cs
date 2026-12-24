using HowdyRdp.Core.Models;
using HowdyRdp.Core.Storage;

namespace HowdyRdp.Core.Tests;

/// <summary>接続中のウィンドウの左のツリー (Issue #23) の並びと線。</summary>
public class HostTreeTests
{
    private const HostTreeGuide N = HostTreeGuide.None;
    private const HostTreeGuide P = HostTreeGuide.Pass;
    private const HostTreeGuide T = HostTreeGuide.Tee;
    private const HostTreeGuide E = HostTreeGuide.Elbow;

    /// <summary>
    /// 本社 (web01, dc01 が 2 つ, 子 検証ラボ に test-win11) と 支店 (jump01)、空のグループ 倉庫、グループなしの home-pc。
    /// </summary>
    private static (HostRepository Repo, HostGroup Hq, HostGroup Lab, HostGroup Branch) Seed(TempDir dir)
    {
        var repo = new HostRepository(dir.Paths);
        var hq = repo.AddGroup("本社", "#C5DAF7");
        var lab = repo.AddGroup("検証ラボ", null, hq.Id);
        var branch = repo.AddGroup("支店");
        repo.AddGroup("倉庫");
        repo.AddGroup("空の子", null, branch.Id);
        repo.Upsert(new HostEntry { DisplayName = "web01", HostName = "192.0.2.10", GroupId = hq.Id });
        repo.Upsert(new HostEntry { DisplayName = "dc01", HostName = "192.0.2.11", UserName = "svc-backup", GroupId = hq.Id });
        repo.Upsert(new HostEntry { DisplayName = "dc01", HostName = "192.0.2.11", UserName = "admin", GroupId = hq.Id });
        repo.Upsert(new HostEntry { DisplayName = "test-win11", HostName = "198.51.100.21", GroupId = lab.Id });
        repo.Upsert(new HostEntry { DisplayName = "jump01", HostName = "jump.example.invalid", GroupId = branch.Id });
        repo.Upsert(new HostEntry { DisplayName = "home-pc", HostName = "192.0.2.50" });
        return (repo, hq, lab, branch);
    }

    private static string Label(HostTreeRow r) =>
        r.Kind == HostTreeRowKind.Host ? r.Host!.Title + (r.ShowUser ? $" ({r.Host.UserName})" : "") : r.Group?.Name ?? "グループなし";

    [Fact]
    public void Build_OrdersLikeTheHostList_AndSkipsEmptyGroups()
    {
        using var dir = new TempDir();
        var (repo, _, _, _) = Seed(dir);

        var rows = HostTree.Build(repo);

        Assert.Equal(
            ["本社", "dc01 (admin)", "dc01 (svc-backup)", "web01", "検証ラボ", "test-win11", "支店", "jump01", "グループなし", "home-pc"],
            rows.Select(Label));
        Assert.Equal([0, 1, 1, 1, 1, 2, 0, 1, 0, 1], rows.Select(r => r.Depth));
        Assert.True(rows[^2].IsUngrouped);
        Assert.Equal(Guid.Empty, rows[^2].GroupKey);
    }

    [Fact]
    public void Build_DrawsTeeForMiddleChildren_ElbowForTheLast_AndPassThroughForOpenParents()
    {
        using var dir = new TempDir();
        var (repo, _, _, _) = Seed(dir);

        var rows = HostTree.Build(repo);

        Assert.Empty(rows[0].Guides);                 // 本社
        Assert.Equal([T], rows[1].Guides);            // ├ dc01
        Assert.Equal([T], rows[3].Guides);            // ├ web01
        Assert.Equal([E], rows[4].Guides);            // └ 検証ラボ (本社の最後の子)
        Assert.Equal([N, E], rows[5].Guides);         //   └ test-win11 (検証ラボは最後なので、本社の線は通らない)
        Assert.Equal([E], rows[7].Guides);            // └ jump01
        Assert.Equal([E], rows[9].Guides);            // └ home-pc
    }

    [Fact]
    public void Build_PassesTheParentLine_WhenAChildGroupIsNotLast()
    {
        using var dir = new TempDir();
        var repo = new HostRepository(dir.Paths);
        var top = repo.AddGroup("A");
        var a1 = repo.AddGroup("A-1", null, top.Id);
        var a2 = repo.AddGroup("A-2", null, top.Id);
        repo.Upsert(new HostEntry { DisplayName = "a1-x", HostName = "a1x.example.invalid", GroupId = a1.Id });
        repo.Upsert(new HostEntry { DisplayName = "a2-x", HostName = "a2x.example.invalid", GroupId = a2.Id });

        var rows = HostTree.Build(repo);

        Assert.Equal(["A", "A-1", "a1-x", "A-2", "a2-x"], rows.Select(Label));
        Assert.Equal([T], rows[1].Guides);     // ├ A-1
        Assert.Equal([P, E], rows[2].Guides);  // │ └ a1-x
        Assert.Equal([E], rows[3].Guides);     // └ A-2
        Assert.Equal([N, E], rows[4].Guides);  //   └ a2-x
        Assert.True(rows[0].HasChildren);
    }

    [Fact]
    public void Build_HidesTheInsideOfCollapsedGroups()
    {
        using var dir = new TempDir();
        var (repo, hq, _, _) = Seed(dir);

        var rows = HostTree.Build(repo, new HashSet<Guid> { hq.Id, Guid.Empty });

        Assert.Equal(["本社", "支店", "jump01", "グループなし"], rows.Select(Label));
        Assert.True(rows[0].Collapsed);
        Assert.True(rows[0].HasChildren);
        Assert.True(rows[3].Collapsed);
    }

    [Fact]
    public void Build_WithoutGroups_ListsHostsWithoutAHeading()
    {
        using var dir = new TempDir();
        var repo = new HostRepository(dir.Paths);
        repo.Upsert(new HostEntry { DisplayName = "b", HostName = "b.example.invalid" });
        repo.Upsert(new HostEntry { DisplayName = "a", HostName = "a.example.invalid" });

        var rows = HostTree.Build(repo);

        Assert.Equal(["a", "b"], rows.Select(Label));
        Assert.All(rows, r => Assert.Equal(0, r.Depth));
        Assert.All(rows, r => Assert.Empty(r.Guides));
    }

    [Fact]
    public void Build_WithOnlyEmptyGroups_StillHeadsTheUngroupedHosts_LikeTheHostList()
    {
        using var dir = new TempDir();
        var repo = new HostRepository(dir.Paths);
        repo.AddGroup("空");
        repo.Upsert(new HostEntry { DisplayName = "a", HostName = "a.example.invalid" });

        var rows = HostTree.Build(repo);

        Assert.Equal(["グループなし", "a"], rows.Select(Label));
        Assert.Equal([HostTreeGuide.Elbow], rows[1].Guides);
    }

    [Fact]
    public void Build_OnAnEmptyList_IsEmpty()
    {
        using var dir = new TempDir();
        Assert.Empty(HostTree.Build(new HostRepository(dir.Paths)));
    }

    [Fact]
    public void SessionTreeLayout_DefaultsOpen_AndClampsTheWidth()
    {
        var layout = new SessionTreeLayout();
        Assert.True(layout.Open);
        Assert.Equal(240, layout.Width);

        Assert.Equal(240, new SessionTreeLayout { Width = 0 }.Normalize().Width);
        Assert.Equal(160, new SessionTreeLayout { Width = 20 }.Normalize().Width);
        Assert.Equal(480, new SessionTreeLayout { Width = 9999 }.Normalize().Width);
    }

    [Fact]
    public void Settings_RememberTheTree_AndOldFilesOpenIt()
    {
        using var dir = new TempDir();
        var repo = new SettingsRepository(dir.Paths);
        var s = repo.Current;
        s.SessionTree = new SessionTreeLayout { Open = false, Width = 300 };
        repo.Save(s);

        var loaded = new SettingsRepository(dir.Paths).Current;
        Assert.False(loaded.SessionTree.Open);
        Assert.Equal(300, loaded.SessionTree.Width);

        using var old = new TempDir();
        Directory.CreateDirectory(Path.GetDirectoryName(old.Paths.SettingsFile)!);
        File.WriteAllText(old.Paths.SettingsFile, """{ "HelloSkipMinutes": 5 }""");
        var fromOld = new SettingsRepository(old.Paths).Current;
        Assert.True(fromOld.SessionTree.Open);
        Assert.Equal(240, fromOld.SessionTree.Width);
    }

    [Fact]
    public void Build_PutsFavoritesOnTop_AndKeepsThemInTheirGroups()
    {
        using var dir = new TempDir();
        var (repo, _, _, _) = Seed(dir);
        repo.SetFavorite(repo.All.Single(h => h.DisplayName == "web01").Id, true);
        repo.SetFavorite(repo.All.Single(h => h.DisplayName == "home-pc").Id, true);

        var rows = HostTree.Build(repo);

        Assert.True(rows[0].IsFavorites);
        Assert.False(rows[0].IsUngrouped);
        Assert.Equal(HostTreeRow.FavoritesKey, rows[0].GroupKey);
        Assert.Equal(["home-pc", "web01"], rows.Skip(1).Take(2).Select(Label));
        Assert.All(rows.Take(3), r => Assert.True(r.InFavorites));
        Assert.Equal([T], rows[1].Guides);
        Assert.Equal([E], rows[2].Guides);

        // 下は今までと同じ並び (お気に入りのホストも元のグループに残る)
        Assert.Equal(
            ["本社", "dc01 (admin)", "dc01 (svc-backup)", "web01", "検証ラボ", "test-win11", "支店", "jump01", "グループなし", "home-pc"],
            rows.Skip(3).Select(Label));
        Assert.All(rows.Skip(3), r => Assert.False(r.InFavorites));
        Assert.True(rows[^2].IsUngrouped);
    }

    [Fact]
    public void Build_CollapsesFavorites_WithItsOwnKey()
    {
        using var dir = new TempDir();
        var (repo, _, _, _) = Seed(dir);
        repo.SetFavorite(repo.All.Single(h => h.DisplayName == "home-pc").Id, true);

        var rows = HostTree.Build(repo, new HashSet<Guid> { HostTreeRow.FavoritesKey });

        Assert.True(rows[0].IsFavorites);
        Assert.True(rows[0].Collapsed);
        Assert.Equal("本社", Label(rows[1]));
        Assert.Equal("home-pc", Label(rows[^1])); // 「グループなし」は閉じない
    }

    [Fact]
    public void Build_WithFavoritesButNoGroups_AddsTheUngroupedHeading()
    {
        using var dir = new TempDir();
        var repo = new HostRepository(dir.Paths);
        repo.Upsert(new HostEntry { DisplayName = "a", HostName = "a.example.invalid", Favorite = true });
        repo.Upsert(new HostEntry { DisplayName = "b", HostName = "b.example.invalid" });

        var rows = HostTree.Build(repo);

        Assert.Equal([true, true, false, false, false], rows.Select(r => r.InFavorites));
        Assert.True(rows[2].IsUngrouped);
        Assert.Equal(["a", "b"], rows.Skip(3).Select(Label));
    }

    [Fact]
    public void IsSameRow_TellsTheTwoRowsOfAFavoriteApart()
    {
        using var dir = new TempDir();
        var (repo, _, _, _) = Seed(dir);
        var web = repo.All.Single(h => h.DisplayName == "web01");
        repo.SetFavorite(web.Id, true);

        var before = HostTree.Build(repo).Where(r => r.Host?.Id == web.Id).ToList();
        var after = HostTree.Build(repo).Where(r => r.Host?.Id == web.Id).ToList();

        Assert.Equal(2, before.Count);
        Assert.True(before[0].IsSameRow(after[0]));
        Assert.True(before[1].IsSameRow(after[1]));
        Assert.False(before[0].IsSameRow(after[1]));
    }
}
