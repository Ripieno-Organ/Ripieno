using System.IO.Pipes;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;

namespace Ripieno.Avalonia;

/// <summary>
/// One Ripieno at a time (5 Dec 2026, user request): a second start of the program does not open a second window
/// (two engines would fight over the sound card and the RAM) but brings the running one to the front and quits.
/// The first instance owns a named mutex for its whole life and listens on a named pipe; the second one finds the
/// mutex taken, writes on the pipe and returns. Both work on Windows, Linux and macOS. Tool runs (any «--» argument:
/// --scatti, --temi, --prova-avvio…) are left out, so checks can run while the user plays.
/// </summary>
internal static class SingleInstance
{
    private static readonly string Name = "Ripieno-istanza-"
        + string.Join("-", Environment.UserName.Split('\\', '/'))   // (a domain's user on Linux is «DOMAIN\name»: no name of a mutex)
        + (Ripieno.Core.Io.UserFolders.Trial is { } trial ? "-prova-" + string.Join("-", trial.Split('\\', '/', ':')) : "");   // a trial home beside the user's Ripieno

    /// <summary>
    /// The mutex's name. Off Windows a plain name is seen only inside the session of the process that made it (28 Dec 2026, clean
    /// Ubuntu: Ripieno started from the menu and from a terminal were two sessions, so two Ripieno ran together); «Global\» is
    /// seen by the whole computer, and the user's name inside keeps each user's own.
    /// </summary>
    internal static string MutexName => OperatingSystem.IsWindows() ? Name : @"Global\" + Name;
    private static Mutex? owned;   // kept alive for the whole run: the GC must not release it

    /// <summary>True when this run is a tool run that may live beside the user's Ripieno.</summary>
    public static bool IsToolRun(string[] args) => args.Any(a => a.StartsWith("--", StringComparison.Ordinal) && a != AfterRestart);

    /// <summary>
    /// Given to the Ripieno that the settings start in place of this one (a language, the work folder): it waits a few seconds
    /// for the old one to end instead of giving way to it at once (28 Dec 2026: whether the new one found the old still there
    /// was a matter of luck).
    /// </summary>
    public const string AfterRestart = "--dopo-riavvio";

    /// <summary>
    /// True = this is the first Ripieno: it keeps the mutex and starts listening. False = another one runs: it has
    /// been asked to come to the front and this process should end at once.
    /// </summary>
    public static bool TryBecomeFirst(string[] args)
    {
        var mutex = new Mutex(false, MutexName);
        bool first;
        try { first = mutex.WaitOne(args.Contains(AfterRestart) ? 10000 : 0); }
        catch (AbandonedMutexException) { first = true; }   // the previous Ripieno crashed: the mutex is ours now
        if (first)
        {
            owned = mutex;
            new Thread(Listen) { IsBackground = true, Name = "Ripieno single instance" }.Start();
            return true;
        }
        mutex.Dispose();
        AskFirstToShow(Ripieno.Player.Services.LinuxLauncher.TakeOver() ? Newer : Show);
        return false;
    }

    // What a second start says to the first one: come to the front, or also that it is a newer version (every byte brings to the front)
    private const byte Show = 1, Newer = 2;

    /// <summary>Another Ripieno in place of this one: this file again, or a newer one. The caller has asked the user already.</summary>
    public static void Restart(string? file = null)
    {
        // (from an AppImage the program's own path is inside a mount that goes away with this Ripieno: the file itself is started)
        if ((file ?? Ripieno.Player.Services.LinuxLauncher.AppImage ?? Environment.ProcessPath) is not { } exe) return;
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe) { UseShellExecute = false, ArgumentList = { AfterRestart } });
        End();
    }

    /// <summary>This Ripieno ends in good order for another one that takes its place; the caller has asked the user already.</summary>
    public static void End() => (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.Shutdown();

    private static void AskFirstToShow(byte what)
    {
        // The new process was started by the user, so Windows lets it give the foreground away to the running one
        if (OperatingSystem.IsWindows()) AllowSetForegroundWindow(-1);
        try
        {
            using var pipe = new NamedPipeClientStream(".", Name, PipeDirection.Out);
            pipe.Connect(3000);
            pipe.WriteByte(what);
        }
        catch (Exception) { /* the first one is closing or still starting: nothing more to do */ }
    }

    private static void Listen()
    {
        while (true)
        {
            try
            {
                using var pipe = new NamedPipeServerStream(Name, PipeDirection.In, 1);
                pipe.WaitForConnection();
                int said = pipe.ReadByte();
                if (said >= 0) Dispatcher.UIThread.Post(BringToFront);
                if (said == Newer) Dispatcher.UIThread.Post(() => _ = ((Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.MainWindow as MainWindow)?.OfferNewer());
            }
            catch (Exception) { Thread.Sleep(500); }
        }
    }

    /// <summary>The main window (or the first-start window, before it exists) restored, shown and put in front.</summary>
    private static void BringToFront()
    {
        if (Application.Current?.ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime desktop) return;
        Window? window = desktop.MainWindow ?? desktop.Windows.FirstOrDefault(w => w.IsVisible);
        if (window == null) return;
        if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
        window.Show();
        window.Activate();
        // Windows may still refuse the foreground: a moment on top makes the window seen anyway
        window.Topmost = true;
        window.Topmost = false;
    }

    [DllImport("user32.dll")]
    private static extern bool AllowSetForegroundWindow(int processId);
}
