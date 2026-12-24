using HowdyRdp.App.Forms;

namespace HowdyRdp.App.Tests;

/// <summary>ボタンや入力欄のある画面を、マウスとキーで使う。</summary>
internal static class FormDriver
{
    /// <summary>その題名の画面が開くのを待って返す。</summary>
    public static async Task<Form> TitledAsync(string title)
    {
        await Howdy.Until(() => Application.OpenForms.Cast<Form>().Any(f => f.Visible && f.Text == title), $"「{title}」が開いた状態");
        await Task.Delay(200);
        return Application.OpenForms.Cast<Form>().Last(f => f.Visible && f.Text == title);
    }

    /// <summary>その文字のボタンを押す。</summary>
    public static Task PressAsync(this Form form, string text) =>
        Desktop.ClickAsync(form.All<Button>().Single(b => b.Visible && b.Text == text));

    /// <summary>OK か保存を押して、画面が閉じるのを待つ。</summary>
    public static async Task PressAndCloseAsync(this Form form, string text)
    {
        await form.PressAsync(text);
        await form.ClosedAsync();
    }

    public static Task ClosedAsync(this Form form) => Howdy.Until(() => form.IsDisposed || !form.Visible, $"「{form.Text}」が閉じた状態");

    /// <summary>入力欄を押して、中の文字を打ち直す。</summary>
    public static async Task RetypeAsync(this TextBox box, string text)
    {
        await Desktop.ClickAsync(box, new Point(6, Math.Min(10, box.Height / 2)));
        await Keyboard.PressAsync(Keys.ControlKey, Keys.A);
        await Keyboard.TypeAsync(text);
        Assert.Equal(text, box.Text);
    }

    /// <summary>ラジオ ボタンやチェック ボックスの印を押す。</summary>
    public static async Task ToggleAsync(this ButtonBase box)
    {
        await Desktop.ClickAsync(box, new Point(8, box.Height / 2));
    }

    /// <summary>「…」のタブを開く。</summary>
    public static async Task OpenTabAsync(this Form form, string page)
    {
        var tabs = form.All<TabControl>().Single();
        var tab = tabs.GetTabRect(tabs.TabPages.Cast<TabPage>().ToList().FindIndex(p => p.Text == page));
        await Desktop.ClickAsync(tabs, new Point(tab.Left + (tab.Width / 2), tab.Top + (tab.Height / 2)));
        await Howdy.Until(() => tabs.SelectedTab?.Text == page, $"「{page}」のタブが出た状態");
    }

    /// <summary>表の行を押して選ぶ (グループの一覧など。字下げは見ない)。</summary>
    public static async Task SelectAsync(this ListView list, string text)
    {
        var rect = list.ItemOf(text).Bounds;
        await Desktop.ClickAsync(list, new Point(rect.Left + 60, rect.Top + (rect.Height / 2)));
        Assert.True(list.ItemOf(text).Selected);
    }

    public static ListViewItem ItemOf(this ListView list, string text) =>
        list.Items.Cast<ListViewItem>().Single(i => i.Text.EndsWith(text, StringComparison.Ordinal));

    /// <summary>開いているメニューから選ぶ。中にメニューがある項目を選ぶと、それが開く。</summary>
    public static async Task ChooseAsync(string text)
    {
        ToolStripMenuItem? Find() => Desktop.Windows()
            .Select(Control.FromHandle)
            .OfType<ToolStripDropDown>()
            .SelectMany(m => m.Items.OfType<ToolStripMenuItem>())
            .FirstOrDefault(i => i.Text == text);
        await Howdy.Until(() => Find() is not null, $"「{text}」のあるメニューが出た状態");
        await Task.Delay(200);
        await Desktop.ClickAsync(Find()!);
    }

    /// <summary>ファイルを選ぶ Windows の画面に、パスを打って Enter を押す。</summary>
    public static async Task PickFileAsync(string title, string path)
    {
        IntPtr Find() => Desktop.Dialogs().FirstOrDefault(d => Desktop.Title(d) == title);
        await Howdy.Until(() => Find() != IntPtr.Zero && Desktop.Foreground == Find(), $"「{title}」が前に出た状態", 30);
        var dialog = Find();
        await Howdy.Until(() => Desktop.FocusedClass == "Edit", () => $"ファイル名の欄にカーソルが入った状態 (今は {Desktop.FocusedClass})", 20);
        await Task.Delay(300);
        await Keyboard.PressAsync(Keys.ControlKey, Keys.A);
        await Keyboard.TypeAsync(path);
        await Keyboard.PressAsync(Keys.Enter);
        await Howdy.Until(() => !Desktop.Exists(dialog) || !Desktop.Dialogs().Contains(dialog), $"「{title}」が閉じた状態", 20);
    }

    /// <summary>設定の画面を開いて、そのタブを出す。</summary>
    public static async Task<SettingsForm> OpenSettingsAsync(this Howdy app, string page)
    {
        await app.ClickToolAsync("設定");
        var form = await Howdy.FormOf<SettingsForm>();
        await form.OpenTabAsync(page);
        return form;
    }
}
