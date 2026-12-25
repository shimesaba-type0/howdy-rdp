using HowdyRdp.Core.Models;
using HowdyRdp.Core.Storage;
using HowdyRdp.Core.Vault;

namespace HowdyRdp.Core.Transfer;

/// <summary>インポートで、すでにあるホストと重なったときの扱い。</summary>
public enum ImportConflictMode
{
    /// <summary>今のホストを、ファイルの内容で上書きする (Id はそのまま)。</summary>
    Overwrite,

    /// <summary>今のホストを残し、ファイルのほうは取り込まない。</summary>
    Skip,

    /// <summary>両方残す (ファイルのほうを別のホストとして足す)。</summary>
    AddAsNew,
}

/// <summary>取り込む前の確認に出す数。HasHosts・HasSettings は、ファイルにホスト一覧・設定が入っているか。</summary>
public sealed record ImportPreview(int Hosts, int Groups, int Conflicts, int Passwords, BackupKind Kind = BackupKind.Hosts, bool HasHosts = true, bool HasSettings = false);

public sealed class ImportResult
{
    public int Added { get; set; }

    public int Replaced { get; set; }

    public int Skipped { get; set; }

    public int GroupsAdded { get; set; }

    /// <summary>パスワードを取り込む先。(ファイルでの Id, この PC での Id)。</summary>
    public List<(Guid From, Guid To)> PasswordMap { get; } = [];
}

/// <summary>ホスト一覧のエクスポートとインポート。</summary>
public static class HostImporter
{
    /// <summary>今のホスト一覧からエクスポートの中身を作る。passwords は暗号化したままのもの (任意)。</summary>
    public static HostExportDocument CreateExport(HostRepository repo, VaultDocument? passwords, string? appVersion) =>
        CreateBackup(BackupKind.Hosts, repo, passwords, null, appVersion);

    /// <summary>
    /// バックアップの中身を作る。すべて: ホスト一覧と設定。ホスト一覧だけ: 設定なし。設定だけ: ホストもパスワードもなし。
    /// </summary>
    public static HostExportDocument CreateBackup(BackupKind kind, HostRepository repo, VaultDocument? passwords, BackupSettings? settings, string? appVersion)
    {
        var withHosts = kind != BackupKind.Settings;
        var withSettings = kind != BackupKind.Hosts;
        if (withSettings && settings is null)
        {
            throw new ArgumentNullException(nameof(settings), "設定を入れる種類なのに、設定がありません。");
        }

        return new HostExportDocument
        {
            Version = 2,
            Kind = kind,
            AppVersion = appVersion,
            Groups = withHosts ? repo.Groups.Select(g => g.Clone()).ToList() : [],
            TagColors = withHosts ? repo.TagColors.Select(t => t.Clone()).ToList() : null,
            Hosts = withHosts ? repo.All.Select(h => h.Clone()).ToList() : [],
            Passwords = withHosts ? passwords : null,
            Settings = withSettings ? settings : null,
        };
    }

    public static ImportPreview Preview(HostRepository repo, HostExportDocument doc) => doc.HasHosts
        ? new(
            doc.Hosts.Count,
            doc.Groups.Count,
            MatchExisting(repo, doc.Hosts).Count(m => m is not null),
            (doc.PasswordsForPassphrase?.Count ?? 0) + (doc.Passwords?.Items.Count ?? 0),
            doc.Kind ?? BackupKind.Hosts,
            HasHosts: true,
            HasSettings: doc.HasSettings)
        : new(0, 0, 0, 0, doc.Kind ?? BackupKind.Hosts, HasHosts: false, HasSettings: doc.HasSettings);

    /// <summary>パスワードの中身 (パスフレーズのファイル) を、取り込んだ先のホストの Id に付け替える。</summary>
    public static Dictionary<Guid, string> MapPlainPasswords(HostExportDocument doc, ImportResult result)
    {
        var mapped = new Dictionary<Guid, string>();
        if (doc.PasswordsForPassphrase is null)
        {
            return mapped;
        }

        foreach (var (from, to) in result.PasswordMap)
        {
            if (doc.PasswordsForPassphrase.TryGetValue(from.ToString("D"), out var password))
            {
                mapped[to] = password;
            }
        }

        return mapped;
    }

    /// <summary>
    /// すでにあるホストを探す。同じ Id か、ホスト名・ポート・ユーザー名がすべて同じもの。
    /// </summary>
    public static HostEntry? FindExisting(HostRepository repo, HostEntry incoming) =>
        repo.Find(incoming.Id)
        ?? repo.All.FirstOrDefault(h => SameAddress(h, incoming));

    /// <summary>
    /// ファイルのホストごとに、取り込む前からあるホストのどれと重なるかを決める (重ならなければ null)。
    /// 同じ Id を先に当て、残りをホスト名・ポート・ユーザー名で当てる。今あるホスト 1 件に当てるのは、ファイルのホスト 1 件だけ。
    /// ファイルの中で同じ接続先のホストが複数あっても (表示名やグループ違い)、取り込み中に互いを上書きしない。
    /// </summary>
    public static IReadOnlyList<HostEntry?> MatchExisting(HostRepository repo, IReadOnlyList<HostEntry> incoming)
    {
        var existing = repo.All.ToList();
        var matches = new HostEntry?[incoming.Count];
        var claimed = new HashSet<Guid>();

        for (var i = 0; i < incoming.Count; i++)
        {
            if (existing.FirstOrDefault(h => h.Id == incoming[i].Id) is { } byId && claimed.Add(byId.Id))
            {
                matches[i] = byId;
            }
        }

        // 同じ Id のホストがファイルにあるもの (そちらに当てる) は、接続先で当てない
        var incomingIds = incoming.Select(h => h.Id).ToHashSet();
        for (var i = 0; i < incoming.Count; i++)
        {
            if (matches[i] is not null || existing.Any(h => h.Id == incoming[i].Id))
            {
                continue;
            }

            var byAddress = existing.FirstOrDefault(h => !claimed.Contains(h.Id) && !incomingIds.Contains(h.Id) && SameAddress(h, incoming[i]));
            if (byAddress is not null)
            {
                claimed.Add(byAddress.Id);
                matches[i] = byAddress;
            }
        }

        return matches;
    }

    private static bool SameAddress(HostEntry a, HostEntry b) =>
        string.Equals(a.HostName, b.HostName, StringComparison.OrdinalIgnoreCase)
        && a.Port == b.Port
        && string.Equals(a.UserName, b.UserName, StringComparison.OrdinalIgnoreCase);

    /// <summary>ホストとグループを取り込む。パスワードは取り込まない (PasswordMap を使って保管庫に入れる)。</summary>
    public static ImportResult Apply(HostRepository repo, HostExportDocument doc, ImportConflictMode mode)
    {
        var result = new ImportResult();
        var hasPassword = (doc.Passwords?.Items.Keys ?? Enumerable.Empty<string>()).Concat(doc.PasswordsForPassphrase?.Keys ?? Enumerable.Empty<string>()).ToHashSet();

        // グループ: 同じ Id か、同じ段の同じ名前 (子なら同じ親の下の同じ名前) があればそれを使う。なければ足す。
        // 親を先に取り込み、子の親はこの PC での親に付け替える
        var groupMap = new Dictionary<Guid, Guid>();
        var docIds = doc.Groups.Select(g => g.Id).ToHashSet();
        var ordered = doc.Groups.Where(g => g.ParentId is null || !docIds.Contains(g.ParentId.Value) || g.ParentId == g.Id)
            .Concat(doc.Groups.Where(g => g.ParentId is { } p && p != g.Id && docIds.Contains(p)))
            .ToList();
        foreach (var g in ordered)
        {
            Guid? parent = g.ParentId is { } pid && pid != g.Id && groupMap.TryGetValue(pid, out var mappedParent) ? mappedParent : null;
            var existing = repo.FindGroup(g.Id)
                ?? repo.Groups.FirstOrDefault(x => x.ParentId == parent && string.Equals(x.Name.Trim(), g.Name.Trim(), StringComparison.CurrentCultureIgnoreCase));
            if (existing is null)
            {
                var copy = g.Clone();
                copy.ParentId = parent;
                repo.AddGroup(copy);
                groupMap[g.Id] = copy.Id;
                result.GroupsAdded++;
            }
            else
            {
                groupMap[g.Id] = existing.Id;
                // 上書きのときは、ファイルにある色・接続設定・保管先にする (ファイルに無いもの = 古いバックアップは、この PC のまま)
                if (mode == ImportConflictMode.Overwrite && (g.Color is not null || g.Rdp is not null || g.Source is not null))
                {
                    var updated = existing.Clone();
                    updated.Color = g.Color ?? updated.Color;
                    updated.Rdp = g.Rdp?.Clone() ?? updated.Rdp;
                    updated.Source = g.Source ?? updated.Source;
                    repo.UpdateGroup(updated);
                }
            }
        }

        // タグの色: この PC で色を決めていないタグは足す。上書きのときは、ファイルの色にする
        foreach (var tag in doc.TagColors ?? [])
        {
            if (repo.ColorOfTag(tag.Name) is null || mode == ImportConflictMode.Overwrite)
            {
                repo.SetTagColor(tag.Name, tag.Color);
            }
        }

        // 重なりは取り込む前の一覧で決める (取り込んだばかりのホストに当てて上書きしないため)
        var matches = MatchExisting(repo, doc.Hosts);
        for (var i = 0; i < doc.Hosts.Count; i++)
        {
            var incoming = doc.Hosts[i];
            var host = incoming.Clone();
            host.GroupId = host.GroupId is { } gid && groupMap.TryGetValue(gid, out var mapped) ? mapped : null;
            var existing = matches[i];

            if (existing is not null && mode == ImportConflictMode.Skip)
            {
                result.Skipped++;
                continue;
            }

            if (existing is not null && mode == ImportConflictMode.Overwrite)
            {
                host.Id = existing.Id;

                // 古いファイルにはお気に入りがないので、今の星は消さない
                host.Favorite |= existing.Favorite;

                // 1.1.0 までのファイルには「このホストだけの保管先」がないので、今の選び方を残す
                if (host.HasOwnSource is null && host.OwnSource is null)
                {
                    host.OwnSource = existing.OwnSource;
                    host.KeePassXcEntry = existing.KeePassXcEntry;
                }

                result.Replaced++;
            }
            else
            {
                if (repo.Find(host.Id) is not null)
                {
                    host.Id = Guid.NewGuid();
                }

                result.Added++;
            }

            repo.Upsert(host);
            if (hasPassword.Contains(incoming.Id.ToString("D")) && host.Source == CredentialSourceKind.BuiltIn)
            {
                result.PasswordMap.Add((incoming.Id, host.Id));
            }
        }

        return result;
    }
}
