using System.Diagnostics;

namespace HowdyRdp.App.Tests;

/// <summary>howdy-rdp ではない、ほかのアプリの窓 (文字コード表)。</summary>
internal sealed class OtherApp : IDisposable
{
    private readonly Process _process = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "charmap.exe")) { UseShellExecute = false })!;

    public async Task<IntPtr> FrontAsync()
    {
        await Howdy.Until(() =>
        {
            _process.Refresh();
            return _process.MainWindowHandle != IntPtr.Zero;
        }, "ほかのアプリの窓が出た状態");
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
