using System.Runtime.InteropServices;

namespace Ripieno.Player.Services;

/// <summary>A rectangle of the virtual desktop in physical pixels (the same numbers as Avalonia's PixelRect, kept apart from it).</summary>
public readonly record struct ScreenRect(int X, int Y, int Width, int Height);

/// <summary>One screen connected to the PC, in physical pixels of the virtual desktop.</summary>
/// <param name="Device">Windows' name for it ("\\.\DISPLAY2"): what the settings remember.</param>
public sealed record MonitorInfo(string Device, ScreenRect Bounds, bool IsPrimary)
{
    /// <summary>"\\.\DISPLAY2" -> 2.</summary>
    public int Number => int.TryParse(new string(Device.Reverse().TakeWhile(char.IsDigit).Reverse().ToArray()), out int n) ? n : 0;
}

/// <summary>
/// The screens of the PC and which one a window is on (Win32, since WPF does not list them). Shared with Avalonia, which
/// keeps the same device names in the settings; on other systems the list is empty and Avalonia lists its own screens.
/// </summary>
public static partial class Monitors
{
    /// <summary>Screens made up for the pictures of the demonstration videos, in place of those of the PC (null: the real ones).</summary>
    internal static IReadOnlyList<MonitorInfo>? Pictured { get; set; }

    public static List<MonitorInfo> All()
    {
        if (Pictured != null) return [.. Pictured];
        var list = new List<MonitorInfo>();
        if (!OperatingSystem.IsWindows()) return list;
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (handle, _, _, _) =>
        {
            if (Info(handle) is { } info) list.Add(info);
            return true;
        }, IntPtr.Zero);
        return list.OrderBy(m => m.Bounds.X).ThenBy(m => m.Bounds.Y).ToList();
    }

    /// <summary>The screen holding most of the window with this Win32 handle.</summary>
    public static MonitorInfo? OfHandle(IntPtr hwnd) =>
        Pictured != null || hwnd == IntPtr.Zero || !OperatingSystem.IsWindows() ? null : Info(MonitorFromWindow(hwnd, MonitorDefaultToNearest));

    private static MonitorInfo? Info(IntPtr monitor)
    {
        var info = new MONITORINFOEX { cbSize = Marshal.SizeOf<MONITORINFOEX>() };
        if (!GetMonitorInfo(monitor, ref info)) return null;
        var r = info.rcMonitor;
        return new MonitorInfo(info.szDevice, new ScreenRect(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top), (info.dwFlags & 1) != 0);
    }

    private const uint MonitorDefaultToNearest = 2;

    private delegate bool MonitorEnumProc(IntPtr monitor, IntPtr hdc, IntPtr rect, IntPtr data);

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MONITORINFOEX
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string szDevice;
    }

    [DllImport("user32.dll")]
    private static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr clip, MonitorEnumProc callback, IntPtr data);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MONITORINFOEX info);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);
}
