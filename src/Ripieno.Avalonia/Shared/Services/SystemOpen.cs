using System.ComponentModel;
using System.Diagnostics;

namespace Ripieno.Player.Services;

/// <summary>
/// A file, a folder or an address handed to the program the system uses for it (30 Dec 2026: it was written three times).
/// The one owner. True only says that the system took the request: with no program for it nothing opens and no error
/// comes back, so whoever needs the user to know says it anyway.
/// </summary>
public static class SystemOpen
{
    public static bool Try(string what)
    {
        try { Process.Start(new ProcessStartInfo(what) { UseShellExecute = true })?.Dispose(); return true; }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or PlatformNotSupportedException)
        {
            AudioLoadLog.AppendError("non aperto dal sistema", ex);
            return false;
        }
    }
}
