using System.Diagnostics;

namespace HowdyRdp.App.Tests;

/// <summary>howdy-rdp ではない、ほかのアプリの窓 (文字コード表)。</summary>
internal sealed class OtherApp : IDisposable
{
    private readonly Process _process = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "charmap.exe")) { UseShellExecute = false })!;

    public OtherApp()
    {
        // 窓が出るまで待つ (あとから出ると、howdy-rdp を操作している途中で前に来てしまう)
        var deadline = DateTime.UtcNow.AddSeconds(20);
        while (_process.MainWindowHandle == IntPtr.Zero)
        {
            Assert.True(DateTime.UtcNow < deadline, "ほかのアプリの窓が出ません。");
            Thread.Sleep(100);
            _process.Refresh();
        }
    }

    public async Task<IntPtr> FrontAsync()
    {
        var window = _process.MainWindowHandle;
        Desktop.Front(window);
        await Howdy.Until(() => Desktop.Foreground == window, "ほかのアプリが前に出た状態");
        await Task.Delay(300);
        return window;
    }

    public void Dispose()
    {
        _process.Kill();
        _process.Dispose();
    }
}
