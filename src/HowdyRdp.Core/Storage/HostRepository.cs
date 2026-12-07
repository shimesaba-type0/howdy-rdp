using System.Security.Cryptography;
using System.Text.Json;
using HowdyRdp.Core.Models;

namespace HowdyRdp.Core.Storage;

/// <summary>
/// ホスト一覧とグループ (hosts.json)。パスワードは含まない。
/// 起動時のロックがオンなら、ファイルはまるごと暗号化してある (<see cref="HostListLock"/>)。開いている間は鍵をメモリに置き、保存のたびに暗号化する。
/// </summary>
public sealed class HostRepository : IDisposable
{
    private readonly string _path;
    private readonly List<HostEntry> _hosts;
    private readonly List<HostGroup> _groups;
    private HostListKey? _key;

    /// <summary>ホスト一覧を開く。ロックされたファイルなら key が要る (なければ、鍵が違えば <see cref="HostListUnlockException"/>)。</summary>
    public HostRepository(AppPaths paths, HostListKey? key = null)
    {
        _path = paths.HostsFile;
        var doc = Load(_path, key, out var oldFormat);
        _key = key;
        _hosts = doc?.Hosts ?? [];
        _groups = doc?.Groups ?? [];
        Repair();

        // 0.1.24 - 0.1.25 の形で暗号化したファイルは、開けたらすぐ今の形で書き直す
        if (oldFormat)
        {
            Save();
        }
    }

    /// <summary>今のロックの種類。</summary>
    public HostListLockKind Lock => _key?.Kind ?? HostListLockKind.None;

    /// <summary>
    /// ロックを変えて、すぐ保存し直す。null でロックなし (平文に戻す)。
    /// 渡した鍵はこのリポジトリが持ち、次に変えるときか閉じるときに消す。
    /// </summary>
    public void SetLock(HostListKey? key)
    {
        var old = _key;
        _key = key;
        try
        {
            Save();
        }
        catch
        {
            _key = old;
            throw;
        }

        if (old is not null && !ReferenceEquals(old, key))
        {
            old.Dispose();
        }
    }

    /// <summary>
    /// 今のロックで本人を確かめる (ロックを外したり変えたりする前)。
    /// password を渡せばマスターパスワードで (重いので UI スレッドの外で)、hello を渡せば Hello で確かめる。ロックなしなら true。
    /// 今のロックで使えない方法を渡したら false。
    /// </summary>
    public async Task<bool> ConfirmCurrentLockAsync(string? password, Vault.IVaultKeyProvider? hello)
    {
        if (_key is null)
        {
            return true;
        }

        var header = HostListLock.HeaderOf(_key);
        try
        {
            using var candidate =
                password is not null && HostListLock.UsesPassword(_key.Kind) ? HostListLock.UnlockWithPassword(header, password)
                : hello is not null && HostListLock.UsesHello(_key.Kind) ? await HostListLock.UnlockWithHelloAsync(header, hello).ConfigureAwait(true)
                : null;
            return candidate is not null && HostListLock.SameKey(_key, candidate);
        }
        catch (HostListUnlockException)
        {
            return false;
        }
    }

    /// <summary>今の鍵。ロックを変えるときに <see cref="HostListLock.CreateAsync"/> へ渡す (残す方法をそのまま使うため)。</summary>
    public HostListKey? CurrentKey => _key;

    /// <summary>メモリの鍵を消す。終了時に呼ぶ。</summary>
    public void Dispose()
    {
        _key?.Dispose();
        _key = null;
    }

    public IReadOnlyList<HostEntry> All => _hosts;

    /// <summary>グループ。並びは一覧に出す順。</summary>
    public IReadOnlyList<HostGroup> Groups => _groups;

    public HostEntry? Find(Guid id) => _hosts.FirstOrDefault(h => h.Id == id);

    public HostGroup? FindGroup(Guid? id) => id is null ? null : _groups.FirstOrDefault(g => g.Id == id);

    public HostGroup? GroupOf(HostEntry host) => FindGroup(host.GroupId);

    /// <summary>実際に使う色。ホストの色があればそれ、なければグループの色。どちらもなければ null。</summary>
    public string? ColorOf(HostEntry host) =>
        HostColors.Normalize(host.Color) ?? HostColors.Normalize(GroupOf(host)?.Color);

    public void Upsert(HostEntry host)
    {
        if (FindGroup(host.GroupId) is null)
        {
            host.GroupId = null;
        }

        host.Color = HostColors.Normalize(host.Color);
        host.Notes = CleanNotes(host.Notes);
        var index = _hosts.FindIndex(h => h.Id == host.Id);
        if (index >= 0)
        {
            _hosts[index] = host;
        }
        else
        {
            _hosts.Add(host);
        }

        Save();
    }

    public bool Remove(Guid id)
    {
        var removed = _hosts.RemoveAll(h => h.Id == id) > 0;
        if (removed)
        {
            Save();
        }

        return removed;
    }

    /// <summary>ホストを別のグループへ移す (null でグループなし)。</summary>
    public void MoveToGroup(Guid hostId, Guid? groupId)
    {
        var host = Find(hostId);
        if (host is null)
        {
            return;
        }

        host.GroupId = FindGroup(groupId)?.Id;
        Save();
    }

    public HostGroup AddGroup(string name, string? color = null)
    {
        var group = new HostGroup { Name = CleanName(name), Color = HostColors.Normalize(color) };
        _groups.Add(group);
        Save();
        return group;
    }

    /// <summary>Id ごとグループを足す (インポート用)。同じ Id があれば足さない。</summary>
    public void AddGroup(HostGroup group)
    {
        if (FindGroup(group.Id) is not null)
        {
            return;
        }

        group.Name = CleanName(group.Name);
        group.Color = HostColors.Normalize(group.Color);
        _groups.Add(group);
        Save();
    }

    /// <summary>名前・色・開閉を変える。</summary>
    public void UpdateGroup(HostGroup group)
    {
        var index = _groups.FindIndex(g => g.Id == group.Id);
        if (index < 0)
        {
            return;
        }

        group.Name = CleanName(group.Name);
        group.Color = HostColors.Normalize(group.Color);
        _groups[index] = group;
        Save();
    }

    /// <summary>グループを消す。中のホストは消さず、グループなしにする。</summary>
    public bool RemoveGroup(Guid id)
    {
        var removed = _groups.RemoveAll(g => g.Id == id) > 0;
        if (!removed)
        {
            return false;
        }

        foreach (var host in _hosts.Where(h => h.GroupId == id))
        {
            host.GroupId = null;
        }

        Save();
        return true;
    }

    /// <summary>グループの並びを 1 つ動かす (-1 で上、+1 で下)。</summary>
    public void MoveGroup(Guid id, int offset)
    {
        var index = _groups.FindIndex(g => g.Id == id);
        var target = index + offset;
        if (index < 0 || target < 0 || target >= _groups.Count)
        {
            return;
        }

        (_groups[index], _groups[target]) = (_groups[target], _groups[index]);
        Save();
    }

    public void Save()
    {
        var doc = new HostFileDocument { Groups = _groups, Hosts = _hosts };
        if (_key is null)
        {
            JsonFile.Write(_path, doc);
            return;
        }

        var plain = JsonSerializer.SerializeToUtf8Bytes(doc, JsonFile.Options);
        try
        {
            JsonFile.Write(_path, HostListLock.Seal(_key, plain));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plain);
        }
    }

    private static HostFileDocument? Load(string path, HostListKey? key, out bool oldFormat)
    {
        oldFormat = false;
        if (!File.Exists(path))
        {
            return null;
        }

        var bytes = File.ReadAllBytes(path);
        var locked = HostListLock.ParseHeader(bytes);
        if (locked is null)
        {
            // 平文のファイル。鍵を渡されていれば、次の保存で暗号化する
            return JsonSerializer.Deserialize<HostFileDocument>(bytes, JsonFile.Options);
        }

        if (key is null)
        {
            throw new HostListUnlockException("ホスト一覧はロックされています。");
        }

        oldFormat = locked.Version == 1;
        var plain = HostListLock.Open(key, locked);
        try
        {
            return JsonSerializer.Deserialize<HostFileDocument>(plain, JsonFile.Options)
                ?? throw new HostListUnlockException("ホスト一覧のファイルが壊れています。");
        }
        catch (JsonException ex)
        {
            throw new HostListUnlockException("ホスト一覧のファイルが壊れています。", ex);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plain);
        }
    }

    private static string CleanName(string name)
    {
        var trimmed = (name ?? "").Trim();
        return trimmed.Length == 0 ? "新しいグループ" : trimmed;
    }

    /// <summary>手で書き換えたファイルなどで、無いグループを指していたらグループなしにする。</summary>
    private void Repair()
    {
        foreach (var group in _groups)
        {
            group.Name = CleanName(group.Name);
            group.Color = HostColors.Normalize(group.Color);
        }

        foreach (var host in _hosts)
        {
            if (host.GroupId is not null && FindGroup(host.GroupId) is null)
            {
                host.GroupId = null;
            }

            host.Color = HostColors.Normalize(host.Color);
            host.Notes = CleanNotes(host.Notes);
        }
    }

    /// <summary>メモの改行を CRLF にそろえ、長すぎれば切る。</summary>
    public static string CleanNotes(string? notes)
    {
        var text = (notes ?? "").Replace("\r\n", "\n").Replace('\r', '\n').TrimEnd();
        text = text.Replace("\n", "\r\n");
        return text.Length > HostEntry.MaxNotesLength ? text[..HostEntry.MaxNotesLength] : text;
    }

    private sealed class HostFileDocument
    {
        public int Version { get; set; } = 2;

        public List<HostGroup> Groups { get; set; } = [];

        public List<HostEntry> Hosts { get; set; } = [];
    }
}
