using System.Diagnostics;
using System.IO;
using Ripieno.Conversion.Batch;
using Ripieno.Player.Engine.Loading;

namespace Ripieno.Player.Services;

/// <summary>An organ of the evening batch: a .organ to pack, or a Hauptwerk organ to convert first.</summary>
public sealed record PackageJob(string Name, string? Organ, BatchCandidate? Hauptwerk);

/// <summary>
/// «Crea tutti i pacchetti» (6 Nov 2026, user: "apro la cartella degli organi .organ o anche quelli di hauptwerk, crea tutte
/// le cache, la faccio alla sera e poi opzione spegni il pc alla fine"): the package of every organ that has none, one organ
/// after the other, on every core, without loading them. Hauptwerk organs not converted yet are converted first (every
/// microphone), with the batch converter of the editor: protected (encrypted) sets and sets whose samples are not installed
/// are skipped with the reason. One batch at a time; it goes on when its window is left.
/// </summary>
public sealed class PackageBatch
{
    private readonly IReadOnlyList<PackageJob> _jobs;
    /// <summary>Where packages are looked for; new ones are made in the first (chosen by the user, 12 Nov 2026).</summary>
    private readonly IReadOnlyList<string> _packageFolders;
    private readonly TaskCompletionSource _done = new();
    private WholeOrganPack.Writer? _current;
    private string _step = "";
    private int _index;
    private volatile bool _stopped;

    /// <summary>The batch working now, null when none is.</summary>
    public static PackageBatch? Running { get; private set; }

    /// <summary>Organs whose package is made; skipped ones (protected Hauptwerk sets...) and failed ones, with why.</summary>
    public List<string> Made { get; } = new();
    public List<string> Skipped { get; } = new();
    public List<string> Failed { get; } = new();

    public Task Done => _done.Task;

    /// <summary>The whole batch, 0 to 1.</summary>
    public double Fraction => _jobs.Count == 0 ? 1 : Math.Min(1, (_index + (_current?.Fraction ?? 0)) / _jobs.Count);

    /// <summary>The organ being worked on, for the waiting box and the status bar.</summary>
    public string Status => _index >= _jobs.Count ? L.T("Cache fatte")
        : L.F("Organo {0} di {1}: {2} · ", _index + 1, _jobs.Count, _jobs[_index].Name) + (_current != null ? L.F("cache {0:0}%", _current.Fraction * 100) : _step);

    private PackageBatch(IReadOnlyList<PackageJob> jobs, IReadOnlyList<string> packageFolders)
    {
        _jobs = jobs;
        _packageFolders = packageFolders;
    }

    /// <summary>
    /// What the batch has to do in <paramref name="folders"/> (subfolders too): every .organ with no package yet (organs opened
    /// from a package are left out) and every Hauptwerk organ of an OrganDefinitions folder not converted yet.
    /// </summary>
    public static IReadOnlyList<PackageJob> Jobs(IEnumerable<string> folders, IReadOnlyList<string> packageFolders)
    {
        var options = new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 6, IgnoreInaccessible = true };
        var jobs = new List<PackageJob>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string folder in folders)
        {
            List<string> organs, definitions;
            try
            {
                organs = Directory.EnumerateFiles(folder, "*.organ", options).ToList();
                definitions = Directory.EnumerateDirectories(folder, "OrganDefinitions", options).ToList();
                if (string.Equals(Path.GetFileName(Path.TrimEndingDirectorySeparator(folder)), "OrganDefinitions", StringComparison.OrdinalIgnoreCase))
                    definitions.Add(folder);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                AudioLoadLog.AppendError("cartella degli organi non letta " + folder, ex);
                continue;
            }
            foreach (string organ in organs)
            {
                if (!seen.Add(Path.GetFullPath(organ)) || WholeOrganPack.PackageNextTo(organ) != null) continue;
                try
                {
                    string name = new Ripieno.Core.Parsing.Go.OdfReader().Read(organ).ChurchName;
                    using var pack = WholeOrganPack.FindIn(packageFolders, organ, name, out _);
                    if (pack == null) jobs.Add(new PackageJob(Path.GetFileNameWithoutExtension(organ), organ, null));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException or InvalidDataException or ArgumentException or InvalidOperationException)
                {
                    AudioLoadLog.AppendError("organo non letto per il pacchetto " + organ, ex);
                }
            }
            // Converted ones have their .organ beside the XML: found above
            foreach (string dir in definitions)
                foreach (var candidate in BatchConverter.Scan(dir).Where(c => !c.AlreadyConverted))
                    if (seen.Add(Path.GetFullPath(candidate.OutputPath)))
                        jobs.Add(new PackageJob(candidate.Name + " (Hauptwerk)", null, candidate));
        }
        return jobs;
    }

    /// <summary>Starts the batch; with <paramref name="shutDown"/> Windows is shut down when every organ is done.</summary>
    /// <param name="packageFolders">Where packages are looked for; the new ones go to the first.</param>
    /// <param name="finished">
    /// Says how it went, on the thread that started the batch: (summary, shutting down) -> true = the user stops the
    /// shutdown. Each program shows it its own way (WPF and Avalonia); the words are <see cref="ShutdownTitle"/> & co.
    /// </param>
    public static PackageBatch Start(IReadOnlyList<PackageJob> jobs, IReadOnlyList<string> packageFolders, bool shutDown, Func<string, bool, Task<bool>> finished)
    {
        var batch = new PackageBatch(jobs, packageFolders);
        Running = batch;
        _ = batch.RunAsync(shutDown, finished);
        return batch;
    }

    // The words of «Crea tutte le cache», asked the same way by both programs (WPF Settings › Cartelle, Avalonia home page)

    public static string WhichTitle => L.T("Di quali organi?");

    public static string WhichQuestion => L.T("Ripieno cerca i file .organ di GrandOrgue e gli organi Hauptwerk (le cartelle OrganDefinitions), anche nelle sottocartelle, e fa la cache di quelli che non ce l'hanno ancora.");

    /// <summary>0 = every organ folder, 1 = a folder to choose, 2 = cancel.</summary>
    public static string[] WhichAnswers => [L.T("Tutte le cartelle degli organi"), L.T("Scegli una cartella…"), L.T("Annulla")];

    public static string PickFolderTitle => L.T("La cartella con gli organi");

    public static string NothingTitle => L.T("Niente da fare");

    public static string NothingText => L.T("Ogni organo di queste cartelle ha già la sua cache.");

    public static string JobsTitle(IReadOnlyList<PackageJob> jobs) => jobs.Count == 1 ? L.T("1 organo senza cache") : L.F("{0} organi senza cache", jobs.Count);

    public static string JobsQuestion(IReadOnlyList<PackageJob> jobs)
    {
        int hauptwerk = jobs.Count(j => j.Hauptwerk != null);
        string list = string.Join(", ", jobs.Take(8).Select(j => j.Name)) + (jobs.Count > 8 ? L.F(" e altri {0}", jobs.Count - 8) : "");
        return list + "."
            + (hauptwerk > 0 ? L.F("\n{0} di Hauptwerk vengono prima convertiti, con tutti i microfoni; quelli protetti (criptati) o con i campioni mancanti vengono saltati.", hauptwerk) : "")
            + L.T("\nRipieno legge tutti i loro campioni, uno dopo l'altro: per un organo grande ci vuole anche più di un'ora. "
            + "Puoi continuare a usare Ripieno, ma il PC sarà più lento.");
    }

    /// <summary>0 = make them, 1 = make them and shut the PC down, 2 = cancel.</summary>
    public static string[] JobsAnswers => [L.T("Crea le cache"), L.T("Crea le cache, poi spegni il PC"), L.T("Annulla")];

    /// <summary>What «Dove metto la cache?» names when asked for the batch.</summary>
    public static string NameOf(IReadOnlyList<PackageJob> jobs) => jobs.Count == 1 ? jobs[0].Name : L.F("{0} organi", jobs.Count);

    public static string WaitTitle => L.T("Creo le cache");

    public static string WaitLeave => L.T("Continua in background");

    public static string DoneTitle => L.T("Cache fatte");

    public static string ShutdownTitle => L.T("Il PC si spegne tra 5 minuti");

    public static string ShutdownNote => L.T("Se sei ancora al PC puoi fermare lo spegnimento.");

    public static string[] ShutdownAnswers => [L.T("Non spegnere"), L.T("Va bene, spegni")];

    /// <summary>Stops after giving up the package being made (nothing half written is kept).</summary>
    public void Stop()
    {
        _stopped = true;
        _current?.Abandon();
    }

    private async Task RunAsync(bool shutDown, Func<string, bool, Task<bool>> finished)
    {
        string? codeMap = Ripieno.Core.Parsing.Hw.HwAttributeCodeMap.FindFile();
        // Every microphone: the package is the whole organ
        var settings = new BatchSettings { AllPerspectives = true };
        for (_index = 0; _index < _jobs.Count && !_stopped; _index++)
        {
            var job = _jobs[_index];
            try
            {
                string? organ = job.Organ;
                if (job.Hauptwerk is { } hw)
                {
                    if (codeMap == null) { Failed.Add(job.Name + L.T(": manca il file dei codici di Hauptwerk accanto a Ripieno")); continue; }
                    _step = L.T("conversione");
                    var progress = new Progress<string>(message => _step = L.T("conversione: ") + message);
                    var converted = await new BatchConverter(codeMap).ConvertAsync(hw, settings, progress);
                    if (converted.Outcome == BatchOutcome.Skipped) { Skipped.Add(job.Name + ": " + converted.Message); continue; }
                    if (converted.Outcome == BatchOutcome.Failed) { Failed.Add(job.Name + ": " + converted.Message); continue; }
                    organ = hw.OutputPath;
                }
                _step = L.T("cache");
                _current = await Task.Run(() => WholeOrganPack.StartFor(organ!, _packageFolders, Environment.ProcessorCount));
                if (_current == null || await _current.Finished) Made.Add(job.Name);
                else Failed.Add(job.Name + L.T(": la cache non è stata scritta (vedi il registro)"));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException or InvalidDataException or ArgumentException or InvalidOperationException)
            {
                AudioLoadLog.AppendError("pacchetto non creato " + job.Name, ex);
                Failed.Add(job.Name + ": " + ex.Message);
            }
            finally
            {
                _current = null;
            }
        }
        AudioLoadLog.AppendNote("pacchetti", $"{Made.Count} fatti, {Skipped.Count} saltati, {Failed.Count} non riusciti"
            + string.Concat(Skipped.Concat(Failed).Select(f => "; " + f)));
        Running = null;
        _done.SetResult();

        // Five minutes of notice: whoever is still at the PC can say no
        bool shuttingDown = shutDown && !_stopped && Run("shutdown", "/s /t 300 /c \"" + L.T("Ripieno ha finito le cache degli organi: il PC si spegne tra 5 minuti.") + "\"");
        if (await finished(Summary(), shuttingDown) && shuttingDown) Run("shutdown", "/a");
    }

    private string Summary()
    {
        string text = Made.Count == 1 ? L.T("1 cache fatta.") : L.F("{0} cache fatte.", Made.Count);
        if (Skipped.Count > 0) text += "\n" + (Skipped.Count == 1 ? L.T("1 saltato: ") : L.F("{0} saltati: ", Skipped.Count)) + string.Join("; ", Skipped.Take(4));
        if (Failed.Count > 0) text += "\n" + (Failed.Count == 1 ? L.T("1 non riuscito: ") : L.F("{0} non riusciti: ", Failed.Count)) + string.Join("; ", Failed.Take(4));
        return text;
    }

    private static bool Run(string exe, string arguments)
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo(exe, arguments) { CreateNoWindow = true, UseShellExecute = false });
            process?.WaitForExit(5000);
            return process is { ExitCode: 0 };
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            AudioLoadLog.AppendError("spegnimento non avviato", ex);
            return false;
        }
    }
}
