using System.Diagnostics;
using System.Numerics;

// Bench: how many pipes of the synthetic Principale 8' one core can compute live (48 kHz, mono, one microphone).
// Same recipe as Synth.Make's sustained part: harmonics up to 19 kHz (150 at most), pitch/level wobble of the pipe,
// own sway of each harmonic tabled every 64 samples, wind noise read from a table.
//   A = the recipe as written today (double, per sample)
//   B = the same sound arranged for real time (float, SIMD over the harmonics, control every 64 samples)

const int Rate = 48000, Step = 64;
int W = Vector<float>.Count;
Console.WriteLine($"CPU: {Environment.ProcessorCount} thread logici, SIMD {W * 32} bit ({W} float), {(Vector.IsHardwareAccelerated ? "accelerato" : "NON accelerato")}");

var rank = Enumerable.Range(36, 54).Select(n => Pipe.Make(n, Rate, W)).ToArray();

// 1. Same sound? A against B on one second, three keys
Console.WriteLine();
Console.WriteLine("Stesso suono (differenza B - A, su 1 s):");
foreach (int note in new[] { 36, 60, 84 })
{
    var p = rank[note - 36];
    var a = new float[Rate / Step * Step]; var b = new float[a.Length];
    RenderA(p, a);
    var v = new Voice(p); RenderB(v, b);
    double ea = 0, ed = 0;
    for (int i = 0; i < a.Length; i++) { ea += a[i] * (double)a[i]; double d = a[i] - b[i]; ed += d * d; }
    Console.WriteLine($"  tasto {note}: {10 * Math.Log10(ed / ea + 1e-30):0.0} dB");
}

// 2. Cost per key
Console.WriteLine();
Console.WriteLine("Costo per canna (un processore):");
Console.WriteLine("  tasto   Hz    armoniche   A ns/campione  canne dal vivo   B ns/campione  canne dal vivo");
foreach (int note in new[] { 36, 48, 60, 72, 84, 89 })
{
    var p = rank[note - 36];
    double nsA = Time(buf => RenderA(p, buf), Rate * 2);
    var v = new Voice(p);
    double nsB = Time(buf => RenderB(v, buf), Rate * 10);
    Console.WriteLine($"  {note,4} {p.F,7:0.0} {p.H,8}     {nsA,10:0.0} {1e9 / Rate / nsA,13:0}     {nsB,10:0.00} {1e9 / Rate / nsB,13:0}");
}

// 3. Whole rank sounding at once (54 pipes), block by block as a card would ask (128 frames), B only
Console.WriteLine();
Console.WriteLine("Tutto il registro insieme (54 canne), blocchi da 128 campioni, un processore:");
{
    var (share, worst) = RankLoad(rank, 5);
    Console.WriteLine($"  occupa il {share * 100:0.0} % di un processore -> {1 / share:0.0} registri interi, cioè {54 / share:0} canne; blocco peggiore {worst * 1000:0.00} ms su 2.67 disponibili");
}

// 4. A hymn chord: 8 keys held on the stop
{
    int[] chord = [36, 43, 48, 55, 60, 64, 67, 72];
    var pipes = chord.Select(n => rank[n - 36]).ToArray();
    var (share, _) = RankLoad(pipes, 5);
    Console.WriteLine($"Accordo di 8 tasti (36 43 48 55 60 64 67 72): {share * 100:0.00} % di un processore per registro -> {1 / share:0} registri di 8' così su un processore");
}

// 5. Every core busy with the same work: what is left of the single-core figure
{
    int cores = Environment.ProcessorCount;
    var shares = new double[cores];
    Parallel.For(0, cores, new ParallelOptions { MaxDegreeOfParallelism = cores }, i =>
    {
        var mine = Enumerable.Range(36, 54).Select(n => Pipe.Make(n, Rate, W)).ToArray();
        shares[i] = RankLoad(mine, 3).Share;
    });
    Console.WriteLine($"Tutti i {cores} thread al lavoro insieme: {shares.Sum(s => 54 / s):0} canne in totale (media {shares.Average(s => 54 / s):0} per thread)");
}
// 6. Sides and microphones made by the synthesis itself (21 Nov 2026, user: stereo and three microphones synthetic, or
// one mono microphone and the rest simulated?). The phasor of each harmonic turns once whatever the outputs; every
// output channel has its own level and phase for each harmonic (and its own slow movement and noise).
Console.WriteLine();
Console.WriteLine("Lati e microfoni fatti dalla sintesi (ns per campione e canne dal vivo su un processore):");
Console.WriteLine("  tasto  armoniche   mono (B)    1 canale     stereo      3 microfoni stereo (6 canali)");
int[] layouts = [1, 2, 6];
foreach (int note in new[] { 36, 48, 60, 72, 84 })
{
    var p = rank[note - 36];
    var v = new Voice(p);
    double mono = Time(buf => RenderB(v, buf), Rate * 10);
    var ns = layouts.Select(c => { var mv = new MultiVoice(p, c); return Time(buf => RenderC(mv, buf), Rate * 5); }).ToArray();
    Console.WriteLine($"  {note,4} {p.H,8}   {mono,6:0.0} {1e9 / Rate / mono,5:0}  " + string.Join("  ", ns.Select(x => $"{x,6:0.0} {1e9 / Rate / x,5:0}")));
}
foreach (int c in layouts)
{
    var voices = rank.Select(p => new MultiVoice(p, c)).ToArray();
    var block = new float[128];
    for (int w = 0; w < 50; w++) foreach (var mv in voices) RenderC(mv, block);
    int blocks = 3 * Rate / 128;
    long start = Stopwatch.GetTimestamp();
    for (int b = 0; b < blocks; b++) foreach (var mv in voices) RenderC(mv, block);
    double share = Stopwatch.GetElapsedTime(start).TotalSeconds / 3;
    Console.WriteLine($"  registro intero (54 canne), {c} canal{(c == 1 ? "e" : "i")}: {share * 100:0.0} % di un processore -> {54 / share:0} canne");
}
return 0;

static double Time(Action<float[]> render, int frames)
{
    var buf = new float[frames / Step * Step];
    render(new float[Rate / 4 / Step * Step]); // warm-up (JIT)
    double best = double.MaxValue;
    for (int run = 0; run < 3; run++)
    {
        long t = Stopwatch.GetTimestamp();
        render(buf);
        best = Math.Min(best, Stopwatch.GetElapsedTime(t).TotalSeconds);
    }
    return best * 1e9 / buf.Length;
}

static (double Share, double Worst) RankLoad(Pipe[] pipes, int seconds)
{
    var voices = pipes.Select(p => new Voice(p)).ToArray();
    var block = new float[128]; var mix = new float[128];
    int blocks = seconds * Rate / 128;
    for (int w = 0; w < 50; w++) foreach (var v in voices) RenderB(v, block);
    double worst = 0; long start = Stopwatch.GetTimestamp();
    for (int b = 0; b < blocks; b++)
    {
        long t = Stopwatch.GetTimestamp();
        Array.Clear(mix);
        foreach (var v in voices)
        {
            RenderB(v, block);
            for (int i = 0; i < 128; i++) mix[i] += block[i];
        }
        worst = Math.Max(worst, Stopwatch.GetElapsedTime(t).TotalSeconds);
    }
    double total = Stopwatch.GetElapsedTime(start).TotalSeconds;
    return (total / seconds, worst);
}

// A: the sustained part of Synth.Make, one channel
static void RenderA(Pipe p, float[] output)
{
    double cps = (double)p.Cycles / p.Loop;
    for (int n = 0; n < output.Length; n++)
    {
        int pos = n % p.Loop;
        double theta = 0, mu = 0;
        foreach (var w in p.Wob)
        {
            theta += w.B * Math.Sin(2 * Math.PI * w.Q * (double)pos / p.Loop + w.Psi);
            mu += w.D * Math.Sin(2 * Math.PI * w.P * (double)pos / p.Loop + w.Chi);
        }
        double phi = 2 * Math.PI * cps * pos + theta;
        double zr = Math.Cos(phi), zi = Math.Sin(phi), kr = zr, ki = zi;
        double sp = pos / (double)Step; int si = (int)sp; double st = sp - si;
        double l = 0;
        for (int k = 0; k < p.H; k++)
        {
            double g = 1 + p.Sway[k][si] + (p.Sway[k][si + 1] - p.Sway[k][si]) * st;
            l += p.Amp[k] * (1 + mu) * g * (kr * p.Cos[k] - ki * p.Sin[k]);
            double nr = kr * zr - ki * zi; ki = kr * zi + ki * zr; kr = nr;
        }
        output[n] = (float)(l + p.Noise[pos]);
    }
}

// B: the same, for real time. One turning phasor per harmonic, turned by a fixed angle inside each 64 samples;
// level of each harmonic ramped over the 64 samples; all harmonics of a pipe computed 8 at a time.
static void RenderB(Voice v, float[] output)
{
    var p = v.Pipe;
    int W = Vector<float>.Count;
    Span<Vector<float>> acc = stackalloc Vector<float>[Step];
    double cps = (double)p.Cycles / p.Loop;
    var half = new Vector<float>(0.5f); var onehalf = new Vector<float>(1.5f);
    for (int from = 0; from < output.Length; from += Step)
    {
        int pos1 = v.Pos + Step;
        var (theta, mu) = p.Wobble(pos1);
        double phi1 = 2 * Math.PI * cps * pos1 + theta;
        double d = (phi1 - v.Phi) / Step;
        v.Phi = phi1;
        // Turn of every harmonic over one sample: powers of the fundamental's turn
        double c1 = Math.Cos(d), s1 = Math.Sin(d), ck = c1, sk = s1;
        int si = Math.Min(pos1 / Step, p.Sway[0].Length - 1);
        float level = (float)(1 + mu);
        for (int k = 0; k < p.H; k++)
        {
            v.C[k] = (float)ck; v.S[k] = (float)sk;
            double nc = ck * c1 - sk * s1; sk = ck * s1 + sk * c1; ck = nc;
            v.Step[k] = (p.Amp[k] * level * (1 + p.Sway[k][si]) - v.A[k]) * (1f / Step);
        }
        acc.Clear();
        for (int h = 0; h < v.Padded; h += W)
        {
            var r = new Vector<float>(v.Re, h); var i = new Vector<float>(v.Im, h);
            var c = new Vector<float>(v.C, h); var s = new Vector<float>(v.S, h);
            var a = new Vector<float>(v.A, h); var da = new Vector<float>(v.Step, h);
            for (int n = 0; n < Step; n++)
            {
                acc[n] += r * a;
                var nr = r * c - i * s;
                i = r * s + i * c;
                r = nr;
                a += da;
            }
            // Keep the phasor on the unit circle
            var g = onehalf - half * (r * r + i * i);
            (r * g).CopyTo(v.Re, h); (i * g).CopyTo(v.Im, h); a.CopyTo(v.A, h);
        }
        int np = v.Pos % p.Loop;
        for (int n = 0; n < Step; n++)
        {
            output[from + n] = Vector.Sum(acc[n]) + p.Noise[np];
            if (++np == p.Loop) np = 0;
        }
        v.Pos = pos1;
        if (v.Pos >= p.Loop) { v.Pos -= p.Loop; v.Phi -= 2 * Math.PI * p.Cycles; }
    }
}

// C: as B, with any number of output channels. Only the first channel is kept in the buffer: the cost is what counts.
static void RenderC(MultiVoice v, float[] output)
{
    var p = v.Pipe;
    int W = Vector<float>.Count, channels = v.Channels;
    Span<Vector<float>> acc = stackalloc Vector<float>[Step * channels];
    Span<Vector<float>> ar = stackalloc Vector<float>[channels], ai = stackalloc Vector<float>[channels], dr = stackalloc Vector<float>[channels], di = stackalloc Vector<float>[channels];
    double cps = (double)p.Cycles / p.Loop;
    var half = new Vector<float>(0.5f); var onehalf = new Vector<float>(1.5f); var inv = new Vector<float>(1f / Step);
    for (int from = 0; from < output.Length; from += Step)
    {
        int pos1 = v.Pos + Step;
        var (theta, mu) = p.Wobble(pos1);
        double phi1 = 2 * Math.PI * cps * pos1 + theta;
        double d = (phi1 - v.Phi) / Step;
        v.Phi = phi1;
        double c1 = Math.Cos(d), s1 = Math.Sin(d), ck = c1, sk = s1;
        for (int k = 0; k < p.H; k++)
        {
            v.C[k] = (float)ck; v.S[k] = (float)sk;
            double nc = ck * c1 - sk * s1; sk = ck * s1 + sk * c1; ck = nc;
        }
        int si = Math.Min(pos1 / Step, v.Points - 1);
        var level = new Vector<float>((float)(1 + mu));
        acc.Clear();
        for (int h = 0; h < v.Padded; h += W)
        {
            var r = new Vector<float>(v.Re, h); var i = new Vector<float>(v.Im, h);
            var c = new Vector<float>(v.C, h); var s = new Vector<float>(v.S, h);
            for (int ch = 0; ch < channels; ch++)
            {
                // Where this channel's harmonics must be at the end of the 64 samples: level and a small turn of phase,
                // each with its own slow movement (the turn as its first-order term: no sine at control rate)
                var a = new Vector<float>(v.Amp[ch], h) * level * (Vector<float>.One + new Vector<float>(v.SwayA[ch][si], h));
                var turn = new Vector<float>(v.SwayP[ch][si], h);
                var c0 = new Vector<float>(v.Cos0[ch], h); var s0 = new Vector<float>(v.Sin0[ch], h);
                ar[ch] = new Vector<float>(v.Ar[ch], h); ai[ch] = new Vector<float>(v.Ai[ch], h);
                dr[ch] = (a * (c0 - s0 * turn) - ar[ch]) * inv;
                di[ch] = (a * (s0 + c0 * turn) - ai[ch]) * inv;
            }
            for (int n = 0; n < Step; n++)
            {
                for (int ch = 0; ch < channels; ch++)
                {
                    acc[n * channels + ch] += r * ar[ch] - i * ai[ch];
                    ar[ch] += dr[ch]; ai[ch] += di[ch];
                }
                var nr = r * c - i * s;
                i = r * s + i * c;
                r = nr;
            }
            var g = onehalf - half * (r * r + i * i);
            (r * g).CopyTo(v.Re, h); (i * g).CopyTo(v.Im, h);
            for (int ch = 0; ch < channels; ch++) { ar[ch].CopyTo(v.Ar[ch], h); ai[ch].CopyTo(v.Ai[ch], h); }
        }
        int np = v.Pos % p.Loop;
        float others = 0;
        for (int n = 0; n < Step; n++)
        {
            output[from + n] = Vector.Sum(acc[n * channels]) + p.Noise[np];
            // The other channels: summed and given their own noise as a real engine would, then dropped
            for (int ch = 1; ch < channels; ch++) others += Vector.Sum(acc[n * channels + ch]) + p.Noise[(np + ch * 7919) % p.Loop];
            if (++np == p.Loop) np = 0;
        }
        v.Sink = others;
        v.Pos = pos1;
        if (v.Pos >= p.Loop) { v.Pos -= p.Loop; v.Phi -= 2 * Math.PI * p.Cycles; }
    }
}

sealed class MultiVoice
{
    public readonly Pipe Pipe;
    public readonly int Padded, Channels, Points;
    public readonly float[] Re, Im, C, S;
    public readonly float[][] Amp, Cos0, Sin0, Ar, Ai;
    /// <summary>Slow movement of level and phase, [channel][point][harmonic].</summary>
    public readonly float[][][] SwayA, SwayP;
    public int Pos;
    public double Phi;
    public float Sink;

    public MultiVoice(Pipe p, int channels)
    {
        Pipe = p; Channels = channels;
        int w = Vector<float>.Count;
        Padded = (p.H + w - 1) / w * w;
        Points = p.Sway[0].Length;
        Re = new float[Padded]; Im = new float[Padded]; C = new float[Padded]; S = new float[Padded];
        Phi = p.Wobble(0).Theta;
        for (int k = 0; k < Padded; k++) { Re[k] = k < p.H ? (float)Math.Cos((k + 1) * Phi) : 1; Im[k] = k < p.H ? (float)Math.Sin((k + 1) * Phi) : 0; }
        var rnd = new Random(p.Note * 31 + channels);
        float[][] Each(Func<int, int, float> f) => Enumerable.Range(0, channels).Select(ch => Enumerable.Range(0, Padded).Select(k => k < p.H ? f(ch, k) : 0f).ToArray()).ToArray();
        var phase = Each((_, _) => (float)(rnd.NextDouble() * 2 * Math.PI));
        Amp = Each((_, k) => p.Amp[k] * (float)(0.7 + 0.6 * rnd.NextDouble()));
        Cos0 = Each((ch, k) => MathF.Cos(phase[ch][k])); Sin0 = Each((ch, k) => MathF.Sin(phase[ch][k]));
        Ar = Each((ch, k) => Amp[ch][k] * Cos0[ch][k]); Ai = Each((ch, k) => Amp[ch][k] * Sin0[ch][k]);
        // Each channel takes the movement tables of other harmonics, so every channel moves on its own
        float[][][] Tables(int shift) => Enumerable.Range(0, channels).Select(ch => Enumerable.Range(0, Points).Select(i =>
            Enumerable.Range(0, Padded).Select(k => k < p.H ? p.Sway[(k + shift + ch * 11) % p.H][i] : 0f).ToArray()).ToArray()).ToArray();
        SwayA = Tables(0); SwayP = Tables(5);
    }
}

sealed class Pipe
{
    public int Note, H, Loop, Cycles;
    public double F;
    public float[] Amp = [], Noise = [];
    public double[] Cos = [], Sin = [], Phase = [];
    public (int Q, double B, double Psi, int P, double D, double Chi)[] Wob = [];
    public float[][] Sway = [];

    public (double Theta, double Mu) Wobble(int pos)
    {
        double theta = 0, mu = 0;
        foreach (var w in Wob)
        {
            theta += w.B * Math.Sin(2 * Math.PI * w.Q * (double)pos / Loop + w.Psi);
            mu += w.D * Math.Sin(2 * Math.PI * w.P * (double)pos / Loop + w.Chi);
        }
        return (theta, mu);
    }

    public static Pipe Make(int note, int rate, int w)
    {
        const int step = 64;
        var rnd = new Random(note);
        double U(double lo, double hi) => lo + (hi - lo) * rnd.NextDouble();
        double f = 440 * Math.Pow(2, (note - 69) / 12.0);
        int cycles = Math.Max(1, (int)Math.Round(f * 1.5));
        int loop = (int)Math.Round(cycles * (double)rate / f);
        int h = Math.Clamp((int)(19000 / f), 1, 150);   // as Measure.cs and Synth.Make
        var p = new Pipe { Note = note, F = f, H = h, Loop = loop, Cycles = cycles };
        p.Amp = Enumerable.Range(0, h).Select(k => (float)(0.05 / Math.Pow(k + 1, 1.2))).ToArray();
        p.Phase = Enumerable.Range(0, h).Select(_ => U(0, 2 * Math.PI)).ToArray();
        p.Cos = p.Phase.Select(Math.Cos).ToArray(); p.Sin = p.Phase.Select(Math.Sin).ToArray();
        int Cyc(double lo, double hi) => Math.Max(1, (int)Math.Round(U(lo, hi) * loop / rate));
        double pitchHz = f * (Math.Pow(2, 2.0 / 1200) - 1), ampDev = 0.02;
        p.Wob = new (int, double, double, int, double, double)[4];
        for (int j = 0; j < 4; j++)
        {
            int q = Cyc(0.7, 5), pp = Cyc(0.7, 4);
            p.Wob[j] = (q, pitchHz * Math.Sqrt(0.5) * loop / (q * (double)rate), U(0, 2 * Math.PI), pp, ampDev * Math.Sqrt(0.5), U(0, 2 * Math.PI));
        }
        int points = loop / step + 2;
        p.Sway = new float[h][];
        for (int k = 0; k < h; k++)
        {
            var t = new float[points];
            for (int j = 0; j < 3; j++)
            {
                int q = Math.Max(1, (int)Math.Round((0.7 + 2.3 * rnd.NextDouble()) * loop / rate));
                double psi = rnd.NextDouble() * 2 * Math.PI, amp = 0.05 * Math.Sqrt(2.0 / 3);
                for (int i = 0; i < points; i++) t[i] += (float)(amp * Math.Sin(2 * Math.PI * q * (i * (double)step % loop) / loop + psi));
            }
            p.Sway[k] = t;
        }
        p.Noise = Enumerable.Range(0, loop).Select(_ => (float)U(-0.001, 0.001)).ToArray();
        return p;
    }
}

sealed class Voice
{
    public readonly Pipe Pipe;
    public readonly int Padded;
    public readonly float[] Re, Im, C, S, A, Step;
    public int Pos;
    public double Phi;

    public Voice(Pipe p)
    {
        Pipe = p;
        int w = Vector<float>.Count;
        Padded = (p.H + w - 1) / w * w;
        Re = new float[Padded]; Im = new float[Padded]; C = new float[Padded]; S = new float[Padded]; A = new float[Padded]; Step = new float[Padded];
        var (theta, mu) = p.Wobble(0);
        Phi = theta;
        for (int k = 0; k < p.H; k++)
        {
            double ph = (k + 1) * Phi + p.Phase[k];
            Re[k] = (float)Math.Cos(ph); Im[k] = (float)Math.Sin(ph);
            A[k] = (float)(p.Amp[k] * (1 + mu) * (1 + p.Sway[k][0]));
        }
        for (int k = p.H; k < Padded; k++) Re[k] = 1;
    }
}
