using System.ComponentModel;
using System.Diagnostics;
using System.IO;

namespace Ripieno.Player.Services;

/// <summary>
/// Linux: the system's «performance» power profile held while an organ is loaded (27 Dec 2026, user; on a laptop «balanced»
/// kept the processor at 800 MHz under a full organ and the sound broke). The one owner of the request. It is a hold, not a
/// setting changed: power-profiles-daemon gives the user's profile back when the holder goes, and a profile the user picks
/// meanwhile wins. The holder is the system's own <c>powerprofilesctl launch</c> around a <c>cat</c> that reads from Ripieno:
/// when Ripieno closes, or even crashes, the pipe ends and the hold with it. No such tool, or no such profile: nothing happens.
/// </summary>
public sealed class PerformanceHold(string tool, IReadOnlyList<string> arguments) : IDisposable
{
    private readonly object _gate = new();
    private Process? _holder;

    public PerformanceHold() : this("powerprofilesctl", ["launch", "--profile", "performance", "--reason", "Ripieno: organ loaded", "--appid", "ripieno", "cat"]) { }

    /// <summary>Asks for the profile; once, however many times it is called.</summary>
    public void Hold()
    {
        if (!OperatingSystem.IsLinux()) return;
        lock (_gate)
        {
            if (_holder is { HasExited: false }) return;
            _holder?.Dispose();
            _holder = null;
            var start = new ProcessStartInfo(tool) { RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
            foreach (string argument in arguments) start.ArgumentList.Add(argument);
            start.Environment.Remove("LD_LIBRARY_PATH");   // the system's tool with the system's libraries, not an AppImage's
            try
            {
                _holder = Process.Start(start);
                _holder?.BeginOutputReadLine();
                _holder?.BeginErrorReadLine();
            }
            catch (Exception ex) when (ex is Win32Exception or IOException or InvalidOperationException) { }   // a system without it
        }
    }

    /// <summary>Gives the user's profile back.</summary>
    public void Release()
    {
        lock (_gate)
        {
            if (_holder == null) return;
            try { _holder.StandardInput.Close(); }
            catch (IOException) { }   // it had already gone
            _holder.Dispose();
            _holder = null;
        }
    }

    public void Dispose() => Release();
}
