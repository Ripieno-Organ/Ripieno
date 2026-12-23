using System.Diagnostics;
using System.Globalization;
using System.Runtime;
using System.Runtime.InteropServices;
using Ripieno.Player.Engine.Samples;
using Ripieno.Player.Engine.Sound;

// Banco di prova del mixer: rende blocchi come farebbe la scheda audio (a tempo, o di seguito) con un
// organo sintetico realistico (campioni stereo 24 bit distinti, rilasci lunghi) e misura per ogni
// blocco quanto ha impiegato, quante voci, quanto hanno tardato i thread di mixaggio, le pause del GC.
//
//   RipienoRenderBench [--frames 256,512] [--threads 1,2,4,9] [--ranks 40] [--seconds 15]
//                      [--reverb] [--garbage] [--unpaced] [--quality auto|max|perf] [--chord 9]
//                      [--throttled] [--trace] [--trace-all] [--show-late 3] [--release 2.5] [--chord-ms 250]
//
// Esempio: RipienoRenderBench --frames 256 --threads 1,9 --ranks 40 --reverb --garbage

var inv = CultureInfo.InvariantCulture;
var opts = Args.Parse(args);
const int Rate = 48000;

timeBeginPeriod(1);
// Like the player: out of Windows' power throttling (EcoQoS), unless asked to measure what it does
if (!opts.Throttled) Console.WriteLine("Risparmio energetico di Windows (EcoQoS) escluso: " + AudioThreads.DisablePowerThrottling());
GCSettings.LatencyMode = GCLatencyMode.SustainedLowLatency;

Console.WriteLine($"CPU: {Environment.ProcessorCount} logici · {RuntimeInformation.OSDescription} · .NET {Environment.Version}");
Console.WriteLine($"Organo sintetico: {opts.Ranks} file x 61 tasti, accordi di {opts.Chord} tasti ogni {opts.ChordMs} ms, " +
                  $"rilasci {opts.ReleaseSeconds:F1} s, 24 bit stereo{(opts.Reverb ? ", riverbero" : "")}{(opts.Garbage ? ", spazzatura UI simulata" : "")}");
var organ = SyntheticOrgan.Build(opts, Rate);
Console.WriteLine($"Campioni in RAM: {organ.Bytes / 1048576} MB");
Console.WriteLine();
Console.WriteLine("frames thr  qualita  blocchi  voci(med/max) med_us  p99_us  max_us  carico_p99  tardivi  sveglia_p99/max_us  GC(n/pausa_ms)  ridotti");

using var garbage = opts.Garbage ? new GarbageMaker() : null;

foreach (int frames in opts.Frames)
    foreach (int threads in opts.Threads)
        Run(frames, threads);

timeEndPeriod(1);

void Run(int frames, int threads)
{
    using var engine = new SoundEngine(Rate, 4096) { MixThreads = threads, MasterGain = 0.02f };
    engine.Quality = opts.Quality;
    engine.SetOrgan(organ.Sound);
    if (opts.Reverb) engine.SetReverb(new ReverbSettings { Enabled = true, Kind = "Cattedrale" });
    var block = new float[frames * 2];
    double period = (double)frames / Rate;
    // Warm-up with notes playing, so the mixing loops are fully compiled (tier 1) before measuring
    var warm = new Player(organ, opts, Rate, seed: 99);
    for (int i = 0; i < (int)(1.0 / period); i++) { warm.Advance(engine, i * period); engine.Render(block); }
    engine.AllNotesOff();
    for (int i = 0; i < 10; i++) engine.Render(block);
    while (engine.ReverbBuilding) Thread.Sleep(10);

    int blocks = (int)(opts.Seconds / period);
    var times = new double[blocks];
    var wakes = new List<double>(blocks);
    var levels = new int[LoadGovernor.MaxLevel + 1];
    int lastLevel = 0;
    long voiceSum = 0; int voiceMax = 0, late = 0, reducedBlocks = 0;
    var player = new Player(organ, opts, Rate, seed: 7);
    int gc0 = GC.CollectionCount(0) + GC.CollectionCount(1) + GC.CollectionCount(2);
    var pause0 = GC.GetTotalPauseDuration();
    var lateLog = new List<string>();

    long start = Stopwatch.GetTimestamp();
    for (int b = 0; b < blocks; b++)
    {
        player.Advance(engine, b * period);
        long t0 = Stopwatch.GetTimestamp();
        engine.Render(block);
        long t1 = Stopwatch.GetTimestamp();
        double us = (t1 - t0) * 1e6 / Stopwatch.Frequency;
        times[b] = us;
        int v = engine.ActiveVoices;
        voiceSum += v; voiceMax = Math.Max(voiceMax, v);
        if (opts.Trace && (b % (int)(0.25 / period) == 0 || engine.QualityLevel != lastLevel || (opts.TraceAll && b < 200)))
        {
            var g = engine.Governor;
            Console.WriteLine(string.Format(inv, "    t={0,5:F2}s liv {1} voci {2,4} carico {3:F2} liscio {4:F2} picco {5:F2} base {6:F3} perVoce {7:E2} budget {8}",
                b * period, g.Level, v, us / (period * 1e6), g.SmoothedLoad, g.PeakLoad, g.BaseLoad, g.LoadPerVoice,
                g.LoadPerVoice > 0 ? (int)((LoadGovernor.TargetLoad - g.BaseLoad) / g.LoadPerVoice) : -1));
        }
        lastLevel = engine.QualityLevel;
        if (engine.QualityLevel > 0) reducedBlocks++;
        levels[engine.QualityLevel]++;
        if (us > period * 1e6)
        {
            late++;
            if (lateLog.Count < 8) lateLog.Add($"    blocco {b}: {us:F0} us, {v} voci, {engine.MixThreadsUsed} thread, livello {engine.QualityLevel}");
        }
        if (!opts.Unpaced)
        {
            // Like a card: the next block is asked for one period after the previous one
            double due = start + (b + 1) * period * Stopwatch.Frequency;
            while (Stopwatch.GetTimestamp() < due - 0.0015 * Stopwatch.Frequency) Thread.Sleep(1);
            while (Stopwatch.GetTimestamp() < due) Thread.SpinWait(20);
        }
    }
    int gcs = GC.CollectionCount(0) + GC.CollectionCount(1) + GC.CollectionCount(2) - gc0;
    double pauseMs = (GC.GetTotalPauseDuration() - pause0).TotalMilliseconds;
    var sorted = times.Order().ToArray();
    var w = wakes.Order().ToArray();
    double P(double[] a, double q) => a.Length == 0 ? 0 : a[Math.Min(a.Length - 1, (int)(q * a.Length))];
    Console.WriteLine(string.Format(inv,
        "{0,6} {1,3}  {2,-7} {3,8}  {4,5}/{5,-5}  {6,7:F0} {7,7:F0} {8,7:F0}  {9,8:P0}  {10,7}  {11,8:F0}/{12,-8:F0}  {13,4}/{14,-7:F1}  {15,6:P0}",
        frames, threads, opts.Quality, blocks, voiceSum / blocks, voiceMax, times.Average(), P(sorted, 0.99), sorted[^1],
        P(sorted, 0.99) / (period * 1e6), late, P(w, 0.99), w.Length == 0 ? 0 : w[^1], gcs, pauseMs, (double)reducedBlocks / blocks));
    Console.WriteLine(string.Format(inv, "    costo: {0:F1} ns per voce e frame (somma dei thread non misurata: tempo del blocco / voci / frame)",
        times.Sum() * 1000 / Math.Max(1, voiceSum) / frames));
    Console.WriteLine("    livelli 0..4: " + string.Join(" ", levels.Select(l => ((double)l / blocks).ToString("P0", inv))) + $", voci rubate {engine.StolenVoices}, stalli {engine.Stalls}");
    foreach (var l in lateLog.Take(opts.ShowLate)) Console.WriteLine(l);
}

[DllImport("winmm.dll")] static extern uint timeBeginPeriod(uint ms);
[DllImport("winmm.dll")] static extern uint timeEndPeriod(uint ms);

sealed class Args
{
    public int[] Frames = [256, 512];
    public int[] Threads = [1, 0];
    public int Ranks = 40;
    public int Chord = 9;
    public int ChordMs = 250;
    public double Seconds = 15;
    public double ReleaseSeconds = 2.5;
    public int Distinct = 3;
    public bool Reverb, Garbage, Unpaced, Trace, TraceAll, Throttled;
    public int ShowLate = 3;
    public QualityMode Quality = QualityMode.Exact;

    public static Args Parse(string[] a)
    {
        var o = new Args();
        for (int i = 0; i < a.Length; i++)
        {
            string Next() => a[++i];
            int[] Ints() => Next().Split(',').Select(s => int.Parse(s, CultureInfo.InvariantCulture)).ToArray();
            switch (a[i])
            {
                case "--frames": o.Frames = Ints(); break;
                case "--threads": o.Threads = Ints(); break;
                case "--ranks": o.Ranks = Ints()[0]; break;
                case "--chord": o.Chord = Ints()[0]; break;
                case "--chord-ms": o.ChordMs = Ints()[0]; break;
                case "--seconds": o.Seconds = double.Parse(Next(), CultureInfo.InvariantCulture); break;
                case "--release": o.ReleaseSeconds = double.Parse(Next(), CultureInfo.InvariantCulture); break;
                case "--distinct": o.Distinct = Ints()[0]; break;
                case "--reverb": o.Reverb = true; break;
                case "--garbage": o.Garbage = true; break;
                case "--unpaced": o.Unpaced = true; break;
                case "--trace": o.Trace = true; break;
                case "--throttled": o.Throttled = true; break;
                case "--trace-all": o.Trace = o.TraceAll = true; break;
                case "--show-late": o.ShowLate = Ints()[0]; break;
                case "--quality":
                    o.Quality = Next() switch { "auto" => QualityMode.Automatic, "perf" => QualityMode.Performance, _ => QualityMode.Exact };
                    break;
                default: throw new ArgumentException("Opzione sconosciuta: " + a[i]);
            }
        }
        return o;
    }
}

/// <summary>Ranks x 61 keys of distinct 24-bit stereo samples: a looped attack and a long release file.</summary>
sealed class SyntheticOrgan
{
    public required OrganSound Sound { get; init; }
    public long Bytes { get; init; }
    public int Ranks { get; init; }

    public static SyntheticOrgan Build(Args o, int rate)
    {
        // o.Distinct sets of samples per key, shared by the ranks in turn: memory traffic like a real set, RAM kept sane
        var rnd = new Random(3);
        var attacks = new SampleData[o.Distinct, 61];
        var releases = new SampleData[o.Distinct, 61];
        long bytes = 0;
        Parallel.For(0, o.Distinct * 61, k =>
        {
            int d = k / 61, key = k % 61;
            double freq = 65.4 * Math.Pow(2, key / 12.0) * (1 + d);
            attacks[d, key] = Make(rate, 1.5, freq, loop: true, seed: k);
            releases[d, key] = Make(rate, o.ReleaseSeconds, freq, loop: false, seed: k + 1000);
        });
        foreach (var s in attacks) bytes += s.MemoryBytes;
        foreach (var s in releases) bytes += s.MemoryBytes;
        var pipes = new PipeSound?[o.Ranks * 61];
        for (int r = 0; r < o.Ranks; r++)
            for (int key = 0; key < 61; key++)
                pipes[r * 61 + key] = new PipeSound
                {
                    Attacks = [new AttackSection { Sample = attacks[r % o.Distinct, key] }],
                    Releases = [new ReleaseSection { Sample = releases[r % o.Distinct, key] }],
                    MidiKey = 36 + key,
                    Windchest = r % 4,
                    Gain = 0.5f,
                };
        var sound = new OrganSound { Pipes = pipes, WindchestCount = 4, WindchestTremulants = [[], [], [], []] };
        return new SyntheticOrgan { Sound = sound, Bytes = bytes, Ranks = o.Ranks };
    }

    private static SampleData Make(int rate, double seconds, double freq, bool loop, int seed)
    {
        int frames = (int)(rate * seconds);
        var data = new short[frames * 2];
        var low = new byte[frames * 2];
        var rnd = new Random(seed);
        for (int f = 0; f < frames; f++)
        {
            double t = (double)f / rate;
            double env = loop ? Math.Min(1, t * 20) : Math.Exp(-t * 3);
            double v = env * (0.3 * Math.Sin(2 * Math.PI * freq * t) + 0.1 * Math.Sin(2 * Math.PI * 2 * freq * t)) + 0.001 * (rnd.NextDouble() - 0.5);
            for (int c = 0; c < 2; c++)
            {
                int s24 = (int)(v * (c == 0 ? 1 : 0.9) * 8_000_000);
                data[2 * f + c] = (short)(s24 >> 8);
                low[2 * f + c] = (byte)(s24 & 0xFF);
            }
        }
        var loops = loop ? new List<SampleLoop> { new(rate / 2, frames - 1) } : new List<SampleLoop>();
        return new SampleData { Data = data, Low = low, Channels = 2, SampleRate = rate, Loops = loops };
    }
}

/// <summary>A pianist: a new chord every ChordMs on random keys of the drawn ranks, legato (old keys up as new ones go down).</summary>
sealed class Player(SyntheticOrgan organ, Args o, int rate, int seed)
{
    private readonly Random _rnd = new(seed);
    private readonly List<int> _held = new();
    private double _next;

    public void Advance(SoundEngine engine, double now)
    {
        if (now < _next) return;
        _next = now + o.ChordMs / 1000.0;
        foreach (int key in _held)
            for (int r = 0; r < organ.Ranks; r++) engine.PipeOff(r * 61 + key);
        _held.Clear();
        while (_held.Count < o.Chord)
        {
            int key = _held.Count == 0 ? _rnd.Next(0, 12) : _rnd.Next(12, 61);
            if (!_held.Contains(key)) _held.Add(key);
        }
        foreach (int key in _held)
            for (int r = 0; r < organ.Ranks; r++) engine.PipeOn(r * 61 + key);
    }
}

/// <summary>What the WPF console does while one plays: small short-lived objects, a few MB a second.</summary>
sealed class GarbageMaker : IDisposable
{
    private volatile bool _stop;
    private readonly Thread _thread;

    public GarbageMaker()
    {
        _thread = new Thread(() =>
        {
            var keep = new List<object>();
            var rnd = new Random(1);
            while (!_stop)
            {
                for (int i = 0; i < 2000; i++) keep.Add(new byte[rnd.Next(16, 2048)]);
                if (keep.Count > 50_000) keep.RemoveRange(0, 25_000);
                Thread.Sleep(2);
            }
        }) { IsBackground = true };
        _thread.Start();
    }

    public void Dispose() { _stop = true; _thread.Join(); }
}
