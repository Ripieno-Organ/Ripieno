using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Ripieno.Player.Engine.Loading;
using Ripieno.Player.Engine.Loading.Import;
using Ripieno.Player.Engine.Sound;

namespace Ripieno.Player.Services;

public enum CheckVerdict { Ok, Warn, Fail }

/// <summary>One line of the self-check: what was looked at and what was found, in words for the organist.</summary>
public sealed record CheckLine(CheckVerdict Verdict, string What, string Said);

/// <summary>
/// «Controlla Ripieno» (25 Dec 2026, user: «autodiagnosi, direi molto importante»): the program looks at itself and says,
/// one line each, what is in order and what is not - the program and its sound engine, the folders it writes to and reads
/// from, the PC's memory, the audio card, the MIDI keyboards, the organ loaded, FFmpeg, the errors of the last day in the
/// audio log. The report is the same lines with the end of the log, to copy or save and send to who helps: nothing is
/// sent by the program, and the user's name in the paths is masked. Every check only reads what its owner already knows
/// (<see cref="AudioOutput"/>, <see cref="MidiInput"/>, <see cref="PlayerSettings"/>, <see cref="AudioLoadLog"/>…).
/// </summary>
public static class SelfCheck
{
    private const long Gb = 1073741824;

    /// <summary>Under this a folder Ripieno writes into is nearly full (a warning), and under <see cref="NoRoom"/> full.</summary>
    internal const long LittleRoom = 2 * Gb, NoRoom = 200L * 1024 * 1024;

    /// <summary>Under this the PC has little memory left for an organ.</summary>
    internal const long LittleMemory = 2 * Gb;

    /// <summary>How many lines of the audio log end the report.</summary>
    internal const int LogTail = 60;

    public static string Title => L.T("Controlla Ripieno");
    public static string Button => L.T("Controlla Ripieno…");
    public static string Tip => L.T("Ripieno si controlla da solo: programma, cartelle, memoria, audio, MIDI, organo. Prepara un rapporto da mandare a chi ti aiuta; non spedisce niente da solo");
    public static string Checking => L.T("Controllo Ripieno");
    public static string Copy => L.T("Copia il rapporto");
    public static string Save => L.T("Salva il rapporto");
    public static string OpenPage => L.T("Apri la pagina delle segnalazioni");
    /// <summary>Where a fault is told: the public code, that anybody can read; writing there needs an account.</summary>
    public const string IssuesPage = "https://github.com/Ripieno-Organ/Ripieno/issues";
    public static string Mail => L.T("Manda per posta");
    /// <summary>The mailbox of the project for reports (user, 29 Dec 2026): the one way that needs no account on the public code.</summary>
    public const string SupportMail = "ripieno.organ@gmail.com";
    /// <summary>The mail ready to be written. The report itself goes by the clipboard: an address of this kind holds only a few lines.</summary>
    public static string MailLink => "mailto:" + SupportMail + "?subject=" + Uri.EscapeDataString("Ripieno " + AppInfo.Version)
        + "&body=" + Uri.EscapeDataString(L.T("Incolla qui il rapporto (Ctrl+V) e scrivi due righe su cosa stavi facendo."));
    public static string Mailing => L.F("Rapporto copiato. Se il programma di posta non si apre, scrivi a {0} e incolla il rapporto.", SupportMail) + BeforeClosing;
    public static string Close => L.T("Chiudi");
    public static string Copied => L.T("Rapporto copiato: incollalo nel messaggio a chi ti aiuta.") + BeforeClosing;
    /// <summary>On Linux what a program copied goes with it when it closes.</summary>
    private static string BeforeClosing => OperatingSystem.IsLinux() ? L.T(" Incollalo prima di chiudere Ripieno.") : "";
    public static string NotCopied => L.T("Non sono riuscito a copiare il rapporto: usa «Salva il rapporto».");
    public static string Saved(string path) => L.F("Rapporto salvato in {0}", path);
    public static string NotSaved(string error) => L.F("Non riesco a salvare il rapporto: {0}", error);

    /// <summary>What can be said of the PC before any session is there (after a sudden end the card is not opened again just to ask).</summary>
    public static IReadOnlyList<CheckLine> OfThePc(PlayerSettings settings)
    {
        var lines = new List<CheckLine>();
        foreach (Func<IEnumerable<CheckLine>> check in new Func<IEnumerable<CheckLine>>[] { () => [Program()], () => [SoundEngineLine()], () => Folders(settings), () => [Memory(SystemMemory.AvailableBytes(), SystemMemory.TotalBytes())] })
            try { lines.AddRange(check()); }
            catch (Exception ex) { lines.Add(new CheckLine(CheckVerdict.Fail, L.T("Programma"), L.F("il controllo non è riuscito: {0}", ex.Message))); }
        return lines;
    }

    /// <summary>Every check, in the order of the page. Never throws: a check that fails is itself a line.</summary>
    public static IReadOnlyList<CheckLine> Run(OrganSession session)
    {
        var lines = new List<CheckLine>();
        void Do(string what, Func<IEnumerable<CheckLine>> check)
        {
            try { lines.AddRange(check()); }
            catch (Exception ex) { lines.Add(new CheckLine(CheckVerdict.Fail, what, L.F("il controllo non è riuscito: {0}", ex.Message))); }
        }
        var settings = session.Settings;
        Do(L.T("Programma"), () => [Program()]);
        Do(L.T("Motore del suono"), () => [SoundEngineLine()]);
        Do(L.T("Cartelle"), () => Folders(settings));
        Do(L.T("Memoria del PC"), () => [Memory(SystemMemory.AvailableBytes(), SystemMemory.TotalBytes())]);
        Do(L.T("Processore"), () => [Processor(Ripieno.Core.Io.ProcessorClock.UnderLoad(), Environment.ProcessorCount)]);
        Do(L.T("Audio"), () => Audio(session));
        Do(L.T("MIDI"), () => [Midi(MidiInput.Devices(), settings.MidiDevices)]);
        Do(L.T("Organo"), () => [Organ(session)]);
        Do(L.T("Registrazione video"), () => [Video(Ffmpeg.Find())]);
        Do(L.T("Registro degli errori"), () => [Errors(ReadLog(), DateTime.Now)]);
        return lines;
    }

    // ------------------------------------------------------------------ the checks

    private static CheckLine Program() => new(CheckVerdict.Ok, L.T("Programma"),
        string.Create(CultureInfo.InvariantCulture, $"{AppInfo.Name} {AppInfo.Version} · .NET {Environment.Version} · {RuntimeInformation.OSDescription} · {RuntimeInformation.ProcessArchitecture}, {Environment.ProcessorCount} core"));

    private static CheckLine SoundEngineLine()
    {
        string what = L.T("Motore del suono");
        return SoundEngine.NativeFault() is { } fault
            ? new CheckLine(CheckVerdict.Fail, what, L.F("non parte: {0}. Installa di nuovo Ripieno.", fault))
            : new CheckLine(CheckVerdict.Ok, what, L.T("in ordine"));
    }

    private static IEnumerable<CheckLine> Folders(PlayerSettings settings)
    {
        // (before the very first start nothing has been saved yet: no fault either, 28 Dec 2026)
        yield return Folder(L.T("Cartella delle impostazioni"), PlayerSettings.Folder, written: true, born: settings.DataFoldersMade);
        yield return Folder(L.T("Cartella di lavoro"), OrganSession.WorkFolder, written: true, born: settings.DataFoldersMade);
        yield return Folder(L.T("Cartella degli organi pronti"), settings.CacheRoot, written: true, born: settings.DataFoldersMade);
        foreach (string folder in settings.LibraryFolders.Where(f => !SamePath(f, settings.CacheRoot)))
            yield return Folder(L.T("Cartella di organi"), folder, written: false);
        if (!string.IsNullOrWhiteSpace(settings.SongsFolder))
            yield return Folder(L.T("Cartella dei canti"), settings.SongsFolder, written: false);
    }

    private static bool SamePath(string a, string b) =>
        string.Equals(a.TrimEnd('\\', '/'), b.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);

    /// <summary>A folder: there, writable when Ripieno writes into it (a file made and deleted), and with room left.</summary>
    internal static CheckLine Folder(string what, string path, bool written, Func<string, long?>? freeBytes = null, bool born = true)
    {
        // before the first use Ripieno has not made its own folders yet: no fault (27 Dec 2026, a new Linux)
        if (!born && !Directory.Exists(path)) return new CheckLine(CheckVerdict.Ok, what, L.F("{0}: si crea al primo uso", path));
        if (!Directory.Exists(path))
            return new CheckLine(written ? CheckVerdict.Fail : CheckVerdict.Warn, what, L.F("{0}: non raggiungibile (disco staccato, rete assente o cartella spostata)", path));
        if (!written) return new CheckLine(CheckVerdict.Ok, what, path);
        try
        {
            string probe = Path.Combine(path, ".ripieno-controllo-" + Guid.NewGuid().ToString("N") + ".tmp");
            File.WriteAllText(probe, "ok");
            File.Delete(probe);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new CheckLine(CheckVerdict.Fail, what, L.F("{0}: Ripieno non riesce a scriverci ({1})", path, ex.Message));
        }
        long? free = (freeBytes ?? OrganImporter.FreeBytes)(path);
        if (free is not { } room) return new CheckLine(CheckVerdict.Ok, what, path);
        string gb = string.Create(L.Culture, $"{room / (double)Gb:0.0} GB");
        if (room < NoRoom) return new CheckLine(CheckVerdict.Fail, what, L.F("{0}: disco pieno (liberi {1})", path, gb));
        if (room < LittleRoom) return new CheckLine(CheckVerdict.Warn, what, L.F("{0}: poco spazio (liberi {1})", path, gb));
        return new CheckLine(CheckVerdict.Ok, what, L.F("{0} (liberi {1})", path, gb));
    }

    /// <summary>
    /// The processor asked to work for a moment (<see cref="Ripieno.Core.Io.ProcessorClock"/> = owner): held back by the
    /// system it plays late whatever Ripieno does, and the organist must hear that it is the PC (27 Dec 2026, user).
    /// </summary>
    internal static CheckLine Processor(Ripieno.Core.Io.ProcessorClock.Reading? clock, int processors)
    {
        string what = L.T("Processore");
        if (clock is not { } c) return new CheckLine(CheckVerdict.Ok, what, L.F("{0} processori; la velocità non si può leggere su questo sistema", processors));
        return c.Held
            ? new CheckLine(CheckVerdict.Warn, what, L.F("frenato dal sistema: {0} MHz sotto carico, ne può dare {1}. Il suono può arrivare in ritardo o a scatti senza colpa di Ripieno: controlla il risparmio energetico, l'alimentatore e il calore; un portatile con la batteria assente o guasta rallenta apposta.", c.CurrentMhz, c.MaxMhz))
            : new CheckLine(CheckVerdict.Ok, what, L.F("{0} processori, {1} MHz sotto carico (massimo {2})", processors, c.CurrentMhz, c.MaxMhz));
    }

    internal static CheckLine Memory(long available, long total)
    {
        string what = L.T("Memoria del PC");
        string said = L.F("libera {0} su {1}", string.Create(L.Culture, $"{available / (double)Gb:0.0} GB"), string.Create(L.Culture, $"{total / (double)Gb:0.0} GB"));
        return available < LittleMemory
            ? new CheckLine(CheckVerdict.Warn, what, said + L.T(": poca per un organo grande. Chiudi gli altri programmi o carica l'organo «Su richiesta»."))
            : new CheckLine(CheckVerdict.Ok, what, said);
    }

    private static IEnumerable<CheckLine> Audio(OrganSession session)
    {
        string what = L.T("Audio");
        if (session.Engine == null)
        {
            yield return new CheckLine(CheckVerdict.Fail, what, session.AudioError != null ? L.F("Audio spento: {0}", session.AudioError) : L.T("Audio spento"));
            yield break;
        }
        var audio = session.Audio;
        string said = string.Create(L.Culture, $"{audio.Description} · {audio.LatencyMs:0} ms");
        if (audio.Notice is { Length: > 0 } notice) yield return new CheckLine(CheckVerdict.Warn, what, said + " — " + notice);
        else yield return new CheckLine(CheckVerdict.Ok, what, said);
        if (audio.CardUnderruns > 0)
            yield return new CheckLine(CheckVerdict.Warn, L.T("Interruzioni del suono"),
                L.F("{0} da quando l'audio è acceso: se si sentono, aumenta il buffer in Impostazioni › Audio.", audio.CardUnderruns));
    }

    /// <summary>The keyboards the PC sees, and those chosen in the settings that are not there now.</summary>
    internal static CheckLine Midi(IReadOnlyList<string> present, IReadOnlyList<string> chosen)
    {
        string what = L.T("MIDI");
        var missing = chosen.Where(c => !present.Contains(c, StringComparer.OrdinalIgnoreCase)).ToList();
        if (missing.Count > 0)
            return new CheckLine(CheckVerdict.Warn, what, L.F("non collegato: {0}. Collegati ora: {1}", string.Join(", ", missing), present.Count == 0 ? L.T("nessuno") : string.Join(", ", present)));
        return present.Count == 0
            ? new CheckLine(CheckVerdict.Warn, what, L.T("nessuna tastiera MIDI collegata: si suona dallo schermo o con un brano"))
            : new CheckLine(CheckVerdict.Ok, what, string.Join(", ", present));
    }

    private static CheckLine Organ(OrganSession session)
    {
        string what = L.T("Organo");
        if (session.Loaded is not { } loaded) return new CheckLine(CheckVerdict.Ok, what, L.T("nessun organo caricato"));
        string name = Path.GetFileNameWithoutExtension(loaded.OrganPath);
        int pipes = loaded.Sound.Pipes.Count(p => p != null);
        return Organ(name, pipes, loaded.SampleBytes, loaded.MissingFiles.Count, loaded.BrokenFiles.Count, loaded.Warnings.Count);
    }

    internal static CheckLine Organ(string name, int pipes, long sampleBytes, int missing, int broken, int warnings)
    {
        string what = L.T("Organo");
        string said = L.F("{0}: {1} canne, {2} in memoria", name, pipes, string.Create(L.Culture, $"{sampleBytes / (double)Gb:0.00} GB"));
        if (pipes == 0) return new CheckLine(CheckVerdict.Fail, what, L.F("{0}: nessuna canna ha un suono", name));
        if (missing + broken > 0)
            return new CheckLine(CheckVerdict.Fail, what, said + L.F("; campioni mancanti {0}, illeggibili {1}: importa di nuovo l'organo", missing, broken));
        if (warnings > 0) return new CheckLine(CheckVerdict.Warn, what, said + L.F("; avvisi del file dell'organo: {0}", warnings));
        return new CheckLine(CheckVerdict.Ok, what, said);
    }

    internal static CheckLine Video(string? ffmpeg) => ffmpeg != null
        ? new CheckLine(CheckVerdict.Ok, L.T("Registrazione video"), L.T("FFmpeg c'è"))
        : new CheckLine(CheckVerdict.Warn, L.T("Registrazione video"), L.T("FFmpeg non c'è: il suono si registra, il video no (Ripieno lo scarica alla prima registrazione video)"));

    /// <summary>The errors written in the audio log in the day before <paramref name="now"/> (lines «data ora ERRORE [dove]: …»).</summary>
    internal static CheckLine Errors(IReadOnlyList<string> log, DateTime now)
    {
        string what = L.T("Registro degli errori");
        var recent = log.Where(l => l.Length > 24 && l.AsSpan(23).StartsWith(" ERRORE", StringComparison.Ordinal)
            && DateTime.TryParseExact(l[..23], "yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture, DateTimeStyles.None, out var at) && now - at < TimeSpan.FromDays(1)).ToList();
        if (recent.Count == 0) return new CheckLine(CheckVerdict.Ok, what, L.T("nessun errore nelle ultime 24 ore"));
        string last = recent[^1][24..].Trim();
        if (last.Length > 160) last = last[..160] + "…";
        return new CheckLine(CheckVerdict.Warn, what, L.F("{0} nelle ultime 24 ore; l'ultimo: {1}", recent.Count, last));
    }

    private static IReadOnlyList<string> ReadLog()
    {
        try { return File.Exists(AudioLoadLog.FilePath) ? File.ReadAllLines(AudioLoadLog.FilePath) : []; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return []; }
    }

    // ------------------------------------------------------------------ what is shown and what is sent

    public static string Mark(CheckVerdict verdict) => verdict switch { CheckVerdict.Ok => "✓", CheckVerdict.Warn => "⚠", _ => "✗" };

    /// <summary>The first line of the box: all in order, or how many things to look at.</summary>
    public static string Summary(IReadOnlyList<CheckLine> lines)
    {
        int fails = lines.Count(l => l.Verdict == CheckVerdict.Fail), warns = lines.Count(l => l.Verdict == CheckVerdict.Warn);
        if (fails == 0 && warns == 0) return L.T("Tutto in ordine.");
        return L.F("Problemi: {0} · avvisi: {1}. Le righe con ✗ e ⚠ dicono che cosa.", fails, warns);
    }

    /// <summary>The lines as the box shows them: the troubles first, then what is in order.</summary>
    public static string Shown(IReadOnlyList<CheckLine> lines) =>
        Summary(lines) + "\n\n" + string.Join("\n", lines.OrderByDescending(l => l.Verdict).Select(Line));

    private static string Line(CheckLine l) => $"{Mark(l.Verdict)} {l.What}: {l.Said}";

    /// <summary>
    /// The report to send: date, the lines in their order, the end of the audio log; the user's name masked, and the other
    /// programs open on the PC left out (the log names them for the memory; the box promises Ripieno, the PC and the card).
    /// </summary>
    public static string Report(IReadOnlyList<CheckLine> lines) =>
        Report(lines, ReadLog(), DateTime.Now, Environment.UserName, Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));

    internal static string Report(IReadOnlyList<CheckLine> lines, IReadOnlyList<string> log, DateTime now, string user, string profile)
    {
        var text = new StringBuilder();
        text.AppendLine(L.F("Rapporto di {0} del {1}", AppInfo.Name, now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)));
        text.AppendLine(Summary(lines));
        text.AppendLine();
        foreach (var line in lines) text.AppendLine(Line(line));
        if (log.Count > 0)
        {
            text.AppendLine();
            text.AppendLine(L.F("Ultime {0} righe del registro audio:", Math.Min(LogTail, log.Count)));
            foreach (string line in log.Skip(Math.Max(0, log.Count - LogTail))) text.AppendLine(AudioLoadLog.WithoutOtherPrograms(line));
        }
        return Mask(text.ToString(), user, profile);
    }

    internal static string Masked(string text) => Mask(text, Environment.UserName, Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));

    /// <summary>The user's folder and name taken out of a text that leaves the PC.</summary>
    internal static string Mask(string text, string user, string profile)
    {
        const string hidden = "<utente>";
        if (profile.Length > 3)
            text = text.Replace(profile, Path.Combine(Path.GetDirectoryName(profile) ?? "", hidden), StringComparison.OrdinalIgnoreCase);
        if (user.Length > 2) text = text.Replace(user, hidden, StringComparison.OrdinalIgnoreCase);
        return text;
    }

    /// <summary>The report written beside Ripieno's data; the path, or the error as the second value.</summary>
    public static (string? Path, string? Error) SaveReport(string report, string? folder = null)
    {
        try
        {
            folder ??= PlayerSettings.DataFolder;
            Directory.CreateDirectory(folder);
            string path = Path.Combine(folder, string.Create(CultureInfo.InvariantCulture, $"Rapporto {AppInfo.Name} {DateTime.Now:yyyy-MM-dd HH.mm}.txt"));
            File.WriteAllText(path, report, new UTF8Encoding(true));
            return (path, null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return (null, ex.Message);
        }
    }
}
