using HowdyRdp.Core.Models;

namespace HowdyRdp.Core.Storage;

/// <summary>ホスト一覧とグループ (hosts.json)。パスワードは含まない。</summary>
public sealed class HostRepository
{
    private readonly string _path;
    private readonly List<HostEntry> _hosts;
    private readonly List<HostGroup> _groups;

    public HostRepository(AppPaths paths)
    {
        _path = paths.HostsFile;
        var doc = JsonFile.Read<HostFileDocument>(_path);
        _hosts = doc?.Hosts ?? [];
        _groups = doc?.Groups ?? [];
        Repair();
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

    public void Save() => JsonFile.Write(_path, new HostFileDocument { Groups = _groups, Hosts = _hosts });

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
        }
    }

    private sealed class HostFileDocument
    {
        public int Version { get; set; } = 2;

        public List<HostGroup> Groups { get; set; } = [];

        public List<HostEntry> Hosts { get; set; } = [];
    }
}
