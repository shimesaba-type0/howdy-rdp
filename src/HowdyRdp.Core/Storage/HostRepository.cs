using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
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
    private readonly List<TagColor> _tagColors;
    private byte[]? _keePassXcLink;
    private HostListKey? _key;
    private bool _disposed;

    /// <summary>ホスト一覧を開く。ロックされたファイルなら key が要る (なければ、鍵が違えば <see cref="HostListUnlockException"/>)。</summary>
    public HostRepository(AppPaths paths, HostListKey? key = null)
    {
        _path = paths.HostsFile;
        var doc = Load(_path, key, out var oldFormat);
        _key = key;
        _hosts = doc?.Hosts ?? [];
        _groups = doc?.Groups ?? [];
        _tagColors = doc?.TagColors ?? [];
        _keePassXcLink = doc?.KeePassXcLink;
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
        _disposed = true;
        _key?.Dispose();
        _key = null;
    }

    public IReadOnlyList<HostEntry> All => _hosts;

    /// <summary>グループ (保存してある並び)。一覧に出す順は <see cref="OrderedGroups"/>。</summary>
    public IReadOnlyList<HostGroup> Groups => _groups;

    /// <summary>一覧に出す順のグループ。いちばん上の段のグループの並びで、それぞれのすぐ後にその子を並べる。</summary>
    public IReadOnlyList<HostGroup> OrderedGroups =>
        _groups.Where(g => g.ParentId is null).SelectMany(g => new[] { g }.Concat(ChildrenOf(g.Id))).ToList();

    public HostEntry? Find(Guid id) => _hosts.FirstOrDefault(h => h.Id == id);

    public HostGroup? FindGroup(Guid? id) => id is null ? null : _groups.FirstOrDefault(g => g.Id == id);

    public HostGroup? GroupOf(HostEntry host) => FindGroup(host.GroupId);

    /// <summary>親のグループ。いちばん上の段なら null。</summary>
    public HostGroup? ParentOf(HostGroup group) => FindGroup(group.ParentId);

    /// <summary>子のグループ (保存してある並び)。</summary>
    public IReadOnlyList<HostGroup> ChildrenOf(Guid id) => _groups.Where(g => g.ParentId == id).ToList();

    /// <summary>グループの道すじ。子なら「親 / 子」。null なら ""。</summary>
    public string PathOf(HostGroup? group) =>
        group is null ? "" : ParentOf(group) is { } parent ? $"{parent.Name} / {group.Name}" : group.Name;

    /// <summary>グループの色。子で色がなければ親の色。どちらもなければ null。</summary>
    public string? ColorOfGroup(HostGroup? group) =>
        group is null ? null : HostColors.Normalize(group.Color) ?? HostColors.Normalize(ParentOf(group)?.Color);

    /// <summary>ホストがこのグループに入っているか (子のグループに入っているものも含む)。</summary>
    public bool IsInGroup(HostEntry host, Guid groupId) =>
        host.GroupId == groupId || GroupOf(host)?.ParentId == groupId;

    /// <summary>実際に使う色 (セッションの窓の線など)。ホストの線の色があればそれ、なければグループの色。どちらもなければ null。</summary>
    public string? ColorOf(HostEntry host) => LineColorOf(host) ?? ColorOfGroup(GroupOf(host));

    /// <summary>
    /// グループから受け継ぐ接続設定の出どころ。<paramref name="groupId"/> のグループから親へたどり、
    /// 最初に自分の設定を持つグループ。どこにもなければ (グループなしも) 全体の既定値。
    /// </summary>
    public RdpSource InheritedRdpOf(Guid? groupId)
    {
        var group = FindGroup(groupId);

        // グループは 2 段までだが、壊れたファイルで親がめぐっていても止まるように、グループの数までで打ち切る
        for (var i = 0; group is not null && i <= _groups.Count; i++)
        {
            if (group.Rdp is not null)
            {
                return new RdpSource(RdpSourceKind.Group, group, group.Rdp);
            }

            group = ParentOf(group);
        }

        return RdpSource.Defaults;
    }

    /// <summary>ホストが実際に使う接続設定の出どころ。ホストだけの設定があればそれ、なければ入っているグループから受け継ぐ。</summary>
    public RdpSource RdpSourceOf(HostEntry host) =>
        host.Rdp is not null ? new RdpSource(RdpSourceKind.Host, null, host.Rdp) : InheritedRdpOf(host.GroupId);

    /// <summary>ホストが実際に使う接続設定 (写し)。</summary>
    public RdpOptions EffectiveRdpOf(HostEntry host, RdpOptions defaults) => RdpSourceOf(host).OptionsOr(defaults);

    /// <summary>グループだけの接続設定を決める。null なら親の設定を使う。変えたら true。</summary>
    public bool SetGroupRdp(Guid id, RdpOptions? rdp)
    {
        var group = FindGroup(id);
        if (group is null)
        {
            return false;
        }

        group.Rdp = rdp?.Clone().Normalize();
        Save();
        return true;
    }

    /// <summary>グループから受け継ぐパスワードの保管先。<paramref name="groupId"/> のグループから親へたどる。どこでも決めていなければ全体の既定。</summary>
    public CredentialSourceChoice InheritedSourceOf(Guid? groupId, CredentialSourceKind defaults)
    {
        var group = FindGroup(groupId);
        for (var i = 0; group is not null && i <= _groups.Count; i++)
        {
            if (group.Source is { } source)
            {
                return new CredentialSourceChoice(source, RdpSourceKind.Group, group);
            }

            group = ParentOf(group);
        }

        return new CredentialSourceChoice(defaults, RdpSourceKind.Defaults);
    }

    /// <summary>ホストが実際に使うパスワードの保管先。</summary>
    public CredentialSourceChoice SourceOf(HostEntry host, CredentialSourceKind defaults) =>
        host.OwnSource is { } own ? new CredentialSourceChoice(own, RdpSourceKind.Host) : InheritedSourceOf(host.GroupId, defaults);

    /// <summary>グループのパスワードの保管先を決める。null なら親の設定を使う。変えたら true。</summary>
    public bool SetGroupSource(Guid id, CredentialSourceKind? source)
    {
        if (FindGroup(id) is not { } group || group.Source == source)
        {
            return false;
        }

        group.Source = source;
        Save();
        return true;
    }

    /// <summary>
    /// KeePassXC との関連付け (暗号化済みのデータ)。なければ null。
    /// ホスト一覧と同じファイルに置くので、起動時のロックがオンなら、ロックを開けるまで読めない。バックアップには入れない。
    /// </summary>
    public byte[]? KeePassXcLink => _keePassXcLink;

    public void SetKeePassXcLink(byte[]? link)
    {
        _keePassXcLink = link;
        Save();
    }

    /// <summary>ホストの線の色。ホストの色があればそれ、なければ色つきタグの 1 個目の色。どちらもなければ null。</summary>
    public string? LineColorOf(HostEntry host) =>
        HostColors.Normalize(host.Color) ?? TagsOf(host).Select(t => t.Color).FirstOrDefault(c => c is not null);

    /// <summary>タグの色。色がなければ null。</summary>
    public IReadOnlyList<TagColor> TagColors => _tagColors;

    public string? ColorOfTag(string tag) =>
        _tagColors.FirstOrDefault(t => string.Equals(t.Name, tag, StringComparison.OrdinalIgnoreCase))?.Color;

    /// <summary>ホストのタグを出す順と色で (色つきが先頭、色は 2 個まで)。</summary>
    public IReadOnlyList<(string Name, string? Color)> TagsOf(HostEntry host) => HostTags.Arrange(host.Tags, ColorOfTag);

    /// <summary>どこかのホストに付いているタグと、色を決めたタグ (名前順)。</summary>
    public IReadOnlyList<string> AllTags =>
        _hosts.SelectMany(h => h.Tags).Concat(_tagColors.Select(t => t.Name))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Order(StringComparer.CurrentCultureIgnoreCase)
            .ToList();

    /// <summary>タグの色を決める。color が null なら色なしに戻す。</summary>
    public void SetTagColor(string tag, string? color)
    {
        var name = HostTags.Normalize([tag]).FirstOrDefault();
        if (name is null)
        {
            return;
        }

        _tagColors.RemoveAll(t => string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase));
        if (HostColors.Normalize(color) is { } hex)
        {
            _tagColors.Add(new TagColor { Name = name, Color = hex });
        }

        Save();
    }

    public void Upsert(HostEntry host)
    {
        if (FindGroup(host.GroupId) is null)
        {
            host.GroupId = null;
        }

        host.HasOwnSource ??= false; // 項目のない古いバックアップと区別する (HostImporter)
        host.Color = HostColors.Normalize(host.Color);
        host.Tags = HostTags.Normalize(host.Tags);
        host.Notes = CleanNotes(host.Notes);
        host.Apps = RemoteAppEntry.CleanList(host.Apps);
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

    /// <summary>お気に入りに入れる・外す。変えたら true。</summary>
    public bool SetFavorite(Guid hostId, bool favorite)
    {
        var host = Find(hostId);
        if (host is null || host.Favorite == favorite)
        {
            return false;
        }

        host.Favorite = favorite;
        try
        {
            Save();
        }
        catch
        {
            // 保存できなかったら戻す (次に起動したとき消える星を見せない)
            host.Favorite = !favorite;
            throw;
        }

        return true;
    }

    /// <summary>グループを足す。parentId を渡すと、その下 (子) に足す。親がいちばん上の段でなければ、いちばん上の段に足す。</summary>
    public HostGroup AddGroup(string name, string? color = null, Guid? parentId = null)
    {
        var group = new HostGroup { Name = CleanName(name), Color = HostColors.Normalize(color), ParentId = CanHaveChildren(parentId) ? parentId : null };
        _groups.Add(group);
        Save();
        return group;
    }

    /// <summary>Id ごとグループを足す (インポート用)。同じ Id があれば足さない。親は先に足しておく (なければいちばん上の段にする)。</summary>
    public void AddGroup(HostGroup group)
    {
        if (FindGroup(group.Id) is not null)
        {
            return;
        }

        group.Name = CleanName(group.Name);
        group.Color = HostColors.Normalize(group.Color);
        group.Rdp = group.Rdp?.Normalize();
        if (!CanHaveChildren(group.ParentId) || group.ParentId == group.Id)
        {
            group.ParentId = null;
        }

        _groups.Add(group);
        Save();
    }

    /// <summary>名前・色・開閉・接続設定を変える。親は変えない (<see cref="SetParent"/> で変える)。</summary>
    public void UpdateGroup(HostGroup group)
    {
        var index = _groups.FindIndex(g => g.Id == group.Id);
        if (index < 0)
        {
            return;
        }

        group.Name = CleanName(group.Name);
        group.Color = HostColors.Normalize(group.Color);
        group.Rdp = group.Rdp?.Normalize();
        group.ParentId = _groups[index].ParentId;
        _groups[index] = group;
        Save();
    }

    /// <summary>
    /// 親を変える (null でいちばん上の段へ)。入れ子は 2 段までなので、子のあるグループは子にできず、子の下にも入れられない。
    /// </summary>
    /// <returns>変えたら true。変えられなければ false。</returns>
    public bool SetParent(Guid id, Guid? parentId)
    {
        var group = FindGroup(id);
        if (group is null || group.ParentId == parentId)
        {
            return false;
        }

        if (parentId is not null && (parentId == id || !CanHaveChildren(parentId) || ChildrenOf(id).Count > 0))
        {
            return false;
        }

        group.ParentId = parentId;

        // 新しい親の下では、子の並びの最後へ。いちばん上の段へ戻すときは、保存してある並びの同じ場所のまま
        if (parentId is { } p)
        {
            _groups.Remove(group);
            var at = _groups.FindLastIndex(g => g.Id == p || g.ParentId == p) + 1;
            _groups.Insert(Math.Clamp(at, 0, _groups.Count), group);
        }

        Save();
        return true;
    }

    /// <summary>子を持てるグループか (いちばん上の段にあるグループ)。</summary>
    public bool CanHaveChildren(Guid? id) => FindGroup(id) is { ParentId: null };

    /// <summary>
    /// グループを消す。中のホストは消さず、親のグループへ移す (いちばん上の段なら、グループなしにする)。
    /// 子のグループは消さず、いちばん上の段へ移す。
    /// </summary>
    public bool RemoveGroup(Guid id)
    {
        var group = FindGroup(id);
        if (group is null)
        {
            return false;
        }

        _groups.Remove(group);
        foreach (var host in _hosts.Where(h => h.GroupId == id))
        {
            host.GroupId = group.ParentId;
        }

        foreach (var child in _groups.Where(g => g.ParentId == id))
        {
            child.ParentId = null;
        }

        Save();
        return true;
    }

    /// <summary>グループの並びを 1 つ動かす (-1 で上、+1 で下)。同じ親の中 (いちばん上の段どうし、同じ親の子どうし) で入れ替える。</summary>
    public void MoveGroup(Guid id, int offset)
    {
        var group = FindGroup(id);
        if (group is null || offset == 0)
        {
            return;
        }

        var siblings = _groups.Where(g => g.ParentId == group.ParentId).ToList();
        var index = siblings.IndexOf(group);
        var target = index + Math.Sign(offset);
        if (target < 0 || target >= siblings.Count)
        {
            return;
        }

        var a = _groups.IndexOf(group);
        var b = _groups.IndexOf(siblings[target]);
        (_groups[a], _groups[b]) = (_groups[b], _groups[a]);
        Save();
    }

    public void Save()
    {
        if (_disposed)
        {
            // 鍵はもう消したので、ここで書くと、ロックした一覧を暗号化せずに書いてしまう (終わる途中に届いた KeePassXC の返事など)
            return;
        }

        var doc = new HostFileDocument { Groups = _groups, Hosts = _hosts, TagColors = _tagColors, KeePassXcLink = _keePassXcLink };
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

    /// <summary>
    /// 手で書き換えたファイルなどを直す。無いグループを指していたらグループなし、無い親や 3 段目になる親はいちばん上の段にする。
    /// </summary>
    private void Repair()
    {
        foreach (var group in _groups)
        {
            group.Name = CleanName(group.Name);
            group.Color = HostColors.Normalize(group.Color);
            group.Rdp = group.Rdp?.Normalize();
            if (group.Source is { } source && !Enum.IsDefined(source))
            {
                group.Source = null;
            }

            if (group.ParentId == group.Id || (group.ParentId is not null && FindGroup(group.ParentId) is null))
            {
                group.ParentId = null;
            }
        }

        // 親にも親があるもの (3 段目や、互いを親にしたもの) は、直す前の形で決めてから、いちばん上の段へ
        var tooDeep = _groups.Where(g => FindGroup(g.ParentId) is { ParentId: not null }).ToList();
        foreach (var group in tooDeep)
        {
            group.ParentId = null;
        }

        // タグの色: 名前を整え、色の形が正しいものだけ、同じ名前は最初の 1 つだけ残す
        var colors = new List<TagColor>();
        foreach (var t in _tagColors)
        {
            var name = HostTags.Normalize([t?.Name ?? ""]).FirstOrDefault();
            var hex = HostColors.Normalize(t?.Color);
            if (name is not null && hex is not null && !colors.Any(c => string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase)))
            {
                colors.Add(new TagColor { Name = name, Color = hex });
            }
        }

        _tagColors.Clear();
        _tagColors.AddRange(colors);

        foreach (var host in _hosts)
        {
            if (host.GroupId is not null && FindGroup(host.GroupId) is null)
            {
                host.GroupId = null;
            }

            host.Color = HostColors.Normalize(host.Color);
            host.Tags = HostTags.Normalize(host.Tags);
            host.Notes = CleanNotes(host.Notes);
            host.Apps = RemoteAppEntry.CleanList(host.Apps);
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

        public List<TagColor> TagColors { get; set; } = [];

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public byte[]? KeePassXcLink { get; set; }
    }
}
