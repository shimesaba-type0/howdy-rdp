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

public sealed record ImportPreview(int Hosts, int Groups, int Conflicts, int Passwords);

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
    public static HostExportDocument CreateExport(HostRepository repo, VaultDocument? passwords, string? appVersion) => new()
    {
        AppVersion = appVersion,
        Groups = repo.Groups.Select(g => g.Clone()).ToList(),
        Hosts = repo.All.Select(h => h.Clone()).ToList(),
        Passwords = passwords,
    };

    public static ImportPreview Preview(HostRepository repo, HostExportDocument doc) => new(
        doc.Hosts.Count,
        doc.Groups.Count,
        doc.Hosts.Count(h => FindExisting(repo, h) is not null),
        (doc.PasswordsForPassphrase?.Count ?? 0) + (doc.Passwords?.Items.Count ?? 0));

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
        ?? repo.All.FirstOrDefault(h =>
            string.Equals(h.HostName, incoming.HostName, StringComparison.OrdinalIgnoreCase)
            && h.Port == incoming.Port
            && string.Equals(h.UserName, incoming.UserName, StringComparison.OrdinalIgnoreCase));

    /// <summary>ホストとグループを取り込む。パスワードは取り込まない (PasswordMap を使って保管庫に入れる)。</summary>
    public static ImportResult Apply(HostRepository repo, HostExportDocument doc, ImportConflictMode mode)
    {
        var result = new ImportResult();
        var hasPassword = (doc.Passwords?.Items.Keys ?? Enumerable.Empty<string>()).Concat(doc.PasswordsForPassphrase?.Keys ?? Enumerable.Empty<string>()).ToHashSet();

        // グループ: 同じ Id か同じ名前があればそれを使う。なければ足す
        var groupMap = new Dictionary<Guid, Guid>();
        foreach (var g in doc.Groups)
        {
            var existing = repo.FindGroup(g.Id)
                ?? repo.Groups.FirstOrDefault(x => string.Equals(x.Name.Trim(), g.Name.Trim(), StringComparison.CurrentCultureIgnoreCase));
            if (existing is null)
            {
                var copy = g.Clone();
                repo.AddGroup(copy);
                groupMap[g.Id] = copy.Id;
                result.GroupsAdded++;
            }
            else
            {
                groupMap[g.Id] = existing.Id;
                if (mode == ImportConflictMode.Overwrite && g.Color is not null)
                {
                    var updated = existing.Clone();
                    updated.Color = g.Color;
                    repo.UpdateGroup(updated);
                }
            }
        }

        foreach (var incoming in doc.Hosts)
        {
            var host = incoming.Clone();
            host.GroupId = host.GroupId is { } gid && groupMap.TryGetValue(gid, out var mapped) ? mapped : null;
            var existing = FindExisting(repo, incoming);

            if (existing is not null && mode == ImportConflictMode.Skip)
            {
                result.Skipped++;
                continue;
            }

            if (existing is not null && mode == ImportConflictMode.Overwrite)
            {
                host.Id = existing.Id;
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
