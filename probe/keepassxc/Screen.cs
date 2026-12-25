using System.Diagnostics;
using System.Windows.Automation;

namespace KeePassXcProbe;

/// <summary>KeePassXC の画面を、UI オートメーションで読んで押す。</summary>
internal static class Screen
{
    public static AutomationElement[] Windows(Process p) =>
        AutomationElement.RootElement.FindAll(TreeScope.Children, new PropertyCondition(AutomationElement.ProcessIdProperty, p.Id)).Cast<AutomationElement>().ToArray();

    /// <summary>メインの窓以外で、この名前のボタンを持つ窓が出るのを待つ。</summary>
    public static async Task<AutomationElement?> WaitForAsync(Process p, string button, int seconds)
    {
        var until = DateTime.UtcNow.AddSeconds(seconds);
        while (DateTime.UtcNow < until)
        {
            foreach (var w in Windows(p))
            {
                try
                {
                    // ダイアログは、親の窓の子として出ることもある
                    if (Find(w, ControlType.Button, button) is not null)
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

    public static AutomationElement? Find(AutomationElement root, ControlType type, string? name) =>
        root.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, type)).Cast<AutomationElement>()
            .FirstOrDefault(e => !e.Current.IsOffscreen && (name is null || e.Current.Name.Replace("&", "") == name));

    public static void Press(AutomationElement e) => ((InvokePattern)e.GetCurrentPattern(InvokePattern.Pattern)).Invoke();

    public static void Type(AutomationElement e, string text) => ((ValuePattern)e.GetCurrentPattern(ValuePattern.Pattern)).SetValue(text);

    public static void Toggle(AutomationElement e) => ((TogglePattern)e.GetCurrentPattern(TogglePattern.Pattern)).Toggle();

    public static void Dump(AutomationElement root, int max = 80)
    {
        foreach (var e in root.FindAll(TreeScope.Subtree, Condition.TrueCondition).Cast<AutomationElement>().Where(e => !e.Current.IsOffscreen && e.Current.Name.Length > 0).Take(max))
        {
            Console.WriteLine($"      [{e.Current.ControlType.ProgrammaticName.Replace("ControlType.", "")}] {e.Current.Name.ReplaceLineEndings(" / ")}{(e.Current.IsEnabled ? "" : " (押せない)")}");
        }
    }
}
