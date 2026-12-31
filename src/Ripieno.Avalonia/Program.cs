using Avalonia;
using Avalonia.Media;

using Ripieno.Player.Controls;

namespace Ripieno.Avalonia;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        // tools\publish-app.ps1 starts the published exe once with this: it proves the exe finds .NET in dotnet\ beside it
        // and that the native libraries load on this system (the sound engine, the 3D, off Windows PortAudio and RtMidi too)
        if (args.Contains("--prova-avvio"))
        {
            var missing = Ripieno.Player.Services.NativeLibraryNames.Missing();
            if (missing.Count > 0) Console.Error.WriteLine("Ripieno: librerie native che non si caricano: " + string.Join(", ", missing));
            return missing.Count > 0 ? 4 : 0;
        }
        // The newer Ripieno, started by the old one, puts itself in its place: UpdateInstall, no window
        if (args.Contains(Ripieno.Player.Services.UpdateInstall.Argument)) return Ripieno.Player.Services.UpdateInstall.Run(args);
        // «Sistema l'archivio» from the command line (dry run unless --davvero): ArchiveTidy, no window
        if (args.Contains("--sistema-archivio")) return Ripieno.Player.Services.ArchiveTidy.Run(args);
        // Ripieno's own C++ runtime before any native library asks Windows for it (24 Nov 2026: Windows' old one broke the OCR)
        Ripieno.Player.Engine.Score.Omr.OwnCppRuntime.Load();
        // The published exe starts PaddleOCR and quits: 0 = the words of scans can be read on this PC (a crash = Windows' DLLs won)
        if (args.Contains("--prova-ocr"))
        {
            try { return Ripieno.Player.Engine.Score.Omr.PaddleOcr.IsAvailable && Ripieno.Player.Engine.Score.Omr.PaddleOcr.Shared != null ? 0 : 2; }
            catch (Exception) { return 3; }
        }
        int close = Array.IndexOf(args, "--prova-chiusura");
        if (close >= 0 && close + 1 < args.Length)
            return CloseCheck.Run(args[close + 1], close + 2 < args.Length && int.TryParse(args[close + 2], out int n) ? n : 4);
        int memory = Array.IndexOf(args, "--prova-memoria");
        if (memory >= 0 && memory + 2 < args.Length)
            return CloseCheck.Memory(args[memory + 1], args[memory + 2], memory + 3 < args.Length && int.TryParse(args[memory + 3], out int r) ? r : 4, memory + 4 < args.Length && double.TryParse(args[memory + 4], System.Globalization.CultureInfo.InvariantCulture, out double s) ? s : 20);
        // One Ripieno at a time: a second start brings the running one to the front and ends here
        if (!SingleInstance.IsToolRun(args) && !SingleInstance.TryBecomeFirst(args)) return 0;
        // The user's own Ripieno leaves a mark while it runs: found again at the next start, it closed by itself
        if (!SingleInstance.IsToolRun(args)) { Ripieno.Player.Services.LastSession.Begin(); Ripieno.Player.Services.ScoreCopies.Begin(); }
        int code = BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        Ripieno.Player.Services.LastSession.End();
        return code;
    }

    /// <summary>
    /// Signs written as text (▶ ◀ ■ ✓ …) are looked for in these fonts before the system's: otherwise Windows takes them from
    /// its emoji font, which paints ▶ and ◀ as blue tiles (6 Dec 2026, user: «il blu non ci sta bene in questo sw»). A font
    /// missing on Linux/macOS is skipped. Since 6 Dec 2026 every font is inside Ripieno (RipienoFonts): the text of the
    /// interface is Selawik, the signs come from Noto Sans Symbols 2, Noto Music and Bravura, never from the system.
    /// </summary>
    private static readonly FontManagerOptions Fonts = new()
    {
        DefaultFamilyName = "avares://Ripieno/Fonts#" + RipienoFonts.Ui,
        FontFallbacks =
        [
            new FontFallback { FontFamily = RipienoFonts.Family(RipienoFonts.Symbols) },
            new FontFallback { FontFamily = RipienoFonts.Family(RipienoFonts.Music) },
            new FontFallback { FontFamily = new("avares://Ripieno/Fonts#Bravura") },
            new FontFallback { FontFamily = RipienoFonts.Family(RipienoFonts.Figures) },
        ],
    };

    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>().UsePlatformDetect().With(Fonts).LogToTrace();
}
