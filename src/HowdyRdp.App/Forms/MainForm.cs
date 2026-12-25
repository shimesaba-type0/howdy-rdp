using HowdyRdp.App.KeePassXc;
using HowdyRdp.App.Rdp;
using HowdyRdp.Core.Commands;
using HowdyRdp.Core.Connecting;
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
internal sealed class MainForm : Form, IConnectPrompts
{
    private readonly HostRepository _hosts;
    private readonly SettingsRepository _settings;
    private readonly BuiltInVault _vault;
    private readonly ConnectionLog _log;
    private readonly IVaultKeyProvider _hostLockKeys;
    private readonly ConnectFlow _connect;
    private readonly HostEditor _editor;
    private readonly BackupFlow _backup;

    private readonly HostListBox _list = new() { Dock = DockStyle.Fill };
    private readonly HostDetailPanel _detail = new() { Dock = DockStyle.Right, Width = 360 };
    private readonly Splitter _splitter = new() { Dock = DockStyle.Right, Width = 5, BackColor = Color.FromArgb(0xE4, 0xE2, 0xDC) };
    private readonly Panel _listPanel = new() { Dock = DockStyle.Fill };
    private HostListHeader? _header;
    private readonly ToolStripMenuItem _moveMenu = new("グループへ移す");
    private readonly ToolStripTextBox _search = new();
    private readonly ToolStripStatusLabel _lockChip = Chip();
    private readonly ToolStripStatusLabel _helloChip = Chip();
    private readonly ToolStripStatusLabel _vaultChip = Chip();
    private readonly ToolStripStatusLabel _connectedChip = Chip();
    private readonly ToolStripStatusLabel _status = new() { Spring = true, TextAlign = ContentAlignment.MiddleRight };
    private readonly SessionWindows _windows;
    private readonly System.Windows.Forms.Timer _clock = new() { Interval = 30_000 };
    private readonly GlassToolStrip _tools = new() { GripStyle = ToolStripGripStyle.Hidden, Padding = new Padding(6, 4, 6, 4) };
    private readonly GlassStatusStrip _statusStrip = new() { SizingGrip = true };
    private readonly GlassBands _glass;
    private bool _ungroupedCollapsed;
    private bool _busy;

    /// <summary>コマンド入力欄。出していないときは null。</summary>
    private CommandBarForm? _commandBar;

    public MainForm(HostRepository hosts, SettingsRepository settings, BuiltInVault vault, CredentialSourceRegistry sources, ConnectionLog log, IVaultKeyProvider hostLockKeys)
    {
        _log = log;
        _hostLockKeys = hostLockKeys;
        _hosts = hosts;
        _settings = settings;
        _vault = vault;
        CredentialSourceKind DefaultSource() => _settings.Current.DefaultSource;
        _connect = new ConnectFlow(hosts, sources, vault, log, defaultSource: DefaultSource);
        _editor = new HostEditor(hosts, vault, log, DefaultSource);
        foreach (var keePassXc in sources.All.OfType<KeePassXcCredentialSource>())
        {
            keePassXc.Prompts = new KeePassXcPrompts(this);
        }

        _backup = new BackupFlow(hosts, vault, settings, log, Ui.BuildVersion);

        _windows = new SessionWindows((h, session) => ConnectAsync(h, session, app: null), (h, owner) => EditHostAsync(h, owner), message => UpdateStatus(message), log, LookOf);
        _windows.Tree = new SessionTreeSource
        {
            Build = collapsed => HostTree.Build(_hosts, collapsed),
            LineColorOf = h => _hosts.LineColorOf(h),
            ColorOfGroup = g => _hosts.ColorOfGroup(g),
            Connect = (h, app, appOnly) => ConnectAsync(h, existing: null, app, appOnly),
            ConnectAdmin = h => ConnectAsync(h, existing: null, admin: true),
            SetFavorite = SetFavorite,
            ShowSessions = () => OpenCommandBar(CommandEngine.ListSessions),
            Layout = () => _settings.Current.SessionTree,
            SaveLayout = layout =>
            {
                var current = _settings.Current;
                current.SessionTree = layout.Clone();
                try
                {
                    _settings.Save(current);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // 覚えられなくても、今のウィンドウではそのまま使える
                    UpdateStatus($"ツリーの開閉と幅を保存できませんでした: {ex.Message}");
                }
            },
        };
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
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.Dpi;
        RestorePlacement();

        BuildList();

        _statusStrip.Items.Add(_lockChip);
        _statusStrip.Items.Add(_helloChip);
        _statusStrip.Items.Add(_vaultChip);
        _statusStrip.Items.Add(_connectedChip);
        _statusStrip.Items.Add(_status);
        Controls.Add(_statusStrip);

        _glass = new GlassBands(this, _tools, _statusStrip, _search.TextBox) { Mode = _settings.Current.MainGlass };

        RefreshList();
        UpdateStatus();

        // 接続中の「何分」を進める
        _clock.Tick += (_, _) => _detail.RefreshTime();
        _clock.Start();
        DpiChanged += (_, _) => BeginInvoke(() =>
        {
            ScaleLimits();
            RefreshList();
        });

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

    /// <summary>大きさは、ウィンドウを出す画面の拡大率が分かってから決める (メインの画面とは違うことがある)。</summary>
    protected override void OnLoad(EventArgs e)
    {
        ScaleLimits();
        if (StartPosition != FormStartPosition.Manual)
        {
            // 前回の場所がない (初めて開いた) とき
            var area = Screen.FromControl(this).WorkingArea;
            Size = new Size(Math.Min(LogicalToDeviceUnits(1100), area.Width), Math.Min(LogicalToDeviceUnits(600), area.Height));
            Location = new Point(area.Left + ((area.Width - Width) / 2), area.Top + ((area.Height - Height) / 2));
        }

        _detail.Width = LogicalToDeviceUnits(_list.Columns.DetailWidth);
        _search.Width = LogicalToDeviceUnits(230);
        base.OnLoad(e);
    }

    private void ScaleLimits()
    {
        var area = Screen.FromControl(this).WorkingArea;
        MinimumSize = new Size(Math.Min(LogicalToDeviceUnits(720), area.Width), Math.Min(LogicalToDeviceUnits(400), area.Height));
        _detail.MinimumSize = new Size(LogicalToDeviceUnits(ListLayout.MinDetail), 0);
        _splitter.MinSize = LogicalToDeviceUnits(ListLayout.MinDetail);
        _splitter.MinExtra = LogicalToDeviceUnits(320);

        // 右下の、大きさを変えるつまみの分を空ける。つまみは拡大率で大きくなるが、空きは 14 px のままなので、知らせの文字 (_status) が重なって消えてしまう
        _statusStrip.Padding = new Padding(1, 0, LogicalToDeviceUnits(14), 0);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        RegisterCommandKey();
    }

    protected override void OnHandleDestroyed(EventArgs e)
    {
        GlobalHotKey.Unregister(Handle);
        base.OnHandleDestroyed(e);
    }

    protected override void WndProc(ref Message m)
    {
        if (GlobalHotKey.IsPressed(m))
        {
            ToggleCommandBar();
            return;
        }

        base.WndProc(ref m);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        // 聞くのは、使う人が閉じたときだけ。Windows の終了やサインアウト、タスク マネージャーからの終了では聞かない (聞くと、そこで止まる)
        var active = _windows.Sessions.Count(s => s.IsConnected);
        if (e.CloseReason == CloseReason.UserClosing && active > 0 && !Ui.Confirm(this, $"接続中のセッションが {active} 件あります。すべて切断して終了しますか?"))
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
        _glass.Dispose();
        SavePlacement();
        _windows.CloseAll();

        _vault.ClearCache();
        _hosts.Dispose();
        base.OnFormClosed(e);
    }

    private void BuildList()
    {
        // 列の幅と詳細の幅は、前回ドラッグで変えたもの (なければ既定)。詳細の幅は OnLoad で合わせる
        var layout = (_settings.Current.MainList ?? new ListLayout()).Clone().Normalize();
        _list.Columns = layout;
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
        _detail.AppClicked += async (_, app) =>
        {
            if (_detail.Detail is { } d)
            {
                await ConnectAsync(d.Host, existing: null, app);
            }
        };
        _detail.AppOnlyClicked += async (_, _) =>
        {
            if (_detail.Detail is { } d)
            {
                await ConnectAsync(d.Host, existing: null, appOnly: true);
            }
        };
        _detail.EditClicked += async (_, _) => await EditSelectedAsync();
        _detail.DeleteConfirmed += (_, _) => DeleteSelected(confirm: false);

        // 右クリックのメニュー。上はツリーと同じ (接続・切断・お気に入り など)、下は一覧だけの編集・グループへ移す・削除
        var menu = new ContextMenuStrip();
        var bold = new Font(Font, FontStyle.Bold);
        menu.Opening += (_, e) =>
        {
            var host = SelectedHost();
            e.Cancel = host is null;
            if (host is not null)
            {
                BuildHostMenu(menu, host, bold);
            }
        };
        _list.ContextMenuStrip = menu;

        var tools = _tools;
        tools.Items.Add(new ToolStripButton("＋ 追加", null, async (_, _) => await AddHostAsync()));
        tools.Items.Add(new ToolStripButton("編集 (F2)", null, async (_, _) => await EditSelectedAsync()));
        tools.Items.Add(new ToolStripButton("セッションのウィンドウ", null, (_, _) => OpenEmptySession())
        {
            ToolTipText = "接続せずに、セッションのウィンドウだけを開きます。左のツリーから接続できます。",
        });
        var command = new ToolStripButton("コマンド", null, (_, _) => OpenCommandBar(""));
        command.MouseEnter += (_, _) => command.ToolTipText = _settings.Current.CommandKeyInUse is { Length: > 0 } key
            ? $"接続や切断をキーボードで行う入力欄を出します ({key})。"
            : "接続や切断をキーボードで行う入力欄を出します。";
        tools.Items.Add(command);
        tools.Items.Add(new ToolStripSeparator());
        tools.Items.Add(new ToolStripButton("グループ…", null, async (_, _) => await OpenGroupsAsync()));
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

        // 接続中のウィンドウの左のツリーと、出していればコマンド入力欄も、ホスト・グループ・接続中に合わせる
        _windows.RefreshTrees();
        _commandBar?.Reload();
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
    private static bool HasTwin(HostEntry host, IReadOnlyList<HostEntry> all) => HostTree.HasTwin(host, all);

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
        var appSession = _windows.FindSession(host.Id, appOnly: true);
        var source = _hosts.SourceOf(host, _settings.Current.DefaultSource);
        var rdpSource = _hosts.RdpSourceOf(host);
        var rdp = rdpSource.OptionsOr(_settings.Current.DefaultRdp);
        _detail.ShowDetail(new HostDetail(
            host,
            _hosts.PathOf(group),
            _hosts.ColorOfGroup(group),
            _hosts.LineColorOf(host),
            _hosts.TagsOf(host),
            HasTwin(host, _hosts.All),
            session is { IsConnected: true } ? session.LoggedInAt ?? DateTimeOffset.Now : null,
            appSession is { IsConnected: true } ? appSession.LoggedInAt ?? DateTimeOffset.Now : null,
            source.Kind == CredentialSourceKind.BuiltIn ? "内蔵 (Windows Hello で保護)" : $"{CredentialSourceRegistry.DisplayNameOf(source.Kind)} ({source.Describe()})",
            $"{rdpSource.Describe()} ({rdp.DesktopWidth} × {rdp.DesktopHeight})"));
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

    /// <summary>右クリックのメニューを、選んだホストの今の状態で作り直す。</summary>
    private void BuildHostMenu(ContextMenuStrip menu, HostEntry host, Font bold)
    {
        // 前に作った項目を捨てる (「グループへ移す」だけは使い回す)
        var old = menu.Items.Cast<ToolStripItem>().ToList();
        menu.Items.Clear();
        foreach (var item in old.Where(i => !ReferenceEquals(i, _moveMenu)))
        {
            item.Dispose();
        }

        HostMenu.AddItems(
            menu.Items,
            host,
            _windows,
            bold,
            async (app, appOnly) => await ConnectAsync(host, existing: null, app, appOnly),
            async () => await ConnectAsync(host, existing: null, admin: true),
            favorite => SetFavorite(host, favorite),
            action => BeginInvoke(action));
        BuildMoveMenu(host);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(new ToolStripMenuItem("編集…", null, async (_, _) => await EditSelectedAsync()) { ShortcutKeyDisplayString = "F2" });
        menu.Items.Add(_moveMenu);
        menu.Items.Add(new ToolStripMenuItem("削除…", null, (_, _) => DeleteSelected(confirm: true)) { ShortcutKeyDisplayString = "Del" });
        HostMenu.AddSessionsItem(menu.Items, _windows, () => OpenCommandBar(CommandEngine.ListSessions));
    }

    /// <summary>お気に入りに入れる・外す。一覧の星と、接続中のウィンドウのツリーを合わせ直す。</summary>
    private void SetFavorite(HostEntry host, bool favorite)
    {
        try
        {
            if (!_hosts.SetFavorite(host.Id, favorite))
            {
                return;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            UpdateStatus($"お気に入りを保存できませんでした: {ex.Message}");
        }

        RefreshList();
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

    /// <summary>接続せずに、セッションのウィンドウだけを開く (全体の既定の画面の大きさで)。</summary>
    private void OpenEmptySession()
    {
        var rdp = _settings.Current.DefaultRdp;
        _windows.OpenEmpty(new Size(rdp.DesktopWidth, rdp.DesktopHeight));
    }

    private async Task OpenGroupsAsync()
    {
        using var form = new GroupsForm(_hosts, _settings.Current.DefaultRdp, _settings.Current.DefaultSource);
        form.ShowDialog(this);
        AfterGroupsChanged();
        if (form.ChoseKeePassXc)
        {
            await AdviseLockAsync();
        }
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
        var hello = _settings.Current.DefaultSource == CredentialSourceKind.KeePassXc ? "本人確認: KeePassXC"
            : minutes == 0 ? "本人確認: 接続のたびに" : $"本人確認: {minutes} 分は省略";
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
            _status.Text = message.Replace("&", "&&"); // ステータス バーは & を下線の印にするので、ホスト名の & を残す
        }
    }

    private HostEntry? SelectedHost() => _list.SelectedHost;

    /// <summary>新しいホストを入れるグループ (選んでいるホストか見出しのグループ)。</summary>
    private Guid? SelectedGroupId() => SelectedHost()?.GroupId ?? _list.SelectedGroupRow?.Group?.Id;

    private async Task AddHostAsync()
    {
        using var form = new HostEditForm(null, hasStoredPassword: false, _settings.Current.DefaultRdp, _hosts, SelectedGroupId(), _settings.Current.DefaultSource);
        if (form.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }

        UseWaitCursor = true;
        try
        {
            ShowSaveResult(await _editor.AddAsync(form.Host, form.NewPassword, ConfirmFirstKeyWithoutWaitCursor));
        }
        finally
        {
            UseWaitCursor = false;
        }

        RefreshList(form.Host.Id);
        UpdateStatus();
        if (form.Host.OwnSource == CredentialSourceKind.KeePassXc)
        {
            await AdviseLockAsync();
        }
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
        host = _editor.Current(host);
        var before = host.OwnSource;
        using var form = new HostEditForm(host, _editor.HasPassword(host.Id), _settings.Current.DefaultRdp, _hosts, defaultSource: _settings.Current.DefaultSource);
        if (form.ShowDialog(owner) != DialogResult.OK)
        {
            return false;
        }

        // ログオンに失敗したセッションの画面から開いたときは、入れ直したことをログに書く
        UseWaitCursor = true;
        try
        {
            ShowSaveResult(await _editor.ApplyEditAsync(form.Host, form.NewPassword, fromFailedSession: !ReferenceEquals(owner, this), ConfirmFirstKeyWithoutWaitCursor));
        }
        finally
        {
            UseWaitCursor = false;
        }

        RefreshList();
        _windows.RefreshAppearance();
        UpdateStatus();
        if (form.Host.OwnSource == CredentialSourceKind.KeePassXc && before != CredentialSourceKind.KeePassXc)
        {
            await AdviseLockAsync();
        }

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

        _editor.Delete(host.Id);
        RefreshList();
        UpdateStatus();
    }

    private async Task OpenSettingsAsync()
    {
        // 設定の画面でショートカットを押して選べるように、開いている間は外しておく
        GlobalHotKey.Unregister(Handle);
        using var form = new SettingsForm(_settings.Current, _vault.Count, _log.DefaultDirectory, _hosts.Lock, key => GlobalHotKey.CanRegister(Handle, key));
        if (form.ShowDialog(this) != DialogResult.OK)
        {
            RegisterCommandKey();
            return;
        }

        var settings = _settings.Current;
        settings.CommandKeyInUse = form.CommandKey;
        settings.HelloSkipMinutes = form.HelloSkipMinutes;
        settings.DefaultRdp = form.DefaultRdp;
        var choseKeePassXc = form.DefaultSource == CredentialSourceKind.KeePassXc && settings.DefaultSource != form.DefaultSource;
        settings.DefaultSource = form.DefaultSource;
        settings.Log = form.Log;
        settings.MainGlass = form.MainGlass;
        try
        {
            _settings.Save(settings);
        }
        finally
        {
            RegisterCommandKey();
        }

        // 詳細の「接続の設定」は全体の既定値を使っていることがあるので、出し直す
        ShowSelectedDetail();
        _glass.Mode = _settings.Current.MainGlass;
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
        else if (choseKeePassXc)
        {
            await AdviseLockAsync();
        }
    }

    /// <summary>
    /// KeePassXC を選んだとき、起動時のロックがオフなら、オンにするのをすすめる (1 回だけ。しなくても使える)。
    /// </summary>
    private async Task AdviseLockAsync()
    {
        var settings = _settings.Current;
        if (settings.KeePassXcLockAdvised || _hosts.Lock != HostListLockKind.None)
        {
            return;
        }

        settings.KeePassXcLockAdvised = true;
        _settings.Save(settings);
        if (MessageBox.Show(
            this,
            "KeePassXC を使うなら、起動時のロックをオンにするのがおすすめです。\n\n" +
            "KeePassXC につなぐための鍵を、この PC に暗号化して保存します。ただ、あなたの Windows のユーザーで動くほかのプログラムからは守れません。\n" +
            "起動時のロックをオンにすると、この鍵もホスト一覧と一緒に暗号化します。\n\n" +
            "オフのままでも KeePassXC は使えます。今、起動時のロックを設定しますか?",
            Ui.AppName,
            MessageBoxButtons.YesNo,
            MessageBoxIcon.Information) == DialogResult.Yes)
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

    /// <summary>保存中は待ちのカーソルを出すが、はじめての鍵の説明を読むあいだは戻しておく。</summary>
    private bool ConfirmFirstKeyWithoutWaitCursor()
    {
        UseWaitCursor = false;
        try
        {
            return ConfirmFirstKey();
        }
        finally
        {
            UseWaitCursor = true;
        }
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
        var savedPasswords = _backup.SavedPasswordCount;
        using var form = new ExportForm(_hosts.All.Count, _hosts.Groups.Count, savedPasswords);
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

        var choices = new ExportChoices(form.Kind, form.Protection, form.IncludePasswords, form.Passphrase);
        if (choices.PutsPlainPasswords && !Ui.Confirm(
                this,
                $"パスワード ({savedPasswords} 件) の中身を、パスフレーズで暗号化したファイルに入れます。\n\n" +
                "・このファイルとパスフレーズがあれば、どの PC でも全部のパスワードを取り出せます。\n" +
                "・ファイルとパスフレーズは別々の場所に保管してください。\n" +
                "・取り出すために、このあと Windows Hello の確認が出ます。\n\n続けますか?",
                MessageBoxIcon.Warning))
        {
            return;
        }

        ExportOutcome outcome;
        UseWaitCursor = true;
        try
        {
            outcome = await _backup.ExportAsync(save.FileName, choices);
        }
        finally
        {
            UseWaitCursor = false;
        }

        if (outcome.ErrorText is { } error)
        {
            Ui.Error(this, error);
            return;
        }

        UpdateStatus(outcome.StatusText);
        if (outcome.Status == BackupStatus.Done)
        {
            Ui.Info(this, $"{outcome.StatusText}\n{save.FileName}");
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

        BackupOpenOutcome opened;
        UseWaitCursor = true;
        try
        {
            opened = await _backup.OpenAsync(open.FileName, () =>
            {
                // パスフレーズを入れるあいだは、待ちのカーソルを戻しておく
                UseWaitCursor = false;
                var pass = Ui.Prompt(this, "バックアップから戻す", "このファイルのパスフレーズ", secret: true);
                UseWaitCursor = true;
                return pass;
            });
        }
        finally
        {
            UseWaitCursor = false;
        }

        if (opened.ErrorText is { } error)
        {
            Ui.Error(this, error);
            return;
        }

        if (opened.Document is not { } doc)
        {
            UpdateStatus(opened.StatusText);
            return;
        }

        var settingsNotes = _backup.SettingsNotes(doc);
        using var form = new ImportForm(_backup.Preview(doc), doc.ExportedAt, doc.PasswordsForPassphrase is { Count: > 0 }, settingsNotes);
        if (form.ShowDialog(this) != DialogResult.OK)
        {
            BackupFlow.Discard(doc);
            return;
        }

        string message;
        UseWaitCursor = true;
        try
        {
            message = await _backup.ApplyAsync(doc, new ImportChoices(form.RestoreHosts, form.Mode, form.RestoreSettings, form.RestorePasswords));
        }
        finally
        {
            UseWaitCursor = false;
        }

        RefreshList();
        _windows.RefreshAppearance();
        _glass.Mode = _settings.Current.MainGlass;
        UpdateStatus();
        RegisterCommandKey();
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

    /// <summary>
    /// パスワードを取り出して接続する。existing を渡すと、そのタブで再接続する。流れそのものは <see cref="ConnectFlow"/>。
    /// app を渡すと、アプリだけ接続でそのアプリを開く (アプリだけ接続のタブがつながっていれば、そこで開くだけ)。
    /// appOnly だけなら、アプリを選ばずにアプリだけ接続でつなぐ (接続先で開いたままのアプリの窓が戻る)。
    /// admin なら、管理用セッションでつなぐ (デスクトップの接続だけ)。
    /// </summary>
    /// <returns>接続を始めたか、つながっているタブに切り替えたら true。途中でやめたら false。</returns>
    private async Task<bool> ConnectAsync(HostEntry host, RdpSessionControl? existing, RemoteAppEntry? app = null, bool appOnly = false, bool admin = false)
    {
        if (_busy)
        {
            return false;
        }

        appOnly = appOnly || app is not null || existing is { IsAppOnly: true };
        admin = admin || existing is { IsAdmin: true }; // タブの「再接続」は、前と同じ形でつなぐ
        host = _connect.Current(host); // 編集したあとなら、新しいホスト名や設定で接続する

        // このホストのタブがあれば、もう 1 本はつながない。接続中ならそのタブへ切り替え、切断したまま開いているならそのタブでつなぎ直す。
        // アプリだけ接続がつながっていれば、パスワードは要らないので、そのままアプリを開く
        if (existing is null && _windows.FindSession(host.Id, appOnly) is { } open)
        {
            if (open.IsActive)
            {
                if (app is not null)
                {
                    open.OpenApp(app);
                    UpdateStatus($"{host.Title}: {app.Title} を開いています…");
                    return true;
                }

                _windows.Activate(open);
                if (admin && !open.IsAdmin)
                {
                    UpdateStatus($"{host.Title} はふつうの接続で接続中です。管理用セッションでつなぐには、切断してからもう一度選んでください。");
                    return true;
                }

                UpdateStatus($"{host.Title} は接続中です。そのタブに切り替えました (もう 1 本はつなぎません)。");
                return true;
            }

            existing = open;
        }

        // デスクトップとアプリだけ接続を同じホストに同時につなぐと、Windows 11 では先の接続が切れる (1 人 1 セッション)
        if (_windows.FindSession(host.Id, !appOnly) is { IsActive: true } && !Ui.Confirm(this, appOnly
            ? $"{host.Title} はデスクトップで接続中です。\nWindows 11 は同じユーザーで 1 つしか接続できないので、アプリだけ接続を始めると、デスクトップの接続が切れることがあります。続けますか?"
            : $"{host.Title} はアプリだけで接続中です。\nWindows 11 は同じユーザーで 1 つしか接続できないので、デスクトップで接続すると、アプリだけ接続が切れることがあります。続けますか?"))
        {
            return false;
        }

        _busy = true;
        ConnectPreparation? prep = null;
        try
        {
            UpdateStatus($"{host.Title}: パスワードを取り出しています…");
            prep = await _connect.PrepareAsync(host, this);
            if (IsDisposed)
            {
                return false; // Windows Hello を待つ間に終了した
            }

            ShowSaveResult(prep.Save);

            if (prep.Status == ConnectPreparationStatus.Failed)
            {
                Ui.Error(this, prep.Message!);
            }

            if (!prep.IsReady)
            {
                UpdateStatus(prep.StatusText);
                return false;
            }

            OpenSession(prep.SessionHost, prep.Password!, prep.LogonUserName, existing, appOnly, app, admin);
            _connect.MarkConnecting(prep.Host);
            RefreshList();
            UpdateStatus(admin ? $"{prep.Host.Title} の管理用セッションに接続しています…"
                : app is null ? $"{prep.Host.Title} に接続しています…"
                : $"{prep.Host.Title} に接続して、{app.Title} を開きます…");
            return true;
        }
        finally
        {
            prep?.ForgetPassword();
            _busy = false;
        }
    }

    /// <summary>コマンド入力欄のショートカットを、今の設定で登録する。ほかのアプリが使っていたら知らせる。</summary>
    private void RegisterCommandKey()
    {
        if (!HotKey.TryParse(_settings.Current.CommandKeyInUse, out var key))
        {
            GlobalHotKey.Unregister(Handle);
        }
        else if (!GlobalHotKey.Register(Handle, key))
        {
            UpdateStatus($"ショートカット {key} はほかのアプリが使っています。設定の「コマンド」で選び直してください。");
        }
    }

    /// <summary>ショートカットを押すたびに、コマンド入力欄を出す・閉じる。</summary>
    private void ToggleCommandBar()
    {
        if (_commandBar is { IsDisposed: false } bar)
        {
            bar.Cancel();
        }
        else
        {
            OpenCommandBar("");
        }
    }

    /// <summary>コマンド入力欄を出す。text は最初に入れておく文字 (「セッション一覧」のボタンなら list session)。</summary>
    private void OpenCommandBar(string text)
    {
        // 確かめの画面や設定を開いている間は出さない (開いている画面の下で状態を変えないため)
        if (!ForegroundWindow.CanUse(this))
        {
            return;
        }

        _commandBar?.Close();
        var bar = new CommandBarForm(
            new CommandBarSource
            {
                Context = CommandContextNow,
                LineColorOf = h => _hosts.LineColorOf(h),
                Run = RunCommand,
                ShowHostMenu = ShowCommandHostMenu,
            },
            text);
        bar.FormClosed += (_, _) =>
        {
            if (ReferenceEquals(_commandBar, bar))
            {
                _commandBar = null;
            }
        };
        _commandBar = bar;
        bar.Show();
        bar.Activate();
    }

    private CommandContext CommandContextNow() => new(
        _hosts.All
            .OrderBy(h => h.Title, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(h => h.UserName, StringComparer.CurrentCultureIgnoreCase)
            .Select(h => new CommandHost(h, _hosts.GroupOf(h) is { } group ? _hosts.PathOf(group) : null))
            .ToList(),
        _windows.Sessions
            .Where(s => !s.IsDisposed)
            .Select(s => new CommandSession(new CommandTarget(s.Host.Id, s.IsAppOnly), s.Host, s.IsActive, s.IsConnected, _windows.IsDetached(s), SessionWindows.CanDetach(s), s.LoggedInAt, s.IsAdmin))
            .ToList(),
        _settings.Current.HelloSkipMinutes);

    /// <summary>コマンド入力欄で決めたことを実行する。今はできないなら、そのわけを返す。</summary>
    private string? RunCommand(CommandAction action)
    {
        if (action.Kind == CommandKind.Connect)
        {
            if (_busy)
            {
                return "ほかの接続の確認が終わってから、もう一度押してください。";
            }

            // Windows Hello の画面が後ろに隠れないよう、入力欄を閉じる前にこのアプリのウィンドウを前に出しておく
            BringForward();
            BeginInvoke(async () => await ConnectInOrderAsync(action.Targets, action.Admin));
            return null;
        }

        foreach (var target in action.Targets)
        {
            // 入力欄を出している間に閉じていることがあるので、ここで探し直す
            if (_windows.FindSession(target.HostId, target.AppOnly) is not { } session)
            {
                continue;
            }

            switch (action.Kind)
            {
                case CommandKind.Switch:
                    _windows.Activate(session);
                    break;
                case CommandKind.Disconnect:
                    _windows.Close(session, ask: false);
                    break;
                case CommandKind.SignOut:
                    session.SignOut(ask: false);
                    break;
                case CommandKind.PopOut when SessionWindows.CanDetach(session):
                    _windows.Detach(session);
                    break;
                case CommandKind.PopIn:
                    _windows.MoveToPrimary(session);
                    break;
            }
        }

        return null;
    }

    /// <summary>1 台ずつ順番に接続する。Windows Hello などを途中でやめたら、残りはつながない。</summary>
    private async Task ConnectInOrderAsync(IReadOnlyList<CommandTarget> targets, bool admin)
    {
        for (var i = 0; i < targets.Count; i++)
        {
            if (_hosts.Find(targets[i].HostId) is not { } host)
            {
                continue;
            }

            if (!await ConnectAsync(host, existing: null, admin: admin))
            {
                if (i < targets.Count - 1)
                {
                    UpdateStatus($"{host.Title} でやめたので、残りの {targets.Count - 1 - i} 台はつないでいません。");
                }

                return;
            }
        }
    }

    /// <summary>接続するタブが入るウィンドウ (なければホスト一覧) を前に出す。</summary>
    private void BringForward()
    {
        if (_windows.Primary is { } primary)
        {
            primary.ShowAndActivate();
            return;
        }

        if (WindowState == FormWindowState.Minimized)
        {
            WindowState = FormWindowState.Normal;
        }

        Activate();
    }

    /// <summary>コマンド入力欄の行を右クリックしたときのメニュー (ツリーと同じ)。</summary>
    private void ShowCommandHostMenu(HostEntry host, Point screen)
    {
        // もう一覧から消したホスト (つないだまま消した) には、接続やお気に入りを出さない
        if (_hosts.Find(host.Id) is null)
        {
            return;
        }

        var menu = new ContextMenuStrip();
        var bold = new Font(menu.Font, FontStyle.Bold);
        menu.Closed += (_, _) => BeginInvoke(menu.Dispose);
        menu.Disposed += (_, _) => bold.Dispose();
        HostMenu.AddItems(
            menu.Items,
            host,
            _windows,
            bold,
            async (app, appOnly) =>
            {
                BringForward();
                await ConnectAsync(host, existing: null, app, appOnly);
            },
            async () =>
            {
                BringForward();
                await ConnectAsync(host, existing: null, admin: true);
            },
            favorite => SetFavorite(host, favorite),
            action => BeginInvoke(action));
        menu.Show(screen);
    }

    PasswordAnswer? IConnectPrompts.AskPassword(HostEntry host)
    {
        using var form = new PasswordPromptForm(host.Title, host.UserName);
        return form.ShowDialog(this) == DialogResult.OK ? new PasswordAnswer(form.Password, form.SaveToVault) : null;
    }

    bool IConnectPrompts.ConfirmFirstKey() => ConfirmFirstKey();

    /// <summary>内蔵への保存の結果を、下の帯かエラーの画面に出す。</summary>
    private void ShowSaveResult(VaultSaveResult? save)
    {
        if (save?.ErrorText is { } error)
        {
            Ui.Error(this, error);
        }
        else if (save?.StatusText is { } text)
        {
            UpdateStatus(text);
        }
    }

    private void OpenSession(HostEntry host, string password, string? logonUserName, RdpSessionControl? existing, bool appOnly, RemoteAppEntry? app, bool admin)
    {
        var options = _hosts.EffectiveRdpOf(host, _settings.Current.DefaultRdp);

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
            session = _windows.NewSession(host, options, appOnly);
            form.Adopt(session);
        }

        form.SelectSession(session);
        form.ShowAndActivate();

        try
        {
            session.Connect(host, password, options, admin, logonUserName);
            if (app is not null)
            {
                // つながってから開く (接続先に届くまでは待たせておく)
                session.OpenApp(app);
            }
            else if (session.IsAppOnly)
            {
                // アプリを選ばずにつないだ (再接続も)。開いたままのアプリの窓を戻す
                session.ResumeApps();
            }

            form.RefreshSession(session, disconnected: false);
        }
        catch (Exception ex) when (RdpSessionControl.IsComFailure(ex))
        {
            Ui.Error(form, $"RDP コントロールを準備できませんでした。\n{ex.Message}");
        }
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
