namespace HowdyRdp.App.Rdp;

/// <summary>調査だけ: 画面のスレッドがどこにいるか。</summary>
internal static class Trail
{
    private static readonly System.Collections.Concurrent.ConcurrentQueue<string> Steps = new();

    public static void Mark(string step)
    {
        Steps.Enqueue($"{DateTime.Now:ss.fff} {step}");
        while (Steps.Count > 40)
        {
            Steps.TryDequeue(out _);
        }
    }

    public static string Last() => string.Join(" | ", Steps);
}
