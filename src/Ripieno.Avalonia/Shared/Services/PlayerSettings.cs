using System.IO;
using System.Text.Json;
using Ripieno.Player.Engine.Midi;

namespace Ripieno.Player.Services;

/// <summary>
/// Windows: WASAPI (shared/exclusive) and ONE ASIO host (PortAudio, the one the native engine drives).
/// Linux/macOS: the value is ignored, the system's PortAudio host is used (ALSA/JACK/PulseAudio, Core Audio).
/// Saved as numbers in settings.json: the removed values 3 (second ASIO), 4 (DirectSound), 5 (WaveOut) are mapped
/// by <see cref="PlayerSettings.Migrate"/> (21 Nov 2026).
/// </summary>
public enum AudioDriver { WasapiShared, WasapiExclusive, Asio }

/// <summary>How the score read while playing is shown: the paper sliding under a line, pages that stand still, rows that climb one at a time, pages turned half at a time, or two pages side by side as an open book.</summary>
public enum ScoreSheet { Scroll, Pages, Rows, Halves, Book }

/// <summary>Everything the player remembers between runs, in %AppData%\Ripieno\settings.json.</summary>
public sealed class PlayerSettings
{
    public List<string> LibraryFolders { get; set; } = new();
    public List<RecentOrgan> RecentOrgans { get; set; } = new();

    /// <summary>The scores and cantos last opened or saved in the Editor partiture, newest first (5 Dec 2026, user: «i recenti»).</summary>
    public List<string> RecentScores { get; set; } = new();

    /// <summary>The starred cantos, by file name (11 Dec 2026): read and written only through <see cref="Services.FavouriteCanti"/>.</summary>
    public List<string> FavouriteCanti { get; set; } = new();

    /// <summary>Cantos renamed with «Nome…», old file name -> new one (19 Dec 2026): read and written only through <see cref="Services.CantoLibrary"/>.</summary>
    public Dictionary<string, string> RenamedCanti { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The organ loaded when the program starts (with its own saved settings); null = start on the library.</summary>
    public string? StartupOrgan { get; set; }

    /// <summary>The main window was left on the full screen: it opens there again (27 Dec 2026, user). Written only by the
    /// user's own choice (F11, «Schermo intero»), never by a page that takes the screen for a while.</summary>
    public bool FullScreen { get; set; }

    /// <summary>Ripieno's entry in the menu and icon on the desktop of a Linux: null = not decided yet (the first start makes
    /// them), false = taken away by the user. <see cref="LinuxLauncher"/> is the owner and the only writer.</summary>
    public bool? Launcher { get; set; }

    /// <summary>At the start Ripieno asks GitHub which version is the last (30 Dec 2026). <see cref="ProgramUpdate"/> reads it.</summary>
    public bool LookForUpdates { get; set; } = true;

    /// <summary>The version the user ticked to skip: not asked about again at the start, the next one is. Written by <see cref="ProgramUpdate.Skip"/>.</summary>
    public string? SkippedVersion { get; set; }

    // The first start's audio (9 Dec 2026, the user): WASAPI exclusive (low latency; AudioOutput falls back to shared
    // when the card refuses it), automatic rate, 512 frames
    public AudioDriver Driver { get; set; } = AudioDriver.WasapiExclusive;
    public string? AudioDevice { get; set; }
    /// <summary>
    /// The output rate; 0 = automatic (9 Dec 2026, the user, the default): the rate the card is set to in Windows (or
    /// the ASIO driver's own), so nothing converts it and a card fixed at 96 kHz just works.
    /// </summary>
    public int SampleRate { get; set; }

    /// <summary>The rate to reckon with before the card is open: the one chosen, 48 kHz when automatic.</summary>
    public int ExpectedRate => SampleRate > 0 ? SampleRate : 48000;
    public int BufferFrames { get; set; } = 512;

    /// <summary>
    /// Surround (6 Dec 2026): Auto = by itself when Windows says the device has the speakers; the rest forces stereo or
    /// that many channels. What it means is all in <see cref="Engine.Sound.SurroundRouting"/>.
    /// </summary>
    public Engine.Sound.SurroundMode Surround { get; set; }
    public int MaxPolyphony { get; set; } = 4096;

    /// <summary>Threads that mix the voices, the audio thread included: 0 = all the cores (at most 9), 1 = the audio thread alone.</summary>
    public int MixThreads { get; set; }

    public double MasterVolumeDb { get; set; } = -12;

    /// <summary>
    /// Every organ at the same loudness (Engine.Sound.OrganLevel.PlayTrimDb), raised or lowered; off = the older way, only
    /// turned down when its full organ would reach the limiter (9 Dec 2026, the user: the same slider, the same loudness,
    /// and the old way back if it gives trouble).
    /// </summary>
    public bool SameLevelForAll { get; set; } = true;

    /// <summary>
    /// The wind lanes of the engine (<c>SoundEngine.WindLanes</c>, windlane.rs): the pipes of a windchest that copy their
    /// frames are summed and retuned by the wind once. Off until the user has heard it (30 Dec 2026).
    /// </summary>
    public bool WindLanes { get; set; }

    /// <summary>
    /// The tuning baked into the samples when an organ is loaded (<c>Sound.Baking</c>), kept between loads in the work
    /// folder (<c>BakedCache</c>). Off until the user has heard it (30 Dec 2026).
    /// </summary>
    public bool Baking { get; set; }

    /// <summary>Once: the per-organ volumes set to make up for the old levels are dropped when the same level came (9 Dec 2026).</summary>
    public bool LevelsEvened { get; set; }

    /// <summary>
    /// What the engine may give up when the computer cannot keep up: Automatic (balanced, default)
    /// steps the sound down only when a dropout is coming; Maximum never; Performance from the start.
    /// </summary>
    /// <summary>The user's choice: Automatic, Performance or Maximum (the finest filter, since 29 Dec 2026). Anything
    /// else saved (the «Massima qualità» of before 11 Dec 2026, value 1, which never reduced and crackled on heavy
    /// organs) is Automatic.</summary>
    public Engine.Sound.QualityMode Quality
    {
        get;
        set => field = value is Engine.Sound.QualityMode.Performance or Engine.Sound.QualityMode.Maximum ? value : Engine.Sound.QualityMode.Automatic;
    } = Engine.Sound.QualityMode.Automatic;

    /// <summary>
    /// «Apri un canto/musica» of the Partitura (19 Dec 2026, user: «dà più scelte possibili all'utente»): what moves the
    /// score read while playing, how the sheet is shown, and whether the place reached is marked. Read by ScoreView.
    /// </summary>
    public ReadAlongAdvance ReadAdvance { get; set; } = ReadAlongAdvance.Melody;

    /// <inheritdoc cref="ReadAdvance"/>
    public ScoreSheet ReadSheet { get; set; } = ScoreSheet.Scroll;

    /// <inheritdoc cref="ReadAdvance"/>
    public bool ReadMarker { get; set; } = true;

    /// <summary>
    /// The staves of a piece read while playing that the organist does NOT play (a soloist, the choir), by the piece's
    /// name: they are drawn but never waited for (19 Dec 2026, user: «fai la scelta di quali righi suoni»). Owner: ScoreView.
    /// </summary>
    public Dictionary<string, List<string>> ReadStavesLeftOut { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Transposer, semitones -12..+12 applied to the notes coming from the MIDI keyboards (GrandOrgue-style).</summary>
    public int TransposeSemitones { get; set; }

    /// <summary>
    /// The loading choices (bits, mono, compression, cache, microphones) are per organ (<see cref="OrganLoads"/>); these
    /// four stay only to read a settings file written before 29 Oct 2026, see <see cref="Migrate"/>.
    /// </summary>
    public int SampleBits { get; set; } = 24;
    public bool LoadStereoAsMono { get; set; }
    public Engine.Loading.CompressionMode SampleCompression { get; set; } = Engine.Loading.CompressionMode.Auto;
    public int CompressionKbps { get; set; } = 192;
    public bool WholeOrganCache { get; set; } = true;

    /// <summary>For a set recorded with one microphone: a far one is simulated from it.</summary>
    public bool FarMicrophone { get; set; }

    /// <summary>The last loading choices made: an organ loaded for the first time starts from them.</summary>
    public OrganLoad? LastLoad { get; set; }

    /// <summary>Per organ file: how its samples are loaded; changing them takes a reload.</summary>
    public Dictionary<string, OrganLoad> OrganLoads { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Releases start in phase with the attack (GrandOrgue's release alignment).</summary>
    public bool ReleaseAlignment { get; set; } = true;

    /// <summary>GrandOrgue's release tail length (ms): releases fade out after it; 0 = whole release.</summary>
    public int ReleaseTailMs { get; set; }

    /// <summary>
    /// Ripieno's own blower for the organs whose set has none, switched on in General Settings from 8 to 10 Dec 2026. Since
    /// then each organ chooses its blower (<see cref="OrganAudio.Blower"/>): this and <see cref="RipienoBlowerVoice"/> are
    /// only read by <see cref="OrganBlower.Decide"/> for an organ saved before, never written.
    /// </summary>
    public bool RipienoBlower { get; set; }

    /// <summary>The voice of <see cref="RipienoBlower"/> (by key), kept for the organs saved before 10 Dec 2026.</summary>
    public string? RipienoBlowerVoice { get; set; }

    /// <summary>
    /// Theme of the generated console, and the stop orientation chosen for it (null = the theme's own).
    /// These and the keyboard settings below are the last choices made: an organ opened for the
    /// first time starts from them, then keeps its own in <see cref="OrganViews"/>.
    /// </summary>
    public string? ThemeName { get; set; }
    public Engine.Layout.StopOrientation? ThemeOrientation { get; set; }

    /// <summary>Size of the keyboards tab, as a share of the largest that fits (0.3 .. 1).</summary>
    public double KeyboardScale { get; set; } = 0.75;

    /// <summary>Look of the keyboards tab (keyboards, pedalboard and console around them).</summary>
    public string? KeyboardThemeName { get; set; }

    /// <summary>The pedalboard chosen apart from the keyboards (null = the keyboards' own).</summary>
    public string? PedalboardThemeName { get; set; }

    /// <summary>The theme whose background the console is painted on (null = the stops' theme's own).</summary>
    public string? GroundThemeName { get; set; }

    /// <summary>The themed console draws keyboards, pistons and pedalboard in its centre.</summary>
    public bool ConsoleKeyboards { get; set; } = true;

    /// <summary>What the live 3D organ draws (reflections, shadows, wood relief, resolution): lighter for a weak graphics card.</summary>
    public Controls.Organ3D.Quality3D Console3DQuality { get; set; } = new();


    /// <summary>The graphics card measured with Ripieno's own 3D (null = not yet): its answer chose <see cref="Console3DQuality"/> once.</summary>
    public Controls.Organ3D.Own3DTrial? Own3DCard { get; set; }

    /// <summary>The hash-named measure folders left beside the packages by versions before 0.6.16 were swept once (8 Nov 2026).</summary>
    public bool MeasureFoldersSwept { get; set; }

    /// <summary>The repertoire the virtual organist had on the stand last time (RepertoireStore), or null.</summary>
    public string? LastRepertoire { get; set; }

    /// <summary>Where the "Scegli MIDI" dialog of the organist opens, the folder of the last file chosen.</summary>
    public string? MidiFolder { get; set; }

    /// <summary>Where «Carica nuovo organo» opens: the folder of the last organ (or archive) imported, so it never lands in the hymns.</summary>
    public string? ImportOrganFolder { get; set; }

    /// <summary>
    /// The hymn archive (6 Nov 2026, page Cartelle): Canti\Momento\Tempo. Choosing the song of a moment opens
    /// its folder here; null = the folder of the last file chosen.
    /// </summary>
    public string? SongsFolder { get; set; }

    /// <summary>
    /// Where the organ packages (.ripieno) and the measures of every organ are kept; null = «Cache» in <see cref="DataFolder"/>
    /// (6 Nov 2026, page Cartelle).
    /// </summary>
    public string? CacheFolder { get; set; }

    /// <summary>The data folders were made once (Canti, Organi, Cache in <see cref="DataFolder"/>): never forced again.</summary>
    public bool DataFoldersMade { get; set; }

    /// <summary>The pieces shipped with Ripieno were put into the archive, or it was the user's own: never again (<see cref="ShippedCanti"/>).</summary>
    public bool ShippedCantiDone { get; set; }

    /// <summary>«Non dirmelo più» ticked on the notice that archives need no unpacking (28 Dec 2026, OrganImportFlow.NoUnpackingText).</summary>
    public bool NoUnpackingNoticeOff { get; set; }

    /// <summary>"it", "en", "hu"... (12 Nov 2026, the codes of Languages); null until the first start asked it.</summary>
    public string? Language { get; set; }

    /// <summary>
    /// Ripieno's data folder, Documenti\Ripieno (6 Nov 2026, user's choice; renamed 12 Nov): Canti, Organi, Cache and
    /// Registrazioni inside. Every one can be moved from Impostazioni › Cartelle.
    /// </summary>
    public static string DataFolder => DataFolderMove.DocumentsFolder;

    /// <summary>The song archive made at the first start, «Canti» in <see cref="DataFolder"/>.</summary>
    public static string DefaultSongsFolder => Path.Combine(DataFolder, "Canti");

    /// <summary>
    /// Where the organ packages live: «Organi» in <see cref="DataFolder"/>, the same folder the library reads (8 Nov 2026, user:
    /// the .ripieno is both cache and organ, so there is no separate Cache folder any more). <see cref="CacheFolder"/> is ignored.
    /// </summary>
    public string CacheRoot => string.IsNullOrWhiteSpace(PackagesFolder) ? DefaultPackagesFolder : PackagesFolder;

    /// <summary>
    /// The default packages folder, «RipienoCache» in <see cref="DataFolder"/> (14 Nov 2026, user: the packages are caches, so
    /// the folder says so; it was «Organi»). <see cref="MakeDataFolders"/> renames an old «Organi» folder.
    /// </summary>
    public const string PackagesFolderName = "RipienoCache";
    public static string DefaultPackagesFolder => Path.Combine(DataFolder, PackagesFolderName);
    public static string OldPackagesFolder => Path.Combine(DataFolder, "Organi");

    /// <summary>
    /// Where new packages are written, chosen in Impostazioni › Cartelle; null = «Organi» in <see cref="DataFolder"/>
    /// (11 Nov 2026, user: Noordbroek filled C: while E: had 165 GB free, «perché usa c:?»). Packages already made stay
    /// where they are and are still read (their folder stays among the organ folders).
    /// </summary>
    public string? PackagesFolder { get; set; }

    /// <summary>The user chose the default folder by hand (<see cref="PackagesFolder"/> null): another with caches inside is not taken in its place.</summary>
    public bool DefaultCachesChosen { get; set; }

    /// <summary>
    /// The folders where packages live (12 Nov 2026, user: an import asks which one when there are more): the packages folder
    /// first, then every reachable organ folder that holds a .ripieno (folders of .organ files and samples are not offered).
    /// </summary>
    public IReadOnlyList<string> PackageFolders()
    {
        var list = new List<string> { CacheRoot };
        foreach (string folder in LibraryFolders)
            try
            {
                if (list.Any(f => string.Equals(Path.GetFullPath(f), Path.GetFullPath(folder), StringComparison.OrdinalIgnoreCase))) continue;
                if (Directory.Exists(folder) && Directory.EnumerateFiles(folder, "*" + Ripieno.Player.Engine.Loading.WholeOrganPack.Extension).Any()) list.Add(folder);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { }
        return list;
    }

    /// <summary>The first organ folder of the user's own (not Documenti\…\Organi) that holds Ripieno packages, or null.</summary>
    internal string? OwnPackagesFolder()
    {
        string fallback = Path.GetFullPath(DefaultPackagesFolder);
        foreach (string folder in LibraryFolders)
            try
            {
                if (string.Equals(Path.GetFullPath(folder), fallback, StringComparison.OrdinalIgnoreCase) || !Directory.Exists(folder)) continue;
                if (Directory.EnumerateFiles(folder, "*" + Ripieno.Player.Engine.Loading.WholeOrganPack.Extension).Any()) return folder;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { }
        return null;
    }

    /// <summary>Renames the old default «Organi» folder to «RipienoCache» once, and the organ folder list with it.</summary>
    private void RenameOldOrganiFolder()
    {
        string old = OldPackagesFolder, now = DefaultPackagesFolder;
        try
        {
            // Both there: «Organi» is a folder the user made, with organs of their own; it stays, and stays listed (30 Dec 2026)
            if (Directory.Exists(old) && Directory.Exists(now)) return;
            // Only the one Ripieno made, with its caches inside, takes the new name
            if (Directory.Exists(old))
            {
                if (!Directory.EnumerateFiles(old, "*" + Ripieno.Player.Engine.Loading.WholeOrganPack.Extension).Any()) return;
                Directory.Move(old, now);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AudioLoadLog.AppendError("cartella Organi non rinominata in " + PackagesFolderName, ex);
            return;
        }
        bool changed = false;
        for (int i = 0; i < LibraryFolders.Count; i++)
            if (string.Equals(Path.GetFullPath(LibraryFolders[i]), Path.GetFullPath(old), StringComparison.OrdinalIgnoreCase))
            {
                if (LibraryFolders.Contains(now, StringComparer.OrdinalIgnoreCase)) LibraryFolders.RemoveAt(i--);
                else LibraryFolders[i] = now;
                changed = true;
            }
        if (PackagesFolder != null && string.Equals(Path.GetFullPath(PackagesFolder), Path.GetFullPath(old), StringComparison.OrdinalIgnoreCase))
        {
            PackagesFolder = null;
            changed = true;
        }
        if (changed) Save();
    }

    /// <summary>Moves the packages left in the old «Cache» folders into «Organi» (a package already there wins).</summary>
    private void MoveOldPackagesToOrgani()
    {
        string target = CacheRoot;
        var olds = new List<string> { Path.Combine(DataFolder, "Cache") };
        if (!string.IsNullOrWhiteSpace(CacheFolder)) olds.Add(CacheFolder);
        foreach (string old in olds.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (string.Equals(Path.GetFullPath(old), Path.GetFullPath(target), StringComparison.OrdinalIgnoreCase) || !Directory.Exists(old)) continue;
            try
            {
                foreach (string file in Directory.GetFiles(old, "*" + Ripieno.Player.Engine.Loading.WholeOrganPack.Extension))
                {
                    string to = Path.Combine(target, Path.GetFileName(file));
                    if (!File.Exists(to)) File.Move(file, to);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                AudioLoadLog.AppendError("pacchetti non spostati da " + old, ex);
            }
        }
    }

    /// <summary>
    /// The first time: makes Canti, Organi and Cache in the data folder, lists Organi among the organ folders and takes
    /// Canti as the hymn archive when none was chosen. Folders chosen before are left as they are.
    /// </summary>
    public void MakeDataFolders()
    {
        // The organ folder the user set up is where packages go (11 Nov 2026, user: «devi usare quella cartella impostata su
        // Ripieno»): the first of their own organ folders that already holds packages, unless one was chosen in Cartelle
        RenameOldOrganiFolder();
        if (string.IsNullOrWhiteSpace(PackagesFolder) && !DefaultCachesChosen && OwnPackagesFolder() is { } own)
        {
            PackagesFolder = own;
            Save();
        }
        try { Directory.CreateDirectory(CacheRoot); MoveOldPackagesToOrgani(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { AudioLoadLog.AppendError("cartella Organi non creata", ex); }
        if (DataFoldersMade) return;
        try
        {
            string songs = DefaultSongsFolder, organs = DefaultPackagesFolder;
            Directory.CreateDirectory(songs);
            SongsFolder ??= songs;
            // 14 Nov 2026, user: with the packages in a folder of their own (D:\RipienoCache) an empty «RipienoCache» in
            // Documenti beside it is only confusing: the default one is listed only when no packages folder was chosen
            if (string.IsNullOrWhiteSpace(PackagesFolder))
            {
                Directory.CreateDirectory(organs);
                if (!LibraryFolders.Contains(organs, StringComparer.OrdinalIgnoreCase)) LibraryFolders.Add(organs);
            }
            DataFoldersMade = true;
            Save();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AudioLoadLog.AppendError("cartelle dei dati non create in " + DataFolder, ex);
        }
    }


    /// <summary>Obsolete general choice (before 11 Nov 2026): what an organ without its own <see cref="OrganView.HomeShowsLastUse"/> shows.</summary>
    public bool HomeShowsLastUse { get; set; }

    /// <summary>Per organ file: how its console looks (theme, orientation, keyboards, tab shown).</summary>
    public Dictionary<string, OrganView> OrganViews { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>MIDI input devices to open, by name; empty = all.</summary>
    public List<string> MidiDevices { get; set; } = new();

    /// <summary>What the "Registra" button produces.</summary>
    public RecordingOptions Recording { get; set; } = new();

    public MetronomeOptions Metronome { get; set; } = new();

    /// <summary>The computer's keys play a keyboard of the organ (see <see cref="Services.ComputerKeyboard"/>).</summary>
    public bool ComputerKeyboardOn { get; set; }

    /// <summary>Which manual they play: its index in the organ, -1 = the first one with keys.</summary>
    public int ComputerKeyboardManual { get; set; } = -1;

    /// <summary>
    /// The keyboard of the user's console the computer's keys play, chosen with «Premi un tasto…» on its drawn keyboard
    /// (21 Nov 2026): 0 = the pedalboard, 1.. = «Tastiera n», -1 = the first keyboard. Valid for every organ: an organ with
    /// fewer keyboards takes the highest it has.
    /// </summary>
    public int ComputerKeyboardNumber { get; set; } = -1;

    /// <summary>Octaves above (+) or below (-) the middle one, -2..+2.</summary>
    public int ComputerKeyboardOctave { get; set; }

    /// <summary>
    /// Per organ file, per piece played from the bar («Suona MIDI…», full path): the stops drawn when it last started from
    /// the beginning, as OrganSession.CaptureRegistration gives them (11 Dec 2026, the user: the Passacaglia needs its own
    /// registration on each organ). Drawn again when the piece is opened on that organ.
    /// </summary>
    public Dictionary<string, Dictionary<string, string[]>> SongRegistrations { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Per organ file: MIDI channel (1..16, 0 = none) of each manual, in file order. Superseded by <see cref="ManualMidi"/>.</summary>
    public Dictionary<string, int[]> ManualChannels { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>MIDI controller (CC number) of each enclosure, per organ. Superseded by <see cref="EnclosureMidi"/>.</summary>
    public Dictionary<string, int[]> EnclosureControllers { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Per organ file: input device and channel of each manual, in file order.</summary>
    public Dictionary<string, MidiBinding[]> ManualMidi { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The keyboards' MIDI inputs shared by every organ with the same layout (see <see cref="GlobalKey"/>): the real keyboards
    /// do not move between organs, so an organ without its own choice starts from here.
    /// </summary>
    public Dictionary<string, MidiBinding[]> GlobalManualMidi { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Key of a keyboard layout: the number of manuals (pedalboard included) and "p" when there is a pedalboard.</summary>
    public static string GlobalKey(int manualCount, bool hasPedals) => manualCount.ToString(System.Globalization.CultureInfo.InvariantCulture) + (hasPedals ? "p" : "");

    /// <summary>Per organ file: the helps of «Una tastiera sola» the organist chose there (<see cref="OneKeyboard"/>); none kept = all off.</summary>
    public Dictionary<string, OneKeyboard> OneKeyboards { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Per organ file: device, channel and controller of each enclosure.</summary>
    public Dictionary<string, EnclosureMidiBinding[]> EnclosureMidi { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Per organ file: the MIDI message of each drawstop and piston learnt with a right click (one per element).</summary>
    public Dictionary<string, List<ControlMidiBinding>> ControlMidi { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Per organ file: the controller that moves the general volume (<see cref="OrganSession.GeneralVolume"/>) and each division's; only those connected.</summary>
    public Dictionary<string, Dictionary<int, EnclosureMidiBinding>> VolumeMidi { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public static string Folder => DataFolderMove.SettingsFolder;
    private static string FilePath => Path.Combine(Folder, "settings.json");
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    /// <summary>
    /// A mark of 0.7.49-0.9.133, when the samples on demand were lit once on every organ saved before: always written
    /// true (see <see cref="Migrate"/>), read by nothing since «Su richiesta» is lit by hand (14 Dec 2026).
    /// </summary>
    public bool OnDemandOnByDefault { get; set; }

    public static PlayerSettings Load()
    {
        try
        {
            if (Ripieno.Core.Io.SafeFile.Read(FilePath, text => JsonSerializer.Deserialize<PlayerSettings>(text, Json)) is { } settings)
            {
                settings.Migrate();
                return settings;
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            // A damaged settings file must not stop the player: start from defaults. The next save keeps the file that could
            // not be read beside (SafeFile, «.rotto»), to be mended by hand
            AudioLoadLog.AppendError("impostazioni non lette", ex);
        }
        return new PlayerSettings { OnDemandOnByDefault = true, LevelsEvened = true };
    }

    /// <summary>
    /// A settings file from before the per-organ loading page: the global loading choices become the starting ones, every
    /// organ used before keeps them (with its microphones, once kept in the sound settings) without being asked again.
    /// </summary>
    public void Migrate()
    {
        // Removed drivers: the second ASIO host (3) becomes the one ASIO, DirectSound/WaveOut (4, 5) become WASAPI shared
        if (!Enum.IsDefined(Driver)) Driver = (int)Driver == 3 ? AudioDriver.Asio : AudioDriver.WasapiShared;
        // Until 0.9.133 a file without this mark had «Su richiesta» lit on every organ, once. No longer (14 Dec 2026: it
        // is the user's choice, organ by organ); the mark stays written, so an older Ripieno reading this file lights nothing
        OnDemandOnByDefault = true;
        if (LastLoad == null)
        {
            LastLoad = new OrganLoad
            {
                SampleBits = SampleBits, LoadStereoAsMono = LoadStereoAsMono, SampleCompression = SampleCompression,
                CompressionKbps = CompressionKbps, WholeOrganCache = WholeOrganCache,
            };
            foreach (var recent in RecentOrgans)
                if (!OrganLoads.ContainsKey(recent.Path)) OrganLoads[recent.Path] = LastLoad.Copy() with { Chosen = true };
        }
        if (!LevelsEvened)
        {
            // Once: the volumes kept organ by organ made up for organs louder or quieter than the others; with the same
            // level for all they would make them different again, so every organ starts from the general volume, -12 dB
            LevelsEvened = true;
            MasterVolumeDb = -12;
            foreach (var audio in OrganAudios.Values) audio.VolumeDb = null;
        }
        foreach (var (path, audio) in OrganAudios)
        {
            if (audio.Microphones == null) continue;
            if (!OrganLoads.TryGetValue(path, out var load)) OrganLoads[path] = load = LastLoad.Copy() with { Chosen = true };
            load.Microphones ??= audio.Microphones;
            audio.Microphones = null;
        }
    }

    /// <summary>
    /// How an organ's samples are loaded; an organ seen for the first time starts from the last choices, not yet confirmed,
    /// but never with «Su richiesta»: that one is lit by hand, organ by organ (14 Dec 2026, user).
    /// </summary>
    public OrganLoad LoadFor(string organPath)
    {
        organPath = LoadKey(organPath);
        if (OrganLoads.TryGetValue(organPath, out var load)) return load;
        return OrganLoads[organPath] = (LastLoad ?? new OrganLoad()).Copy() with { Chosen = false, Microphones = null, Sound = null, OnDemand = false };
    }

    /// <summary>
    /// The cache a load opens for <paramref name="organPath"/> (any variant of the organ, or a plain .organ): the sound
    /// quality chosen in its loading settings, else the first variant there is (samples first). A chosen variant no longer
    /// on the disk falls back, and the audio log says so.
    /// </summary>
    public string VariantToLoad(string organPath)
    {
        string package = organPath.EndsWith(Ripieno.Player.Engine.Loading.WholeOrganPack.Extension, StringComparison.OrdinalIgnoreCase)
            ? organPath
            : Ripieno.Player.Engine.Loading.WholeOrganPack.PackageNextTo(organPath) ?? organPath;
        if (Ripieno.Player.Services.OrganImportFlow.SoundsOf(package) is not { } sounds) return organPath;
        var wanted = OrganLoads.TryGetValue(LoadKey(package), out var load) ? load.Sound : null;
        var (path, kind, fellBack) = sounds.Resolve(wanted);
        if (fellBack)
            AudioLoadLog.AppendNote("qualità del suono", $"{wanted} scelta ma non c'è più per {Path.GetFileName(package)}: apro {kind?.ToString() ?? "nulla"}");
        return path ?? organPath;
    }

    /// <summary>
    /// An organ opened from a package keeps its choices under the package, the library card: 13 Nov 2026 the settings page
    /// (the card, «Su richiesta» on) and the load (the unpacked .organ in Aperti, «Su richiesta» off) read two different
    /// entries, and Litomysl loaded whole until the RAM ran out. The caches of one organ (samples, Fourier fedele, Fourier
    /// ridotto) share one entry, under the samples cache's path (23 Nov 2026, OrganVariants): the page and the load read the
    /// same choices whichever variant is opened.
    /// </summary>
    private static string LoadKey(string organPath) =>
        Ripieno.Player.Engine.Loading.Import.OrganVariants.BaseOf(
            organPath.EndsWith(Ripieno.Player.Engine.Loading.WholeOrganPack.Extension, StringComparison.OrdinalIgnoreCase)
                ? organPath
                : Ripieno.Player.Engine.Loading.WholeOrganPack.PackageNextTo(organPath) ?? organPath);

    /// <summary>The loading choices of this organ go, however it was opened: at its next load they are asked again.</summary>
    public void ForgetLoad(string organPath)
    {
        OrganLoads.Remove(LoadKey(organPath));
        OrganLoads.Remove(organPath);
    }

    /// <summary>Keeps <paramref name="load"/> as this organ's choices and as the start for the next new organ.</summary>
    public void KeepLoad(string organPath, OrganLoad load)
    {
        load.Chosen = true;
        OrganLoads[LoadKey(organPath)] = load;
        LastLoad = load.Copy() with { Microphones = null, Sound = null };
    }

    /// <summary>Set by --confronto (19 Nov 2026): the pictures of the pages are taken beside a Ripieno in use, which owns this file.</summary>
    public static bool ReadOnly { get; set; }

    public void Save()
    {
        if (ReadOnly) return;
        try
        {
            Directory.CreateDirectory(Folder);
            // (aside and swapped: closing Ripieno while it saves must not leave a cut file, which would start from defaults)
            Ripieno.Core.Io.SafeFile.WriteAllText(FilePath, JsonSerializer.Serialize(this, Json));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Not being able to remember the settings is not worth interrupting the music
            AudioLoadLog.AppendError("impostazioni non salvate", ex);
        }
    }

    public Dictionary<string, OrganAudio> OrganAudios { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public OrganAudio AudioFor(string organPath)
    {
        if (!OrganAudios.TryGetValue(organPath, out var audio)) OrganAudios[organPath] = audio = new OrganAudio();
        return audio;
    }

    /// <summary>Range of the volume (top bar and organ settings), dB.</summary>
    // 10 Dec 2026, user: back to +6 (one day at +18): with the same level for every organ no organ needs more, and more
    // only pushed the full organ into the limiter.
    public const double VolumeMinDb = -40, VolumeMaxDb = 6;

    /// <summary>
    /// The volume of an organ (top bar). With <see cref="SameLevelForAll"/> there is one volume, the general one, the same
    /// for every organ (10 Dec 2026, the user: one reference volume; an organ wanted louder or softer has its own gain,
    /// <see cref="OrganAudio.GainDb"/>). Else the organ's own once set, or the last volume used.
    /// </summary>
    public double VolumeFor(string? organPath) => Math.Min(VolumeMaxDb,
        !SameLevelForAll && organPath != null && OrganAudios.TryGetValue(organPath, out var audio) && audio.VolumeDb is { } own ? own : MasterVolumeDb);

    /// <summary>
    /// Keeps <paramref name="db"/> as the general volume and, without <see cref="SameLevelForAll"/>, as the organ's own;
    /// returns it clamped.
    /// </summary>
    public double SetVolume(string? organPath, double db)
    {
        db = Math.Clamp(db, VolumeMinDb, VolumeMaxDb);
        MasterVolumeDb = db;
        if (!SameLevelForAll && organPath != null) AudioFor(organPath).VolumeDb = db;
        return db;
    }

    /// <summary>
    /// The look of an organ's console. An organ seen for the first time starts on the standard look, the first of
    /// everything (first theme with its own background, first keyboards and pedalboard): 30 Nov 2026, user: «non
    /// memorizzare quello delle impostazioni precedenti, imposta tutto il primo di tutto». The one owner of that default.
    /// </summary>
    public OrganView ViewFor(string? organPath)
    {
        if (organPath != null && OrganViews.TryGetValue(organPath, out var saved)) return saved;
        var view = new OrganView();
        if (organPath != null) OrganViews[organPath] = view;
        return view;
    }

    /// <summary>
    /// The Fourier of a composition opened for the first time looks and sounds as the composition is set (30 Dec 2026: one organ,
    /// two sounds); from then on its choices are its own, as those of every organ's Fourier are.
    /// </summary>
    public void StartAs(string fourierOrgan, string compositionOrgan)
    {
        if (!OrganViews.ContainsKey(fourierOrgan) && OrganViews.TryGetValue(compositionOrgan, out var view))
        {
            // on its original console the composition shows that look: here it is simply the organ's
            var look = view.Themed != true && view.Original is { } original ? Views.CompositionConsole.DrawnView(view, original) : view;
            var copy = JsonSerializer.Deserialize<OrganView>(JsonSerializer.Serialize(look)) ?? new OrganView();
            copy.Original = null;
            OrganViews[fourierOrgan] = copy;
        }
        if (!OrganAudios.ContainsKey(fourierOrgan) && OrganAudios.TryGetValue(compositionOrgan, out var audio)
            && JsonSerializer.Deserialize<OrganAudio>(JsonSerializer.Serialize(audio)) is { } same) OrganAudios[fourierOrgan] = same;
    }

    /// <summary>A score or canto opened or saved in the Editor partiture goes first in <see cref="RecentScores"/> (at most 10).</summary>
    public void TouchRecentScore(string path)
    {
        RecentScores.RemoveAll(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase));
        RecentScores.Insert(0, path);
        if (RecentScores.Count > 10) RecentScores.RemoveRange(10, RecentScores.Count - 10);
    }

    public void TouchRecent(string organPath, string name)
    {
        RecentOrgans.RemoveAll(r => string.Equals(r.Path, organPath, StringComparison.OrdinalIgnoreCase));
        RecentOrgans.Insert(0, new RecentOrgan { Path = organPath, Name = name, LastUsed = DateTime.Now });
        if (RecentOrgans.Count > 30) RecentOrgans.RemoveRange(30, RecentOrgans.Count - 30);
    }

    /// <summary>
    /// The channel of each manual. First run: manuals get channels 1, 2, 3... in console order
    /// (first manual above the pedal = 1) and the pedal the next free one.
    /// </summary>
    public int[] ChannelsFor(string organPath, int manualCount, bool hasPedals)
    {
        if (ManualChannels.TryGetValue(organPath, out var saved) && saved.Length == manualCount) return saved;
        return ConsoleMidi.UsualChannels(manualCount, hasPedals);
    }

    /// <summary>The device and channel of each manual; channels saved by older versions listen to any device.</summary>
    public MidiBinding[] ManualBindingsFor(string organPath, int manualCount, bool hasPedals)
    {
        if (ManualMidi.TryGetValue(organPath, out var saved) && saved.Length == manualCount) return saved.ToArray();
        if (FromGlobal(manualCount, hasPedals) is { } shared) return shared;
        return ChannelsFor(organPath, manualCount, hasPedals).Select(c => new MidiBinding(null, c)).ToArray();
    }

    /// <summary>
    /// The keyboards of the general settings - the console the user has at home - for an organ of
    /// <paramref name="manualCount"/> (pedal included), whatever its size (15 Nov 2026, user: «3 tastiere salvate, organo
    /// con 2: la prima in basso e la seconda, poi la pedaliera; la terza non farà nulla»). Null when nothing is saved.
    /// </summary>
    public MidiBinding[]? FromGlobal(int manualCount, bool hasPedals)
    {
        if (manualCount <= 0) return null;
        // One console only (15 Nov 2026): older versions also wrote the layout of each organ opened, «Qualsiasi dispositivo»
        // on its channels, which then beat the user's real console; the largest saved layout is the console, the rest goes
        if (GlobalManualMidi.Count > 1)
        {
            var largest = GlobalManualMidi.OrderByDescending(kv => kv.Value.Length).First();
            GlobalManualMidi.Clear();
            GlobalManualMidi[largest.Key] = largest.Value;
        }
        var console = GlobalManualMidi.FirstOrDefault(kv => kv.Value.Length > 0);
        if (console.Value == null) return null;
        return ConsoleMidi.Onto(console.Value, console.Key.EndsWith('p'), manualCount, hasPedals);
    }

    public EnclosureMidiBinding[] EnclosureBindingsFor(string organPath, int enclosureCount)
    {
        if (EnclosureMidi.TryGetValue(organPath, out var saved) && saved.Length == enclosureCount) return saved.ToArray();
        return ControllersFor(organPath, enclosureCount).Select(cc => new EnclosureMidiBinding(null, 0, cc)).ToArray();
    }

    public int[] ControllersFor(string organPath, int enclosureCount)
    {
        if (EnclosureControllers.TryGetValue(organPath, out var saved) && saved.Length == enclosureCount) return saved;
        return ConsoleMidi.UsualControllers(enclosureCount);
    }
}

/// <summary>What the player remembers of one organ's console between runs.</summary>
/// <summary>Files produced by a recording, and the tempo/metre the MIDI file and the score are written in.</summary>
public sealed class RecordingOptions
{
    /// <summary>The audio file of a take without film: WAV, FLAC or MP3 (1 Dec 2026; was the box «MP3 al posto del WAV»).</summary>
    public RecordingFormat AudioFormat { get; set; }

    /// <summary>Old settings files: «MP3 al posto del WAV» ticked becomes the MP3 format; never written true again.</summary>
    [System.Text.Json.Serialization.JsonPropertyName("Mp3")]
    public bool OldMp3
    {
        get => false;
        set { if (value) AudioFormat = RecordingFormat.Mp3; }
    }

    public bool Midi { get; set; } = true;
    /// <summary>Obsolete: the score is always written with a recording (kept so old settings files still load).</summary>
    public bool Score { get; set; }
    public bool Video { get; set; }
    public double ScoreBpm { get; set; } = 80;
    public int ScoreBeats { get; set; } = 4;
    public int ScoreBeatUnit { get; set; } = 4;

    /// <summary>Where the recordings go (page Cartelle); null = Documenti\Ripieno\Registrazioni.</summary>
    public string? Folder { get; set; }

    /// <summary>
    /// The options of one take (11 Nov 2026, user: the video is chosen at every «Registra»): the film carries the sound, so
    /// with it no audio file is kept beside it (user: «perché ha salvato anche il wav»); without it the audio in its format.
    /// </summary>
    public RecordingOptions Take(bool video)
    {
        var take = (RecordingOptions)MemberwiseClone();
        take.Video = video;
        return take;
    }

    /// <summary>Whether this take needs FFmpeg (a film, FLAC or MP3): Ripieno fetches it first when missing.</summary>
    public bool NeedsFfmpeg => Video || AudioFormat != RecordingFormat.Wav;
}

/// <summary>How one organ sounds, on top of the global audio settings; changed live from the settings page.</summary>
/// <summary>The metronome as last set; applied to the engine's <see cref="Engine.Sound.Metronome"/> whenever audio (re)starts.</summary>
public sealed class MetronomeOptions
{
    public double Bpm { get; set; } = 100;
    public int BeatsPerBar { get; set; } = 4;
    public int BeatUnit { get; set; } = 4;
    public Engine.Sound.MetronomeSubdivision Subdivision { get; set; }
    public bool AccentFirst { get; set; } = true;
    public int SecondaryAccentEvery { get; set; }
    public Engine.Sound.MetronomeSound Sound { get; set; }
    public double Volume { get; set; } = 0.5;
    public int CountInBars { get; set; }
    public bool IncludeInRecording { get; set; }

    public void ApplyTo(Engine.Sound.Metronome m)
    {
        m.Bpm = Bpm; m.BeatsPerBar = BeatsPerBar; m.BeatUnit = BeatUnit; m.Subdivision = Subdivision;
        m.AccentFirst = AccentFirst; m.SecondaryAccentEvery = SecondaryAccentEvery; m.Sound = Sound;
        m.Volume = Volume; m.CountInBars = CountInBars; m.IncludeInRecording = IncludeInRecording;
    }
}

public sealed class OrganAudio
{
    /// <summary>
    /// The volume of the top bar for this organ (dB); null = never set, the organ starts from the last volume used
    /// (<see cref="PlayerSettings.MasterVolumeDb"/>). 23 Nov 2026, user: the volume is kept organ by organ. Read and
    /// written only without <see cref="PlayerSettings.SameLevelForAll"/> (<see cref="PlayerSettings.VolumeFor"/>).
    /// </summary>
    public double? VolumeDb { get; set; }

    /// <summary>Added to the master volume for this organ (dB).</summary>
    public double GainDb { get; set; }

    /// <summary>Tilt in dB: + brighter, - darker; 0 = as recorded.</summary>
    public double BrightnessDb { get; set; }

    /// <summary>Each note starts up to this many cents off, like GrandOrgue (1); 0 = exact.</summary>
    public double RandomDetuneCents { get; set; } = 1;

    /// <summary>Release tail for this organ (ms); null = the global setting.</summary>
    public int? ReleaseTailMs { get; set; }

    /// <summary>Temperament name from Engine.Sound.Temperaments; "Originale" = the sample set's own tuning.</summary>
    public string Temperament { get; set; } = Engine.Sound.Temperaments.OriginalName;

    /// <summary>Overall tuning (diapason) in cents, -100..+100; 0 = as the set (assumed A = 440 Hz).</summary>
    public double PitchCents { get; set; }

    // Reverb (convolution): off by default; the room is a synthetic kind ("Chiesa"...), a bundled
    // real church ("Bundled:<file>") or the user's own WAV ("File" + ReverbIrPath)
    public bool ReverbOn { get; set; }
    public string ReverbRoom { get; set; } = "Chiesa";
    public string? ReverbIrPath { get; set; }
    public double ReverbWetDb { get; set; } = -6;

    /// <summary>Simulated stereo (Engine.Sound.SimulatedStereo, mono samples only) and its width 0..1; on by default.</summary>
    public bool SimulatedStereoOn { get; set; } = true;
    public double StereoWidth { get; set; } = 0.7;
    /// <summary>The simulated stereo with the room (SoundEngine.SimulatedStereoRoom) instead of the plain pan; on by default (21 Nov 2026).</summary>
    public bool StereoRoom { get; set; } = true;

    /// <summary>On a surround system this organ plays all in front all the same (undoes <see cref="Engine.Sound.SurroundRouting"/>'s choice).</summary>
    public bool AllStereo { get; set; }

    /// <summary>Releases cut short by the set go on dying away past their end (Engine.Sound.ReleaseExtension).</summary>
    public bool ReleaseExtensionOn { get; set; }

    /// <summary>Loops that click fade into their start (Engine.Sound.LoopSmoothing).</summary>
    public bool LoopSmoothingOn { get; set; }

    /// <summary>
    /// The organ is turned down by what its full organ needs to stay under the limiter (Engine.Sound.OrganLevel), measured
    /// after each load; on by default. <see cref="MeasuredTrimDb"/> is 0 or negative, null until measured.
    /// </summary>
    public bool AutoLevelOn { get; set; } = true;
    public double? MeasuredTrimDb { get; set; }

    /// <summary>The full organ's peak (dBFS at the reference volume, before the correction), measured with the trim; sets Ripieno's blower level.</summary>
    public double? MeasuredFullDb { get; set; }

    /// <summary>The full organ's RMS (dBFS at the reference volume, before the correction), for the same level on every organ; null until measured.</summary>
    public double? MeasuredRmsDb { get; set; }

    /// <summary>
    /// The RMS of the organ's reference stop alone, its Principale 8' (Engine.Sound.OrganLevel.ReferenceStopLevel; dBFS at
    /// the reference volume, before the correction): the yardstick of the organ with few stops. Null = not measured, or no such stop.
    /// </summary>
    public double? MeasuredStopDb { get; set; }

    /// <summary>Which way of finding the reference stop measured <see cref="MeasuredStopDb"/> (Engine.Sound.OrganLevel.ReferenceStopWay); older = measured again at the next load.</summary>
    public int MeasuredStopWay { get; set; }

    /// <summary>Closing a swell box darkens its division as well as softening it (Engine.Sound.SwellBox); on by default.</summary>
    public bool SwellBoxDarkens { get; set; } = true;

    /// <summary>Last enrichment level set, automatically or by hand; manual tweaks after it are kept as they are.</summary>
    public EnrichmentLevel EnrichmentLevel { get; set; } = EnrichmentLevel.Naturale;

    /// <summary>
    /// The automatic sound enrichment has looked at this organ: it decides once, the first time
    /// the organ is loaded, so whatever the user changes afterwards is never overridden.
    /// </summary>
    public bool EnrichmentDecided { get; set; }

    /// <summary>
    /// Release extension and loop smoothing became always on (they only touch faulty samples):
    /// set once they have been turned on for an organ decided before, so a later manual choice stays.
    /// </summary>
    public bool RepairsAlwaysOn { get; set; }

    /// <summary>Simulated stereo became always on (30 Oct 2026): set once it has been turned on for an organ decided before.</summary>
    public bool StereoAlwaysOn { get; set; }

    /// <summary>
    /// The organ's blower (10 Dec 2026, the user: chosen per organ like the reverb): <see cref="OrganBlower.Off"/>,
    /// <see cref="OrganBlower.Original"/> or a voice of Ripieno's; null until the organ is loaded once
    /// (<see cref="OrganBlower.Decide"/>). Read through <see cref="OrganBlower.Choice"/>.
    /// </summary>
    public string? Blower { get; set; }

    /// <summary>The blower's level («Volume elettroventilatore»), dB, whichever blower plays.</summary>
    public double BlowerDb { get; set; }

    /// <summary>The blower's switch before 10 Dec 2026: read once by <see cref="OrganBlower.Decide"/>, then null and no longer written.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public bool? BlowerOn { get; set; }

    // Noises of the set (drawstop and key actions) at 0 dB like Hauptwerk
    public bool StopNoiseOn { get; set; } = true;
    public double StopNoiseDb { get; set; }
    public bool KeyNoiseOn { get; set; } = true;
    public double KeyNoiseDb { get; set; }

    /// <summary>Level of each microphone of a multi-microphone set (label -> dB, missing = 0); see SoundEngine.SetMicrophoneLevel.</summary>
    public Dictionary<string, double>? MicrophoneLevelsDb { get; set; }

    /// <summary>Where the microphones were kept before 29 Oct 2026; moved to <see cref="OrganLoad.Microphones"/> by <see cref="PlayerSettings.Migrate"/>.</summary>
    public Dictionary<string, Engine.Loading.MicMode>? Microphones { get; set; }
}

/// <summary>
/// How one organ's samples are read into memory: what only a reload can change. Chosen on the loading page before the
/// first load (and whenever the user opens it again), kept per organ.
/// </summary>
public sealed record OrganLoad
{
    /// <summary>24 keeps 24-bit sample sets at full resolution (3 bytes a sample); 16 saves a third of their RAM.</summary>
    public int SampleBits { get; set; } = 24;

    /// <summary>Stereo samples loaded as mono (half the memory and work, no stereo image).</summary>
    public bool LoadStereoAsMono { get; set; }

    /// <summary>
    /// Release tails compressed in RAM: On = up front, as the low rungs of the quality ladder say; Auto = losslessly and only
    /// when the samples would not fit (no tile of its own since 17 Nov 2026: with samples on demand it never acts).
    /// </summary>
    public Engine.Loading.CompressionMode SampleCompression { get; set; } = Engine.Loading.CompressionMode.Auto;

    /// <summary>Opus bitrate of the tails compressed up front (128, 192 or 256 kbps); 0 = lossless. Auto is always lossless.</summary>
    public int CompressionKbps { get; set; } = 192;

    /// <summary>A lossless copy of every sample in the cache folder, read instead of the WAV files from the second load on.</summary>
    public bool WholeOrganCache { get; set; } = true;

    /// <summary>
    /// «Campioni caricati su richiesta»: read from the cache as they are played, only their starts in RAM (10 Nov 2026).
    /// Off unless the user lights it (14 Dec 2026, user: «su richiesta da attivare manualmente non attiva di default»,
    /// after Buckeburg paged and a cold disk left notes waiting); it was on by default from 0.7.49 to 0.9.133.
    /// </summary>
    public bool OnDemand { get; set; }

    /// <summary>For a set recorded with one microphone: a far one is simulated from it. On by default (21 Nov 2026, user): the choice already made for an organ is kept.</summary>
    public bool FarMicrophone { get; set; } = true;

    /// <summary>For a set recorded with several microphones: which are loaded (null = the first one only).</summary>
    public Dictionary<string, Engine.Loading.MicMode>? Microphones { get; set; }

    /// <summary>The user has seen the loading page for this organ: until then, "Carica" opens it first.</summary>
    public bool Chosen { get; set; }

    /// <summary>
    /// «Qualità del suono» (23 Nov 2026): which cache of the organ a load opens - WAV originale, Fourier fedele, Fourier
    /// ridotto. Null = the first there is, samples first (<see cref="PlayerSettings.VariantToLoad"/>).
    /// </summary>
    public Engine.Loading.Import.CacheKind? Sound { get; set; }

    public OrganLoad Copy() => this with { Microphones = Microphones == null ? null : new Dictionary<string, Engine.Loading.MicMode>(Microphones, StringComparer.Ordinal) };

    public bool FullResolution => SampleBits >= 24;

    public Engine.Loading.SampleCompression Compression() =>
        new(SampleCompression, SampleCompression == Engine.Loading.CompressionMode.Auto ? 0 : CompressionKbps);

    /// <summary>What these choices do to the memory of the samples, for the estimates shown before loading.</summary>
    public Engine.Loading.LoadCost Cost => Engine.Loading.LoadCost.From(FullResolution, LoadStereoAsMono, Compression());
}

public sealed class OrganView
{
    public string? ThemeName { get; set; }
    public Engine.Layout.StopOrientation? ThemeOrientation { get; set; }
    public bool ConsoleKeyboards { get; set; } = true;

    /// <summary>With the 3D organ in the console: the stops of the theme in a band above it too (off = only the drawknobs, 6 Nov 2026).</summary>
    public bool StopsBand3D { get; set; } = true;
    public double KeyboardScale { get; set; } = 0.75;
    public string? KeyboardThemeName { get; set; }
    public string? PedalboardThemeName { get; set; }
    public string? GroundThemeName { get; set; }

    /// <summary>The lettering of the stops (RipienoFonts.Letterings; null = the theme's own), 6 Dec 2026.</summary>
    public string? StopLettering { get; set; }

    /// <summary>The first letter of each stop in red (null = as the theme has it), 6 Dec 2026.</summary>
    public bool? RedInitial { get; set; }

    /// <summary>
    /// The themed console is the 3D one (8 Nov 2026: a mode of its own, with its own organ look and pedalboard, apart from the
    /// drawn keyboards and pedalboards). null = not chosen: 3D only if the old keyboard look was a 3D one with the keyboards shown.
    /// </summary>
    public bool? Console3D { get; set; }
    public string? Look3DName { get; set; }
    public string? Pedals3DName { get; set; }

    /// <summary>
    /// The themed console shows a kit in perspective (13 Nov 2026, <see cref="Themes.ConsoleKit"/>): keyboards and
    /// pedalboard in the same wood (the name of the 3D look), the pedalboard in the shape chosen. null = not chosen.
    /// </summary>
    public bool? ConsolePerspective { get; set; }
    public string? KitName { get; set; }
    public string? KitPedalShape { get; set; }

    /// <summary>
    /// The themed console shows a special set (7 Dec 2026, <see cref="Themes.SpecialSet"/>): background, keyboards and
    /// pedalboard of the set together, by its name (null = the first one).
    /// </summary>
    public bool? ConsoleSpecial { get; set; }
    public string? SpecialSetName { get; set; }

    /// <summary>What each other monitor shows full screen, by Windows device name (DISPLAY2 -> "left", "panel:1"...).</summary>
    public Dictionary<string, string> Screens { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Title of the tab that was on screen (a panel, the themed console, the keyboards).</summary>
    public string? Tab { get; set; }

    /// <summary>
    /// The "Console" button shows the themed console (true) or the organ's own (false). Chosen in the organ settings
    /// (Aspetto, Schermi); null = not chosen yet: themed only if it was the tab in use, or the organ has no console of its own.
    /// </summary>
    public bool? Themed { get; set; }

    /// <summary>Which of the organ's own consoles is the main one ("panel:1", "go:0"...); null = the first.</summary>
    public string? MainConsole { get; set; }

    /// <summary>
    /// The card of this organ on the home page shows it as last played (theme, keyboards, colours) instead of its own original
    /// graphics (11 Nov 2026, user: it is a choice of each sample set, in the organ settings). null = as the old general choice.
    /// </summary>
    public bool? HomeShowsLastUse { get; set; }

    /// <summary>
    /// «Disposizione registri» (19 Dec 2026): the stops of each division in the order the user put them on the themed
    /// console, by "orientation|division title"; null = as the organ's own panel has them. Kept on this PC only, for every
    /// stop style chosen. Applied by ThemedConsole (ApplySavedOrder), changed in its arranging mode.
    /// </summary>
    public Dictionary<string, List<string>>? StopOrders { get; set; }

    /// <summary>The couplers' bar over the registration bar (29 Dec 2026): off until chosen in the organ settings. OrganSession.CouplerBar.</summary>
    public bool CouplerBar { get; set; }

    /// <summary>
    /// A composition's «Console originale» (20 Dec 2026, user: «solo quella scelta in fase di creazione diventa la sua
    /// originale»): the look chosen in its «Aspetto» step, as <see cref="LookOnly"/>; null for every other organ. The
    /// fields above stay the themed look, chosen afterwards. Owner of its use: Views.CompositionConsole.
    /// </summary>
    public OrganView? Original { get; set; }

    /// <summary>A copy holding only the look (theme, keyboards, background, 3D, kit, set, lettering): the screens, tabs and choices left out.</summary>
    public OrganView LookOnly()
    {
        var copy = System.Text.Json.JsonSerializer.Deserialize<OrganView>(System.Text.Json.JsonSerializer.Serialize(this)) ?? new OrganView();
        copy.Screens = new(StringComparer.OrdinalIgnoreCase);
        copy.Tab = null;
        copy.Themed = null;
        copy.MainConsole = null;
        copy.HomeShowsLastUse = null;
        copy.StopOrders = null;
        copy.CouplerBar = false;
        copy.Original = null;
        return copy;
    }

    /// <summary>Whether two views have the same look (<see cref="LookOnly"/>).</summary>
    public bool SameLook(OrganView other) =>
        System.Text.Json.JsonSerializer.Serialize(LookOnly()) == System.Text.Json.JsonSerializer.Serialize(other.LookOnly());
}

public sealed class RecentOrgan
{
    public string Path { get; set; } = "";
    public string Name { get; set; } = "";
    public DateTime LastUsed { get; set; }
}
