using System.Globalization;
using System.IO;
using Ripieno.Player.Engine.Loading;

namespace Ripieno.Player.Services;

/// <summary>
/// The file side of the audio log: what any part of the program appends to it (errors, notes, who holds the RAM). Apart
/// from the engine's own lines (AudioLoadLog.cs) so a front end without the audio output can still write here.
/// </summary>
public sealed partial class AudioLoadLog
{
    private const long MaxBytes = 1_000_000;

    public static string FilePath => FileForTests ?? Path.Combine(PlayerSettings.Folder, "audio-log.txt");

    /// <summary>
    /// The unit tests write here instead (25 Dec 2026): the broken theme and the broken canto they make on purpose went into
    /// the user's own log, and «Controlla Ripieno» then counted them as errors of the day on a developer's PC.
    /// </summary>
    internal static string? FileForTests { get; set; }

    /// <summary>
    /// An error from a thread that has no window to show it (MIDI callback, MIDI file, recording, the
    /// audio stream stopping), in the same file as the late blocks: a crash while playing leaves its trace
    /// in the one file the user sends. Never throws.
    /// </summary>
    public static void AppendError(string where, Exception ex) =>
        Append(Invariant($"{Now()} ERRORE [{where}]: {ex}{Environment.NewLine}"));

    /// <summary>Same, for a problem that is a message and not an exception (a sample missing, a file the recording could not make).</summary>
    public static void AppendError(string where, string message) =>
        Append(Invariant($"{Now()} ERRORE [{where}]: {message}{Environment.NewLine}"));

    /// <summary>A step worth finding later that is not an error (what was downloaded, from where, into which folder). Never throws.</summary>
    public static void AppendNote(string where, string message) =>
        Append(Invariant($"{Now()} [{where}]: {message}{Environment.NewLine}"));

    /// <summary>
    /// Who holds the RAM at this moment (9 Nov 2026: Litomysl froze a 16 GB PC and nobody knew what filled it): Ripieno with its
    /// samples and the rest of itself, the PC's free RAM, and the heaviest programs (their processes summed, as a browser has
    /// many). Never throws.
    /// </summary>
    public static void AppendMemory(string when, long sampleBytes = -1)
    {
        try
        {
            static string Gb(long b) => Invariant($"{b / 1073741824.0:0.0} GB");
            using var me = System.Diagnostics.Process.GetCurrentProcess();
            long mine = me.PrivateMemorySize64;
            var programs = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in System.Diagnostics.Process.GetProcesses())
            {
                try { programs[p.ProcessName] = programs.GetValueOrDefault(p.ProcessName) + p.WorkingSet64; }
                catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException) { }
                finally { p.Dispose(); }
            }
            string top = string.Join(", ", programs.OrderByDescending(kv => kv.Value).Take(8).Select(kv => $"{kv.Key} {Gb(kv.Value)}"));
            string samples = sampleBytes >= 0 ? $" (campioni {Gb(sampleBytes)}, il resto {Gb(Math.Max(0, mine - sampleBytes))})" : "";
            AppendNote("memoria " + when, $"Ripieno {Gb(mine)}{samples}, heap .NET {Gb(GC.GetTotalMemory(false))}; "
                + $"PC: libera {Gb(SystemMemory.AvailableBytes())} su {Gb(SystemMemory.TotalBytes())}{OtherPrograms}{top}");
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException or IOException) { }
    }

    /// <summary>What opens, in a memory line, the list of the other programs on the PC: the last thing of the line.</summary>
    private const string OtherPrograms = "; programmi più pesanti: ";

    /// <summary>A line of the log as it may leave the PC: without the names of the other programs open.</summary>
    public static string WithoutOtherPrograms(string line) =>
        line.IndexOf(OtherPrograms, StringComparison.Ordinal) is var at and >= 0 ? line[..at] : line;

    /// <summary>Last-resort handlers: whatever escapes a thread is logged before the process dies.</summary>
    public static void HookProcess()
    {
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            AppendError("non gestita", e.ExceptionObject as Exception ?? new Exception(e.ExceptionObject?.ToString()));
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            AppendError("task non osservato", e.Exception);
            e.SetObserved();
        };
    }

    private static void Append(string text)
    {
        try
        {
            Directory.CreateDirectory(PlayerSettings.Folder);
            var file = new FileInfo(FilePath);
            if (file.Exists && file.Length > MaxBytes)
                File.Move(FilePath, Path.ChangeExtension(FilePath, ".old.txt"), overwrite: true);
            File.AppendAllText(FilePath, text);
        }
        catch (Exception)
        {
            // A log that cannot be written is not worth interrupting the music (nor a crash handler)
        }
    }

    private static string Now() => DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture);

    private static string Invariant(FormattableString s) => s.ToString(CultureInfo.InvariantCulture);
}
