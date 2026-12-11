using HowdyRdp.App.Rdp;
using HowdyRdp.Core.Credentials;
using HowdyRdp.Core.Models;
using HowdyRdp.Core.Storage;
using HowdyRdp.Core.Transfer;
using HowdyRdp.Core.Vault;
using Microsoft.Win32;

namespace HowdyRdp.App.Forms;

/// <summary>
/// メイン画面 (ホスト一覧)。左はグループごとの一覧、右は選んだホストの詳細と大きな接続ボタン。
/// 接続したセッションは別のウィンドウ (<see cref="SessionForm"/>) にタブで開く。同じホストのタブがあれば、もう 1 本はつながず、そのタブに切り替える。
/// </summary>
internal sealed class MainForm : Form
{
    private readonly HostRepository _hosts;
    private readonly SettingsRepository _settings;
    private readonly BuiltInVault _vault;
    private readonly CredentialSourceRegistry _sources;
    private readonly ConnectionLog _log;
    private readonly IVaultKeyProvider _hostLockKeys;

    private readonly HostListBox _list = new() { Dock = DockStyle.Fill };
    private readonly HostDetailPanel _detail = new() { Dock = DockStyle.Right, Width = 360 };
    private readonly Splitter _splitter = new() { Dock = DockStyle.Right, Width = 5, BackColor = Color.FromArgb(0xE4, 0xE2, 0xDC) };
    private readonly Panel _listPanel = new() { Dock = DockStyle.Fill };
    private HostListHeader? _header;
    private readonly ToolStripMenuItem _moveMenu = new("グループへ移す");
    private readonly ToolStripTextBox _search = new() { Width = 230 };
    private readonly ToolStripStatusLabel _lockChip = Chip();
    private readonly ToolStripStatusLabel _helloChip = Chip();
    private readonly ToolStripStatusLabel _vaultChip = Chip();
    private readonly ToolStripStatusLabel _connectedChip = Chip();
    private readonly ToolStripStatusLabel _status = new() { Spring = true, TextAlign = ContentAlignment.MiddleRight };
    private readonly SessionWindows _windows;
    private readonly System.Windows.Forms.Timer _clock = new() { Interval = 30_000 };
    private bool _ungroupedCollapsed;
    private bool _busy;

    public MainForm(HostRepository hosts, SettingsRepository settings, BuiltInVault vault, CredentialSourceRegistry sources, ConnectionLog log, IVaultKeyProvider hostLockKeys)
    {
        _log = log;
        _hostLockKeys = hostLockKeys;
        _hosts = hosts;
        _settings = settings;
        _vault = vault;
        _sources = sources;

        _windows = new SessionWindows((h, session) => ConnectAsync(h, session), (h, owner) => EditHostAsync(h, owner), message => UpdateStatus(message), log, LookOf);
        _windows.SessionsChanged += (_, _) =>
        {
            // タブを閉じたときは、閉じ終わってから数え直す
            if (IsHandleCreated && !IsDisposed)
            {
                BeginInvoke(() =>
                {
                    RefreshList();
                    UpdateStatus();
                });
            }
        };

        Text = $"{Ui.AppName} {Ui.AppVersion} - ホスト一覧";
        Ui.SetAppIcon(this);
        Size = new Size(1100, 600);
        MinimumSize = new Size(LogicalToDeviceUnits(720), LogicalToDeviceUnits(400));
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.Dpi;
        RestorePlacement();

        BuildList();

        var statusStrip = new StatusStrip { SizingGrip = true };
        statusStrip.Items.Add(_lockChip);
        statusStrip.Items.Add(_helloChip);
        statusStrip.Items.Add(_vaultChip);
        statusStrip.Items.Add(_connectedChip);
        statusStrip.Items.Add(_status);
        Controls.Add(statusStrip);

        RefreshList();
        UpdateStatus();

        // 接続中の「何分」を進める
        _clock.Tick += (_, _) => _detail.RefreshTime();
        _clock.Start();
        DpiChanged += (_, _) => BeginInvoke(() => RefreshList());

        // PC をロックしたら、Hello の省略に使っている鍵をメモリから消す
        SystemEvents.SessionSwitch += OnSessionSwitch;
    }

    /// <summary>下の帯の札 (起動時のロック・本人確認・内蔵・接続中)。</summary>
    private static ToolStripStatusLabel Chip() => new()
    {
        BorderSides = ToolStripStatusLabelBorderSides.All,
        BorderStyle = Border3DStyle.Etched,
        Margin = new Padding(2, 3, 2, 2),
        Padding = new Padding(4, 0, 4, 0),
    };

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        var active = _windows.Sessions.Count(s => s.IsConnected);
        if (active > 0 && !Ui.Confirm(this, $"接続中のセッションが {active} 件あります。すべて切断して終了しますか?"))
        {
            e.Cancel = true;
            return;
        }

        base.OnFormClosing(e);
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        SystemEvents.SessionSwitch -= OnSessionSwitch;
        _clock.Dispose();
        SavePlacement();
        _windows.CloseAll();

        _vault.ClearCache();
        _hosts.Dispose();
        base.OnFormClosed(e);
    }

    private void BuildList()
    {
        // 列の幅と詳細の幅は、前回ドラッグで変えたもの (なければ既定)
        var layout = (_settings.Current.MainList ?? new ListLayout()).Clone().Normalize();
        _list.Columns = layout;
        _detail.Width = LogicalToDeviceUnits(layout.DetailWidth);
        _detail.MinimumSize = new Size(LogicalToDeviceUnits(ListLayout.MinDetail), 0);
        _splitter.MinSize = LogicalToDeviceUnits(ListLayout.MinDetail);
        _splitter.MinExtra = LogicalToDeviceUnits(320);
        _splitter.SplitterMoved += (_, _) => SaveListLayout();
        _header = new HostListHeader(_list);
        _header.ColumnsChanged += (_, _) => SaveListLayout();
        _listPanel.Controls.Add(_list);
        _listPanel.Controls.Add(_header);
        _list.HostActivated += async (_, host) => await ConnectAsync(host, existing: null);
        _list.GroupToggled += (_, row) => ToggleGroup(row);
        _list.SelectedIndexChanged += (_, _) => ShowSelectedDetail();
        _list.KeyDown += async (_, e) =>
        {
            if (e.KeyCode == Keys.Delete)
            {
                DeleteSelected(confirm: true);
            }
            else if (e.KeyCode == Keys.F2)
            {
                await EditSelectedAsync();
            }
        };

        _detail.ConnectClicked += async (_, _) =>
        {
            if (_detail.Detail is { } d)
            {
                await ConnectAsync(d.Host, existing: null);
            }
        };
        _detail.EditClicked += async (_, _) => await EditSelectedAsync();
        _detail.DeleteConfirmed += (_, _) => DeleteSelected(confirm: false);

        // 右クリックでも接続・編集・削除できるように
        var menu = new ContextMenuStrip();
        menu.Items.Add(new ToolStripMenuItem("接続", null, async (_, _) => await ConnectSelectedAsync()) { Font = new Font(Font, FontStyle.Bold) });
        menu.Items.Add(new ToolStripMenuItem("編集…", null, async (_, _) => await EditSelectedAsync()) { ShortcutKeyDisplayString = "F2" });
        menu.Items.Add(_moveMenu);
        menu.Items.Add(new ToolStripMenuItem("削除…", null, (_, _) => DeleteSelected(confirm: true)) { ShortcutKeyDisplayString = "Del" });
        menu.Opening += (_, e) =>
        {
            var host = SelectedHost();
            e.Cancel = host is null;
            if (host is not null)
            {
                BuildMoveMenu(host);
            }
        };
        _list.ContextMenuStrip = menu;

        var tools = new ToolStrip { GripStyle = ToolStripGripStyle.Hidden, Padding = new Padding(6, 4, 6, 4) };
        tools.Items.Add(new ToolStripButton("＋ 追加", null, async (_, _) => await AddHostAsync()));
        tools.Items.Add(new ToolStripButton("編集 (F2)", null, async (_, _) => await EditSelectedAsync()));
        tools.Items.Add(new ToolStripSeparator());
        tools.Items.Add(new ToolStripButton("グループ…", null, (_, _) => OpenGroups()));
        tools.Items.Add(new ToolStripButton("タグの色…", null, (_, _) => OpenTagColors()));
        var backup = new ToolStripDropDownButton("バックアップ");
        backup.DropDownItems.Add("エクスポート…", null, async (_, _) => await ExportAsync());
        backup.DropDownItems.Add("インポート…", null, async (_, _) => await ImportAsync());
        tools.Items.Add(backup);
        tools.Items.Add(new ToolStripButton("ログ", null, (_, _) => OpenLogViewer()));
        tools.Items.Add(new ToolStripButton("設定", null, async (_, _) => await OpenSettingsAsync()));
        _search.Alignment = ToolStripItemAlignment.Right;
        _search.TextBox.PlaceholderText = "名前・接続先・タグ・ID で探す";
        _search.TextChanged += (_, _) => RefreshList();
        tools.Items.Add(_search);

        Controls.Add(_listPanel);
        Controls.Add(_splitter);
        Controls.Add(_detail);
        Controls.Add(tools);

        // ドッキングは Controls の後ろから順に決まる。一覧 (Fill) を最後にして、ツールバー・下の欄・詳細・境目に重ならないようにする
        _detail.BringToFront();
        _splitter.BringToFront();
        _listPanel.BringToFront();
        _list.BringToFront();
    }

    /// <summary>列の幅と詳細の幅を、設定に書いておく (次に開いたときも同じ幅で出す)。</summary>
    private void SaveListLayout()
    {
        var layout = _list.Columns.Clone();
        layout.DetailWidth = (int)Math.Round(_detail.Width * 96.0 / DeviceDpi);
        layout.Normalize();
        var settings = _settings.Current;
        settings.MainList = layout;
        try
        {
            _settings.Save(settings);
        }
        catch (IOException)
        {
            // 覚えられなくても、今の幅のまま使える
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    /// <summary>
    /// 一覧を作り直す。グループの見出し (親、その下に子) の下にホストを名前順で。
    /// 親を閉じると子もまとめて隠れる。探しているときは閉じたグループも開いて出す。
    /// </summary>
    private void RefreshList(Guid? select = null)
    {
        var selectedKey = select is { } id ? id : HostListBox.KeyOf(_list.SelectedItem as HostListRow);
        var query = _search.Text.Trim();
        var searching = query.Length > 0;

        var all = _hosts.All;
        var shown = all.Where(h => !searching || Matches(h, query))
            .OrderBy(h => h.Title, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(h => h.UserName, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
        var connected = _windows.Sessions.Where(s => s.IsConnected && !s.IsDisposed).Select(s => s.Host.Id).ToHashSet();

        HostItemRow RowOf(HostEntry h) => new()
        {
            Host = h,
            LineColor = _hosts.LineColorOf(h),
            Tags = _hosts.TagsOf(h),
            ShowUser = HasTwin(h, all),
            Connected = connected.Contains(h.Id),
        };

        var rows = new List<HostListRow>();
        var groups = _hosts.OrderedGroups;
        foreach (var group in groups.Where(g => g.ParentId is null))
        {
            var inside = shown.Where(h => _hosts.IsInGroup(h, group.Id)).ToList();
            if (inside.Count == 0)
            {
                continue;
            }

            var collapsed = !searching && group.Collapsed;
            rows.Add(GroupRowOf(group, inside.Count, collapsed));
            if (collapsed)
            {
                continue;
            }

            rows.AddRange(inside.Where(h => h.GroupId == group.Id).Select(RowOf));
            foreach (var child in _hosts.ChildrenOf(group.Id))
            {
                var mine = inside.Where(h => h.GroupId == child.Id).ToList();
                if (mine.Count == 0)
                {
                    continue;
                }

                var childCollapsed = !searching && child.Collapsed;
                rows.Add(GroupRowOf(child, mine.Count, childCollapsed));
                if (!childCollapsed)
                {
                    rows.AddRange(mine.Select(RowOf));
                }
            }
        }

        var loose = shown.Where(h => _hosts.GroupOf(h) is null).ToList();
        if (loose.Count > 0)
        {
            // グループがひとつもなければ、見出しは出さない
            if (groups.Count > 0)
            {
                var collapsed = !searching && _ungroupedCollapsed;
                rows.Add(new GroupListRow { Group = null, Name = "グループなし", Count = loose.Count, Collapsed = collapsed });
                if (!collapsed)
                {
                    rows.AddRange(loose.Select(RowOf));
                }
            }
            else
            {
                rows.AddRange(loose.Select(RowOf));
            }
        }

        _list.SetRows(rows, selectedKey);
        ShowSelectedDetail();
    }

    private GroupListRow GroupRowOf(HostGroup group, int count, bool collapsed) => new()
    {
        Group = group,
        Name = group.Name,
        Color = _hosts.ColorOfGroup(group),
        IsChild = group.ParentId is not null,
        InheritsColor = group.ParentId is not null && HostColors.Normalize(group.Color) is null && _hosts.ColorOfGroup(group) is not null,
        Count = count,
        Collapsed = collapsed,
    };

    /// <summary>名前・接続先 (ホスト名:ポート)・タグ・ホスト ID の先頭で探す。</summary>
    private static bool Matches(HostEntry host, string query) =>
        host.Title.Contains(query, StringComparison.CurrentCultureIgnoreCase)
        || $"{host.HostName}:{host.Port}".Contains(query, StringComparison.CurrentCultureIgnoreCase)
        || HostTags.Matches(host.Tags, query)
        || MatchesId(host, query);

    /// <summary>同じ接続先 (ホスト名・ポート) で、ユーザーなどが違うホストがほかにもある。</summary>
    private static bool HasTwin(HostEntry host, IReadOnlyList<HostEntry> all) =>
        all.Any(o => o.Id != host.Id && o.Port == host.Port && string.Equals(o.HostName, host.HostName, StringComparison.OrdinalIgnoreCase));

    /// <summary>見出しを開閉する。開閉は保存する (「グループなし」はこの起動の間だけ)。</summary>
    private void ToggleGroup(GroupListRow row)
    {
        if (_search.Text.Trim().Length > 0)
        {
            return;
        }

        if (row.Group is null)
        {
            _ungroupedCollapsed = !_ungroupedCollapsed;
        }
        else if (_hosts.FindGroup(row.Group.Id) is { } current)
        {
            var copy = current.Clone();
            copy.Collapsed = !current.Collapsed;
            _hosts.UpdateGroup(copy);
        }

        RefreshList();
    }

    /// <summary>選んだホストの詳細を出す (見出しを選んだときは「選んでください」)。</summary>
    private void ShowSelectedDetail()
    {
        var host = SelectedHost();
        if (host is null)
        {
            _detail.ShowDetail(null);
            return;
        }

        var group = _hosts.GroupOf(host);
        var session = _windows.FindSession(host.Id);
        var source = CredentialSourceRegistry.DisplayNameOf(host.Source);
        _detail.ShowDetail(new HostDetail(
            host,
            _hosts.PathOf(group),
            _hosts.ColorOfGroup(group),
            _hosts.LineColorOf(host),
            _hosts.TagsOf(host),
            HasTwin(host, _hosts.All),
            session is { IsConnected: true } ? session.LoggedInAt ?? DateTimeOffset.Now : null,
            host.Source == CredentialSourceKind.BuiltIn ? $"{source} (Windows Hello で保護)" : source));
    }

    private void OpenLogViewer()
    {
        // 伏せた行 (起動時のロック中の行) にも接続先名を出す。表示名だけを渡す (ホスト名・IP は渡さない)。
        using var viewer = new LogViewerForm(_log.Directory, id => _hosts.Find(id)?.DisplayName);
        viewer.ShowDialog(this);
    }

    /// <summary>ホスト ID (ログの hostId) の先頭 4 文字以上で探せるようにする。ハイフンはあってもなくてもよい。</summary>
    private static bool MatchesId(HostEntry host, string query)
    {
        var q = query.Replace("-", "", StringComparison.Ordinal);
        return q.Length >= 4 && host.Id.ToString("N").StartsWith(q, StringComparison.OrdinalIgnoreCase);
    }

    private void BuildMoveMenu(HostEntry host)
    {
        _moveMenu.DropDownItems.Clear();
        void Add(string text, Guid? groupId)
        {
            var item = new ToolStripMenuItem(text) { Checked = host.GroupId == groupId };
            item.Click += (_, _) =>
            {
                _hosts.MoveToGroup(host.Id, groupId);
                AfterGroupsChanged();
            };
            _moveMenu.DropDownItems.Add(item);
        }

        Add("(グループなし)", null);
        foreach (var group in _hosts.OrderedGroups)
        {
            Add(_hosts.PathOf(group), group.Id);
        }

        _moveMenu.DropDownItems.Add(new ToolStripSeparator());
        _moveMenu.DropDownItems.Add("新しいグループ…", null, (_, _) =>
        {
            var name = Ui.Prompt(this, "グループの追加", "グループの名前 (例: 九州、検証ラボ)");
            if (name is not null)
            {
                var group = _hosts.AddGroup(name);
                _hosts.MoveToGroup(host.Id, group.Id);
                AfterGroupsChanged();
            }
        });
    }

    private void OpenTagColors()
    {
        using var form = new TagColorsForm(_hosts);
        form.ShowDialog(this);
        AfterGroupsChanged();
    }

    private void OpenGroups()
    {
        using var form = new GroupsForm(_hosts);
        form.ShowDialog(this);
        AfterGroupsChanged();
    }

    /// <summary>グループや色が変わったら、一覧と開いているセッションの色を合わせる。</summary>
    private void AfterGroupsChanged()
    {
        RefreshList();
        _windows.RefreshAppearance();
    }

    /// <summary>ホストの見た目 (色とグループの道すじ)。セッションのウィンドウが使う。いつも今のホスト一覧から引く。</summary>
    private HostLook LookOf(HostEntry host)
    {
        var current = _hosts.Find(host.Id) ?? host;
        var group = _hosts.GroupOf(current);
        return new HostLook(_hosts.ColorOf(current), group is null ? null : _hosts.PathOf(group), _hosts.ColorOfGroup(group));
    }

    private void UpdateStatus(string? message = null)
    {
        var minutes = _settings.Current.HelloSkipMinutes;
        var hello = minutes == 0 ? "本人確認: 接続のたびに" : $"本人確認: {minutes} 分は省略";
        var connected = _windows.Sessions.Count(s => s.IsConnected && !s.IsDisposed);
        var locked = _hosts.Lock switch
        {
            HostListLockKind.HelloOrMasterPassword => "起動時のロック: Hello かマスターパスワード",
            HostListLockKind.WindowsHello => "起動時のロック: Hello",
            HostListLockKind.MasterPassword => "起動時のロック: マスターパスワード",
            _ => "起動時のロック: なし",
        };
        _lockChip.Text = locked;
        _helloChip.Text = hello;
        _vaultChip.Text = $"内蔵 {_vault.Count} 件";
        _vaultChip.ToolTipText = "内蔵のパスワードは Windows Hello の鍵で暗号化しています。";
        _connectedChip.Text = $"接続中 {connected}";
        _connectedChip.ForeColor = connected > 0 ? Color.FromArgb(0x1B, 0x4D, 0x2C) : SystemColors.ControlText;
        if (message is not null)
        {
            _status.Text = message;
        }
    }

    private HostEntry? SelectedHost() => _list.SelectedHost;

    /// <summary>新しいホストを入れるグループ (選んでいるホストか見出しのグループ)。</summary>
    private Guid? SelectedGroupId() => SelectedHost()?.GroupId ?? _list.SelectedGroupRow?.Group?.Id;

    private async Task AddHostAsync()
    {
        using var form = new HostEditForm(null, hasStoredPassword: false, _settings.Current.DefaultRdp, _hosts, SelectedGroupId());
        if (form.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }

        _hosts.Upsert(form.Host);
        await SavePasswordIfGivenAsync(form.Host, form.NewPassword);
        RefreshList(form.Host.Id);
        UpdateStatus();
    }

    private async Task EditSelectedAsync()
    {
        var host = SelectedHost();
        if (host is not null)
        {
            await EditHostAsync(host, this);
        }
    }

    /// <summary>
    /// ホストの設定を編集する。ホスト一覧と、ログオンに失敗したセッションの画面から開く。
    /// パスワードを変えたら、Hello で確認して内蔵に保存する (接続は始めない)。
    /// </summary>
    /// <returns>保存したら true。</returns>
    private async Task<bool> EditHostAsync(HostEntry host, IWin32Window owner)
    {
        host = _hosts.Find(host.Id) ?? host;
        using var form = new HostEditForm(host, _vault.HasPassword(host.Id), _settings.Current.DefaultRdp, _hosts);
        if (form.ShowDialog(owner) != DialogResult.OK)
        {
            return false;
        }

        var edited = form.Host;
        _hosts.Upsert(edited);
        if (edited.Source != CredentialSourceKind.BuiltIn && _vault.HasPassword(edited.Id))
        {
            // 保管先を内蔵から変えたら、内蔵の分は消す
            _vault.Remove(edited.Id);
        }

        var newPassword = form.NewPassword;
        var saved = newPassword.Length > 0 && await SavePasswordIfGivenAsync(edited, newPassword);
        if (newPassword.Length > 0 && !ReferenceEquals(owner, this))
        {
            // ログオンに失敗したセッションの画面からパスワードを変えた (中身は書かない)
            var entry = ConnectionLogEntry.For(ConnectionEvents.PasswordReentered, edited);
            entry.Message = saved ? "ホストの設定からパスワードを入れ直し、内蔵に保存しました。" : "ホストの設定からパスワードを入れ直しましたが、保存していません。";
            _log.Write(entry);
        }

        RefreshList();
        _windows.RefreshAppearance();
        UpdateStatus();
        return true;
    }

    /// <summary>選んだホストを消す。詳細の「削除…」はその場で確認済みなので、confirm は false。</summary>
    private void DeleteSelected(bool confirm)
    {
        var host = SelectedHost();
        if (host is null || (confirm && !Ui.Confirm(this, $"「{host.Title}」を削除しますか? 内蔵に保存したパスワードも消えます。", MessageBoxIcon.Warning)))
        {
            return;
        }

        _hosts.Remove(host.Id);
        _vault.Remove(host.Id);
        RefreshList();
        UpdateStatus();
    }

    private async Task OpenSettingsAsync()
    {
        using var form = new SettingsForm(_settings.Current, _vault.Count, _log.DefaultDirectory, _hosts.Lock);
        if (form.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }

        var settings = _settings.Current;
        settings.HelloSkipMinutes = form.HelloSkipMinutes;
        settings.DefaultRdp = form.DefaultRdp;
        settings.Log = form.Log;
        _settings.Save(settings);
        _log.Configure(_settings.Current.Log);
        _vault.SkipDuration = TimeSpan.FromMinutes(_settings.Current.HelloSkipMinutes);
        _vault.ClearCache();
        UpdateStatus();

        if (form.ResetRequested)
        {
            await ResetVaultAsync();
        }
        else if (form.LockRequested)
        {
            await ChangeLockAsync();
        }
    }

    /// <summary>起動時のロックを変える。今のロックがあれば、先にそのロックで本人を確かめる。</summary>
    private async Task ChangeLockAsync()
    {
        using var form = new LockForm(_hosts.Lock, _settings.Current.PreferHelloAtUnlock);
        if (form.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }

        if (form.PreferHelloChanged)
        {
            // 起動時の画面の出し方だけなので、今のロックの確認はいらない
            var settings = _settings.Current;
            settings.PreferHelloAtUnlock = form.PreferHello;
            _settings.Save(settings);
            if (!form.HasChange)
            {
                UpdateStatus(form.PreferHello ? "次の起動から、ロック画面で Windows Hello を先に出します。" : "次の起動から、ロック画面の Windows Hello はボタンを押したときだけ出します。");
                return;
            }
        }

        if (!form.HasChange)
        {
            return;
        }

        var current = _hosts.Lock;
        var next = form.Selected;
        var newPassword = form.NewPassword;
        if (next == HostListLockKind.None
            && !Ui.Confirm(this, "ロックを外すと、ホスト一覧 (ホスト名・IP アドレス・ユーザー名・メモ) は暗号化しないファイルに戻り、起動しただけで見られるようになります。続けますか?", MessageBoxIcon.Warning))
        {
            return;
        }

        HostListKey? key = null;
        try
        {
            UseWaitCursor = true;

            // 今のロックで本人を確かめる (ロックを外す・変えるのは、開けた本人だけ)。両方なら Hello を先に、だめならマスターパスワード
            var confirmed = false;
            if (HostListLock.UsesHello(current))
            {
                try
                {
                    confirmed = await _hosts.ConfirmCurrentLockAsync(null, _hostLockKeys);
                }
                catch (VaultKeyException) when (HostListLock.UsesPassword(current))
                {
                    // キャンセルや鍵がないとき。マスターパスワードで確かめる
                }

                if (!confirmed && !HostListLock.UsesPassword(current))
                {
                    Ui.Error(this, "Windows Hello の鍵が、ホスト一覧をロックしたときの鍵と違います。ロックは変えていません。");
                    return;
                }
            }

            if (!confirmed && HostListLock.UsesPassword(current))
            {
                UseWaitCursor = false;
                var typed = Ui.Prompt(this, "起動時のロックの変更", "今のマスターパスワード", secret: true);
                if (typed is null)
                {
                    return;
                }

                UseWaitCursor = true;
                if (!await Task.Run(() => _hosts.ConfirmCurrentLockAsync(typed, null)))
                {
                    Ui.Error(this, "今のマスターパスワードが違います。ロックは変えていません。");
                    return;
                }
            }

            // Hello の確認は UI スレッドから出す。新しいマスターパスワードの PBKDF2 は 1 秒ほど待たせる
            key = next == HostListLockKind.None
                ? null
                : await HostListLock.CreateAsync(next, newPassword, _hostLockKeys, _hosts.CurrentKey);
            _hosts.SetLock(key);
            key = null;
            _log.HideTarget = _hosts.Lock != HostListLockKind.None;
        }
        catch (VaultKeyException ex) when (ex.Error == VaultKeyError.Cancelled)
        {
            UpdateStatus("本人確認がキャンセルされたので、ロックは変えていません。");
            return;
        }
        catch (Exception ex) when (ex is VaultKeyException or HostListUnlockException or IOException or UnauthorizedAccessException)
        {
            Ui.Error(this, $"ロックを変えられませんでした。\n{ex.Message}");
            return;
        }
        finally
        {
            key?.Dispose();
            UseWaitCursor = false;
        }

        UpdateStatus(next switch
        {
            HostListLockKind.None => "ロックを外しました。ホスト一覧は暗号化していません。",
            _ when next == current => "マスターパスワードを変えました。",
            HostListLockKind.HelloOrMasterPassword => "ホスト一覧を暗号化しました。次の起動から Hello かマスターパスワードで開きます。",
            HostListLockKind.WindowsHello => "ホスト一覧を暗号化しました。次の起動から Windows Hello で開きます。",
            _ => "ホスト一覧を暗号化しました。次の起動からマスターパスワードで開きます。",
        });

        if (next != HostListLockKind.None
            && Ui.Confirm(this, "マスターパスワードを忘れたり Hello の鍵が消えたりすると、ロックしたホスト一覧は開けなくなります。戻せるのはバックアップからだけです。\n\n今、バックアップ (エクスポート) を取りますか?"))
        {
            await ExportAsync();
        }
    }

    private async Task ResetVaultAsync()
    {
        if (!Ui.Confirm(
                this,
                $"内蔵の鍵を作り直します。内蔵に保存したパスワード ({_vault.Count} 件) はすべて消え、入れ直しになります。続けますか?",
                MessageBoxIcon.Warning))
        {
            return;
        }

        await RunVaultOperationAsync(() => _vault.ResetAsync(), "鍵を作り直しました。");
        UpdateStatus();
    }

    /// <summary>内蔵にパスワードを保存する。初回は鍵を作る前に説明を出す。</summary>
    private async Task<bool> SavePasswordIfGivenAsync(HostEntry host, string password)
    {
        if (host.Source != CredentialSourceKind.BuiltIn || password.Length == 0)
        {
            return true;
        }

        if (!_vault.IsInitialized && !ConfirmFirstKey())
        {
            return false;
        }

        return await RunVaultOperationAsync(() => _vault.SetPasswordAsync(host.Id, password), "パスワードを暗号化して保存しました。");
    }

    private bool ConfirmFirstKey() => Ui.Confirm(
        this,
        "はじめて内蔵に保存するので、このPC専用の鍵を作ります。\n\n" +
        "・Windows Hello の確認が 2 回出ます。\n" +
        "　(鍵を作るときと、保存するとき)\n" +
        "・鍵は TPM の中に作られ、PC の外には出せません。\n" +
        "・Windows の再インストールや Hello・PIN のリセットで\n" +
        "　鍵は消え、内蔵のパスワードは戻せません。\n" +
        "・PC が壊れたり替わったりしたときも取り出せません。\n" +
        "・元のパスワードは KeePassXC などのパスワード マネージャーにも\n" +
        "　必ず保管してください。内蔵は、毎回の接続を Hello で守るための\n" +
        "　この PC 用の控えです。",
        MessageBoxIcon.Information);

    private async Task ExportAsync()
    {
        var passwords = _vault.ExportEncrypted(_hosts.All.Select(h => h.Id));
        using var form = new ExportForm(_hosts.All.Count, _hosts.Groups.Count, passwords?.Items.Count ?? 0);
        if (form.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }

        using var save = new SaveFileDialog
        {
            Title = "エクスポート先",
            Filter = "howdy-rdp のエクスポート (*.json)|*.json|すべてのファイル (*.*)|*.*",
            FileName = HostExportFile.DefaultFileName(form.Kind, form.Protection, DateTime.Now),
            OverwritePrompt = true,
        };
        if (save.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }

        var withHosts = form.Kind != BackupKind.Settings;
        var withPlain = withHosts && form.IncludePasswords && form.Protection == ExportProtection.Passphrase;
        if (withPlain && !Ui.Confirm(
                this,
                $"パスワード ({passwords!.Items.Count} 件) の中身を、パスフレーズで暗号化したファイルに入れます。\n\n" +
                "・このファイルとパスフレーズがあれば、どの PC でも全部のパスワードを取り出せます。\n" +
                "・ファイルとパスフレーズは別々の場所に保管してください。\n" +
                "・取り出すために、このあと Windows Hello の確認が出ます。\n\n続けますか?",
                MessageBoxIcon.Warning))
        {
            return;
        }

        var doc = HostImporter.CreateBackup(
            form.Kind,
            _hosts,
            withHosts && form.IncludePasswords && !withPlain ? passwords : null,
            BackupSettings.From(_settings.Current, _hosts.Lock),
            Ui.BuildVersion);
        try
        {
            UseWaitCursor = true;
            if (withPlain)
            {
                var plain = await _vault.ExportPlainAsync(_hosts.All.Select(h => h.Id));
                doc.PasswordsForPassphrase = plain.ToDictionary(p => p.Key.ToString("D"), p => p.Value);
            }

            var passphrase = form.Passphrase;
            await Task.Run(() => HostExportFile.WriteAsync(save.FileName, doc, form.Protection, passphrase, _vault.KeyProvider));
            var passwordCount = doc.PasswordsForPassphrase?.Count ?? doc.Passwords?.Items.Count ?? 0;
            var what = !withHosts
                ? "設定"
                : (form.IncludePasswords ? $"ホスト {doc.Hosts.Count} 件とパスワード {passwordCount} 件" : $"ホスト {doc.Hosts.Count} 件")
                  + (doc.HasSettings ? "と設定" : "");
            UpdateStatus($"{what}をエクスポートしました。");
            Ui.Info(this, $"{what}をエクスポートしました。\n{save.FileName}");
        }
        catch (VaultKeyException ex) when (ex.Error == VaultKeyError.Cancelled)
        {
            UpdateStatus("本人確認がキャンセルされたので、エクスポートしていません。");
        }
        catch (Exception ex) when (ex is VaultKeyException or IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        {
            Ui.Error(this, $"エクスポートできませんでした。\n{ex.Message}");
        }
        finally
        {
            doc.PasswordsForPassphrase?.Clear();
            UseWaitCursor = false;
        }
    }

    private async Task ImportAsync()
    {
        using var open = new OpenFileDialog
        {
            Title = "インポートするファイル",
            Filter = "howdy-rdp のエクスポート (*.json)|*.json|すべてのファイル (*.*)|*.*",
        };
        if (open.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }

        HostExportDocument doc;
        try
        {
            var content = HostExportFile.Read(open.FileName);
            if (content.Document is not null)
            {
                doc = content.Document;
            }
            else if (content.Encrypted is { Protection: ExportProtection.Passphrase } env)
            {
                var pass = Ui.Prompt(this, "バックアップから戻す", "このファイルのパスフレーズ", secret: true);
                if (pass is null)
                {
                    return;
                }

                UseWaitCursor = true;
                doc = await Task.Run(() => HostExportFile.DecryptWithPassphrase(env, pass));
            }
            else
            {
                UseWaitCursor = true;
                doc = await HostExportFile.DecryptWithHelloAsync(content.Encrypted!, _vault.KeyProvider);
            }
        }
        catch (VaultKeyException ex) when (ex.Error == VaultKeyError.Cancelled)
        {
            UpdateStatus("本人確認がキャンセルされたので、インポートしていません。");
            return;
        }
        catch (System.Security.Cryptography.CryptographicException)
        {
            Ui.Error(this, "ファイルを開けませんでした。パスフレーズが違うか、この PC の鍵では開けないファイルです (Hello で暗号化したものは、暗号化した PC でしか開けません)。");
            return;
        }
        catch (Exception ex) when (ex is VaultKeyException or IOException or UnauthorizedAccessException or InvalidDataException or System.Text.Json.JsonException)
        {
            Ui.Error(this, $"ファイルを読めませんでした。\n{ex.Message}");
            return;
        }
        finally
        {
            UseWaitCursor = false;
        }

        var settingsNotes = doc.HasSettings ? doc.Settings!.Notes(_hosts.Lock, Directory.Exists) : [];
        using var form = new ImportForm(HostImporter.Preview(_hosts, doc), doc.ExportedAt, doc.PasswordsForPassphrase is { Count: > 0 }, settingsNotes);
        if (form.ShowDialog(this) != DialogResult.OK)
        {
            doc.PasswordsForPassphrase?.Clear();
            return;
        }

        var lines = new List<string>();
        var result = new ImportResult();
        if (form.RestoreHosts)
        {
            result = HostImporter.Apply(_hosts, doc, form.Mode);
            lines.Add($"ホストを {result.Added} 件追加、{result.Replaced} 件上書き、{result.Skipped} 件そのままにしました。");
            if (result.GroupsAdded > 0)
            {
                lines.Add($"グループを {result.GroupsAdded} 件追加しました。");
            }
        }

        if (form.RestoreSettings)
        {
            var settings = _settings.Current;
            doc.Settings!.ApplyTo(settings, Directory.Exists);
            _settings.Save(settings);
            _log.Configure(_settings.Current.Log);
            lines.Add("設定を戻しました。");
            lines.AddRange(settingsNotes);
        }

        var message = string.Join("\n", lines);

        if (form.RestorePasswords && (doc.Passwords is not null || doc.PasswordsForPassphrase is not null) && result.PasswordMap.Count > 0)
        {
            try
            {
                UseWaitCursor = true;
                var count = doc.PasswordsForPassphrase is not null
                    ? await _vault.ImportPlainAsync(HostImporter.MapPlainPasswords(doc, result))
                    : await _vault.ImportEncryptedAsync(doc.Passwords!, result.PasswordMap);
                message += $"\nパスワードを {count} 件戻しました。";
            }
            catch (VaultKeyException ex) when (ex.Error == VaultKeyError.Cancelled)
            {
                message += "\n本人確認がキャンセルされたので、パスワードは戻していません。接続するときに入れ直してください。";
            }
            catch (VaultKeyException ex)
            {
                message += $"\nパスワードは戻せませんでした。接続するときに入れ直してください。\n({ex.Message})";
            }
            finally
            {
                UseWaitCursor = false;
            }
        }

        doc.PasswordsForPassphrase?.Clear();
        RefreshList();
        _windows.RefreshAppearance();
        UpdateStatus();
        Ui.Info(this, message);
    }

    private async Task<bool> RunVaultOperationAsync(Func<Task> operation, string doneMessage)
    {
        try
        {
            UseWaitCursor = true;
            await operation();
            UpdateStatus(doneMessage);
            return true;
        }
        catch (VaultKeyException ex) when (ex.Error == VaultKeyError.Cancelled)
        {
            UpdateStatus("本人確認がキャンセルされたので、保存していません。");
            return false;
        }
        catch (VaultKeyException ex)
        {
            Ui.Error(this, ex.Message);
            return false;
        }
        finally
        {
            UseWaitCursor = false;
        }
    }

    private async Task ConnectSelectedAsync()
    {
        var host = SelectedHost();
        if (host is not null)
        {
            await ConnectAsync(host, existing: null);
        }
    }

    /// <summary>パスワードを取り出して接続する。existing を渡すと、そのタブで再接続する。</summary>
    private async Task ConnectAsync(HostEntry host, RdpSessionControl? existing)
    {
        if (_busy)
        {
            return;
        }

        host = _hosts.Find(host.Id) ?? host; // 編集したあとなら、新しいホスト名や設定で接続する

        // このホストのタブがあれば、もう 1 本はつながない。接続中ならそのタブへ切り替え、切断したまま開いているならそのタブでつなぎ直す
        if (existing is null && _windows.FindSession(host.Id) is { } open)
        {
            if (open.IsActive)
            {
                _windows.Activate(open);
                UpdateStatus($"{host.Title} は接続中です。そのタブに切り替えました (もう 1 本はつなぎません)。");
                return;
            }

            existing = open;
        }

        _busy = true;
        string? password = null;
        try
        {
            UpdateStatus($"{host.Title}: パスワードを取り出しています…");
            var result = await _sources.Get(host.Source).GetPasswordAsync(host);

            switch (result.Status)
            {
                case CredentialStatus.Ok:
                    password = result.Password;
                    break;

                case CredentialStatus.NotFound when host.Source == CredentialSourceKind.BuiltIn:
                    password = AskPassword(host, out var save);
                    if (password is null)
                    {
                        LogCredentialNotUsed(host, "パスワードの入力をキャンセルしました。");
                        UpdateStatus();
                        return;
                    }

                    if (save)
                    {
                        // 保存に失敗しても (Hello のキャンセルなど)、入力されたパスワードで接続は続ける
                        if (_vault.IsInitialized || ConfirmFirstKey())
                        {
                            await RunVaultOperationAsync(() => _vault.SetPasswordAsync(host.Id, password), "パスワードを暗号化して保存しました。");
                        }
                    }

                    break;

                case CredentialStatus.Cancelled:
                    LogCredentialNotUsed(host, "本人確認がキャンセルされました。");
                    UpdateStatus("本人確認がキャンセルされました。パスワードは取り出していません。");
                    return;

                default:
                    LogCredentialNotUsed(host, result.Message ?? "パスワードを取り出せませんでした。");
                    Ui.Error(this, result.Message ?? "パスワードを取り出せませんでした。");
                    UpdateStatus();
                    return;
            }

            if (password is null)
            {
                return;
            }

            OpenSession(host, password, existing);
            host.LastConnected = DateTimeOffset.Now;
            _hosts.Upsert(host);
            RefreshList();
            UpdateStatus($"{host.Title} に接続しています…");
        }
        finally
        {
            password = null;
            _busy = false;
        }
    }

    private string? AskPassword(HostEntry host, out bool save)
    {
        using var form = new PasswordPromptForm(host.Title, host.UserName);
        var ok = form.ShowDialog(this) == DialogResult.OK;
        save = ok && form.SaveToVault;
        return ok ? form.Password : null;
    }

    private void OpenSession(HostEntry host, string password, RdpSessionControl? existing)
    {
        var options = host.EffectiveRdp(_settings.Current.DefaultRdp);

        RdpSessionControl session;
        SessionForm form;
        if (existing is { IsDisposed: false } && existing.FindForm() is SessionForm current)
        {
            session = existing;
            form = current;
        }
        else
        {
            form = _windows.GetOrCreatePrimary();
            session = _windows.NewSession(host, options);
            form.Adopt(session);
        }

        form.SelectSession(session);
        form.ShowAndActivate();

        try
        {
            session.Connect(host, password, options);
            form.RefreshSession(session, disconnected: false);
        }
        catch (Exception ex) when (RdpSessionControl.IsComFailure(ex))
        {
            Ui.Error(form, $"RDP コントロールを準備できませんでした。\n{ex.Message}");
        }
    }

    private void LogCredentialNotUsed(HostEntry host, string message)
    {
        var entry = ConnectionLogEntry.For(ConnectionEvents.CredentialNotUsed, host);
        entry.Message = message;
        _log.Write(entry);
    }

    /// <summary>前回閉じたときの位置と大きさに戻す。画面の外になるときは中央のまま。</summary>
    private void RestorePlacement()
    {
        var p = _settings.Current.MainWindow;
        if (p is null || p.Width < 200 || p.Height < 150)
        {
            return;
        }

        var bounds = new Rectangle(p.X, p.Y, p.Width, p.Height);
        var visible = Screen.AllScreens.Any(s => s.WorkingArea.IntersectsWith(new Rectangle(bounds.X, bounds.Y, bounds.Width, 40)));
        if (!visible)
        {
            return;
        }

        StartPosition = FormStartPosition.Manual;
        Bounds = bounds;
        if (p.Maximized)
        {
            WindowState = FormWindowState.Maximized;
        }
    }

    private void SavePlacement()
    {
        var bounds = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
        var settings = _settings.Current;
        settings.MainWindow = new WindowPlacement
        {
            X = bounds.X,
            Y = bounds.Y,
            Width = bounds.Width,
            Height = bounds.Height,
            Maximized = WindowState == FormWindowState.Maximized,
        };
        try
        {
            _settings.Save(settings);
        }
        catch (IOException)
        {
            // 位置を覚えられなくても終了は続ける
        }
    }

    private void OnSessionSwitch(object? sender, SessionSwitchEventArgs e)
    {
        if (e.Reason is SessionSwitchReason.SessionLock or SessionSwitchReason.ConsoleDisconnect or SessionSwitchReason.RemoteDisconnect)
        {
            _vault.ClearCache();
        }
    }
}
