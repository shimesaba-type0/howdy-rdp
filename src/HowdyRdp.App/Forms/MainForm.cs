using HowdyRdp.App.Rdp;
using HowdyRdp.Core.Credentials;
using HowdyRdp.Core.Models;
using HowdyRdp.Core.Storage;
using HowdyRdp.Core.Vault;
using Microsoft.Win32;

namespace HowdyRdp.App.Forms;

/// <summary>メイン画面 (ホスト一覧)。接続したセッションは別のウィンドウ (<see cref="SessionForm"/>) にタブで開く。</summary>
internal sealed class MainForm : Form
{
    private readonly HostRepository _hosts;
    private readonly SettingsRepository _settings;
    private readonly BuiltInVault _vault;
    private readonly CredentialSourceRegistry _sources;
    private readonly ConnectionLog _log;

    private readonly ListView _list = new()
    {
        Dock = DockStyle.Fill,
        View = View.Details,
        FullRowSelect = true,
        MultiSelect = false,
        HideSelection = false,
    };
    private readonly ToolStripTextBox _search = new() { Width = 200 };
    private readonly ToolStripStatusLabel _status = new() { Spring = true, TextAlign = ContentAlignment.MiddleLeft };
    private readonly SessionWindows _windows;
    private bool _busy;

    public MainForm(HostRepository hosts, SettingsRepository settings, BuiltInVault vault, CredentialSourceRegistry sources, ConnectionLog log)
    {
        _log = log;
        _hosts = hosts;
        _settings = settings;
        _vault = vault;
        _sources = sources;

        _windows = new SessionWindows((h, session) => ConnectAsync(h, session), message => UpdateStatus(message), log);

        Text = $"{Ui.AppName} {Ui.AppVersion} - ホスト一覧";
        Size = new Size(900, 520);
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.Dpi;
        RestorePlacement();

        BuildList();

        var statusStrip = new StatusStrip();
        statusStrip.Items.Add(_status);
        Controls.Add(statusStrip);

        RefreshList();
        UpdateStatus();

        // PC をロックしたら、Hello の省略に使っている鍵をメモリから消す
        SystemEvents.SessionSwitch += OnSessionSwitch;
    }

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
        SavePlacement();
        _windows.CloseAll();

        _vault.ClearCache();
        base.OnFormClosed(e);
    }

    private void BuildList()
    {
        _list.Columns.Add("名前", 200);
        _list.Columns.Add("ホスト", 240);
        _list.Columns.Add("ユーザー", 180);
        _list.Columns.Add("保管先", 110);
        _list.Columns.Add("最終接続", 140);
        _list.ItemActivate += async (_, _) => await ConnectSelectedAsync();
        _list.KeyDown += async (_, e) =>
        {
            if (e.KeyCode == Keys.Delete)
            {
                DeleteSelected();
            }
            else if (e.KeyCode == Keys.F2)
            {
                await EditSelectedAsync();
            }
        };

        // 右クリックでも接続・編集・削除できるように
        var menu = new ContextMenuStrip();
        menu.Items.Add(new ToolStripMenuItem("接続", null, async (_, _) => await ConnectSelectedAsync()) { Font = new Font(Font, FontStyle.Bold) });
        menu.Items.Add(new ToolStripMenuItem("編集…", null, async (_, _) => await EditSelectedAsync()) { ShortcutKeyDisplayString = "F2" });
        menu.Items.Add(new ToolStripMenuItem("削除", null, (_, _) => DeleteSelected()) { ShortcutKeyDisplayString = "Del" });
        menu.Opening += (_, e) => e.Cancel = SelectedHost() is null;
        _list.ContextMenuStrip = menu;

        var tools = new ToolStrip { GripStyle = ToolStripGripStyle.Hidden, Padding = new Padding(6, 4, 6, 4) };
        tools.Items.Add(new ToolStripButton("接続", null, async (_, _) => await ConnectSelectedAsync()) { Font = new Font(Font, FontStyle.Bold) });
        tools.Items.Add(new ToolStripButton("追加", null, async (_, _) => await AddHostAsync()));
        tools.Items.Add(new ToolStripButton("編集 (F2)", null, async (_, _) => await EditSelectedAsync()));
        tools.Items.Add(new ToolStripButton("削除", null, (_, _) => DeleteSelected()));
        tools.Items.Add(new ToolStripSeparator());
        tools.Items.Add(new ToolStripButton("設定", null, async (_, _) => await OpenSettingsAsync()));
        tools.Items.Add(new ToolStripLabel("検索") { Alignment = ToolStripItemAlignment.Right });
        _search.Alignment = ToolStripItemAlignment.Right;
        _search.TextChanged += (_, _) => RefreshList();
        tools.Items.Insert(tools.Items.Count - 1, _search);

        Controls.Add(_list);
        Controls.Add(tools);
    }

    private void RefreshList()
    {
        var selectedId = SelectedHost()?.Id;
        var query = _search.Text.Trim();
        _list.BeginUpdate();
        _list.Items.Clear();
        foreach (var host in _hosts.All.OrderBy(h => h.Title, StringComparer.CurrentCultureIgnoreCase))
        {
            if (query.Length > 0
                && !host.Title.Contains(query, StringComparison.CurrentCultureIgnoreCase)
                && !host.HostName.Contains(query, StringComparison.CurrentCultureIgnoreCase))
            {
                continue;
            }

            var item = new ListViewItem(host.Title) { Tag = host };
            item.SubItems.Add(host.Port == 3389 ? host.HostName : $"{host.HostName}:{host.Port}");
            item.SubItems.Add(host.UserName);
            item.SubItems.Add(CredentialSourceRegistry.DisplayNameOf(host.Source));
            item.SubItems.Add(host.LastConnected?.ToLocalTime().ToString("yyyy/MM/dd HH:mm") ?? "");
            item.Selected = host.Id == selectedId;
            _list.Items.Add(item);
        }

        if (_list.SelectedItems.Count == 0 && _list.Items.Count > 0)
        {
            _list.Items[0].Selected = true;
        }

        _list.EndUpdate();
    }

    private void UpdateStatus(string? message = null)
    {
        var minutes = _settings.Current.HelloSkipMinutes;
        var hello = minutes == 0 ? "本人確認: 接続のたびに" : $"本人確認: {minutes} 分は省略";
        var baseText = $"内蔵: Hello 鍵で暗号化 ({_vault.Count} 件)   {hello}";
        _status.Text = message is null ? baseText : $"{message}   |   {baseText}";
    }

    private HostEntry? SelectedHost() =>
        _list.SelectedItems.Count > 0 ? _list.SelectedItems[0].Tag as HostEntry : null;

    private async Task AddHostAsync()
    {
        using var form = new HostEditForm(null, hasStoredPassword: false, _settings.Current.DefaultRdp);
        if (form.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }

        _hosts.Upsert(form.Host);
        await SavePasswordIfGivenAsync(form.Host, form.NewPassword);
        RefreshList();
        UpdateStatus();
    }

    private async Task EditSelectedAsync()
    {
        var host = SelectedHost();
        if (host is null)
        {
            return;
        }

        using var form = new HostEditForm(host, _vault.HasPassword(host.Id), _settings.Current.DefaultRdp);
        if (form.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }

        var edited = form.Host;
        _hosts.Upsert(edited);
        if (edited.Source != CredentialSourceKind.BuiltIn && _vault.HasPassword(edited.Id))
        {
            // 保管先を内蔵から変えたら、内蔵の分は消す
            _vault.Remove(edited.Id);
        }

        await SavePasswordIfGivenAsync(edited, form.NewPassword);
        RefreshList();
        UpdateStatus();
    }

    private void DeleteSelected()
    {
        var host = SelectedHost();
        if (host is null || !Ui.Confirm(this, $"「{host.Title}」を削除しますか? 内蔵に保存したパスワードも消えます。", MessageBoxIcon.Warning))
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
        using var form = new SettingsForm(_settings.Current, _vault.Count, _log.DefaultDirectory);
        if (form.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }

        if (form.ResetRequested)
        {
            await ResetVaultAsync();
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

        _busy = true;
        host = _hosts.Find(host.Id) ?? host; // 編集したあとなら、新しいホスト名や設定で接続する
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
