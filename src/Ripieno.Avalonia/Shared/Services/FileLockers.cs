using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;

namespace Ripieno.Player.Services;

/// <summary>
/// Which programs hold a file open (Windows Restart Manager), so a «cannot delete» can say who is in the way (9 Nov 2026: a
/// .ripieno could not be deleted for ~40 s after Ripieno started; nothing held it afterwards).
/// </summary>
public static class FileLockers
{
    [StructLayout(LayoutKind.Sequential)]
    private struct RmUniqueProcess { public int ProcessId; public FILETIME StartTime; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct RmProcessInfo
    {
        public RmUniqueProcess Process;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string AppName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string ServiceShortName;
        public int ApplicationType;
        public uint AppStatus;
        public uint TSSessionId;
        [MarshalAs(UnmanagedType.Bool)] public bool Restartable;
    }

    [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)] private static extern int RmStartSession(out uint handle, int flags, string key);
    [DllImport("rstrtmgr.dll")] private static extern int RmEndSession(uint handle);
    [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)]
    private static extern int RmRegisterResources(uint handle, uint files, string[] names, uint apps, RmUniqueProcess[]? processes, uint services, string[]? serviceNames);
    [DllImport("rstrtmgr.dll")]
    private static extern int RmGetList(uint handle, out uint needed, ref uint count, [In, Out] RmProcessInfo[]? info, ref uint reasons);

    /// <summary>"Name (pid)" of each program holding <paramref name="path"/>; empty when none or when Windows cannot tell.</summary>
    public static IReadOnlyList<string> Of(string path)
    {
        var result = new List<string>();
        try
        {
            if (RmStartSession(out uint session, 0, Guid.NewGuid().ToString("N")) != 0) return result;
            try
            {
                if (RmRegisterResources(session, 1, [path], 0, null, 0, null) != 0) return result;
                uint count = 0, reasons = 0;
                int rc = RmGetList(session, out uint needed, ref count, null, ref reasons);
                if (needed == 0) return result;
                var info = new RmProcessInfo[needed];
                count = needed;
                if (RmGetList(session, out needed, ref count, info, ref reasons) != 0) return result;
                foreach (var p in info.Take((int)count))
                {
                    string name = p.AppName;
                    try { name = Process.GetProcessById(p.Process.ProcessId).ProcessName + (string.IsNullOrWhiteSpace(p.AppName) ? "" : " · " + p.AppName); }
                    catch (Exception ex) when (ex is ArgumentException or InvalidOperationException) { }
                    result.Add($"{name} ({p.Process.ProcessId})");
                }
            }
            finally { RmEndSession(session); }
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or IOException) { }
        return result;
    }

    /// <summary>Deletes a file, trying again for a few seconds while another program has it open (an antivirus scanning it).</summary>
    public static void DeleteWithRetry(string path, int seconds = 8)
    {
        var until = DateTime.UtcNow.AddSeconds(seconds);
        while (true)
        {
            try { File.Delete(path); return; }
            catch (IOException) when (DateTime.UtcNow < until) { Thread.Sleep(500); }
        }
    }
}
