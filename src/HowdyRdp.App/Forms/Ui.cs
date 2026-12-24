namespace HowdyRdp.App.Forms;

/// <summary>画面づくりの小さな共通部品。</summary>
internal static class Ui
{
    public const string AppName = "howdy-rdp";

    /// <summary>画面に出すバージョン (開発中は 1.1.0-dev.90、リリースでは 1.1.0 や 1.1.0-rc.1)。</summary>
    public static string AppVersion { get; } = ReadVersion();

    /// <summary>どのコミットのビルドか追えるバージョン (1.1.0-dev.90+コミット)。接続ログに書く。</summary>
    public static string BuildVersion { get; } = typeof(Ui).Assembly
        .GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false)
        .OfType<System.Reflection.AssemblyInformationalVersionAttribute>()
        .FirstOrDefault()?.InformationalVersion ?? AppVersion;

    /// <summary>
    /// アプリのアイコン (重なった窓と指紋)。タイトル バーとタスク バーに出す。
    /// 16〜256px の絵が入っていて、Windows が大きさに合う絵を選ぶ。
    /// </summary>
    public static Icon? AppIcon { get; } = LoadAppIcon();

    private static Icon? LoadAppIcon()
    {
        using var stream = typeof(Ui).Assembly.GetManifestResourceStream("HowdyRdp.App.app.ico");
        return stream is null ? null : new Icon(stream);
    }

    /// <summary>画面にアプリのアイコンを付ける (読めなければ Windows の既定のまま)。</summary>
    public static void SetAppIcon(Form form)
    {
        if (AppIcon is { } icon)
        {
            form.Icon = icon;
        }
    }

    private static string ReadVersion()
    {
        var info = typeof(Ui).Assembly
            .GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false)
            .OfType<System.Reflection.AssemblyInformationalVersionAttribute>()
            .FirstOrDefault()?.InformationalVersion ?? "0.0.0";
        var plus = info.IndexOf('+');
        if (plus < 0)
        {
            return info;
        }

        // コミットはタイトルに出さない (exe のプロパティと接続ログには残る)
        return info[..plus];
    }

    // 説明の文は & をそのまま出す (WinForms のラベルは & を「次の文字に下線」の印として消してしまう)
    public static Label Caption(string text) => new()
    {
        Text = text,
        UseMnemonic = false,
        AutoSize = true,
        ForeColor = SystemColors.GrayText,
        Margin = new Padding(0, 8, 0, 2),
    };

    public static Label Note(string text, int width = 360) => new()
    {
        Text = text,
        UseMnemonic = false,
        AutoSize = true,
        MaximumSize = new Size(width, 0),
        ForeColor = SystemColors.GrayText,
        Margin = new Padding(0, 4, 0, 4),
    };

    public static void Error(IWin32Window? owner, string message) =>
        MessageBox.Show(owner, message, AppName, MessageBoxButtons.OK, MessageBoxIcon.Error);

    public static void Info(IWin32Window? owner, string message) =>
        MessageBox.Show(owner, message, AppName, MessageBoxButtons.OK, MessageBoxIcon.Information);

    public static bool Confirm(IWin32Window? owner, string message, MessageBoxIcon icon = MessageBoxIcon.Question) =>
        MessageBox.Show(owner, message, AppName, MessageBoxButtons.OKCancel, icon, MessageBoxDefaultButton.Button2) == DialogResult.OK;

    /// <summary>OK / キャンセルのボタン列を作り、フォームの既定ボタンにする。</summary>
    public static FlowLayoutPanel DialogButtons(Form form, string okText = "保存")
    {
        var ok = new Button { Text = okText, DialogResult = DialogResult.OK, AutoSize = true, MinimumSize = new Size(88, 0) };
        var cancel = new Button { Text = "キャンセル", DialogResult = DialogResult.Cancel, AutoSize = true, MinimumSize = new Size(88, 0) };
        form.AcceptButton = ok;
        form.CancelButton = cancel;
        var panel = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.RightToLeft,
            Dock = DockStyle.Bottom,
            AutoSize = true,
            Padding = new Padding(8),
        };
        panel.Controls.Add(ok);
        panel.Controls.Add(cancel);
        return panel;
    }

    public static void SetupDialog(Form form, string title)
    {
        form.Text = title;
        SetAppIcon(form);
        form.FormBorderStyle = FormBorderStyle.FixedDialog;
        form.MaximizeBox = false;
        form.MinimizeBox = false;
        form.ShowInTaskbar = false;
        form.StartPosition = FormStartPosition.CenterParent;
        form.AutoSize = true;
        form.AutoSizeMode = AutoSizeMode.GrowAndShrink;
        ScaleAndFitOnLoad(form);
    }

    /// <summary>
    /// 開くときに、画面 (フォーム) を画面の拡大率に合わせて広げ、タスク バーを除いた範囲に収める。コンストラクターの初めに呼ぶ。
    /// 部品の大きさや表の列の幅は 100% (96 DPI) のときの値で書いてあり、文字だけが拡大率で大きくなるので、
    /// ここで合わせないと、文字が欄から切れたり、下の「保存」がタスク バーに隠れて押せなくなったりする。
    /// </summary>
    public static void ScaleAndFitOnLoad(Form form)
    {
        // 出す画面が決まる前に WinForms に広げさせない (メインの画面と拡大率が違うと、2 回広げたり、広げなかったりする)
        form.AutoScaleMode = AutoScaleMode.None;
        form.Load += (_, _) =>
        {
            ScaleToDisplay(form);
            FitToScreen(form);
        };
        form.DpiChanged += (_, e) =>
        {
            // 拡大率の違う画面に動かした。部品は WinForms が合わせるが、表の列は合わせない
            var columns = ColumnsIn(form).Select(c => (Column: c, c.Width)).ToList();
            form.BeginInvoke(() =>
            {
                columns.ForEach(c => c.Column.Width = c.Width * e.DeviceDpiNew / e.DeviceDpiOld);
                LimitToScreen(form);
                form.Location = Inside(Screen.FromControl(form).WorkingArea, form.Size, form.Location);
            });
        };
    }

    private static void ScaleToDisplay(Form form)
    {
        form.AutoScaleMode = AutoScaleMode.Dpi;
        form.AutoScaleDimensions = new SizeF(96, 96);
        form.PerformAutoScale();
        foreach (var column in ColumnsIn(form))
        {
            column.Width = form.LogicalToDeviceUnits(column.Width);
        }
    }

    /// <summary>今出ている画面の、タスク バーを除いた大きさより大きくしない。</summary>
    private static void LimitToScreen(Form form)
    {
        var area = Screen.FromControl(form).WorkingArea;
        if (form.FormBorderStyle != FormBorderStyle.FixedDialog)
        {
            if (form.WindowState == FormWindowState.Normal)
            {
                form.Size = new Size(Math.Min(form.Width, area.Width), Math.Min(form.Height, area.Height));
            }

            return;
        }

        form.MaximumSize = Size.Empty; // 前の画面の上限を外してから、要る高さを聞く
        if (form.AutoSize && form.PreferredSize.Height > area.Height)
        {
            ScrollContent(form);
        }

        form.MaximumSize = area.Size;
    }

    private static void FitToScreen(Form form)
    {
        LimitToScreen(form);
        var area = Screen.FromControl(form).WorkingArea;

        // 大きさが変わったので、置き直す (開いたウィンドウの真ん中。なければ画面の真ん中)
        var around = form.Owner is { WindowState: not FormWindowState.Minimized } owner ? owner.Bounds : area;
        form.Location = Inside(area, form.Size, new Point(around.Left + ((around.Width - form.Width) / 2), around.Top + ((around.Height - form.Height) / 2)));
        if (form.AutoSize)
        {
            // 開いたあとに行が増えて (入力の誤りの説明など) 高くなっても、下がはみ出したり、切れたりしないように
            form.SizeChanged += (_, _) =>
            {
                var now = Screen.FromControl(form).WorkingArea;
                if (form.Height >= Math.Min(now.Height, form.MaximumSize.Height))
                {
                    ScrollContent(form);
                }

                form.Location = Inside(now, form.Size, form.Location);
            };
        }
    }

    /// <summary>入りきらないとき。下のボタンは出したまま、上の中身だけをスクロールできるようにする。</summary>
    private static void ScrollContent(Form form)
    {
        foreach (var stack in form.Controls.OfType<TableLayoutPanel>().Where(p => p.Dock == DockStyle.Fill && !p.AutoScroll))
        {
            stack.Padding = stack.Padding with { Right = stack.Padding.Right + SystemInformation.GetVerticalScrollBarWidthForDpi(form.DeviceDpi) };
            stack.AutoScroll = true;
        }
    }

    private static Point Inside(Rectangle area, Size size, Point at) => new(
        Math.Max(area.Left, Math.Min(at.X, area.Right - size.Width)),
        Math.Max(area.Top, Math.Min(at.Y, area.Bottom - size.Height)));

    private static IEnumerable<ColumnHeader> ColumnsIn(Control root) =>
        root.Controls.Cast<Control>().SelectMany(c => c is ListView list ? list.Columns.Cast<ColumnHeader>() : ColumnsIn(c));

    /// <summary>"#RRGGBB" を Color に。形が正しくなければ null。</summary>
    public static Color? ToColor(string? hex) =>
        HowdyRdp.Core.Models.HostColors.ToRgb(hex) is { } c ? Color.FromArgb(c.R, c.G, c.B) : null;

    public static string ToHex(Color color) => HowdyRdp.Core.Models.HostColors.FromRgb(color.R, color.G, color.B);

    /// <summary>色の上に載せる文字の色 (白か、少しやわらかい黒)。</summary>
    public static Color TextOn(string? hex) =>
        HowdyRdp.Core.Models.HostColors.PrefersWhiteText(hex) ? Color.White : ToColor(HowdyRdp.Core.Models.HostColors.DarkText)!.Value;

    /// <summary>色見本の四角。色がなければ枠だけ。</summary>
    public static Bitmap Swatch(string? hex, int size)
    {
        var bmp = new Bitmap(size, size);
        using var g = Graphics.FromImage(bmp);
        g.Clear(Color.Transparent);
        var rect = new Rectangle(1, 1, size - 3, size - 3);
        if (ToColor(hex) is { } color)
        {
            using var brush = new SolidBrush(color);
            g.FillRectangle(brush, rect);
            using var pen = new Pen(Color.FromArgb(80, 0, 0, 0));
            g.DrawRectangle(pen, rect);
        }

        return bmp;
    }

    /// <summary>
    /// グループとホストの色見本。両方あって違えば左半分がグループ、右半分がホスト。片方だけならその色。
    /// </summary>
    public static Bitmap Swatch(string? groupHex, string? hostHex, int size)
    {
        if (ToColor(groupHex) is not { } group || ToColor(hostHex) is not { } host || groupHex == hostHex)
        {
            return Swatch(hostHex ?? groupHex, size);
        }

        var bmp = new Bitmap(size, size);
        using var g = Graphics.FromImage(bmp);
        g.Clear(Color.Transparent);
        var rect = new Rectangle(1, 1, size - 3, size - 3);
        var half = rect.Width / 2;
        using (var brush = new SolidBrush(group))
        {
            g.FillRectangle(brush, rect.X, rect.Y, half, rect.Height);
        }

        using (var brush = new SolidBrush(host))
        {
            g.FillRectangle(brush, rect.X + half, rect.Y, rect.Width - half, rect.Height);
        }

        using var pen = new Pen(Color.FromArgb(80, 0, 0, 0));
        g.DrawRectangle(pen, rect);
        g.DrawLine(pen, rect.X + half, rect.Y, rect.X + half, rect.Bottom);
        return bmp;
    }

    /// <summary>1 行の文字を入れてもらう小さなダイアログ。キャンセルなら null。</summary>
    public static string? Prompt(IWin32Window owner, string title, string caption, string initial = "", bool secret = false)
    {
        using var form = new Form();
        SetupDialog(form, title);
        var box = new TextBox { Width = 300, Text = initial, UseSystemPasswordChar = secret };
        var stack = Stack();
        stack.Controls.Add(Caption(caption));
        stack.Controls.Add(box);
        form.Controls.Add(stack);
        form.Controls.Add(DialogButtons(form, "OK"));
        form.Shown += (_, _) => box.SelectAll();
        if (form.ShowDialog(owner) != DialogResult.OK)
        {
            return null;
        }

        // パスフレーズは前後の空白も含めてそのまま
        var text = secret ? box.Text : box.Text.Trim();
        return text.Length > 0 ? text : null;
    }

    /// <summary>設定画面のタブ 1 枚。中身は上から順に並べ、はみ出したらスクロールする。</summary>
    public static TabPage Page(string title, params Control[] controls)
    {
        var page = new TabPage(title) { UseVisualStyleBackColor = true };
        var stack = Stack();
        stack.AutoScroll = true;
        foreach (var control in controls)
        {
            stack.Controls.Add(control);
        }

        page.Controls.Add(stack);
        return page;
    }

    private static System.Windows.Forms.Timer? _clipboardTimer;

    /// <summary>
    /// パスフレーズなどの秘密をクリップボードに入れる。Windows のクリップボード履歴とクラウドの同期には載せず、
    /// 1 分たってもそのまま残っていれば消す。
    /// </summary>
    public static void CopySecret(string text, int clearAfterSeconds = 60)
    {
        if (text.Length == 0)
        {
            return;
        }

        var data = new DataObject();
        data.SetText(text);
        data.SetData("ExcludeClipboardContentFromMonitorProcessing", new MemoryStream(new byte[4]));
        data.SetData("CanIncludeInClipboardHistory", new MemoryStream(BitConverter.GetBytes(0)));
        data.SetData("CanUploadToCloudClipboard", new MemoryStream(BitConverter.GetBytes(0)));
        try
        {
            Clipboard.SetDataObject(data, copy: true, retryTimes: 5, retryDelay: 100);
        }
        catch (System.Runtime.InteropServices.ExternalException)
        {
            Error(null, "クリップボードに入れられませんでした。もう一度試してください。");
            return;
        }

        _clipboardTimer?.Dispose();
        _clipboardTimer = new System.Windows.Forms.Timer { Interval = clearAfterSeconds * 1000 };
        _clipboardTimer.Tick += (_, _) =>
        {
            _clipboardTimer?.Dispose();
            _clipboardTimer = null;
            try
            {
                if (Clipboard.ContainsText() && Clipboard.GetText() == text)
                {
                    Clipboard.Clear();
                }
            }
            catch (System.Runtime.InteropServices.ExternalException)
            {
                // ほかのアプリがクリップボードを使っているときは、そのままにする
            }
        };
        _clipboardTimer.Start();
    }

    /// <summary>入れている途中のパスフレーズ (マスターパスワード) の文字数と、使えない文字があればその位置を label に出す。</summary>
    public static void ShowPassphraseState(Label label, string text)
    {
        var min = HowdyRdp.Core.Transfer.HostExportFile.MinPassphraseLength;
        var max = HowdyRdp.Core.Transfer.HostExportFile.MaxPassphraseLength;
        var invalid = HowdyRdp.Core.Transfer.HostExportFile.FindInvalidPassphraseChar(text);
        if (invalid >= 0)
        {
            label.ForeColor = Color.Firebrick;
            label.Text = $"{invalid + 1} 文字目に使えない文字があります。使えるのは半角の英字 (大文字・小文字)、数字、ハイフン (-)、アンダーバー (_) だけです (スペースや、ほかの記号、全角の文字は使えません)。";
        }
        else if (text.Length > 0 && (text.Length < min || text.Length > max))
        {
            label.ForeColor = Color.Firebrick;
            label.Text = $"{text.Length} 文字 ({min} - {max} 文字にしてください)";
        }
        else
        {
            label.ForeColor = SystemColors.GrayText;
            label.Text = $"{text.Length} 文字";
        }
    }

    public static TableLayoutPanel Stack() => new()
    {
        ColumnCount = 1,
        AutoSize = true,
        AutoSizeMode = AutoSizeMode.GrowAndShrink,
        Dock = DockStyle.Fill,
        Padding = new Padding(16, 12, 16, 4),
    };
}
