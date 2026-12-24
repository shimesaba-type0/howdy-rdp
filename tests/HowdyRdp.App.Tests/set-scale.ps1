# GitHub Actions の Windows の、画面の拡大率を変える (設定アプリの「拡大/縮小」と同じ)。
# -ForNow: テストの途中で一時的に変えるとき (このあとの手順には伝えない)。
param([Parameter(Mandatory)][int]$Percent, [switch]$ForNow)
$ErrorActionPreference = 'Stop'
if ($env:GITHUB_ACTIONS -ne 'true' -or $env:RUNNER_ENVIRONMENT -ne 'github-hosted') {
    throw 'これは GitHub Actions の使い捨ての Windows 専用です。手元の PC では動かしません。'
}

Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class DisplayScale {
    [StructLayout(LayoutKind.Sequential)] struct Header { public int Type, Size; public uint AdapterLow; public int AdapterHigh; public uint Id; }
    [StructLayout(LayoutKind.Sequential)] struct GetScale { public Header Header; public int Min, Current, Max; }
    [StructLayout(LayoutKind.Sequential)] struct SetScale { public Header Header; public int Relative; }
    [DllImport("user32.dll")] static extern int GetDisplayConfigBufferSizes(uint flags, out uint paths, out uint modes);
    [DllImport("user32.dll")] static extern int QueryDisplayConfig(uint flags, ref uint paths, byte[] path, ref uint modes, byte[] mode, IntPtr topology);
    [DllImport("user32.dll")] static extern int DisplayConfigGetDeviceInfo(ref GetScale info);
    [DllImport("user32.dll")] static extern int DisplayConfigSetDeviceInfo(ref SetScale info);
    static readonly int[] Steps = { 100, 125, 150, 175, 200, 225, 250, 300, 350, 400, 450, 500 };

    public static string Set(int percent) {
        uint paths, modes;
        int error = GetDisplayConfigBufferSizes(2, out paths, out modes); // 2: 今使っている画面だけ
        if (error != 0 || paths == 0) throw new Exception("画面が見つかりません (" + error + ")");
        var path = new byte[paths * 72]; var mode = new byte[modes * 64];
        error = QueryDisplayConfig(2, ref paths, path, ref modes, mode, IntPtr.Zero);
        if (error != 0) throw new Exception("画面の設定を読めません (" + error + ")");
        // DISPLAYCONFIG_PATH_INFO の先頭が、画面の元 (アダプターの LUID と番号)
        var get = new GetScale();
        get.Header.Type = -3; get.Header.Size = Marshal.SizeOf(typeof(GetScale));
        get.Header.AdapterLow = BitConverter.ToUInt32(path, 0); get.Header.AdapterHigh = BitConverter.ToInt32(path, 4); get.Header.Id = BitConverter.ToUInt32(path, 8);
        error = DisplayConfigGetDeviceInfo(ref get);
        if (error != 0) throw new Exception("拡大率を読めません (" + error + ")");
        int recommended = -get.Min; // 値は「おすすめ」からの差で表す。いちばん小さいのが 100%
        int wanted = Array.IndexOf(Steps, percent) - recommended;
        if (wanted < get.Min || wanted > get.Max) throw new Exception(percent + "% は選べません (" + Steps[0] + "% から " + Steps[recommended + get.Max] + "% まで)");
        var set = new SetScale(); set.Header = get.Header;
        set.Header.Type = -4; set.Header.Size = Marshal.SizeOf(typeof(SetScale)); set.Relative = wanted;
        error = DisplayConfigSetDeviceInfo(ref set);
        if (error != 0) throw new Exception("拡大率を変えられません (" + error + ")");
        DisplayConfigGetDeviceInfo(ref get);
        return Steps[recommended + get.Current] + "%";
    }
}
'@
$now = [DisplayScale]::Set($Percent)
"画面の拡大率: $now"
if ($now -ne "$Percent%") { throw '拡大率が変わっていません。' }
if (-not $ForNow) { "HOWDY_RDP_TEST_SCALE=$Percent" | Out-File -FilePath $env:GITHUB_ENV -Append -Encoding utf8 }
