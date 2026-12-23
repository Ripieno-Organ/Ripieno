using System.Diagnostics;
using System.IO.Compression;
using Ripieno.Player.Engine.Liturgy;
using Ripieno.Player.Engine.Loading;
using Ripieno.Player.Engine.Midi;
using Ripieno.Player.Engine.Model;
using Ripieno.Player.Engine.Sound;

namespace Ripieno.Android;

/// <summary>
/// The organ of the light app: the package and the pieces inside the app put in its folder once, the organ loaded with the
/// player's own loader, a piece played with the player's own rules (HymnVoicing, HymnRegistration, MidiSongPlayer).
/// One for the whole life of the process: turning the phone does not load it again.
/// </summary>
internal sealed class LightOrgan : IMidiSongTarget
{
    public static LightOrgan? Current;

    public const int Rate = 48000;
    private readonly string _folder;
    private readonly SoundEngine _engine;
    private AAudioOut? _out;
    private Thread? _player;
    private volatile bool _stop;
    private HymnVoicing? _voicing;
    private readonly Dictionary<(int Manual, int Key), int> _held = new();

    public OrganController Organ { get; }
    public LoadedOrgan Loaded { get; }
    public IReadOnlyList<string> Pieces { get; }
    public string Timing { get; }
    public string? Playing { get; private set; }
    public string? Error { get; private set; }
    public bool Quick { get; private set; }
    public double Position { get; private set; }
    public double Length { get; private set; }
    public int MostVoices { get; private set; }
    public double MostLoad { get; private set; }
    private int _gapsBefore;

    private LightOrgan(string folder, LoadedOrgan loaded, IReadOnlyList<string> pieces, string timing)
    {
        _folder = folder;
        Loaded = loaded;
        Pieces = pieces;
        Timing = timing;
        _engine = new SoundEngine(Rate, 1024) { Quality = QualityMode.Automatic };
        _engine.SetOrgan(loaded.Sound);
        Organ = new OrganController(loaded.Odf, _engine, _engine.SetTremulant, _engine.SetWindchestGain, _engine.SetWindchestClosed);
        Organ.PlayThrough(_engine);
        Organ.Start();
        DrawUsualStops();
        OpenCard(quick: false);
    }

    public static LightOrgan Load(global::Android.Content.Context context, Action<string> tell)
    {
        var clock = Stopwatch.StartNew();
        string folder = context.FilesDir!.AbsolutePath;
        // A new version of the app brings its own organ and pieces
        string stamp = Path.Combine(folder, "versione.txt");
        string version = context.PackageManager!.GetPackageInfo(context.PackageName!, 0)!.LastUpdateTime.ToString();
        string package = Path.Combine(folder, "organo.ripienoCache"), pieces = Path.Combine(folder, "brani");
        if (!File.Exists(stamp) || File.ReadAllText(stamp) != version)
        {
            tell("Preparo l'organo e i brani (solo la prima volta)…");
            using (var from = context.Assets!.Open("organo.ripienoCache"))
            using (var to = File.Create(package)) from.CopyTo(to);
            string zip = Path.Combine(folder, "brani.zip");
            using (var from = context.Assets.Open("brani.zip"))
            using (var to = File.Create(zip)) from.CopyTo(to);
            if (Directory.Exists(pieces)) Directory.Delete(pieces, recursive: true);
            ZipFile.ExtractToDirectory(zip, pieces);
            File.Delete(zip);
            File.WriteAllText(stamp, version);
        }
        double copied = clock.Elapsed.TotalSeconds;
        tell("Apro l'organo…");
        string work = Path.Combine(folder, "lavoro");
        string organ = WholeOrganPack.Unpack(package, work);
        var odf = OrganLoader.ReadOdf(organ);
        LeftOutMicrophones? leftOut = null;
        if (MicrophoneSelection.Plan(organ, odf) is { } plan) leftOut = MicrophoneSelection.Apply(odf, plan.Complete(null));
        var compression = SampleCompression.Default with { CacheFolder = work, WholeOrganCache = true };
        int shown = -1;
        var loaded = OrganLoader.Load(organ, odf, new Told(p =>
        {
            int now = (int)(p.Fraction * 100);
            if (now == shown) return;
            shown = now;
            tell($"Carico le canne: {now} %");
        }), default, fullResolution: false, mono: false, compression, leftOut);
        var list = Directory.GetFiles(pieces, "*" + CantoPackage.Extension).Order(StringComparer.CurrentCultureIgnoreCase).ToList();
        return new LightOrgan(folder, loaded, list, $"copia {copied:0.0} s, caricamento {clock.Elapsed.TotalSeconds - copied:0.0} s, canne {loaded.Sound.Pipes.Count(p => p != null)}, mancanti {loaded.MissingFiles.Count}, illeggibili {loaded.BrokenFiles.Count}");
    }

    /// <summary>Progress told on the loading thread, in order (Progress&lt;T&gt; would post it who knows where).</summary>
    private sealed class Told(Action<LoadProgress> tell) : IProgress<LoadProgress>
    {
        public void Report(LoadProgress value) => tell(value);
    }

    public IEnumerable<(int Manual, StopControl Stop)> Stops =>
        Organ.Manuals.SelectMany((m, i) => m.Stops.Where(Playable).Select(s => (i, s)));

    private static bool Playable(StopControl s) => !s.IsNoise && s.IsReachable && !s.IsForEffects && !HymnRegistration.IsNoiseName(s.Name);

    private void DrawUsualStops()
    {
        lock (Organ.Sync)
            for (int m = 0; m < Organ.Manuals.Count; m++)
            {
                var stops = Organ.Manuals[m].Stops;
                var names = stops.Select(s => Playable(s) ? s.Name : "").ToList();
                int[] chosen = m == 0 && Loaded.Odf.HasPedals && Organ.Manuals.Count > 1 ? HymnRegistration.ForPedal(names, HymnSound.Flauti)
                    : HymnRegistration.ForManual(names, HymnSound.Flauti);
                foreach (int i in chosen) stops[i].Engage(true);
            }
    }

    public float Volume { get => _engine.MasterGain; set => _engine.MasterGain = value; }

    public void OpenCard(bool quick)
    {
        _out?.Dispose();
        _out = null;
        Quick = quick;
        try { _out = new AAudioOut(_engine, quick ? 240 : 960, quick); Error = null; }
        catch (Exception ex) { Error = "Uscita audio: " + ex.Message; }
        _gapsBefore = 0;
    }

    public void Play(string path)
    {
        StopPlaying();
        var song = CantoPackage.LoadSong(path);
        var canto = CantoPackage.LoadCanto(path);
        bool pedals = Loaded.Odf.HasPedals;
        int main = pedals && Organ.Manuals.Count > 1 ? 1 : 0;
        string title = Path.GetFileNameWithoutExtension(path);
        if (canto?.MusicOnly == true)
        {
            song = OrganPiece.Clean(song);
            _voicing = HymnVoicing.PlanOrganPiece(song, Organ.Manuals.Count, pedals, main, main + 1 < Organ.Manuals.Count ? main + 1 : -1,
                canto.PedalTrack, canto.SecondManualTrack, title.Contains("trio", StringComparison.OrdinalIgnoreCase));
        }
        else _voicing = HymnVoicing.Plan(song, Organ.Manuals.Select(m => m.Name).ToList(), pedals, main, canto?.PedalTrack);
        var player = new MidiSongPlayer(song);
        Length = song.DurationSeconds;
        Run(title, clock =>
        {
            player.Play();
            while (!_stop)
            {
                bool more;
                lock (Organ.Sync) more = player.Pump(clock.Elapsed.TotalSeconds, this);
                Position = player.Position;
                if (!more) break;
                Thread.Sleep(2);
            }
        });
    }

    /// <summary>
    /// The heaviest thing this organ can be asked, for 30 seconds: every stop, nine keys four times a second and the bass, as
    /// «RipienoCheck perf» does on the PC. Then the stops go back.
    /// </summary>
    public void PlayHard()
    {
        StopPlaying();
        var before = Stops.Where(s => s.Stop.IsEngaged).Select(s => s.Stop).ToHashSet();
        Length = 30;
        Run("Prova pesante", clock =>
        {
            lock (Organ.Sync) foreach (var (_, s) in Stops) s.Set(true);
            var random = new Random(7);
            bool pedals = Loaded.Odf.HasPedals && Organ.Manuals.Count > 1;
            var manual = Organ.Manuals[pedals ? 1 : 0];
            while (!_stop && clock.Elapsed.TotalSeconds < 30)
            {
                Position = clock.Elapsed.TotalSeconds;
                lock (Organ.Sync)
                {
                    ReleaseAll();
                    for (int k = 0; k < 9; k++) Press(pedals ? 1 : 0, manual.FirstAccessibleMidiNote + random.Next(manual.AccessibleKeyCount));
                    if (pedals) Press(0, Organ.Manuals[0].FirstAccessibleMidiNote + random.Next(Organ.Manuals[0].AccessibleKeyCount));
                }
                Thread.Sleep(250);
            }
            lock (Organ.Sync)
            {
                ReleaseAll();
                foreach (var (_, s) in Stops) s.Set(before.Contains(s));
            }
        });
    }

    private void Run(string title, Action<Stopwatch> play)
    {
        MostVoices = 0;
        MostLoad = 0;
        _gapsBefore = _out?.Gaps ?? 0;
        _stop = false;
        Position = 0;
        Playing = title;
        _player = new Thread(() =>
        {
            try { play(Stopwatch.StartNew()); }
            catch (Exception ex) { Error = ex.GetType().Name + ": " + ex.Message; }
            lock (Organ.Sync) ReleaseAll();
            Note();
            Playing = null;
        }) { IsBackground = true, Name = "Ripieno piece", Priority = ThreadPriority.AboveNormal };
        _player.Start();
    }

    public void StopPlaying()
    {
        _stop = true;
        _player?.Join(2000);
        _player = null;
    }

    /// <summary>Called a few times a second by the screen: keeps the worst seen, and opens the card again after the headphones moved.</summary>
    public void Watch()
    {
        MostVoices = Math.Max(MostVoices, _engine.ActiveVoices);
        if (Playing != null) MostLoad = Math.Max(MostLoad, _engine.SmoothedLoad);
        if (_out?.Lost == true) OpenCard(Quick);
    }

    public string Measures =>
        $"voci {_engine.ActiveVoices} (max {MostVoices}) · carico {_engine.SmoothedLoad:P0} (max {MostLoad:P0}) · buchi {(_out?.Gaps ?? 0) - _gapsBefore}\n" +
        $"blocchi in ritardo {_engine.LateBlocks} · blocco peggiore {_engine.NativeWorstBlockMs:0.0} ms · voci tolte {_engine.StolenVoices} · core {_engine.MixThreadsUsed}\n" +
        $"memoria {Memory()} MB · {(Quick ? "risposta veloce" : "sicura")} ({(_out?.BufferFrames ?? 0) * 1000.0 / Rate:0} ms) · picco {_engine.Peak:0.000} · {(IntPtr.Size == 4 ? "32" : "64")} bit";

    private static long Memory() => (SystemMemory.MemInfo("VmRSS:", "/proc/self/status") ?? 0) / 1048576;

    public string LogFile => Path.Combine(_folder, "misure.txt");

    private void Note()
    {
        global::Android.Util.Log.Info("Ripieno", $"{Playing}, {Position:0} s; {Timing}; {Measures}; registri: {string.Join(", ", Stops.Where(s => s.Stop.IsEngaged).Select(s => s.Stop.Name))}; {string.Join(" | ", Loaded.BrokenFiles.Concat(Loaded.MissingFiles).Concat(Loaded.Warnings).Take(5))}; errore: {Error}");
        try { File.AppendAllText(LogFile, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {Playing}, {Position:0} s\n{Timing}\n{Measures}\n\n"); }
        catch (IOException) { }
    }

    // --- IMidiSongTarget: called with the organ locked ---

    public void Note(int track, int channel, int note, int velocity)
    {
        foreach (int m in _voicing!.ManualsFor(track))
            if (velocity > 0) Press(m, note); else Release(m, note);
    }

    private void Press(int manual, int key)
    {
        int count = _held.GetValueOrDefault((manual, key));
        _held[(manual, key)] = count + 1;
        if (count == 0) Organ.Manuals[manual].SetMidiNoteState(key, 100);
    }

    /// <summary>Two voices on one key: it goes up with the last of them.</summary>
    private void Release(int manual, int key)
    {
        int count = _held.GetValueOrDefault((manual, key));
        if (count <= 0) return;
        if (count > 1) { _held[(manual, key)] = count - 1; return; }
        _held.Remove((manual, key));
        Organ.Manuals[manual].SetMidiNoteState(key, 0);
    }

    public void ReleaseAll()
    {
        foreach (var (manual, key) in _held.Keys) Organ.Manuals[manual].SetMidiNoteState(key, 0);
        _held.Clear();
    }

    public void Controller(int track, int channel, int controller, int value) { }
    public void Stop(string name, bool on) { }
}
