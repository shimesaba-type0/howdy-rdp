using System.Globalization;
using System.Text.RegularExpressions;
using HowdyRdp.Core.Models;

namespace HowdyRdp.Core.Commands;

/// <summary>
/// コマンド入力欄 (Issue #32) の中身。打った文字と今の状態から、出す候補と、Enter で実行することを決める。
/// 画面には依存しない。語順は「コマンド ホスト[,ホスト…] [ユーザー]」で、ホスト名から打ち始めてもよい。
/// </summary>
public static class CommandEngine
{
    public const string ListSessions = "list session";

    private const string UsualFooter = "↑↓ 選ぶ　Tab 補う　Enter 決める　Esc 閉じる";

    private static readonly IReadOnlyList<Verb> Verbs =
    [
        new(CommandKind.Connect, "connect", "接続する (Windows Hello)"),
        new(CommandKind.Disconnect, "disconnect", "切断する。接続先のアプリは残る"),
        new(CommandKind.SignOut, "logout", "サインアウトする。接続先のアプリは全部閉じる"),
        new(CommandKind.PopOut, "popout", "タブを別のウィンドウに出す"),
        new(CommandKind.PopIn, "popin", "メインのウィンドウに戻す"),
        new(CommandKind.Switch, ListSessions, "開いているセッションの一覧を出す"),
    ];

    /// <param name="text">打ってある文字。</param>
    /// <param name="context">今のホストとタブ。</param>
    /// <param name="excluded">まとめて選んだ中から外したもの。</param>
    public static CommandView Evaluate(string text, CommandContext context, IReadOnlySet<CommandTarget>? excluded = null)
    {
        var tokens = CommandText.Split(text, word => Verbs.Any(v => Same(v.Name.Split(' ')[0], word)));
        var first = tokens[0].Parts is [{ Quoted: false } word] ? word.Text : null;
        if (tokens.Count > 1 && first is not null)
        {
            if (string.Equals(first, "list", StringComparison.OrdinalIgnoreCase))
            {
                return EvaluateList(tokens, context);
            }

            if (tokens.Count == 4 && tokens[3].IsEmpty)
            {
                // ユーザー名の後の空白は、なかったことにする
                tokens = [.. tokens.Take(3)];
            }

            var verb = Verbs.FirstOrDefault(v => v.Kind != CommandKind.Switch && string.Equals(v.Name, first, StringComparison.OrdinalIgnoreCase));
            if (verb is not null)
            {
                return EvaluateHosts(verb, text, tokens, context, excluded ?? new HashSet<CommandTarget>());
            }
        }

        return EvaluateStart(text, tokens, first, context);
    }

    /// <summary>サインアウトの前に確かめる文。</summary>
    public static string SignOutQuestion(CommandAction action, CommandContext context)
    {
        var names = action.Targets
            .Select(t => context.Sessions.FirstOrDefault(s => s.Target == t))
            .OfType<CommandSession>()
            .Select(s => HostOf(s, context))
            .Select(h => IsTwin(h.Host, context) && h.Host.UserName.Length > 0 ? $"{h.Host.Title} ({h.Host.UserName})" : h.Host.Title);
        return $"{string.Join("、", names)} からサインアウトしますか? そのユーザーが接続先で開いているアプリは全部閉じます。保存していない内容は消えることがあります。";
    }

    /// <summary>最初の語を打っているところ。コマンドの候補と、名前が当たったホストへの操作を並べる。</summary>
    private static CommandView EvaluateStart(string text, IReadOnlyList<CommandToken> tokens, string? first, CommandContext context)
    {
        var rows = new List<CommandRow>();
        if (tokens.Count == 1 && first is not null)
        {
            rows.AddRange(Verbs
                .Where(v => v.Name.StartsWith(first, StringComparison.OrdinalIgnoreCase))
                .Select(v => VerbRow(v)));
        }

        // 1 文字だけでホストまで出すと、コマンドが埋もれる
        var typed = text.Trim();
        var hit = "";
        if (typed.Length > 1 || (typed.Length == 1 && rows.Count == 0))
        {
            if (tokens[0].IsMulti)
            {
                // 「web*」のように始めたときは、接続のコマンドに直して見せる
                if (Match(tokens[0].Parts[0], Desktops(context)).Count > 0)
                {
                    rows.Add(new CommandRow { Text = $"connect {typed}", Note = "まとめて接続する", Fill = $"connect {typed}", Footer = "Enter で対象を見る" });
                }
            }
            else
            {
                var (hosts, shown) = MatchBare(typed, tokens, context);
                hit = shown;
                foreach (var host in hosts)
                {
                    rows.AddRange(RowsForHost(host, context));
                }
            }
        }

        return new CommandView(rows, rows.Count > 0 ? UsualFooter : "当てはまるコマンドもホストもありません") { Hit = hit };
    }

    private static CommandRow VerbRow(Verb verb) => new()
    {
        Text = verb.Name,
        Note = verb.Description,
        Fill = verb.Kind == CommandKind.Switch ? verb.Name : verb.Name + " ",
        Footer = UsualFooter,
    };

    private static (IReadOnlyList<Candidate> Hosts, string Hit) MatchBare(string typed, IReadOnlyList<CommandToken> tokens, CommandContext context)
    {
        var all = Desktops(context);
        var part = tokens.Count == 1 ? tokens[0].Parts[0] : new CommandPart(typed, Quoted: true);
        var hosts = Match(part, all);
        if (hosts.Count == 0 && tokens.Count == 2)
        {
            part = tokens[0].Parts[0];
            hosts = FilterUser(Match(part, all), tokens[1]);
        }

        return (hosts, part.Text);
    }

    /// <summary>
    /// ホスト名から打ち始めたときに並べる操作。いちばん上は、何度押しても困らない「接続 (切り替え)」にする。
    /// </summary>
    private static IEnumerable<CommandRow> RowsForHost(Candidate host, CommandContext context)
    {
        var tabs = context.Sessions.Where(s => s.Target.HostId == host.Host.Host.Id).ToList();
        yield return Prefixed(CommandKind.Connect, host);
        foreach (var verb in Verbs.Where(v => v.Kind is CommandKind.PopOut or CommandKind.PopIn or CommandKind.Disconnect or CommandKind.SignOut).OrderBy(v => v.Kind is CommandKind.PopOut or CommandKind.PopIn ? 0 : 1))
        {
            foreach (var tab in tabs.Where(t => InPool(verb.Kind, t) && BlockedReason(verb.Kind, t) is null))
            {
                yield return Prefixed(verb.Kind, new Candidate(host.Host, tab.Target, tab));
            }
        }

        CommandRow Prefixed(CommandKind kind, Candidate candidate)
        {
            var verb = Verbs.First(v => v.Kind == kind);
            var row = HostRow(verb, candidate, context, withUser: false, verb.Name + " ");
            return row with { Text = $"{verb.Name} {row.Text}" };
        }
    }

    private static CommandView EvaluateList(IReadOnlyList<CommandToken> tokens, CommandContext context)
    {
        var word = tokens[1].Parts is [{ Quoted: false } part] ? part.Text : "?";
        var rest = tokens.Skip(2).All(t => t.IsEmpty);
        if (!rest || !(string.Equals(word, "session", StringComparison.OrdinalIgnoreCase) || string.Equals(word, "sessions", StringComparison.OrdinalIgnoreCase)))
        {
            return rest && "session".StartsWith(word, StringComparison.OrdinalIgnoreCase)
                ? new CommandView([VerbRow(Verbs.First(v => v.Kind == CommandKind.Switch)) with { Footer = "Tab か Enter で一覧を出す" }], "")
                : new CommandView([], "list の後に使えるのは session です");
        }

        var rows = new List<CommandRow>();
        foreach (var tab in context.Sessions)
        {
            var host = HostOf(tab, context);
            var since = !tab.Active ? "切断"
                : tab.Since is { } at ? $"{at.ToLocalTime().ToString("HH:mm", CultureInfo.InvariantCulture)} から"
                : "接続しています";
            rows.Add(new CommandRow
            {
                Text = TitleOf(host.Host, tab.Target),
                User = host.Host.UserName.Length > 0 ? host.Host.UserName : null,
                Note = $"{since}・{(tab.Detached ? "別のウィンドウ" : "メイン")}",
                Footer = "Enter で切り替え　右クリックで切断など　Esc 閉じる",
                Host = host.Host,
                Target = tab.Target,
                Fill = ListSessions,
                Action = new CommandAction(CommandKind.Switch, [tab.Target]),
            });
        }

        return new CommandView(rows, rows.Count > 0 ? "" : "開いているセッションはありません");
    }

    private static CommandView EvaluateHosts(Verb verb, string text, IReadOnlyList<CommandToken> tokens, CommandContext context, IReadOnlySet<CommandTarget> excluded)
    {
        var pool = Pool(verb.Kind, context);
        var hostToken = tokens[1];
        if (hostToken.IsMulti)
        {
            return EvaluateMulti(verb, text, tokens, pool, context, excluded);
        }

        var part = hostToken.Parts[0];
        var userTyped = tokens.Count > 2;
        IReadOnlyList<Candidate> hosts = tokens.Count switch
        {
            2 => Match(part, pool),
            3 => FilterUser(Match(part, pool), tokens[2]),
            _ => [],
        };

        if (hosts.Count == 0 && userTyped)
        {
            // 囲まずに「connect 検証用 PC」と打ったとき。残り全部を 1 つの名前と見る
            part = new CommandPart(text.TrimStart()[verb.Name.Length..].Trim(), Quoted: true);
            hosts = Match(part, pool);
            userTyped = false;
        }

        var rows = hosts.Select(h => HostRow(verb, h, context, userTyped, verb.Name + " ")).ToList();
        return new CommandView(rows, rows.Count > 0 ? "" : NothingText(verb.Kind, pool.Count)) { Hit = part.Text };
    }

    private static CommandView EvaluateMulti(Verb verb, string text, IReadOnlyList<CommandToken> tokens, IReadOnlyList<Candidate> pool, CommandContext context, IReadOnlySet<CommandTarget> excluded)
    {
        var token = tokens[1];
        var chosen = new List<Candidate>();
        string? problem = tokens.Count > 3 ? "ホストは、空白ではなくカンマで区切ってください" : null;
        string? fill = null;
        for (var i = 0; i < token.Parts.Count; i++)
        {
            var part = token.Parts[i];
            if (part.Text.Length == 0)
            {
                continue;
            }

            var found = Match(part, pool);
            if (tokens.Count == 3)
            {
                found = FilterUser(found, tokens[2]);
            }

            if (!part.IsWildcard)
            {
                // 名前がそのまま同じものがあれば、接続先だけが同じものは入れない
                var exact = found.Where(c => Same(c.Host.Host.Title, part.Text)).ToList();
                if (exact.Count == 0)
                {
                    exact = found.Where(c => Same(c.Host.Host.HostName, part.Text)).ToList();
                }

                if (exact.Count > 0)
                {
                    found = exact;
                }
            }

            if (tokens.Count == 3)
            {
                found = NarrowUser(found, tokens[2], out var unclear);
                if (unclear is not null)
                {
                    problem ??= $"「{unclear}」に当てはまるユーザーが 2 つ以上あります。ユーザー名を続けて打ってください";
                }
            }

            if (!part.IsWildcard && !found.Any(c => Same(c.Host.Host.Title, part.Text) || Same(c.Host.Host.HostName, part.Text)))
            {
                if (found.Select(c => c.Target.HostId).Distinct().Count() > 1)
                {
                    // 打ちかけの名前に当たる全部を、まとめて対象にはしない (切断やサインアウトで困る)
                    problem ??= $"「{part.Text}」は {found.Count} 件に当てはまります。続けて打つか、* を付けてください";
                    if (i == token.Parts.Count - 1 && tokens.Count == 2)
                    {
                        fill = text[..token.LastPartStart] + CommandText.Quote(found[0].Host.Host.Title);
                    }

                    continue;
                }
                else if (found.Count > 0 && i == token.Parts.Count - 1 && tokens.Count == 2)
                {
                    fill = text[..token.LastPartStart] + CommandText.Quote(found[0].Host.Host.Title);
                }
            }

            if (found.Count == 0)
            {
                problem ??= $"「{part.Text}」に{NothingText(verb.Kind, pool.Count, inQuotes: true)}";
            }

            chosen.AddRange(found.Where(f => chosen.All(c => c.Target != f.Target)));
        }

        var targets = new List<CommandTarget>();
        var rows = new List<CommandRow>();
        foreach (var c in chosen)
        {
            var row = HostRow(verb, c, context, withUser: tokens.Count == 3, verb.Name + " ");
            var stays = verb.Kind == CommandKind.Connect && c.Session is { Active: true };
            var take = !row.Disabled && !stays && !excluded.Contains(c.Target);
            if (take)
            {
                targets.Add(c.Target);
            }

            rows.Add(row with
            {
                Checked = take,
                Note = stays ? row.Note + "・そのまま" : row.Disabled ? "サインアウトできません" : row.Note,
                Footer = "",
                Action = null,
                Fill = text,
            });
        }

        var ready = problem is null && targets.Count > 0;
        return new CommandView(rows, problem ?? MultiFooter(verb.Kind, targets.Count, rows, context))
        {
            Multi = true,
            Action = ready ? new CommandAction(verb.Kind, targets) : null,
            Fill = fill,
        };
    }

    private static string MultiFooter(CommandKind kind, int count, List<CommandRow> rows, CommandContext context)
    {
        if (rows.Count == 0)
        {
            return "ホストの名前か * を打ってください";
        }

        if (count == 0)
        {
            return kind == CommandKind.Connect && rows.All(r => r.Note.EndsWith("そのまま", StringComparison.Ordinal))
                ? "全部つないであります"
                : "対象がありません";
        }

        var hello = context.HelloSkipMinutes > 0 && count > 1 ? "多くて 1 回" : $"{count} 回";
        return "Enter で " + kind switch
        {
            CommandKind.Connect => $"{count} 台に順番に接続 (Windows Hello は{hello})",
            CommandKind.Disconnect => $"{count} 件を切断",
            CommandKind.SignOut => $"{count} 件のサインアウトを確かめる",
            // 1 つのウィンドウのタブを全部選ぶと最後の 1 つは残るので、数は言わない
            CommandKind.PopOut => "それぞれ別のウィンドウに出す",
            _ => $"{count} 件をメインのウィンドウに戻す",
        } + (rows.Count > 1 ? "　↑↓ と Del で外す" : "");
    }

    private static string NothingText(CommandKind kind, int poolCount, bool inQuotes = false) => kind switch
    {
        CommandKind.Connect => "当てはまるホストがありません",
        _ when inQuotes || poolCount > 0 => "当てはまるものが、開いているセッションにありません",
        CommandKind.PopOut => "別のウィンドウに出せるタブがありません (タブが 1 つだけのウィンドウからは出せません)",
        CommandKind.PopIn => "別のウィンドウに出しているタブはありません",
        _ => "接続中のホストはありません",
    };

    private static CommandRow HostRow(Verb verb, Candidate c, CommandContext context, bool withUser, string prefix)
    {
        var host = c.Host.Host;
        var showUser = (withUser || IsTwin(host, context)) && host.UserName.Length > 0;
        var blocked = c.Session is { } session ? BlockedReason(verb.Kind, session) : null;
        var active = c.Session is { Active: true };
        var state = verb.Kind == CommandKind.Connect
            ? active ? "・接続中" : ""
            : c.Session is { Detached: true } ? "・別のウィンドウ" : "";
        return new CommandRow
        {
            Text = TitleOf(host, c.Target),
            User = showUser ? host.UserName : null,
            Note = (c.Host.Group ?? "グループなし") + state,
            Host = host,
            Target = c.Target,
            Fill = prefix + CommandText.Quote(host.Title) + (showUser ? " " + CommandText.Quote(host.UserName) : ""),
            Disabled = blocked is not null,
            Action = blocked is null ? new CommandAction(verb.Kind, [c.Target]) : null,
            Footer = blocked ?? "Enter で " + verb.Kind switch
            {
                CommandKind.Connect => active ? "そのタブに切り替え" : "Windows Hello を通して接続",
                CommandKind.Disconnect => "切断",
                CommandKind.SignOut => "サインアウトを確かめる",
                CommandKind.PopOut => "別のウィンドウに出す",
                _ => "メインのウィンドウに戻す",
            },
        };
    }

    private static string TitleOf(HostEntry host, CommandTarget target) => target.AppOnly ? $"{host.Title} (アプリ)" : host.Title;

    private static List<Candidate> Desktops(CommandContext context) =>
        context.Hosts.Select(h =>
        {
            var target = new CommandTarget(h.Host.Id, AppOnly: false);
            return new Candidate(h, target, context.Sessions.FirstOrDefault(s => s.Target == target));
        }).ToList();

    /// <summary>そのコマンドの相手になれるもの。接続はすべてのホスト、ほかは開いているタブから。</summary>
    private static List<Candidate> Pool(CommandKind kind, CommandContext context) =>
        kind == CommandKind.Connect
            ? Desktops(context)
            : context.Sessions
                .Where(s => InPool(kind, s))
                .Select(s => new Candidate(HostOf(s, context), s.Target, s))
                .OrderBy(c => c.Host.Host.Title, StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(c => c.Host.Host.UserName, StringComparer.CurrentCultureIgnoreCase)
                .ToList();

    /// <summary>タブのホスト。今の一覧から引き、もう消してあれば、つないだときのもの。</summary>
    private static CommandHost HostOf(CommandSession session, CommandContext context) =>
        context.Hosts.FirstOrDefault(h => h.Host.Id == session.Target.HostId) ?? new CommandHost(session.Host, null);

    private static bool InPool(CommandKind kind, CommandSession session) => kind switch
    {
        CommandKind.Disconnect or CommandKind.SignOut => session.Active,
        CommandKind.PopOut => session.CanPopOut,
        CommandKind.PopIn => session.Detached,
        _ => false,
    };

    /// <summary>選べないわけ。右クリックのメニューと同じ文 (<see cref="HostMenuState.SignOutNote"/>)。</summary>
    private static string? BlockedReason(CommandKind kind, CommandSession session) =>
        kind != CommandKind.SignOut
            ? null
            : new HostMenuState(!session.Target.AppOnly, session.Target.AppOnly, session.SignedIn).SignOutNote;

    /// <summary>同じ名前のホストがほかにもある (ユーザー名を添えて見分ける)。</summary>
    private static bool IsTwin(HostEntry host, CommandContext context) =>
        context.Hosts.Any(o => o.Host.Id != host.Id && Same(o.Host.Title, host.Title));

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    /// <summary>名前か接続先が当たるもの。名前がそのまま同じものを先に、続けて前から同じもの、途中に含むもの。</summary>
    private static IReadOnlyList<Candidate> Match(CommandPart part, IReadOnlyList<Candidate> pool)
    {
        if (part.Text.Length == 0)
        {
            return pool;
        }

        if (part.IsWildcard)
        {
            // NonBacktracking: * を並べても遅くならない
            var pattern = Regex.Escape(part.Text).Replace("\\*", ".*", StringComparison.Ordinal).Replace("\\?", ".", StringComparison.Ordinal);
            var regex = new Regex($"^{pattern}$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Singleline | RegexOptions.NonBacktracking);
            return pool.Where(c => regex.IsMatch(c.Host.Host.Title) || regex.IsMatch(c.Host.Host.HostName)).ToList();
        }

        int Rank(Candidate c)
        {
            var host = c.Host.Host;
            return Same(host.Title, part.Text) ? 0
                : Same(host.HostName, part.Text) ? 1
                : host.Title.StartsWith(part.Text, StringComparison.OrdinalIgnoreCase) ? 2
                : host.Title.Contains(part.Text, StringComparison.OrdinalIgnoreCase) ? 3
                : host.HostName.Contains(part.Text, StringComparison.OrdinalIgnoreCase) ? 4
                : int.MaxValue;
        }

        return pool.Select(c => (Candidate: c, Rank: Rank(c)))
            .Where(x => x.Rank < int.MaxValue)
            .OrderBy(x => x.Rank)
            .Select(x => x.Candidate)
            .ToList();
    }

    /// <summary>ユーザー名の先頭で絞る。DOMAIN\user は、user だけでも当たる。</summary>
    private static IReadOnlyList<Candidate> FilterUser(IReadOnlyList<Candidate> hosts, CommandToken token)
    {
        if (token.IsEmpty)
        {
            return hosts;
        }

        var user = token.Parts[0].Text;
        return token.Parts.Count > 1
            ? []
            : hosts
                .Where(c => c.Host.Host.UserName.StartsWith(user, StringComparison.OrdinalIgnoreCase)
                    || c.Host.Host.SplitUserName().User.StartsWith(user, StringComparison.OrdinalIgnoreCase))
                .OrderBy(c => IsUser(c, user) ? 0 : 1)
                .ToList();
    }

    private static bool IsUser(Candidate c, string user) =>
        Same(c.Host.Host.UserName, user) || Same(c.Host.Host.SplitUserName().User, user);

    /// <summary>
    /// まとめて選ぶとき、同じ名前のホストからは 1 つに決まるようにする。ユーザー名がそのまま同じものがあれば、それだけ。
    /// 打ちかけで 2 つ以上に当たるなら、その名前を unclear に入れる。
    /// </summary>
    private static IReadOnlyList<Candidate> NarrowUser(IReadOnlyList<Candidate> hosts, CommandToken token, out string? unclear)
    {
        unclear = null;
        if (token.IsEmpty)
        {
            return hosts;
        }

        var user = token.Parts[0].Text;
        var result = new List<Candidate>();
        foreach (var same in hosts.GroupBy(c => c.Host.Host.Title, StringComparer.OrdinalIgnoreCase))
        {
            // 「Administrator」は、EXAMPLE\Administrator よりローカルの Administrator を先に見る
            var exact = same.Where(c => Same(c.Host.Host.UserName, user)).ToList();
            if (exact.Count == 0)
            {
                exact = same.Where(c => IsUser(c, user)).ToList();
            }

            var chosen = exact.Count > 0 ? exact : same.ToList();
            if (chosen.Select(c => c.Target.HostId).Distinct().Count() > 1)
            {
                unclear ??= token.Parts[0].Text;
            }

            result.AddRange(chosen);
        }

        return result;
    }

    private sealed record Verb(CommandKind Kind, string Name, string Description);

    /// <summary>コマンドの相手の候補。接続では、つながっていなければ Session は null。</summary>
    private sealed record Candidate(CommandHost Host, CommandTarget Target, CommandSession? Session);
}
