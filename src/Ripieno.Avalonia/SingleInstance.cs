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
    private static readonly string Name = "Ripieno-istanza-" + Environment.UserName;
    private static Mutex? owned;   // kept alive for the whole run: the GC must not release it

    /// <summary>True when this run is a tool run that may live beside the user's Ripieno.</summary>
    public static bool IsToolRun(string[] args) => args.Any(a => a.StartsWith("--", StringComparison.Ordinal));

    /// <summary>
    /// True = this is the first Ripieno: it keeps the mutex and starts listening. False = another one runs: it has
    /// been asked to come to the front and this process should end at once.
    /// </summary>
    public static bool TryBecomeFirst()
    {
        var mutex = new Mutex(false, Name);
        bool first;
        try { first = mutex.WaitOne(0); }
        catch (AbandonedMutexException) { first = true; }   // the previous Ripieno crashed: the mutex is ours now
        if (first)
        {
            owned = mutex;
            new Thread(Listen) { IsBackground = true, Name = "Ripieno single instance" }.Start();
            return true;
        }
        mutex.Dispose();
        AskFirstToShow();
        return false;
    }

    private static void AskFirstToShow()
    {
        // The new process was started by the user, so Windows lets it give the foreground away to the running one
        if (OperatingSystem.IsWindows()) AllowSetForegroundWindow(-1);
        try
        {
            using var pipe = new NamedPipeClientStream(".", Name, PipeDirection.Out);
            pipe.Connect(3000);
            pipe.WriteByte(1);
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
                if (pipe.ReadByte() >= 0) Dispatcher.UIThread.Post(BringToFront);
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
