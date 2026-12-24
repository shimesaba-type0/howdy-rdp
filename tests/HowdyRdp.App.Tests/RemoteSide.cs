using System.Diagnostics;
using System.Runtime.InteropServices;

namespace HowdyRdp.App.Tests;

/// <summary>
/// 接続される側 (同じ PC の中の、テスト用のユーザーのセッション) を、管理者として外から見る。
/// 接続先でほんとうに何が起きているかを、howdy-rdp の画面を信じずに確かめるために使う。
/// </summary>
internal static class RemoteSide
{
    public sealed record Session(int Id, string User, int State, Size Display)
    {
        /// <summary>0 = 使っている、4 = 切断したまま残っている。</summary>
        public bool Active => State == 0;

        public bool Disconnected => State == 4;

        public override string ToString() => $"{Id}:{(User.Length > 0 ? User : "-")}:{State}:{Display.Width}x{Display.Height}";
    }

    /// <summary>そのユーザーのセッション。なければ null。</summary>
    public static Session? Find(string user)
    {
        var name = user[(user.LastIndexOf('\\') + 1)..];
        return All().FirstOrDefault(s => string.Equals(s.User, name, StringComparison.OrdinalIgnoreCase));
    }

    public static IReadOnlyList<Session> All()
    {
        var found = new List<Session>();
        if (!WTSEnumerateSessions(IntPtr.Zero, 0, 1, out var list, out var count))
        {
            return found;
        }

        try
        {
            var size = Marshal.SizeOf<SessionInfo>();
            for (var i = 0; i < count; i++)
            {
                var info = Marshal.PtrToStructure<SessionInfo>(list + (i * size));
                found.Add(new Session(info.Id, QueryText(info.Id, 5), info.State, QueryDisplay(info.Id)));
            }
        }
        finally
        {
            WTSFreeMemory(list);
        }

        return found;
    }

    /// <summary>そのユーザーのセッションで動いているプログラム (拡張子なしの名前)。</summary>
    public static IReadOnlyList<int> ProcessesOf(string user, string name)
    {
        if (Find(user) is not { } session)
        {
            return [];
        }

        var ids = new List<int>();
        foreach (var p in Process.GetProcessesByName(name))
        {
            using (p)
            {
                if (p.SessionId == session.Id)
                {
                    ids.Add(p.Id);
                }
            }
        }

        return ids;
    }

    /// <summary>前のテストのセッションを残さない。</summary>
    public static void SignOut(string user)
    {
        if (Find(user) is { } session)
        {
            WTSLogoffSession(IntPtr.Zero, session.Id, true);
        }
    }

    private static string QueryText(int id, int what)
    {
        if (!WTSQuerySessionInformation(IntPtr.Zero, id, what, out var data, out _))
        {
            return "";
        }

        try
        {
            return Marshal.PtrToStringUni(data) ?? "";
        }
        finally
        {
            WTSFreeMemory(data);
        }
    }

    private static Size QueryDisplay(int id)
    {
        const int clientDisplay = 15;
        if (!WTSQuerySessionInformation(IntPtr.Zero, id, clientDisplay, out var data, out var bytes) || bytes < 8)
        {
            return Size.Empty;
        }

        try
        {
            return new Size(Marshal.ReadInt32(data), Marshal.ReadInt32(data, 4));
        }
        finally
        {
            WTSFreeMemory(data);
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SessionInfo
    {
        public int Id;
        public IntPtr Station;
        public int State;
    }

    [DllImport("wtsapi32.dll", EntryPoint = "WTSEnumerateSessionsW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool WTSEnumerateSessions(IntPtr server, int reserved, int version, out IntPtr sessions, out int count);

    [DllImport("wtsapi32.dll", EntryPoint = "WTSQuerySessionInformationW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool WTSQuerySessionInformation(IntPtr server, int session, int what, out IntPtr data, out int bytes);

    [DllImport("wtsapi32.dll", SetLastError = true)]
    private static extern bool WTSLogoffSession(IntPtr server, int session, bool wait);

    [DllImport("wtsapi32.dll")]
    private static extern void WTSFreeMemory(IntPtr memory);
}
