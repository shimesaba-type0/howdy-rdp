using HowdyRdp.Core.Models;
using HowdyRdp.Core.Storage;

namespace HowdyRdp.Core.Tests;

public class HostGroupTests
{
    [Fact]
    public void Groups_PersistWithColorAndCollapsedState()
    {
        using var dir = new TempDir();
        var repo = new HostRepository(dir.Paths);
        var group = repo.AddGroup(" 本番 ", "e53935");
        group.Collapsed = true;
        repo.UpdateGroup(group);
        repo.Upsert(new HostEntry { HostName = "host.example.invalid", GroupId = group.Id });

        var loaded = new HostRepository(dir.Paths);
        var g = Assert.Single(loaded.Groups);
        Assert.Equal("本番", g.Name);
        Assert.Equal("#E53935", g.Color);
        Assert.True(g.Collapsed);
        Assert.Equal(g.Id, loaded.All[0].GroupId);
    }

    [Fact]
    public void HostColor_WinsOverGroupColor()
    {
        using var dir = new TempDir();
        var repo = new HostRepository(dir.Paths);
        var group = repo.AddGroup("本番", "#E53935");
        var plain = new HostEntry { HostName = "a.example.invalid", GroupId = group.Id };
        var own = new HostEntry { HostName = "b.example.invalid", GroupId = group.Id, Color = "#1E88E5" };
        var none = new HostEntry { HostName = "c.example.invalid" };
        repo.Upsert(plain);
        repo.Upsert(own);
        repo.Upsert(none);

        Assert.Equal("#E53935", repo.ColorOf(plain));
        Assert.Equal("#1E88E5", repo.ColorOf(own));
        Assert.Null(repo.ColorOf(none));
    }

    [Fact]
    public void RemoveGroup_KeepsHostsUngrouped()
    {
        using var dir = new TempDir();
        var repo = new HostRepository(dir.Paths);
        var group = repo.AddGroup("検証");
        var host = new HostEntry { HostName = "host.example.invalid", GroupId = group.Id };
        repo.Upsert(host);

        Assert.True(repo.RemoveGroup(group.Id));

        var loaded = new HostRepository(dir.Paths);
        Assert.Empty(loaded.Groups);
        var h = Assert.Single(loaded.All);
        Assert.Null(h.GroupId);
    }

    [Fact]
    public void UnknownGroupId_BecomesUngrouped()
    {
        using var dir = new TempDir();
        var repo = new HostRepository(dir.Paths);
        var host = new HostEntry { HostName = "host.example.invalid", GroupId = Guid.NewGuid() };
        repo.Upsert(host);

        Assert.Null(repo.Find(host.Id)!.GroupId);
    }

    [Fact]
    public void MoveGroup_ChangesOrder()
    {
        using var dir = new TempDir();
        var repo = new HostRepository(dir.Paths);
        var a = repo.AddGroup("A");
        var b = repo.AddGroup("B");

        repo.MoveGroup(b.Id, -1);

        Assert.Equal([b.Id, a.Id], new HostRepository(dir.Paths).Groups.Select(g => g.Id));
    }

    [Fact]
    public void OldHostsFile_WithoutGroups_StillLoads()
    {
        using var dir = new TempDir();
        File.WriteAllText(dir.Paths.HostsFile, """{"Version":1,"Hosts":[{"Id":"6f1c2a0e-1b2c-4d5e-8f90-123456789abc","HostName":"host.example.invalid","Port":3389}]}""");

        var repo = new HostRepository(dir.Paths);
        Assert.Empty(repo.Groups);
        Assert.Single(repo.All);
    }

    [Theory]
    [InlineData("#e53935", "#E53935")]
    [InlineData("1e88e5", "#1E88E5")]
    [InlineData("red", null)]
    [InlineData("#12345", null)]
    [InlineData(null, null)]
    public void Normalize_Color(string? input, string? expected) => Assert.Equal(expected, HostColors.Normalize(input));

    [Fact]
    public void Palette_Has24DistinctColors()
    {
        Assert.Equal(24, HostColors.Palette.Count);
        Assert.Equal(24, HostColors.Palette.Select(p => p.Hex).Distinct().Count());
        Assert.All(HostColors.Palette, p => Assert.Equal(p.Hex, HostColors.Normalize(p.Hex)));
        Assert.Equal(0, HostColors.Palette.Count % HostColors.PaletteColumns);
    }

    [Fact]
    public void Palette_Rows_AreClearlyDifferentTones()
    {
        // 2 段目 (ふつう) は、同じ色相の 1 段目 (淡い) よりはっきり暗い
        for (var i = 0; i < HostColors.PaletteColumns; i++)
        {
            var light = HostColors.ToRgb(HostColors.Palette[i].Hex)!.Value;
            var mid = HostColors.ToRgb(HostColors.Palette[i + HostColors.PaletteColumns].Hex)!.Value;
            var diff = HostColors.RelativeLuminance(light.R, light.G, light.B) - HostColors.RelativeLuminance(mid.R, mid.G, mid.B);
            Assert.True(diff >= 0.15, HostColors.Palette[i].Name);
        }
    }

    [Fact]
    public void Palette_IsSoft_AndDarkTextIsReadable()
    {
        foreach (var (name, hex) in HostColors.Palette)
        {
            Assert.False(HostColors.PrefersWhiteText(hex), name);
            Assert.True(HostColors.ContrastRatio(hex, HostColors.DarkText) >= 4.5, name);

            // やわらかい色: 明るめ (相対輝度 0.3 以上)
            var c = HostColors.ToRgb(hex)!.Value;
            Assert.True(HostColors.RelativeLuminance(c.R, c.G, c.B) >= 0.3, name);
        }
    }

    [Theory]
    [InlineData("#212121", true)]
    [InlineData("#FDD835", false)]
    [InlineData("#81D4FA", false)]
    [InlineData("#B71C1C", true)]
    public void TextColor_FollowsBrightness(string color, bool white) => Assert.Equal(white, HostColors.PrefersWhiteText(color));
}
