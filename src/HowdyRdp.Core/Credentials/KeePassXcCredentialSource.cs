using HowdyRdp.Core.KeePassXc;
using HowdyRdp.Core.Models;

namespace HowdyRdp.Core.Credentials;

/// <summary>
/// KeePassXC からの取り出し。KeePassXC の「ブラウザー統合」と同じプロトコルで、名前付きパイプに直接つなぐ。
///
/// 1. ロック中なら、KeePassXC に解除の画面を出してもらう
/// 2. はじめてなら関連付けを頼む (KeePassXC の画面で承認する)。ID と鍵は <see cref="IKeePassXcLinks"/> に保存する
/// 3. rdp://ホスト名 に当たるエントリを聞く (KeePassXC に確認の画面が出る)
/// 4. ホストのユーザー名で絞る。1 つに決まらなければ選んでもらう
///
/// Windows Hello は使わない。守るのは KeePassXC のロックと確認の画面。
/// </summary>
public sealed class KeePassXcCredentialSource : ICredentialSource
{
    /// <summary>覚えておく関連付けの数。データベースを作り直すたびに増え続けないようにする。</summary>
    private const int MaxLinks = 8;

    private readonly IKeePassXcLinks _links;
    private readonly Func<CancellationToken, Task<Stream>> _open;
    private readonly TimeSpan? _replyTimeout;
    private readonly TimeSpan? _personTimeout;

    /// <param name="links">関連付けの保存先。</param>
    /// <param name="open">KeePassXC につなぐ。つながらなければ <see cref="KeePassXcException"/> (NotRunning)。</param>
    /// <param name="replyTimeout">画面の出ない返事を待つ時間 (テストで短くする)。</param>
    /// <param name="personTimeout">人の操作を待つ時間 (テストで短くする)。</param>
    public KeePassXcCredentialSource(
        IKeePassXcLinks links,
        Func<CancellationToken, Task<Stream>> open,
        TimeSpan? replyTimeout = null,
        TimeSpan? personTimeout = null)
    {
        _links = links;
        _open = open;
        _replyTimeout = replyTimeout;
        _personTimeout = personTimeout;
    }

    public CredentialSourceKind Kind => CredentialSourceKind.KeePassXc;

    public string DisplayName => "KeePassXC";

    /// <summary>画面。ホスト一覧ができてから入れる。</summary>
    public IKeePassXcPrompts? Prompts { get; set; }

    public async Task<CredentialResult> GetPasswordAsync(HostEntry host, CancellationToken cancellationToken = default)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        try
        {
            return await FetchAsync(host, stop).ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            return CredentialResult.Cancelled("KeePassXC からの取り出しをやめました。");
        }
        catch (KeePassXcException ex)
        {
            return ex.Error switch
            {
                KeePassXcError.Denied => CredentialResult.Cancelled("KeePassXC の画面で許可されなかったので、パスワードは取り出していません。"),
                KeePassXcError.NotRunning => CredentialResult.Unavailable(
                    "KeePassXC につながりません。KeePassXC を開き、「ツール」→「設定」→「ブラウザー統合」で「ブラウザー統合を有効にする」をオンにしてください。"),
                KeePassXcError.Locked => CredentialResult.Unavailable("KeePassXC のロックが解除されなかったので、パスワードを取り出せませんでした。"),
                KeePassXcError.Timeout => CredentialResult.Failed("KeePassXC から返事がありません。KeePassXC に確認の画面が出たままになっていないか見てください。"),
                _ => CredentialResult.Failed(ex.Message),
            };
        }
    }

    private async Task<CredentialResult> FetchAsync(HostEntry host, CancellationTokenSource stop)
    {
        var stream = await _open(stop.Token).ConfigureAwait(true);
        using var client = await KeePassXcClient.StartAsync(stream, stop.Token, _replyTimeout, _personTimeout).ConfigureAwait(true);

        if (!await client.RequestUnlockAsync(stop.Token).ConfigureAwait(true))
        {
            using (Wait(host, KeePassXcWait.Unlock, stop))
            {
                await client.WaitUnlockedAsync(stop.Token).ConfigureAwait(true);
            }
        }

        var links = await LinkAsync(client, host, stop).ConfigureAwait(true);
        IReadOnlyList<KeePassXcLogin> logins;
        using (Wait(host, KeePassXcWait.Allow, stop))
        {
            logins = await client.GetLoginsAsync(UrlFor(host), links, stop.Token).ConfigureAwait(true);
        }

        return Select(host, logins);
    }

    /// <summary>今開いているデータベースで使える関連付けを確かめ、なければ頼んで保存する。</summary>
    private async Task<IReadOnlyList<KeePassXcAssociation>> LinkAsync(KeePassXcClient client, HostEntry host, CancellationTokenSource stop)
    {
        var links = _links.Load();
        foreach (var link in links)
        {
            if (await client.TestAssociationAsync(link, stop.Token).ConfigureAwait(true))
            {
                return links;
            }
        }

        KeePassXcAssociation added;
        using (Wait(host, KeePassXcWait.Associate, stop))
        {
            added = await client.AssociateAsync(stop.Token).ConfigureAwait(true);
        }

        stop.Token.ThrowIfCancellationRequested();
        links = [added, .. links.Take(MaxLinks - 1)];
        _links.Save(links);
        return links;
    }

    private CredentialResult Select(HostEntry host, IReadOnlyList<KeePassXcLogin> logins)
    {
        if (logins.Count == 0)
        {
            return CredentialResult.NotFound(
                $"KeePassXC に、このホストのエントリが見つかりません。\n\n" +
                $"KeePassXC のエントリの URL を {host.KeePassXcUrl} にしてください。\n" +
                "エントリの期限切れや、KeePassXC の確認の画面で「記憶」して断ったときも、見つかりません。") with
            {
                LogMessage = "KeePassXC に、このホストのエントリが見つかりません。",
            };
        }

        var (matches, sure) = MatchUser(logins, host.UserName);
        if (matches.Count == 0)
        {
            return CredentialResult.NotFound(
                $"KeePassXC に、ユーザー名が「{host.UserName}」のエントリがありません。\n\n" +
                $"このホストに当たったエントリのユーザー名: {string.Join("、", logins.Select(l => l.UserName.Length > 0 ? $"「{l.UserName}」" : "(空)").Distinct().Take(5))}\n\n" +
                "ホストの編集か KeePassXC で、ユーザー名をそろえてください。") with
            {
                LogMessage = "KeePassXC に、このホストのユーザー名に合うエントリがありません。",
            };
        }

        // 前に選んだものがあれば、それを使う。なければ、中身が同じものをまとめて、それでも残れば選んでもらう。
        // 前に選んだものが見つからない (消した、期限が切れた) ときは、残りが 1 つでも、だまって別のものを使わずに選んでもらう
        var login = matches.FirstOrDefault(l => l.Uuid.Length > 0 && l.Uuid == host.KeePassXcEntry);
        string? remember = null;
        if (login is null)
        {
            var chosenIsGone = host.KeePassXcEntry is not null && logins.All(l => l.Uuid != host.KeePassXcEntry);
            if (sure && !chosenIsGone && matches.Select(l => (l.UserName, l.Password)).Distinct().Count() == 1)
            {
                login = matches[0];
            }
            else if (Prompts?.Choose(host, matches) is { } choice)
            {
                login = choice.Login;
                remember = choice.Remember && login.Uuid.Length > 0 ? login.Uuid : null;
            }
            else
            {
                return CredentialResult.Cancelled("KeePassXC のエントリを選ばなかったので、接続していません。");
            }
        }

        if (login.Password.Length == 0)
        {
            return CredentialResult.NotFound($"KeePassXC のエントリ「{login.Title}」に、パスワードが入っていません。") with
            {
                LogMessage = "KeePassXC のエントリに、パスワードが入っていません。",
            };
        }

        return CredentialResult.Success(login.Password) with { UserName = login.UserName, EntryToRemember = remember };
    }

    /// <summary>
    /// ホストのユーザー名に合うエントリ。書き方の近いものから順に見て、当たった段のものだけを返す。
    /// 1. 同じ書き方 (大文字小文字は区別しない)
    /// 2. ドメインの部分を除けば同じで、ドメインも違わない (片方にドメインがないか、EXAMPLE\user と user@example.invalid のように頭が同じ)
    /// 3. エントリのユーザー名が空
    /// 4. ユーザーは同じで、ドメインの書き方が違うので同じ人か決められない (CORP\user と user@example.invalid)。だまって使わず、選んでもらう (Sure が false)
    /// ホストのユーザー名が空なら、すべて。ドメインが違うとわかるもの (A\user と B\user) は使わない。
    /// </summary>
    internal static (IReadOnlyList<KeePassXcLogin> Logins, bool Sure) MatchUser(IReadOnlyList<KeePassXcLogin> logins, string userName)
    {
        var wanted = userName.Trim();
        if (wanted.Length == 0)
        {
            return (logins, true);
        }

        List<KeePassXcLogin> Of(UserMatch match) => logins.Where(l => Compare(l.UserName.Trim(), wanted) == match).ToList();
        foreach (var match in new[] { UserMatch.Same, UserMatch.Near, UserMatch.Blank })
        {
            if (Of(match) is { Count: > 0 } found)
            {
                return (found, true);
            }
        }

        return (Of(UserMatch.Unsure), false);
    }

    private enum UserMatch
    {
        Other,
        Same,
        Near,
        Blank,
        Unsure,
    }

    private static UserMatch Compare(string entry, string wanted)
    {
        if (entry.Length == 0)
        {
            return UserMatch.Blank;
        }

        if (string.Equals(entry, wanted, StringComparison.OrdinalIgnoreCase))
        {
            return UserMatch.Same;
        }

        var (user, domain, upn) = Split(entry);
        var (wantedUser, wantedDomain, wantedUpn) = Split(wanted);
        if (user.Length == 0 || !string.Equals(user, wantedUser, StringComparison.OrdinalIgnoreCase))
        {
            return UserMatch.Other;
        }

        if (domain is null || wantedDomain is null)
        {
            return UserMatch.Near;
        }

        if (upn == wantedUpn)
        {
            return UserMatch.Other; // 同じ書き方でドメインが違う (同じなら Same)
        }

        return string.Equals(domain.Split('.')[0], wantedDomain.Split('.')[0], StringComparison.OrdinalIgnoreCase) ? UserMatch.Near : UserMatch.Unsure;
    }

    /// <summary>ドメインと名前に分ける。「.\user」の「.」はこの PC のことなので、ドメインなしとして扱う。</summary>
    private static (string User, string? Domain, bool IsUpn) Split(string name)
    {
        var slash = name.IndexOf('\\');
        if (slash >= 0)
        {
            var domain = name[..slash];
            return (name[(slash + 1)..], domain is "" or "." ? null : domain, false);
        }

        var at = name.LastIndexOf('@');
        return at > 0 ? (name[..at], name[(at + 1)..], true) : (name, null, false);
    }

    /// <summary>
    /// KeePassXC に聞く URL。ポートも付ける (ポート付きのエントリは、同じポートを聞いたときだけ当たる。ポートのないエントリは、いつも当たる)。
    /// </summary>
    internal static string UrlFor(HostEntry host) => $"{host.KeePassXcUrl}:{host.Port}";

    private IDisposable? Wait(HostEntry host, KeePassXcWait wait, CancellationTokenSource stop) => Prompts?.ShowWaiting(host, wait, () =>
    {
        try
        {
            stop.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // 押したときには、もう終わっていた
        }
    });
}
