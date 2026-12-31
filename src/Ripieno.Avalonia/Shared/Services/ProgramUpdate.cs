using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using Ripieno.Core.Io;

namespace Ripieno.Player.Services;

/// <summary>A release published on GitHub: its number, its page, and the file for this system (null = none, or without its SHA-256).</summary>
public sealed record NewerRipieno(string Version, string Page, UpdateFile? File);

/// <summary>The file of a release: where it is, how big, and the SHA-256 GitHub worked out when it was put there.</summary>
public sealed record UpdateFile(string Name, string Url, long Bytes, string Sha256);

/// <summary>How the Ripieno running now came to this PC: it says how a newer one can take its place.</summary>
public enum RipienoCopy
{
    /// <summary>The zip of a release, unpacked: the new files go in its folder (<see cref="UpdateInstall"/>).</summary>
    WindowsFolder,
    /// <summary>The AppImage of a release: the new one is put beside it and opened, the icons follow (<see cref="LinuxLauncher"/>).</summary>
    AppImage,
    /// <summary>Built by the user with tools\publish-app.ps1: the newer sources are built on this PC too, no program is downloaded.</summary>
    BuiltHere,
    /// <summary>Anything else (built by hand elsewhere, macOS): only the page of the new version is offered.</summary>
    Other,
}

/// <summary>
/// Whether a newer Ripieno is out and how this copy becomes it, the one owner (30 Dec 2026, user: «controllo ultima versione e
/// chiedi se aggiornare o saltare la versione … gli utenti non si fidano dell'exe non firmato, scaricano il sorgente e lo
/// compilano in locale»). The question is asked by MainWindow.Update.cs. Only the number of the last release is asked to
/// GitHub, nothing of the user is sent; a copy built from the sources never gets a downloaded program in its place.
/// </summary>
public static class ProgramUpdate
{
    private const string Repository = "https://github.com/Ripieno-Organ/Ripieno";
    private const string LastRelease = "https://api.github.com/repos/Ripieno-Organ/Ripieno/releases/latest";

    /// <summary>
    /// Where the last release is asked. RIPIENO_AGGIORNAMENTI_DA: another address, to try an update without publishing one -
    /// listened to only in a trial home (<see cref="UserFolders.Trial"/>), never by the user's own Ripieno.
    /// </summary>
    private static readonly string? TrialSource = UserFolders.Trial != null ? Environment.GetEnvironmentVariable("RIPIENO_AGGIORNAMENTI_DA") : null;

    /// <summary>The folder the program is in, without the final separator.</summary>
    public static string ProgramFolder => Path.TrimEndingDirectorySeparator(Path.GetDirectoryName(Environment.ProcessPath) ?? AppContext.BaseDirectory);

    /// <summary>True for a program built by the release workflow on GitHub (RIPIENO_RELEASE in release.yml, the mark is in the .csproj).</summary>
    private static bool FromRelease { get; } =
        typeof(ProgramUpdate).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().Any(a => a is { Key: "RipienoBuild", Value: "release" });

    public static RipienoCopy Copy => CopyOf(FromRelease, ProgramFolder, LinuxLauncher.AppImage != null, OperatingSystem.IsWindows());

    internal static RipienoCopy CopyOf(bool fromRelease, string folder, bool appImage, bool windows)
    {
        if (fromRelease && appImage) return RipienoCopy.AppImage;
        // The .NET beside the exe is what only publish-app.ps1 puts there
        if (!windows || !File.Exists(Path.Combine(folder, "dotnet", "versione.txt"))) return RipienoCopy.Other;
        if (fromRelease) return RipienoCopy.WindowsFolder;
        return SourcesOf(folder) != null ? RipienoCopy.BuiltHere : RipienoCopy.Other;
    }

    /// <summary>The folder of the sources a program in publish\app was built from; null when it does not lie in one.</summary>
    internal static string? SourcesOf(string programFolder)
    {
        var app = new DirectoryInfo(programFolder);
        return app is { Name: var name, Parent: { Name: var parent, Parent: { } root } }
            && name.Equals("app", StringComparison.OrdinalIgnoreCase) && parent.Equals("publish", StringComparison.OrdinalIgnoreCase)
            && File.Exists(Path.Combine(root.FullName, "tools", BuildScript)) ? root.FullName : null;
    }

    private const string BuildScript = "aggiorna-da-sorgenti.ps1";

    // ------------------------------------------------------------------ is there a newer one?

    /// <summary>The last release when it is newer than this Ripieno, else null. Throws when GitHub cannot be asked.</summary>
    public static async Task<NewerRipieno?> LookAsync(CancellationToken cancel = default)
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd(AppInfo.Name);   // GitHub wants a name: the program's, no version and nothing of the user
        string json = await http.GetStringAsync(TrialSource ?? LastRelease, cancel);
        return Read(json, AppInfo.Version, OperatingSystem.IsWindows(), RuntimeInformation.OSArchitecture, TrialSource != null ? "http://localhost" : Repository + "/releases/");
    }

    /// <summary>What GitHub answered; null when it is not newer than <paramref name="mine"/>. Only addresses of <paramref name="from"/> are taken.</summary>
    internal static NewerRipieno? Read(string json, string mine, bool windows, Architecture machine, string from = Repository + "/releases/")
    {
        using var document = JsonDocument.Parse(json);
        var release = document.RootElement;
        string version = (release.GetProperty("tag_name").GetString() ?? "").TrimStart('v');
        // The number goes into a file name and a command: nothing but a number is taken
        if (!Version.TryParse(version, out _) || !LinuxLauncher.IsNewer(version, mine)) return null;
        string? page = release.GetProperty("html_url").GetString();
        if (page?.StartsWith(from, StringComparison.Ordinal) != true) page = Repository + "/releases/latest";
        string? wanted = windows ? $"Ripieno-{version}-win-x64.zip" : machine == Architecture.X64 ? $"Ripieno-{version}-x86_64.AppImage" : null;
        UpdateFile? file = null;
        foreach (var asset in release.GetProperty("assets").EnumerateArray())
        {
            const string kind = "sha256:";
            if (asset.GetProperty("name").GetString() is not { } name || name != wanted
                || asset.GetProperty("browser_download_url").GetString() is not { } url || !url.StartsWith(from, StringComparison.Ordinal)
                || !asset.TryGetProperty("digest", out var digest) || digest.GetString() is not { } sum || !sum.StartsWith(kind, StringComparison.Ordinal)) continue;
            file = new UpdateFile(name, url, asset.GetProperty("size").GetInt64(), sum[kind.Length..]);
        }
        return new NewerRipieno(version, page, file);
    }

    /// <summary>Asked at the start: only when the user wants it, and not for the version they said to skip.</summary>
    public static bool ToAsk(PlayerSettings settings, NewerRipieno newer) => settings.LookForUpdates && settings.SkippedVersion != newer.Version;

    /// <summary>The tick of the question: this version is not asked about again, the next one is.</summary>
    public static void Skip(PlayerSettings settings, NewerRipieno newer)
    {
        settings.SkippedVersion = newer.Version;
        settings.Save();
    }

    /// <summary>This copy can become <paramref name="newer"/> by itself; false = only its page can be opened.</summary>
    public static bool CanUpdate(NewerRipieno newer) => Copy switch
    {
        RipienoCopy.WindowsFolder => newer.File != null && UpdateInstall.CanWrite(ProgramFolder),
        RipienoCopy.AppImage => newer.File != null && UpdateInstall.CanWrite(Path.GetDirectoryName(LinuxLauncher.AppImage!)!),
        RipienoCopy.BuiltHere => true,
        _ => false,
    };

    // ------------------------------------------------------------------ a newer one from the release

    /// <summary>
    /// The newer Ripieno downloaded, checked against GitHub's SHA-256 and started once with no window, to know that it runs on
    /// this PC before the one in use is touched. The answer is the program to start: the new AppImage beside the old one, or
    /// the new Ripieno.exe that will put itself in this folder (<see cref="UpdateInstall.Start"/>).
    /// </summary>
    public static async Task<string> FetchAsync(NewerRipieno newer, IProgress<double> progress, CancellationToken cancel)
    {
        var file = newer.File ?? throw new InvalidOperationException(newer.Version);
        bool windows = Copy == RipienoCopy.WindowsFolder;
        string folder = windows ? UpdateInstall.Folder : Path.GetDirectoryName(LinuxLauncher.AppImage!)!;
        if (windows) UpdateInstall.Clean(ProgramFolder);
        Directory.CreateDirectory(folder);
        string part = Path.Combine(folder, file.Name + ".part");
        try
        {
            var (sum, _) = await WebFile.FetchAsync(file.Url, part, new WebFile.Part(progress, windows ? 0.7 : 0.95), cancel, size => Room(size ?? file.Bytes, windows));
            if (!string.Equals(sum, file.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException(L.T("Il file scaricato non è integro (l'impronta SHA-256 non corrisponde): non lo uso."));
            string program;
            if (windows)
            {
                await Task.Run(() => ZipFile.ExtractToDirectory(part, UpdateInstall.Staged), cancel);
                progress.Report(0.85);
                program = Path.Combine(UpdateInstall.Staged, UpdateInstall.Exe);
            }
            else
            {
                program = Path.Combine(folder, file.Name);
                File.Move(part, program, overwrite: true);
                MakeRunnable(program);
            }
            var (code, _, errors) = await Task.Run(() => Ffmpeg.Run(program, ["--prova-avvio"], TimeSpan.FromSeconds(90)), cancel);
            if (code != 0)
            {
                if (!windows) File.Delete(program);
                throw new InvalidOperationException(L.F("La versione nuova non parte su questo computer ({0}): resta quella che hai.", code > 0 && errors.Trim() is { Length: > 0 } said ? said : code.ToString()));
            }
            cancel.ThrowIfCancellationRequested();
            if (windows) await Task.Run(() => UpdateInstall.Prepare(UpdateInstall.Staged, ProgramFolder), cancel);
            progress.Report(1);
            return program;
        }
        finally
        {
            try { File.Delete(part); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    private static void MakeRunnable(string file)
    {
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(file, File.GetUnixFileMode(file) | UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute);
    }

    // The zip, the program unpacked (about 2.3 times the zip) in the work folder and once more in its own folder
    private static void Room(long bytes, bool windows)
    {
        void Need(string folder, double wanted)
        {
            if (Disk.FreeBytes(folder) is { } free && free < wanted)
                throw new IOException(L.F("Il disco {0} è quasi pieno ({1:0} MB liberi): per l'aggiornamento ne servono circa {2:0}. Libera spazio e riprova.", Disk.NameOf(folder), free / 1e6, wanted / 1e6));
        }
        if (!windows) { Need(Path.GetDirectoryName(LinuxLauncher.AppImage!)!, bytes * 1.2); return; }
        bool same = string.Equals(Path.GetPathRoot(UpdateInstall.Folder), Path.GetPathRoot(ProgramFolder), StringComparison.OrdinalIgnoreCase);
        Need(UpdateInstall.Folder, bytes * (same ? 6 : 3.6));
        if (!same) Need(ProgramFolder, bytes * 2.5);
    }

    // ------------------------------------------------------------------ a newer one from its sources

    /// <summary>
    /// The sources of <paramref name="newer"/> taken with git and built on this PC, in a window of their own that says what it
    /// does (tools\aggiorna-da-sorgenti.ps1). Ripieno goes on meanwhile; the script waits for it to be closed, then puts the
    /// new one in its place. The user's own folder of the sources is not touched.
    /// </summary>
    public static void BuildHere(NewerRipieno newer)
    {
        string root = SourcesOf(ProgramFolder) ?? throw new DirectoryNotFoundException(ProgramFolder);
        UpdateInstall.Clean(ProgramFolder);
        var start = new System.Diagnostics.ProcessStartInfo("powershell.exe") { UseShellExecute = true, WorkingDirectory = root };
        foreach (string a in new[] { "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", Path.Combine(root, "tools", BuildScript),
            "-Versione", newer.Version, "-Programma", ProgramFolder, "-Lavoro", OrganSession.WorkFolder }) start.ArgumentList.Add(a);
        System.Diagnostics.Process.Start(start)?.Dispose();
    }

    // ------------------------------------------------------------------ the words

    public static string Title(NewerRipieno newer) => L.F("È uscita la versione {0} di Ripieno", newer.Version);
    public static string Question(NewerRipieno newer) => L.F("Ora hai la {0}.", AppInfo.Version) + " " + (!CanUpdate(newer)
        ? L.T("Questa copia non può aggiornarsi da sola: dalla pagina della versione nuova la scarichi, o ne prendi i sorgenti.")
        : Copy == RipienoCopy.BuiltHere
            ? L.T("Questa copia l'hai compilata tu: Ripieno scarica i sorgenti della versione nuova e li compila su questo computer, senza scaricare programmi già pronti. Ci vogliono alcuni minuti, intanto puoi continuare a suonare; modifiche tue ai sorgenti non ci saranno. La tua cartella dei sorgenti resta com'è.")
            : L.F("Ripieno la scarica ({0:0} MB), controlla che sia integra e si riapre aggiornato. Impostazioni, organi e canti restano; la versione di prima viene conservata.", (newer.File?.Bytes ?? 0) / 1e6));
    public static string Update => L.T("Aggiorna ora");
    public static string News => L.T("Che cosa c'è di nuovo");
    public static string OpenPage => L.T("Apri la pagina della versione nuova");
    public static string Later => L.T("Più tardi");
    public static string SkipTick(NewerRipieno newer) => L.F("Salta la versione {0}: non chiedermelo più", newer.Version);
    public static string Fetching => L.T("Scarico la versione nuova di Ripieno");
    public static string Failed => L.T("Aggiornamento non riuscito");
    public static string Building => L.T("Si è aperta una finestra che compila la versione nuova. Quando ha finito te lo dice: chiudi Ripieno e si riapre aggiornato.");
    public static string NotAsked(string why) => L.F("Non riesco a sapere qual è l'ultima versione: {0}", why);
    public static string UpToDate => L.F("Hai già l'ultima versione di Ripieno ({0}).", AppInfo.Version);
    public static string LookNow => L.T("Cerca aggiornamenti…");
    public static string Looking => L.T("Cerco aggiornamenti");
    public static string LookLabel => L.T("Avvisami quando esce una versione nuova");
    public static string LookTip => L.T("All'avvio Ripieno chiede a GitHub il numero dell'ultima versione. Non manda niente di tuo, e senza internet non dice niente.");
}
