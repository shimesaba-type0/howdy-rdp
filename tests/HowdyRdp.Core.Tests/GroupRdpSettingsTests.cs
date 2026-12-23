using HowdyRdp.Core.Models;
using HowdyRdp.Core.Storage;
using HowdyRdp.Core.Transfer;

namespace HowdyRdp.Core.Tests;

/// <summary>グループの接続設定と、その受け継ぎ (Issue #22)。</summary>
public class GroupRdpSettingsTests
{
    private static readonly RdpOptions Defaults = new() { DesktopWidth = 1920, DesktopHeight = 1080 };

    private static RdpOptions Size(int width, int height) => new() { DesktopWidth = width, DesktopHeight = height };

    /// <summary>
    /// Issue の例の形。A (自分の設定) の下に A-1・A-2 (受け継ぐ) と A-3 (自分の設定)。A-2 の中に受け継ぐホストと、自分の設定のホスト A-2-5。
    /// B は設定なし。グループなしのホストもある。
    /// </summary>
    private sealed class Example
    {
        public Example(TempDir dir)
        {
            Repo = new HostRepository(dir.Paths);
            A = Repo.AddGroup("A");
            A1 = Repo.AddGroup("A-1", null, A.Id);
            A2 = Repo.AddGroup("A-2", null, A.Id);
            A3 = Repo.AddGroup("A-3", null, A.Id);
            B = Repo.AddGroup("B");
            Repo.SetGroupRdp(A.Id, Size(2560, 1440));
            Repo.SetGroupRdp(A3.Id, Size(1920, 1200));

            A21 = Add("A-2-1", A2.Id);
            A25 = Add("A-2-5", A2.Id, Size(1280, 800));
            A11 = Add("A-1-1", A1.Id);
            ADirect = Add("A-0", A.Id);
            A31 = Add("A-3-1", A3.Id);
            B1 = Add("b-01", B.Id);
            Loose = Add("home-pc", null);
        }

        public HostRepository Repo { get; }

        public HostGroup A { get; }

        public HostGroup A1 { get; }

        public HostGroup A2 { get; }

        public HostGroup A3 { get; }

        public HostGroup B { get; }

        public HostEntry A21 { get; }

        public HostEntry A25 { get; }

        public HostEntry A11 { get; }

        public HostEntry ADirect { get; }

        public HostEntry A31 { get; }

        public HostEntry B1 { get; }

        public HostEntry Loose { get; }

        private HostEntry Add(string name, Guid? group, RdpOptions? rdp = null)
        {
            var host = new HostEntry { DisplayName = name, HostName = $"{name}.example.invalid", GroupId = group, Rdp = rdp };
            Repo.Upsert(host);
            return host;
        }
    }

    [Fact]
    public void Effective_FollowsHost_ChildGroup_ParentGroup_ThenDefaults()
    {
        using var dir = new TempDir();
        var x = new Example(dir);
        var r = x.Repo;

        Assert.Equal(2560, r.EffectiveRdpOf(x.A21, Defaults).DesktopWidth);   // A-2 は受け継ぐので A の設定
        Assert.Equal(2560, r.EffectiveRdpOf(x.A11, Defaults).DesktopWidth);   // A-1 も同じ
        Assert.Equal(2560, r.EffectiveRdpOf(x.ADirect, Defaults).DesktopWidth); // A の直下
        Assert.Equal(1280, r.EffectiveRdpOf(x.A25, Defaults).DesktopWidth);   // ホストだけの設定
        Assert.Equal(1200, r.EffectiveRdpOf(x.A31, Defaults).DesktopHeight);  // A-3 は自分の設定
        Assert.Equal(1080, r.EffectiveRdpOf(x.B1, Defaults).DesktopHeight);   // B は設定なし → 全体の既定値
        Assert.Equal(1080, r.EffectiveRdpOf(x.Loose, Defaults).DesktopHeight); // グループなし → 全体の既定値
    }

    [Fact]
    public void Source_SaysWhereTheSettingsComeFrom()
    {
        using var dir = new TempDir();
        var x = new Example(dir);
        var r = x.Repo;

        var a21 = r.RdpSourceOf(x.A21);
        Assert.Equal(RdpSourceKind.Group, a21.Kind);
        Assert.Equal(x.A.Id, a21.Group!.Id);
        Assert.Equal("グループ「A」の設定", a21.Describe());

        Assert.Equal(RdpSourceKind.Host, r.RdpSourceOf(x.A25).Kind);
        Assert.Equal("このホストだけの設定", r.RdpSourceOf(x.A25).Describe());
        Assert.Equal(x.A3.Id, r.RdpSourceOf(x.A31).Group!.Id);
        Assert.Equal(RdpSourceKind.Defaults, r.RdpSourceOf(x.B1).Kind);
        Assert.Equal("全体の既定値", r.RdpSourceOf(x.Loose).Describe());

        // グループどうし: 子が受け継ぐ先は親、親が受け継ぐ先は全体の既定値
        Assert.Equal(x.A.Id, r.InheritedRdpOf(x.A2.Id).Group!.Id);
        Assert.Equal(RdpSourceKind.Defaults, r.InheritedRdpOf(x.A.ParentId).Kind);
        Assert.Equal(RdpSourceKind.Defaults, r.InheritedRdpOf(null).Kind);
    }

    [Fact]
    public void Effective_IsACopy_AndNormalized()
    {
        using var dir = new TempDir();
        var x = new Example(dir);

        var used = x.Repo.EffectiveRdpOf(x.A21, Defaults);
        used.DesktopWidth = 1280;
        Assert.Equal(2560, x.Repo.FindGroup(x.A.Id)!.Rdp!.DesktopWidth);

        // おかしな値は、決めるときに直す
        x.Repo.SetGroupRdp(x.B.Id, new RdpOptions { DesktopWidth = 1234, DesktopHeight = 567, ColorDepth = 7 });
        var b = x.Repo.EffectiveRdpOf(x.B1, Defaults);
        Assert.Equal((1920, 1080), (b.DesktopWidth, b.DesktopHeight));
        Assert.Equal(32, b.ColorDepth);
    }

    [Fact]
    public void ClearingGroupSettings_GoesBackToTheParent()
    {
        using var dir = new TempDir();
        var x = new Example(dir);

        Assert.True(x.Repo.SetGroupRdp(x.A3.Id, null));
        Assert.Equal(2560, x.Repo.EffectiveRdpOf(x.A31, Defaults).DesktopWidth);
        Assert.False(x.Repo.SetGroupRdp(Guid.NewGuid(), null));
    }

    [Fact]
    public void MovingAHost_UsesTheNewParentsSettings()
    {
        using var dir = new TempDir();
        var x = new Example(dir);

        x.Repo.MoveToGroup(x.A21.Id, x.B.Id);
        Assert.Equal(RdpSourceKind.Defaults, x.Repo.RdpSourceOf(x.Repo.Find(x.A21.Id)!).Kind);

        x.Repo.MoveToGroup(x.B1.Id, x.A3.Id);
        Assert.Equal(1200, x.Repo.EffectiveRdpOf(x.Repo.Find(x.B1.Id)!, Defaults).DesktopHeight);

        // ホストだけの設定は、どこへ移してもそのまま
        x.Repo.MoveToGroup(x.A25.Id, null);
        Assert.Equal(1280, x.Repo.EffectiveRdpOf(x.Repo.Find(x.A25.Id)!, Defaults).DesktopWidth);
    }

    [Fact]
    public void MovingAGroup_UsesTheNewParentsSettings()
    {
        using var dir = new TempDir();
        var x = new Example(dir);

        Assert.True(x.Repo.SetParent(x.A2.Id, x.B.Id));
        Assert.Equal(1080, x.Repo.EffectiveRdpOf(x.A21, Defaults).DesktopHeight);

        // 自分の設定を持つグループは、移しても自分の設定のまま
        Assert.True(x.Repo.SetParent(x.A3.Id, null));
        Assert.Equal(1200, x.Repo.EffectiveRdpOf(x.A31, Defaults).DesktopHeight);
    }

    [Fact]
    public void GroupSettings_PersistAcrossReload_AndRenameKeepsThem()
    {
        using var dir = new TempDir();
        var x = new Example(dir);
        var renamed = x.Repo.FindGroup(x.A.Id)!.Clone();
        renamed.Name = "A (新)";
        x.Repo.UpdateGroup(renamed);

        var loaded = new HostRepository(dir.Paths);
        Assert.Equal(2560, loaded.FindGroup(x.A.Id)!.Rdp!.DesktopWidth);
        Assert.Null(loaded.FindGroup(x.A2.Id)!.Rdp);
        Assert.Equal(2560, loaded.EffectiveRdpOf(loaded.Find(x.A21.Id)!, Defaults).DesktopWidth);
    }

    [Fact]
    public void Clone_CopiesGroupSettings()
    {
        var group = new HostGroup { Name = "A", Rdp = Size(2560, 1440) };
        var copy = group.Clone();
        copy.Rdp!.DesktopWidth = 1280;

        Assert.Equal(2560, group.Rdp.DesktopWidth);
    }

    [Fact]
    public void OldFile_WithoutGroupSettings_BehavesAsBefore()
    {
        using var dir = new TempDir();
        var groupId = Guid.NewGuid();
        Directory.CreateDirectory(Path.GetDirectoryName(dir.Paths.HostsFile)!);
        File.WriteAllText(dir.Paths.HostsFile, $$"""
            {
              "Version": 2,
              "Groups": [ { "Id": "{{groupId}}", "Name": "本社" } ],
              "Hosts": [
                { "Id": "{{Guid.NewGuid()}}", "HostName": "a.example.invalid", "GroupId": "{{groupId}}" },
                { "Id": "{{Guid.NewGuid()}}", "HostName": "b.example.invalid", "GroupId": "{{groupId}}", "Rdp": { "DesktopWidth": 1600, "DesktopHeight": 900 } }
              ]
            }
            """);

        var repo = new HostRepository(dir.Paths);
        Assert.Null(repo.FindGroup(groupId)!.Rdp);
        var a = repo.All.Single(h => h.HostName == "a.example.invalid");
        var b = repo.All.Single(h => h.HostName == "b.example.invalid");
        Assert.Equal(RdpSourceKind.Defaults, repo.RdpSourceOf(a).Kind);
        Assert.Equal(1600, repo.EffectiveRdpOf(b, Defaults).DesktopWidth);
    }

    [Fact]
    public void Backup_CarriesGroupSettings_IntoAnEmptyList()
    {
        using var dir = new TempDir();
        var x = new Example(dir);
        var doc = HostImporter.CreateExport(x.Repo, null, null);

        using var other = new TempDir();
        var target = new HostRepository(other.Paths);
        HostImporter.Apply(target, doc, ImportConflictMode.AddAsNew);

        var a21 = target.All.Single(h => h.DisplayName == "A-2-1");
        var src = target.RdpSourceOf(a21);
        Assert.Equal("A", src.Group!.Name);
        Assert.Equal(2560, src.Options!.DesktopWidth);
        Assert.Equal(1200, target.EffectiveRdpOf(target.All.Single(h => h.DisplayName == "A-3-1"), Defaults).DesktopHeight);
    }

    [Fact]
    public void Import_Overwrite_TakesTheFilesGroupSettings_SkipKeepsThisPcs()
    {
        using var dir = new TempDir();
        var x = new Example(dir);
        var doc = HostImporter.CreateExport(x.Repo, null, null);

        // この PC で A の設定を変え、B に設定を足す
        x.Repo.SetGroupRdp(x.A.Id, Size(1366, 768));
        x.Repo.SetGroupRdp(x.B.Id, Size(1440, 900));

        HostImporter.Apply(x.Repo, doc, ImportConflictMode.Skip);
        Assert.Equal(1366, x.Repo.FindGroup(x.A.Id)!.Rdp!.DesktopWidth);

        HostImporter.Apply(x.Repo, doc, ImportConflictMode.Overwrite);
        Assert.Equal(2560, x.Repo.FindGroup(x.A.Id)!.Rdp!.DesktopWidth);

        // ファイルで設定のないグループ (古いバックアップと同じ) は、この PC の設定のまま
        Assert.Equal(1440, x.Repo.FindGroup(x.B.Id)!.Rdp!.DesktopWidth);
    }

    [Fact]
    public void BrokenFile_WithAParentLoop_StillResolves()
    {
        using var dir = new TempDir();
        var g1 = Guid.NewGuid();
        var g2 = Guid.NewGuid();
        Directory.CreateDirectory(Path.GetDirectoryName(dir.Paths.HostsFile)!);
        File.WriteAllText(dir.Paths.HostsFile, $$"""
            {
              "Version": 2,
              "Groups": [
                { "Id": "{{g1}}", "Name": "x", "ParentId": "{{g2}}" },
                { "Id": "{{g2}}", "Name": "y", "ParentId": "{{g1}}" }
              ],
              "Hosts": [ { "Id": "{{Guid.NewGuid()}}", "HostName": "a.example.invalid", "GroupId": "{{g1}}" } ]
            }
            """);

        var repo = new HostRepository(dir.Paths);
        Assert.Equal(RdpSourceKind.Defaults, repo.RdpSourceOf(repo.All[0]).Kind);
    }
}
