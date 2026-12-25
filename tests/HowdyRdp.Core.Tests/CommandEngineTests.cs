using HowdyRdp.Core.Commands;
using HowdyRdp.Core.Models;

namespace HowdyRdp.Core.Tests;

/// <summary>コマンド入力欄 (Issue #32) で、打った文字から何が候補になり、Enter で何をするか。</summary>
public class CommandEngineTests
{
    private readonly List<CommandHost> _hosts = [];
    private readonly List<CommandSession> _sessions = [];
    private int _helloSkip;

    public CommandEngineTests()
    {
        Add("branch-fs", "admin", "支店");
        Add("branch-pc", "user", "支店");
        Add("dc01", "admin", "本社", "192.0.2.11");
        Add("dc01", @"EXAMPLE\backup", "本社", "192.0.2.11");
        Add("web01", "admin", "本社");
        Add("web011", "admin", "本社");
    }

    [Fact]
    public void Empty_ListsAllCommands()
    {
        Assert.Equal(["connect", "disconnect", "logout", "popout", "popin", "list session"], Texts(""));
    }

    [Theory]
    [InlineData("co", "connect ")]
    [InlineData("LOG", "logout ")]
    [InlineData("li", "list session")]
    [InlineData("connect", "connect ")]
    public void Prefix_CompletesCommand(string text, string fill)
    {
        var row = View(text).Rows[0];
        Assert.Equal(fill, row.Fill);
        Assert.Null(row.Action);
    }

    [Fact]
    public void Connect_ExactNameComesFirst()
    {
        var view = View("connect web01");
        Assert.Equal(["web01", "web011"], view.Rows.Select(r => r.Text));
        Assert.Equal(CommandKind.Connect, view.Rows[0].Action!.Kind);
        Assert.Equal([Id("web01")], view.Rows[0].Action!.Targets.Select(t => t.HostId));
    }

    [Fact]
    public void Connect_MatchesMiddleOfName_AndAddress()
    {
        Assert.Equal(["branch-pc"], Texts("connect pc"));
        Assert.Equal(2, View("connect 192.0.2.").Rows.Count);
    }

    /// <summary>同じ名前が 2 つあるときだけ、ユーザー名で選ぶ。ドメインは打たなくてよい。</summary>
    [Fact]
    public void SameName_IsChosenByUser()
    {
        var both = View("connect dc01");
        Assert.Equal(["admin", @"EXAMPLE\backup"], both.Rows.Select(r => r.User));
        Assert.Equal(@"connect dc01 EXAMPLE\backup", both.Rows[1].Fill);
        Assert.Null(View("connect web01").Rows[0].User);

        var row = Assert.Single(View("connect dc01 back").Rows);
        Assert.Equal(@"EXAMPLE\backup", row.User);
        Assert.Single(View(@"connect dc01 example\backup ").Rows);
        Assert.Empty(View("connect dc01 nobody").Rows);
    }

    [Fact]
    public void Wildcard_SelectsAll_AndCountsHello()
    {
        var view = View("connect branch-*");
        Assert.True(view.Multi);
        Assert.Equal([Id("branch-fs"), Id("branch-pc")], view.Action!.Targets.Select(t => t.HostId));
        Assert.Contains("2 台", view.Footer);
        Assert.Contains("2 回", view.Footer);

        _helloSkip = 5;
        Assert.Contains("多くて 1 回", View("connect branch-*").Footer);
        Assert.Equal(["web011"], Texts("connect web01?"));
    }

    [Fact]
    public void Wildcard_LeavesConnectedHostsAlone()
    {
        Open("branch-fs");
        var view = View("connect branch-*");
        Assert.Equal([Id("branch-pc")], view.Action!.Targets.Select(t => t.HostId));
        Assert.Equal([false, true], view.Rows.Select(r => r.Checked));

        Open("branch-pc");
        view = View("connect branch-*");
        Assert.Null(view.Action);
        Assert.Equal("全部つないであります", view.Footer);
    }

    [Theory]
    [InlineData("connect web01,branch-pc")]
    [InlineData("connect web01, branch-pc")]
    [InlineData("connect web01 , branch-pc")]
    [InlineData("connect　web01、branch-pc")]
    public void Comma_SelectsEach(string text) =>
        Assert.Equal([Id("web01"), Id("branch-pc")], View(text).Action!.Targets.Select(t => t.HostId));

    /// <summary>打ちかけの名前で、当たるもの全部を切断したりしない。</summary>
    [Fact]
    public void Comma_UnfinishedName_DoesNotRun()
    {
        Open("web01");
        Open("branch-fs");
        Open("branch-pc");
        var view = View("disconnect web01,bra");
        Assert.Null(view.Action);
        Assert.Contains("2 件", view.Footer);
        Assert.Equal("disconnect web01,branch-fs", view.Fill);

        Assert.Null(View("disconnect web01,nothing").Action);
        Assert.Null(View("disconnect ,").Action);
        Assert.NotNull(View("disconnect web01,").Action);
        Assert.Single(View("disconnect ,web01").Action!.Targets);
        Assert.Null(View("disconnect web01,branch-fs branch-pc x").Action);
    }

    /// <summary>まとめて選ぶときも、ユーザー名がそのまま同じものだけ。打ちかけなら実行しない。</summary>
    [Fact]
    public void Comma_WithUser_PicksOnePerName()
    {
        Add("dc02", "admin", null);
        Add("dc02", "administrator", null);
        var view = View("connect dc02,web01 admin");
        Assert.Equal(["admin", "admin"], view.Rows.Select(r => r.User));
        Assert.Equal(2, view.Action!.Targets.Count);
        Assert.Null(View("connect dc02,web01 adm").Action);
    }

    /// <summary>ローカルとドメインで同じユーザー名のときは、打ったとおりのほうを選ぶ。</summary>
    [Fact]
    public void Comma_WithUser_PrefersLocalOverDomain()
    {
        Add("srv01", "Administrator", null);
        Add("srv01", @"EXAMPLE\Administrator", null);
        Assert.Equal(["Administrator"], View("connect srv* Administrator").Rows.Select(r => r.User));
        Assert.Equal([@"EXAMPLE\Administrator"], View(@"connect srv* EXAMPLE\Administrator").Rows.Select(r => r.User));
    }

    /// <summary>対象にならないホスト (名前の途中だけが同じ) のユーザーで、止めない。</summary>
    [Fact]
    public void Comma_WithUser_IgnoresOtherNames()
    {
        Add("web011", "administrator", null);
        Assert.Equal([Id("web01"), Id("branch-fs")], View("connect web01,branch-fs adm").Action!.Targets.Select(t => t.HostId));
    }

    [Theory]
    [InlineData("web01,dc01")]
    [InlineData("web01 ,dc01")]
    [InlineData("web01 、dc01")]
    public void BareHostList_OffersConnect(string text) => Assert.Equal($"connect {text}", Assert.Single(View(text).Rows).Fill);

    /// <summary>名前が同じホストがあれば、接続先だけが同じ別のホストは入れない。</summary>
    [Fact]
    public void Comma_PrefersNameOverAddress()
    {
        Add("old-web", "admin", null, "web01");
        Assert.Equal([Id("web01"), Id("branch-pc")], View("connect web01,branch-pc").Action!.Targets.Select(t => t.HostId));
    }

    /// <summary>接続したまま一覧から消したホストのタブも、一覧に出て、切断できる。</summary>
    [Fact]
    public void DeletedHost_StillListsItsTab()
    {
        Open("web01");
        _hosts.RemoveAll(h => h.Host.Title == "web01");
        Assert.Equal(["web01"], Texts("list session"));
        Assert.Equal(["web01"], Texts("disconnect web01"));
        Assert.Equal(["web011"], Texts("connect web01"));
    }

    [Fact]
    public void QuoteInName_RoundTrips()
    {
        Add("lab \"A\"", "test", null);
        var fill = Assert.Single(View("connect lab").Rows).Fill;
        Assert.Equal("connect \"lab \"\"A\"\"\"", fill);
        Assert.Equal(Id("lab \"A\""), Assert.Single(Assert.Single(View(fill).Rows).Action!.Targets).HostId);
    }

    [Fact]
    public void Excluded_IsNotRun()
    {
        var view = CommandEngine.Evaluate("connect branch-*", Context(), new HashSet<CommandTarget> { new(Id("branch-fs"), false) });
        Assert.Equal([Id("branch-pc")], view.Action!.Targets.Select(t => t.HostId));
        Assert.Equal([false, true], view.Rows.Select(r => r.Checked));
    }

    [Fact]
    public void Disconnect_OnlyOffersConnected()
    {
        Assert.Equal("接続中のホストはありません", View("disconnect ").Footer);
        Open("web01");
        Open("branch-pc", active: false);
        Assert.Equal(["web01"], Texts("disconnect "));
        Assert.Empty(View("disconnect branch").Rows);
    }

    /// <summary>デスクトップの接続には、こちらからサインアウトする手段がない。</summary>
    [Fact]
    public void Logout_OnlyRunsForSignedInAppSession()
    {
        Open("web01");
        Open("branch-pc", appOnly: true);
        Open("branch-fs", appOnly: true, signedIn: false);

        var desktop = Assert.Single(View("logout web01").Rows);
        Assert.True(desktop.Disabled);
        Assert.Null(desktop.Action);
        Assert.Contains("スタート メニュー", desktop.Footer);

        var app = Assert.Single(View("logout branch-pc").Rows);
        Assert.Equal("branch-pc (アプリ)", app.Text);
        Assert.Equal(new CommandTarget(Id("branch-pc"), true), Assert.Single(app.Action!.Targets));

        Assert.Equal([new CommandTarget(Id("branch-pc"), true)], View("logout *").Action!.Targets);
        Assert.StartsWith("branch-pc からサインアウトしますか?", CommandEngine.SignOutQuestion(app.Action, Context()));
    }

    [Fact]
    public void PopOut_AndPopIn_OfferWhatCanMove()
    {
        Open("web01", canPopOut: true);
        Open("branch-pc", detached: true);
        Assert.Equal(["web01"], Texts("popout "));
        Assert.Equal(["branch-pc"], Texts("popin "));
        Assert.Equal([new CommandTarget(Id("branch-pc"), false)], View("popin *").Action!.Targets);
    }

    [Theory]
    [InlineData("list session")]
    [InlineData("LIST sessions ")]
    public void ListSession_ShowsEveryTab(string text)
    {
        Assert.Equal("開いているセッションはありません", View(text).Footer);
        Open("web01");
        Open("branch-pc", active: false, detached: true);
        var view = View(text);
        Assert.Equal(["web01", "branch-pc"], view.Rows.Select(r => r.Text));
        Assert.EndsWith("から・メイン", view.Rows[0].Note);
        Assert.Equal("切断・別のウィンドウ", view.Rows[1].Note);
        Assert.All(view.Rows, r => Assert.Equal(CommandKind.Switch, r.Action!.Kind));
    }

    [Fact]
    public void List_HasNoHosts() => Assert.Empty(View("list hosts").Rows);

    /// <summary>ホスト名から打ち始めたとき、いちばん上は接続か切り替え (すぐ Enter を押しても困らない)。</summary>
    [Fact]
    public void HostName_OffersActions_ConnectFirst()
    {
        Assert.Equal(["connect branch-pc"], Texts("branch-pc"));
        Open("branch-pc", canPopOut: true);
        var view = View("branch-pc");
        Assert.Equal(["connect branch-pc", "popout branch-pc", "disconnect branch-pc"], view.Rows.Select(r => r.Text));
        Assert.Equal("disconnect branch-pc", view.Rows[2].Fill);
        Assert.Equal("connect web*", Assert.Single(View("web*").Rows).Fill);
        Assert.Empty(View("nothing").Rows);
    }

    [Theory]
    [InlineData("connect 検証用 PC")]
    [InlineData("connect \"検証用 PC\"")]
    [InlineData("connect \"検証用")]
    [InlineData("検証用 PC")]
    public void NameWithSpace(string text)
    {
        Add("検証用 PC", "test", null);
        var row = Assert.Single(View(text).Rows);
        Assert.Equal(Id("検証用 PC"), Assert.Single(row.Action!.Targets).HostId);
        Assert.Equal("connect \"検証用 PC\"", row.Fill);
    }

    /// <summary>/admin は、コマンドかホストの後ならどこに打っても同じ。補うと後ろに付く。</summary>
    [Theory]
    [InlineData("connect web01 /admin")]
    [InlineData("connect web01 /ADMIN ")]
    [InlineData("connect /admin web01")]
    [InlineData("connect web01 admin /admin")]
    [InlineData("connect web01 /admin admin")]
    [InlineData("connect　web01　／admin")]
    [InlineData("web01 /admin")]
    public void Admin_ConnectsToTheAdminSession(string text)
    {
        var row = View(text).Rows[0];
        Assert.Equal(CommandKind.Connect, row.Action!.Kind);
        Assert.True(row.Action.Admin);
        Assert.Equal(Id("web01"), Assert.Single(row.Action.Targets).HostId);
        Assert.StartsWith("connect web01", row.Fill);
        Assert.EndsWith(" /admin", row.Fill);
        Assert.Contains("管理用セッション", row.Footer);
        Assert.Contains("管理用セッション", row.Note);
    }

    [Fact]
    public void WithoutAdmin_IsAnOrdinaryConnection()
    {
        Assert.False(View("connect web01").Rows[0].Action!.Admin);
        Assert.False(View("connect branch-*").Action!.Admin);
    }

    /// <summary>打ちかけのホスト名を補っても、/admin は残る。</summary>
    [Fact]
    public void Admin_StaysWhenTheNameIsCompleted()
    {
        Assert.Equal("connect branch-fs /admin", View("connect branch /admin").Rows[0].Fill);
        Assert.Equal(@"connect dc01 EXAMPLE\backup /admin", Assert.Single(View("connect dc01 back /admin").Rows).Fill);
        Assert.Equal("connect web01,branch-fs /admin", View("connect web01,branch-f /admin").Fill);
        Assert.Equal(6, View("connect /admin").Rows.Count);
        Assert.Equal("connect branch-* /admin", Assert.Single(View("branch-* /admin").Rows).Fill);

        Add("検証用 PC", "test", null);
        Assert.Equal("connect \"検証用 PC\" /admin", Assert.Single(View("connect 検証用 PC /admin").Rows).Fill);
    }

    [Theory]
    [InlineData("connect web01 /", "connect web01 /admin")]
    [InlineData("connect web01 /AD", "connect web01 /admin")]
    [InlineData("connect web01,dc01 /a", "connect web01,dc01 /admin")]
    [InlineData("connect /adm", "connect /admin")]
    [InlineData("web01 /a", "web01 /admin")]
    public void Admin_IsCompleted(string text, string fill)
    {
        var view = View(text);
        var row = Assert.Single(view.Rows);
        Assert.False(view.Multi);
        Assert.Equal("/admin", row.Text);
        Assert.Equal(fill, row.Fill);
        Assert.Null(row.Action);
    }

    [Fact]
    public void Admin_IsOnlyForConnect()
    {
        Open("web01");
        var view = View("disconnect web01 /admin");
        Assert.Empty(view.Rows);
        Assert.Contains("connect だけ", view.Footer);
        Assert.Empty(View("disconnect web01 /a").Rows);
        Assert.Empty(View("list session /admin").Rows);
        Assert.Empty(View("connect web01 /other").Rows);
        Assert.Empty(View("connect nothing /a").Rows);
        Assert.Empty(View("connect web01 \"/admin\"").Rows);
    }

    [Fact]
    public void Admin_Multi()
    {
        var view = View("connect branch-* /admin");
        Assert.True(view.Action!.Admin);
        Assert.Equal([Id("branch-fs"), Id("branch-pc")], view.Action.Targets.Select(t => t.HostId));
        Assert.StartsWith("Enter で 2 台の管理用セッションに接続", view.Footer);

        // ふつうにつながっているホストは、つなぎ替えない
        Open("branch-fs");
        view = View("connect branch-* /admin");
        Assert.Equal([Id("branch-pc")], view.Action!.Targets.Select(t => t.HostId));
        Open("branch-pc", admin: true);
        view = View("connect branch-* /admin");
        Assert.Null(view.Action);
        Assert.Contains("切断してから", view.Footer);
    }

    /// <summary>ふつうの接続でつながっているときは、黙ってそのタブに切り替えず、わけを出す。</summary>
    [Fact]
    public void Admin_WhileConnected()
    {
        Open("web01");
        var row = View("connect web01 /admin").Rows[0];
        Assert.True(row.Disabled);
        Assert.Null(row.Action);
        Assert.Contains("切断してから", row.Footer);

        Open("branch-pc", admin: true);
        row = Assert.Single(View("connect branch-pc /admin").Rows);
        Assert.Equal("Enter で そのタブに切り替え", row.Footer);
        Assert.EndsWith("管理用セッションで接続中", row.Note);
        Assert.False(row.Disabled);
        Assert.Equal("Enter で そのタブに切り替え", Assert.Single(View("connect branch-pc").Rows).Footer);
        Assert.Contains("branch-pc (管理用)", Texts("list session"));
        Assert.Contains("branch-pc (管理用)", Texts("disconnect "));

        // 切断したまま開いているタブなら、つなぎ直せる
        Open("branch-fs", active: false);
        Assert.True(Assert.Single(View("connect branch-fs /admin").Rows).Action!.Admin);
    }

    /// <summary>/ で始まる名前のホストも、囲めば選べる。</summary>
    [Fact]
    public void NameThatLooksLikeASwitch()
    {
        Add("/admin", "test", null);
        var row = Assert.Single(View("connect /adm").Rows);
        Assert.Equal("connect \"/admin\"", row.Fill);
        Assert.Equal(Id("/admin"), Assert.Single(Assert.Single(View(row.Fill).Rows).Action!.Targets).HostId);
    }

    private void Add(string name, string user, string? group, string address = "host.example") =>
        _hosts.Add(new CommandHost(new HostEntry { DisplayName = name, HostName = address, UserName = user }, group));

    private Guid Id(string name) => _hosts.First(h => h.Host.Title == name).Host.Id;

    private void Open(string name, bool appOnly = false, bool active = true, bool signedIn = true, bool detached = false, bool canPopOut = false, bool admin = false) =>
        _sessions.Add(new CommandSession(new CommandTarget(Id(name), appOnly), _hosts.First(h => h.Host.Title == name).Host, active, signedIn, detached, canPopOut, DateTimeOffset.Now, admin));

    private CommandContext Context() => new(_hosts, _sessions, _helloSkip);

    private CommandView View(string text) => CommandEngine.Evaluate(text, Context());

    private IEnumerable<string> Texts(string text) => View(text).Rows.Select(r => r.Text);
}
