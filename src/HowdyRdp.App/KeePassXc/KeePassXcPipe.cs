using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Principal;
using HowdyRdp.Core.KeePassXc;
using Microsoft.Win32.SafeHandles;

namespace HowdyRdp.App.KeePassXc;

/// <summary>KeePassXC のブラウザー統合が待っている名前付きパイプにつなぐ。</summary>
internal static class KeePassXcPipe
{
    private const int ConnectTimeoutMilliseconds = 1500;

    /// <exception cref="KeePassXcException">KeePassXC が動いていないか、ブラウザー統合がオフ (NotRunning)。違うユーザーが動かしている (Other)。</exception>
    public static async Task<Stream> OpenAsync(CancellationToken cancellationToken)
    {
        // KeePassXC と同じ決め方 (環境変数 USERNAME)
        var user = Environment.GetEnvironmentVariable("USERNAME") ?? Environment.UserName;

        // Identification: パイプの相手に、自分の権限を使わせない
        var pipe = new NamedPipeClientStream(
            ".",
            $"org.keepassxc.KeePassXC.BrowserServer_{user}",
            PipeDirection.InOut,
            PipeOptions.Asynchronous,
            TokenImpersonationLevel.Identification);
        try
        {
            await pipe.ConnectAsync(ConnectTimeoutMilliseconds, cancellationToken).ConfigureAwait(false);
            if (!IsOwnedByCurrentUser(pipe))
            {
                throw new UnauthorizedAccessException("パイプの持ち主が違います。");
            }
        }
        catch (UnauthorizedAccessException ex)
        {
            await pipe.DisposeAsync().ConfigureAwait(false);
            throw new KeePassXcException(
                KeePassXcError.Other,
                "KeePassXC につなげません。KeePassXC と howdy-rdp を、同じユーザー・同じ権限で起動してください (片方だけを管理者として実行していると、つながりません)。",
                ex);
        }
        catch (Exception ex) when (ex is TimeoutException or IOException)
        {
            await pipe.DisposeAsync().ConfigureAwait(false);
            throw new KeePassXcException(KeePassXcError.NotRunning, "KeePassXC につながりません。", ex);
        }
        catch
        {
            await pipe.DisposeAsync().ConfigureAwait(false);
            throw;
        }

        // KeePassXC が確認の画面を前に出せるようにする (前に出せるのは、今使っているアプリが許したものだけ)
        if (GetNamedPipeServerProcessId(pipe.SafePipeHandle, out var processId))
        {
            AllowSetForegroundWindow(processId);
        }

        return pipe;
    }

    /// <summary>
    /// パイプの持ち主が自分か。ほかのユーザーが同じ名前のパイプを作って待っていても、だまされないようにする。
    /// PipeOptions.CurrentUserOnly は使えない: KeePassXC はパイプの持ち主を「ユーザー」にするが、
    /// CurrentUserOnly は管理者として実行していると「Administrators」と比べるので、つながらない。
    /// </summary>
    private static bool IsOwnedByCurrentUser(NamedPipeClientStream pipe)
    {
        using var me = WindowsIdentity.GetCurrent();
        var owner = pipe.GetAccessControl().GetOwner(typeof(SecurityIdentifier));
        return owner is not null && (owner.Equals(me.User) || owner.Equals(me.Owner));
    }

    [DllImport("kernel32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetNamedPipeServerProcessId(SafePipeHandle pipe, out uint serverProcessId);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AllowSetForegroundWindow(uint processId);
}
