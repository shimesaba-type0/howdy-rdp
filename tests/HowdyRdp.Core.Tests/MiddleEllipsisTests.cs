using HowdyRdp.Core.Models;

namespace HowdyRdp.Core.Tests;

/// <summary>ツリーの長いホスト名とユーザー名の省略 (真ん中を「…」にして前と後ろを残す)。</summary>
public class MiddleEllipsisTests
{
    /// <summary>n 文字までなら入る欄 (「…」も 1 文字に数える)。</summary>
    private static Func<string, bool> Width(int n) => s => s.Length <= n;

    [Fact]
    public void Fit_KeepsATextThatFits()
    {
        Assert.Equal("dc01", MiddleEllipsis.Fit("dc01", Width(10)));
        Assert.Equal("0123456789", MiddleEllipsis.Fit("0123456789", Width(10)));
    }

    [Fact]
    public void Fit_CutsTheMiddle_KeepingMoreOfTheStart()
    {
        var cut = MiddleEllipsis.Fit("CORP\\tanaka.hiroshi", Width(10));
        Assert.Equal("CORP\\t…shi", cut);
        Assert.Equal(10, cut.Length);
        Assert.Equal("web-to…-01", MiddleEllipsis.Fit("web-tokyo-honsha-01", Width(10)));
    }

    [Fact]
    public void Fit_UsesAsMuchOfTheWidthAsItCan()
    {
        foreach (var n in new[] { 3, 5, 8, 13 })
        {
            Assert.Equal(n, MiddleEllipsis.Fit("tokyo-honsha-fileserver-primary-01", Width(n)).Length);
        }
    }

    [Fact]
    public void Fit_WhenNothingFits_GivesTheShortestForm()
    {
        Assert.Equal("a…z", MiddleEllipsis.Fit("abcdefz", Width(1)));
        Assert.Equal("ab", MiddleEllipsis.Fit("ab", Width(1)));
        Assert.Equal("", MiddleEllipsis.Fit("", Width(0)));
    }

    [Fact]
    public void Fit_DoesNotSplitAnEmoji()
    {
        // 👍🏽 は 1 文字に見えるが、char では 4 つ
        var cut = MiddleEllipsis.Fit("👍🏽abcdefghij👍🏽", s => new System.Globalization.StringInfo(s).LengthInTextElements <= 5);
        Assert.Equal("👍🏽ab…👍🏽", cut);
    }

    [Fact]
    public void FitDistinct_TwoNamesThatWouldLookTheSame_StayDifferent()
    {
        string[] names = ["svc-backup-01", "svc-batch-01"];

        // それぞれに省略すると同じ見た目になる幅
        Assert.Equal(MiddleEllipsis.Fit(names[0], Width(9)), MiddleEllipsis.Fit(names[1], Width(9)));

        var labels = MiddleEllipsis.FitDistinct(names, (_, s) => s.Length <= 9);
        Assert.NotEqual(labels[0], labels[1]);
        Assert.All(labels, l => Assert.True(l.Length <= 9, l));
        Assert.All(labels, l => Assert.Contains(MiddleEllipsis.Mark, l));
        Assert.All(labels, l => Assert.StartsWith("svc-", l));
        Assert.All(labels, l => Assert.EndsWith("-01", l));
    }

    [Fact]
    public void FitDistinct_AlsoWhenOneOfTheNamesIsOnTwoRows()
    {
        // お気に入りに入れたホストは、お気に入りと元のグループの 2 行に出る
        var labels = MiddleEllipsis.FitDistinct(["svc-backup-01", "svc-backup-01", "svc-batch-01"], (_, s) => s.Length <= 9);
        Assert.Equal(labels[0], labels[1]);
        Assert.NotEqual(labels[0], labels[2]);
        Assert.All(labels, l => Assert.True(l.Length <= 9, l));
    }

    [Fact]
    public void FitDistinct_LeavesOtherNamesAsFitWouldMakeThem()
    {
        string[] names = ["admin", "tokyo-honsha-fileserver-01", "tokyo-honsha-fileserver-01", "jumpuser"];
        var labels = MiddleEllipsis.FitDistinct(names, (_, s) => s.Length <= 12);
        Assert.Equal("admin", labels[0]);
        Assert.Equal(MiddleEllipsis.Fit(names[1], Width(12)), labels[1]);

        // 同じ名前どうしは、同じ見た目でいい (お気に入りと元のグループに出る同じホスト)
        Assert.Equal(labels[1], labels[2]);
        Assert.Equal("jumpuser", labels[3]);
    }

    [Fact]
    public void FitDistinct_UsesEachRowsOwnWidth()
    {
        // 深い段の行は欄がせまい
        var labels = MiddleEllipsis.FitDistinct(["web-tokyo-01", "web-tokyo-02"], (i, s) => s.Length <= (i == 0 ? 12 : 8));
        Assert.Equal("web-tokyo-01", labels[0]);
        Assert.Equal(8, labels[1].Length);
        Assert.EndsWith("02", labels[1]);
    }

    [Fact]
    public void FitDistinct_WhenNoWayFits_KeepsTheSimpleCut()
    {
        var labels = MiddleEllipsis.FitDistinct(["ab-x-yz", "ab-y-yz"], (_, s) => s.Length <= 3);
        Assert.Equal(["a…z", "a…z"], labels);
    }

    [Fact]
    public void TipOf_ShowsTheWholeNameAndTheUserWithItsDomain()
    {
        Assert.Equal("web01\nCORP\\tanaka.hiroshi", HostTree.TipOf(new HostEntry { DisplayName = "web01", HostName = "192.0.2.10", UserName = " CORP\\tanaka.hiroshi " }));
        Assert.Equal("192.0.2.10", HostTree.TipOf(new HostEntry { HostName = "192.0.2.10" }));
    }

    [Fact]
    public void TargetKeyOf_MatchesTheTwinRule()
    {
        var a = new HostEntry { HostName = "DC01.example.invalid", Port = 3389 };
        var b = new HostEntry { HostName = "dc01.example.invalid", Port = 3389 };
        var c = new HostEntry { HostName = "dc01.example.invalid", Port = 13389 };
        Assert.Equal(HostTree.TargetKeyOf(a), HostTree.TargetKeyOf(b));
        Assert.NotEqual(HostTree.TargetKeyOf(a), HostTree.TargetKeyOf(c));
        Assert.True(HostTree.HasTwin(a, [a, b]));
    }
}
