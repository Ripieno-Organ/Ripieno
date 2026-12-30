using System.Diagnostics;

namespace Ripieno.Player.Services;

/// <summary>
/// A small tool of the system asked a question (gio, wpctl, pactl): the one place that starts it. A system without the tool, or
/// one that does not answer in two seconds, is no fault: the answer is null.
/// </summary>
internal static class SystemTool
{
    /// <summary>What <paramref name="program"/> printed, or null when it is not there, failed or took too long.</summary>
    public static string? Run(string program, params string[] arguments)
    {
        try
        {
            var start = new ProcessStartInfo(program) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
            foreach (string a in arguments) start.ArgumentList.Add(a);
            using var p = Process.Start(start);
            if (p == null) return null;
            // Read while it runs, both streams: one that hangs is closed after the two seconds instead of holding the caller for ever
            var said = p.StandardOutput.ReadToEndAsync();
            _ = p.StandardError.ReadToEndAsync();
            if (!p.WaitForExit(2000) || !said.Wait(500))
            {
                try { p.Kill(entireProcessTree: true); } catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
                return null;
            }
            return p.ExitCode == 0 ? said.Result : null;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException or AggregateException) { return null; }
    }
}
