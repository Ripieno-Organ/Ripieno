using Ripieno.Player.Engine.Loading;
using Ripieno.Player.Engine.Sound;

namespace Ripieno.Player.Services;

/// <summary>
/// Every loading choice of an organ, one row each, as the loading page lists them under the bar (both programs: WPF
/// MainWindow.LoadingSpecs, Avalonia Pages/LoadingPage), so it is clear what is being read and how.
/// </summary>
public static class LoadingSpecs
{
    /// <summary>The rows for <paramref name="path"/>; the microphones are known only once the loader has planned them.</summary>
    /// <param name="promisedBytes">Memory the samples take with these choices (<see cref="LoadChoices.Promised"/>); 0 while not known.</param>
    /// <param name="channels">The channels the card is playing with (AudioOutput.Channels); 0 = no card, no «Casse» row.</param>
    public static IReadOnlyList<(string Label, string Value)> Rows(PlayerSettings settings, string path, long promisedBytes = 0, int channels = 0)
    {
        var load = settings.LoadFor(path);
        var rows = new List<(string, string)>
        {
            (L.T("Risoluzione"), load.FullResolution ? L.T("24 bit, piena qualità") : L.T("16 bit (un terzo di memoria in meno sui set a 24 bit)")),
            (L.T("Canali"), load.LoadStereoAsMono ? L.T("stereo caricato in mono (metà memoria)") : L.T("come registrati (stereo resta stereo)")),
            (L.T("Stereo simulato"), !settings.AudioFor(path).SimulatedStereoOn ? L.T("no, spento nelle impostazioni dell'organo")
                : load.LoadStereoAsMono ? L.T("sì, su tutte le canne: il mono viene aperto a destra e sinistra") : L.T("solo sulle canne registrate in mono")),
            (L.T("Microfoni"), Microphones(load.Microphones)),
        };
        // Which ones: InventedMicrophones, by the microphones the organ was recorded with (saved the closest first)
        var invented = load.FarMicrophone ? InventedMicrophones.NamesFor(load.Microphones?.Keys.ToList()) : [];
        if (invented.Count > 0) rows.Add((LoadChoices.FarTitle, string.Join(", ", invented) + ": " + LoadChoices.FarLoaded));
        rows.Add((L.T("Compressione"), load.SampleCompression switch
        {
            CompressionMode.On => L.F("sì, code dei rilasci {0}", CompressionName(load.CompressionKbps)),
            CompressionMode.Off => L.T("no, tutto in RAM senza compressione"),
            _ => L.T("solo se la memoria non basta, senza perdita"),
        }));
        rows.Add((CacheLabel, Cache(settings, path, promisedBytes)));
        rows.Add((DiskLabel, Disk(settings, path)));
        if (channels > 0) rows.Add((L.T("Casse"), Speakers(settings, path, channels)));
        return rows;
    }

    /// <summary>
    /// Stereo or surround, and what plays behind with these microphones (6 Dec 2026, user: «quando ci sarà il surround lo
    /// indicherai in fase di caricamento?»). Decided by <see cref="SurroundRouting.For"/>, the one owner, fed with the
    /// microphones chosen: real ones as loaded, simulated ones as simulated.
    /// </summary>
    public static string Speakers(PlayerSettings settings, string path, int channels)
    {
        if (SurroundRouting.RearChannels(channels).Length == 0) return L.T("stereo, due casse");
        string system = channels switch { 4 => "4.0", 6 => "5.1", 8 => "7.1", _ => channels.ToString(System.Globalization.CultureInfo.InvariantCulture) };
        if (settings.AudioFor(path).AllStereo) return L.F("surround {0}, ma tutto davanti: «Tutto in stereo» è acceso per questo organo", system);
        var mics = settings.LoadFor(path).Microphones;
        var labels = mics?.Keys.ToList() ?? [];
        var routing = SurroundRouting.For(channels, false, labels, labels.Select(l => mics![l] == MicMode.Real).ToList(),
            labels.Where(l => mics![l] == MicMode.Simulated).ToList());
        return routing.Behind.Length == 0
            ? L.F("surround {0}: questo organo non ha microfoni posteriori, suona tutto davanti", system)
            : L.F("surround {0}: dietro suona {1}", system, routing.Behind);
    }

    public static string CacheLabel => L.T("Cache");

    public static string DiskLabel => L.T("Disco");

    /// <summary>
    /// The disk the samples are read from: the cache's when the organ has one, else the organ's own (28 Dec 2026, user:
    /// «disco, modello, tipo e velocità» while the organ loads). What the disk is comes from <see cref="Ripieno.Core.Io.DiskDevice"/>,
    /// the one owner; the speed is added by the page while it reads (<see cref="DiskWithSpeed"/>).
    /// </summary>
    public static string Disk(PlayerSettings settings, string path) =>
        Ripieno.Core.Io.DiskDevice.Text(settings.LoadFor(path).WholeOrganCache && OrganSession.PackageOf(path) is { } package ? package : path);

    /// <summary>Under this the speed is not said: the first moments say nothing.</summary>
    private const double SpeedAfterSeconds = 1;

    /// <summary>
    /// The disk row with the speed of the load so far: the bytes taken from the disk over the time gone. It is the speed of
    /// the LOAD (the cache is decoded as it is read), not the most the disk can give: said so, or a fast disk looks broken.
    /// Once the files are read (the live stops are being prepared) the last speed stays.
    /// </summary>
    public static string DiskWithSpeed(string disk, LoadProgress? progress, TimeSpan elapsed, string shown)
    {
        if (progress == null || progress.ReadBytes <= 0 || elapsed.TotalSeconds < SpeedAfterSeconds) return disk;
        if (progress.Preparing || progress.FilesDone >= progress.FilesTotal) return shown.Length > 0 ? shown : disk;
        return disk + " · " + L.F("{0} MB/s di caricamento", (progress.ReadBytes / 1e6 / elapsed.TotalSeconds).ToString("0", L.Culture));
    }

    /// <summary>
    /// The «Cache» row. The cache holds the whole organ at the highest quality (every microphone, 24 bit, stereo); a loading
    /// reads only what its choices need, so the row says what these choices take (6 Dec 2026, user: it said 27.59 GB, the
    /// whole cache, while only one microphone of three was loaded). The number is the settings page's and the card's,
    /// fixed, not a second progress (6 Dec 2026, user: the bytes read from disk, 3.84 GB, ran beside the 3.6 GB in RAM).
    /// Memory and disk are said apart: the cache is compressed, so the memory can be the larger one (22 Dec 2026: «2,03 GB dei 0,92 GB»).
    /// </summary>
    public static string Cache(PlayerSettings settings, string path, long promisedBytes)
    {
        var load = settings.LoadFor(path);
        if (!load.WholeOrganCache) return L.T("no, campioni letti dai file WAV");
        string? package = OrganSession.PackageOf(path);
        if (package == null) return L.T("primo caricamento: letti dai WAV; poi, mentre suoni, Ripieno fa la cache con tutto l'organo alla qualità massima");
        string whole = Gb(OrganSession.WholeBytes(package));
        if (promisedBytes <= 0) return L.F("sì, dalla cache ({0} con tutto l'organo): si legge solo quello che serve a questi microfoni e a questa qualità", whole);
        return load.OnDemand
            ? L.F("sì, {0} in memoria (cache su disco {1}): solo l'inizio dei campioni dei microfoni veri, il resto mentre suoni", Gb(promisedBytes), whole)
            : L.F("sì, {0} in memoria (cache su disco {1}): solo i microfoni veri, alla qualità scelta", Gb(promisedBytes), whole);
    }

    /// <summary>True when the rows can still change: the loader has not planned the microphones yet.</summary>
    public static bool MicrophonesPending(PlayerSettings settings, string path) => settings.LoadFor(path).Microphones == null;

    public static string CompressionName(int kbps) => kbps <= 0 ? L.T("senza perdita") : L.F("Opus {0} kbps, piccola perdita di qualità", kbps);

    private static string Microphones(IReadOnlyDictionary<string, MicMode>? choice)
    {
        if (choice == null || choice.Count == 0) return L.T("uno solo (set registrato con un microfono)");
        string Names(MicMode mode) => string.Join(", ", choice.Where(c => c.Value == mode).Select(c => L.T(c.Key)));
        int real = choice.Count(c => c.Value == MicMode.Real), simulated = choice.Count(c => c.Value == MicMode.Simulated);
        int off = choice.Count - real - simulated;
        var parts = new List<string> { L.F("{0} veri ({1})", real, Names(MicMode.Real)) };
        if (simulated > 0) parts.Add(L.F("{0} simulati ({1})", simulated, Names(MicMode.Simulated)));
        if (off > 0) parts.Add(L.F("{0} spenti", off));
        return L.F("{0} nel set: {1}", choice.Count, string.Join(" · ", parts));
    }

    private static string Gb(long bytes) => $"{bytes / 1073741824.0:0.00} GB";
}
