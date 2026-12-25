using System.Diagnostics;
using System.Windows.Automation;

namespace KeePassXcProbe;

/// <summary>KeePassXC の画面を、UI オートメーションで読んで押す。</summary>
internal static class Screen
{
    public static AutomationElement[] Windows(Process p) =>
        AutomationElement.RootElement.FindAll(TreeScope.Children, new PropertyCondition(AutomationElement.ProcessIdProperty, p.Id)).Cast<AutomationElement>().ToArray();

    /// <summary>
    /// この名前のボタンを持つ窓が出るのを待つ。確認画面の表の中まで探すと UI オートメーションが戻らないので、
    /// ふつうは窓のすぐ下だけを見る (deep なら中まで)。
    /// </summary>
    public static async Task<AutomationElement?> WaitForAsync(Process p, string button, int seconds, bool deep = false, Task? orUntil = null)
    {
        var until = DateTime.UtcNow.AddSeconds(seconds);
        while (DateTime.UtcNow < until && orUntil?.IsCompleted != true)
        {
            foreach (var w in Dialogs(p))
            {
                try
                {
                    if (Find(w, ControlType.Button, button, deep) is not null)
                    {
                        return w;
                    }
                }
                catch (ElementNotAvailableException)
                {
                }
            }

            await Task.Delay(200);
        }

        return null;
    }

    /// <summary>窓と、その子として出ているダイアログ。</summary>
    public static IEnumerable<AutomationElement> Dialogs(Process p) =>
        Windows(p).SelectMany(w => w.FindAll(TreeScope.Children, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Window)).Cast<AutomationElement>().Append(w));

    public static AutomationElement? Find(AutomationElement root, ControlType type, string? name, bool deep = false) =>
        root.FindAll(deep ? TreeScope.Descendants : TreeScope.Children, new PropertyCondition(AutomationElement.ControlTypeProperty, type)).Cast<AutomationElement>()
            .FirstOrDefault(e => !e.Current.IsOffscreen && (name is null || e.Current.Name.Replace("&", "") == name));

    public static void Press(AutomationElement e) => ((InvokePattern)e.GetCurrentPattern(InvokePattern.Pattern)).Invoke();

    public static void Type(AutomationElement e, string text) => ((ValuePattern)e.GetCurrentPattern(ValuePattern.Pattern)).SetValue(text);

    public static void Toggle(AutomationElement e) => ((TogglePattern)e.GetCurrentPattern(TogglePattern.Pattern)).Toggle();

    public static void Dump(AutomationElement root, int max = 40)
    {
        foreach (var e in root.FindAll(TreeScope.Element | TreeScope.Children, Condition.TrueCondition).Cast<AutomationElement>().Where(e => !e.Current.IsOffscreen && e.Current.Name.Length > 0).Take(max))
        {
            Console.WriteLine($"      [{e.Current.ControlType.ProgrammaticName.Replace("ControlType.", "")}] {e.Current.Name.ReplaceLineEndings(" / ")}{(e.Current.IsEnabled ? "" : " (押せない)")}");
        }
    }
}
