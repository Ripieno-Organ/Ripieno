using System.IO.Compression;
using System.Text.Json;

namespace Ripieno.Core.Synthesis;

/// <summary>
/// How tightly a stop is written by <see cref="CompactCopy"/>.
/// <paramref name="PrecisionDb"/>: the error allowed on a harmonic, in dB under the strongest harmonic of the pipe (a weak
/// harmonic is written with coarser steps than a strong one: the same error in the sound).
/// <paramref name="Tolerance"/>: how far, in those steps, a curve may pass from a measured point that is left out
/// (0 = only points lying exactly on the line are left out).
/// <paramref name="ShapeEvery"/>: one pipe in so many keeps its own attack and release; the others take those of the
/// nearest such pipe and keep only their own steady sound (1 = every pipe its own).
/// </summary>
public sealed record CompactOptions(double PrecisionDb, double Tolerance, int ShapeEvery)
{
    /// <summary>The same numbers as the copy, only written tightly.</summary>
    public static readonly CompactOptions Faithful = new(84, 0, 1);
    /// <summary>
    /// The small one, to be judged by ear against <see cref="Faithful"/>. Every pipe keeps its own attack and release:
    /// the first trial (60 dB, 1, shapes of one pipe in 3) was 8 dB away from the samples at home on 23 Nov 2026, and
    /// on the stand-in pipes the shared shapes alone were the error (+14 dB against -57 without). The weight is taken
    /// back by a wider allowed error instead.
    /// </summary>
    public static readonly CompactOptions Reduced = new(54, 2, 1);
}

/// <summary>
/// A stop's copy (<see cref="RankCopy"/>) written for playing live and for shipping (23 Nov 2026: the whole organ as
/// «copia.json.gz» was 554 MB and its tables took minutes to make at the first load). Only what the live generator
/// reads: no breath, no harmonics above the ones the pipe plays, no movement for the harmonics too weak to move
/// (<see cref="LiveFloorDb"/>). The attack and release curves, 95 % of a copy, are written as whole steps sized by
/// what is heard and as the points of a broken line; a pipe is read on its own, when its table is made.
/// </summary>
public sealed class CompactCopy
{
    public const string FileName = "copia.ripienoVivo";
    /// <summary>Only the harmonics within this many dB of the strongest one move when played live (LiveTable.Make).</summary>
    public const double LiveFloorDb = 60;

    private const uint Magic = 0x31564352; // "RCV1"
    /// <summary>A curve value this far under the allowed error is silence.</summary>
    private const double SilenceDb = 30;

    private sealed record Entry(int ShapeFrom, int Steady, int SteadyLength, int Shapes, int ShapesLength);

    private readonly byte[] _bytes;
    // A note can have two pipes: where a rank of the ripieno breaks back, the key an octave above sounds the same note
    // from another pipe. They are told apart by their order in the copy, which is the order of the keys
    private readonly Dictionary<(int Note, int Again), Entry> _index = new();

    public int Rate { get; }
    public string Source { get; }
    public IReadOnlyCollection<int> Notes => _index.Keys.Select(k => k.Note).Distinct().ToList();

    /// <summary>
    /// The name of a pipe in a stop: its note, and «-2» for the second pipe of the same note («060», «060-2»). The live
    /// pipes of an .organ are named so (LiveStops).
    /// </summary>
    public static string PipeName(int note, int again = 0) => again > 0 ? $"{note:000}-{again + 1}" : $"{note:000}";

    public static bool TryPipeName(string name, out int note, out int again)
    {
        again = 0;
        string[] parts = name.Split('-');
        if (parts.Length > 2 || !int.TryParse(parts[0], out note)) { note = 0; return false; }
        if (parts.Length == 1) return true;
        if (!int.TryParse(parts[1], out int nth) || nth < 2) return false;
        again = nth - 1;
        return true;
    }

    /// <summary>For each pipe of a copy, how many pipes of the same note come before it.</summary>
    public static int[] Again(IReadOnlyList<PipeCopy> pipes) => Again(pipes.Select(p => p.Note));

    /// <summary>The same from the notes of the pipes, in their order.</summary>
    public static int[] Again(IEnumerable<int> notes)
    {
        var seen = new Dictionary<int, int>();
        return notes.Select(note => { int n = seen.GetValueOrDefault(note); seen[note] = n + 1; return n; }).ToArray();
    }

    private CompactCopy(byte[] bytes)
    {
        _bytes = bytes;
        using var r = new BinaryReader(new MemoryStream(bytes));
        if (bytes.Length < 16 || r.ReadUInt32() != Magic) throw new InvalidDataException("non è un registro dal vivo di Ripieno");
        Rate = r.ReadInt32();
        Source = r.ReadString();
        int count = r.ReadInt32();
        var rows = new (int Note, int From, int Steady, int Shapes)[count];
        for (int i = 0; i < count; i++) rows[i] = (r.ReadInt32(), r.ReadInt32(), r.ReadInt32(), r.ReadInt32());
        int at = (int)r.BaseStream.Position;
        var seen = new Dictionary<int, int>();
        foreach (var row in rows)
        {
            int again = seen.GetValueOrDefault(row.Note);
            seen[row.Note] = again + 1;
            _index[(row.Note, again)] = new Entry(row.From, at, row.Steady, at + row.Steady, row.Shapes);
            at += row.Steady + row.Shapes;
        }
        if (at > bytes.Length || Rate <= 0) throw new InvalidDataException("registro dal vivo troncato");
    }

    public static CompactCopy Read(string file) => new(File.ReadAllBytes(file));

    /// <summary>The copy as «RipienoSintesi copia» wrote it.</summary>
    public static RankCopy ReadJson(string file)
    {
        using var gz = new GZipStream(File.OpenRead(file), CompressionMode.Decompress);
        return JsonSerializer.Deserialize<RankCopy>(gz) ?? throw new InvalidDataException("copia vuota");
    }

    /// <summary>
    /// The numbers of one pipe (callable from several threads); null when the stop has no such note.
    /// <paramref name="again"/>: 1 for the second pipe of that note.
    /// </summary>
    public PipeCopy? Pipe(int note, int again = 0)
    {
        if (!_index.TryGetValue((note, again), out var e)) return null;
        var pipe = new PipeCopy { Note = note };
        using (var r = Open(e.Steady, e.SteadyLength)) ReadSteady(r, pipe);
        var from = e.ShapeFrom != note && _index.TryGetValue((e.ShapeFrom, 0), out var other) && other.ShapesLength > 0 ? other : e;
        if (from.ShapesLength > 0)
            using (var r = Open(from.Shapes, from.ShapesLength)) ReadShapes(r, pipe);
        return pipe;
    }

    /// <summary>
    /// Bytes the table of one pipe takes in the engine once loaded (LiveTable.Make: level and phase of every harmonic and
    /// side with the slow sines that move them, their attack curves hop by hop and the release rows as long as
    /// <see cref="LiveTable.ReleaseRows"/> keeps them): what the loading settings page counts for a stop played live.
    /// The pipe is unpacked for it (milliseconds; callable from several threads). 0 when the stop has no such note.
    /// </summary>
    public long TableBytes(int note, int again = 0)
    {
        if (Pipe(note, again) is not { Channels.Count: > 0 } steady) return 0;
        int sides = steady.Channels.Count, harmonics = steady.Channels[0].Amp.Length;
        // The slow sines of the harmonics that move (LiveTable.Make: those within LiveFloorDb of the side's strongest, level
        // and phase, a sine per band and one more where the sides also move apart), five numbers each
        long moving = 2 * steady.Channels.Sum(ch => ch.Amp.Length == 0 ? 0 : ch.Amp.Count(a => a >= ch.Amp.Max() * Math.Pow(10, -LiveFloorDb / 20)));
        long sines = 5L * (CopyLayout.SwayEdges.Length - 1) * (sides < 2 ? 1 : 2) * moving;
        bool shapes = steady.Channels[0].AttackAmp.Length > 0;
        int[] release = LiveTable.ReleaseRows(steady, harmonics, Rate);
        long each = (long)harmonics * sides;
        // Per release hop: its row, its pitch, where the row begins and how long it is
        return sizeof(float) * (each * (2 + (shapes ? 2L * CopyLayout.AttackHops : 0)) + (long)sides * release.Sum(n => (long)n) + 3L * release.Length + sines);
    }

    /// <summary>
    /// A block unpacked whole, then read from memory: the numbers are read a byte or four at a time, and asking the
    /// unpacker for each of them was 88 % of the load of a Fourier organ (15 Dec 2026, Pibrac: 60 s of 68 of work).
    /// </summary>
    private BinaryReader Open(int offset, int length)
    {
        var plain = new MemoryStream();
        using (var brotli = new BrotliStream(new MemoryStream(_bytes, offset, length, writable: false), CompressionMode.Decompress)) brotli.CopyTo(plain);
        plain.Position = 0;
        return new BinaryReader(plain);
    }

    /// <summary>
    /// A harmonic this far under the pipe's strongest one, even at its loudest moment, is not played live: it is under
    /// the threshold of hearing at any volume an organ is played at, and the low pipes have a hundred of them (23 Nov
    /// 2026: the live organ was over the time of a block where the sampled one was not). synth.rs RELATIVE_SILENT is the same.
    /// 80 dB at first: on the real pipes it left out next to nothing (87-100 % played); at 70 the low stops, the dear
    /// ones, play 67-78 % of their harmonics.
    /// </summary>
    public const double SilentDb = 70;

    /// <summary>How many harmonics a pipe of this note plays live: those under 19 kHz (CopySynth.Plan) that can be heard.</summary>
    public static int Harmonics(PipeCopy m, int rate) => Audible(m, Under19k(m, rate));

    /// <summary>The harmonics of the pipe under 19 kHz, heard or not.</summary>
    public static int Under19k(PipeCopy m, int rate)
    {
        double f = 440 * Math.Pow(2, (m.Note - 69) / 12.0);
        return Math.Clamp((int)(Math.Min(19000, 0.45 * rate) / f), 1, Math.Max(1, m.Channels.Min(c => c.Amp.Length)));
    }

    /// <summary>Of the first <paramref name="harmonics"/>, how many up to the last one within <paramref name="silentDb"/> of the strongest.</summary>
    public static int Audible(PipeCopy m, int harmonics, double silentDb = SilentDb)
    {
        double least = m.Channels.Max(c => c.Amp.Take(harmonics).Max()) * Math.Pow(10, -silentDb / 20);
        // The release is played from where the harmonic is, 16 times its steady level at most (synth.rs)
        bool Heard(ChannelCopy c, int k) => c.Amp[k] * Math.Max(Most(c.AttackAmp, k), Math.Min(16, Most(c.ReleaseAmp, k))) >= least;
        while (harmonics > 1 && !m.Channels.Any(c => Heard(c, harmonics - 1))) harmonics--;
        return harmonics;
    }

    /// <summary>
    /// One pipe as it lies in the file: a tenth of the megabytes its <see cref="PipeCopy"/> takes in memory. The Fourier
    /// import packs each pipe as soon as it is measured and keeps only this (15 Dec 2026: the copies of a whole organ
    /// held until the end were 3 MB a pipe, 8 GB on an organ of 2500 pipes).
    /// </summary>
    public sealed record PackedPipe(int Note, double Cents, byte[] Steady, byte[] Shapes);

    public static PackedPipe Pack(PipeCopy m, int rate, CompactOptions options)
    {
        int harmonics = Harmonics(m, rate);
        return new PackedPipe(m.Note, m.Cents, Packed(w => WriteSteady(w, m, harmonics)), Packed(w => WriteShapes(w, m, harmonics, options)));
    }

    public static void Write(string file, RankCopy rank, CompactOptions options)
    {
        var packed = new PackedPipe[rank.Pipes.Count];
        Parallel.For(0, packed.Length, i => packed[i] = Pack(rank.Pipes[i], rank.Rate, options));
        Write(file, rank.Source, rank.Rate, packed, options.ShapeEvery);
    }

    /// <summary>The stop's file from its pipes already packed, in the order of the copy.</summary>
    public static void Write(string file, string? source, int rate, IReadOnlyList<PackedPipe> packed, int shapeEvery = 1)
    {
        // A stable sort: two pipes of one note stay in the order of the copy
        var pipes = packed.OrderBy(p => p.Note).ToList();
        int every = Math.Max(1, shapeEvery);
        // The pipe in the middle of each group keeps the shapes for the group; with its own shapes a pipe names itself
        int Keeper(int i) => every == 1 ? pipes[i].Note : pipes[Math.Min(pipes.Count - 1, i / every * every + every / 2)].Note;
        byte[] Shapes(int i) => every == 1 || Keeper(i) == pipes[i].Note ? pipes[i].Shapes : [];
        string temp = file + ".tmp";
        using (var w = new BinaryWriter(File.Create(temp)))
        {
            w.Write(Magic); w.Write(rate); w.Write(source ?? ""); w.Write(pipes.Count);
            for (int i = 0; i < pipes.Count; i++) { w.Write(pipes[i].Note); w.Write(Keeper(i)); w.Write(pipes[i].Steady.Length); w.Write(Shapes(i).Length); }
            for (int i = 0; i < pipes.Count; i++) { w.Write(pipes[i].Steady); w.Write(Shapes(i)); }
        }
        File.Move(temp, file, overwrite: true);
    }

    /// <summary>
    /// Brotli's effort, 0-11. At 11 packing a pipe took longer than measuring it (15 Dec 2026, Pibrac: 2087 s of 3360 of
    /// work), for a file a few per cent smaller.
    /// </summary>
    private const int PackQuality = 9;

    private static byte[] Packed(Action<BinaryWriter> write)
    {
        // Written plain, then packed in one go: the same bytes as packing number by number, without a call per number
        using var plain = new MemoryStream();
        using (var w = new BinaryWriter(plain, System.Text.Encoding.UTF8, leaveOpen: true)) write(w);
        using var bytes = new MemoryStream();
        using (var brotli = new BrotliStream(bytes, new BrotliCompressionOptions { Quality = PackQuality }, leaveOpen: true)) brotli.Write(plain.GetBuffer(), 0, (int)plain.Length);
        return bytes.ToArray();
    }

    // ---- the steady sound: a few numbers per harmonic ----

    private static void WriteSteady(BinaryWriter w, PipeCopy m, int harmonics)
    {
        w.Write(m.F0); w.Write(m.Cents); w.Write(harmonics); w.Write((byte)m.Channels.Count);
        Halves(w, m.PitchSway, m.PitchSway.Length);
        Halves(w, m.AmpTogether, Math.Min(harmonics, m.AmpTogether.Length));
        Halves(w, m.PhaseTogether, Math.Min(harmonics, m.PhaseTogether.Length));
        foreach (var ch in m.Channels)
        {
            double least = ch.Amp.Take(harmonics).Max() * Math.Pow(10, -LiveFloorDb / 20);
            for (int k = 0; k < harmonics; k++) w.Write((float)ch.Amp[k]);
            for (int k = 0; k < harmonics; k++) w.Write((float)(k < ch.Phase.Length ? ch.Phase[k] : 0));
            foreach (var sway in new[] { ch.AmpSway, ch.PhaseSway })
                for (int k = 0; k < harmonics; k++)
                {
                    // A harmonic under the floor stands still when played live: its movement is not kept
                    var bands = k < sway.Length && ch.Amp[k] >= least ? sway[k] : [];
                    Halves(w, bands, bands.Length);
                }
        }
    }

    private static void ReadSteady(BinaryReader r, PipeCopy m)
    {
        m.F0 = r.ReadDouble(); m.Cents = r.ReadDouble();
        int harmonics = r.ReadInt32(), sides = r.ReadByte();
        m.PitchSway = Halves(r); m.AmpTogether = Halves(r); m.PhaseTogether = Halves(r);
        for (int side = 0; side < sides; side++)
        {
            var ch = new ChannelCopy { Amp = new double[harmonics], Phase = new double[harmonics], AmpSway = new double[harmonics][], PhaseSway = new double[harmonics][] };
            for (int k = 0; k < harmonics; k++) ch.Amp[k] = r.ReadSingle();
            for (int k = 0; k < harmonics; k++) ch.Phase[k] = r.ReadSingle();
            foreach (var sway in new[] { ch.AmpSway, ch.PhaseSway })
                for (int k = 0; k < harmonics; k++) sway[k] = Halves(r);
            m.Channels.Add(ch);
        }
    }

    private static void Halves(BinaryWriter w, double[] values, int count)
    {
        w.Write7BitEncodedInt(count);
        for (int i = 0; i < count; i++) w.Write((Half)values[i]);
    }

    private static double[] Halves(BinaryReader r)
    {
        var values = new double[r.Read7BitEncodedInt()];
        for (int i = 0; i < values.Length; i++) values[i] = (double)r.ReadHalf();
        return values;
    }

    // ---- attack and release: curves in time ----

    private static void WriteShapes(BinaryWriter w, PipeCopy m, int harmonics, CompactOptions o)
    {
        double peak = m.Channels.Max(c => c.Amp.Take(harmonics).Max());
        double allowed = peak * Math.Pow(10, -o.PrecisionDb / 20);
        w.Write(m.ReleaseWindow);
        // The pitch of the release turns every harmonic by its number: the step is the allowed error on the highest
        double pitchStep = Math.Clamp(Math.Pow(10, -o.PrecisionDb / 20) / harmonics, 1e-6, 1e-3);
        w.Write(pitchStep);
        Points(w, m.ReleasePitch, pitchStep, o.Tolerance);
        w.Write((byte)m.Channels.Count);
        foreach (var ch in m.Channels)
        {
            Levels(w, ch.AttackAmp, ch, harmonics, allowed, o);
            int count = Math.Min(harmonics, ch.AttackPhase.Length);
            w.Write7BitEncodedInt(count);
            for (int c = 0; c < count; c++)
            {
                double step = ch.Amp[c] > 0 ? Math.Clamp(allowed / (ch.Amp[c] * Most(ch.AttackAmp, c)), 1e-5, 0.25) : 0.25;
                w.Write((float)step);
                Points(w, ch.AttackPhase[c], (float)step, o.Tolerance);
            }
            Levels(w, ch.ReleaseAmp, ch, harmonics, allowed, o);
        }
    }

    private static void ReadShapes(BinaryReader r, PipeCopy m)
    {
        m.ReleaseWindow = r.ReadInt32();
        m.ReleasePitch = Points(r, r.ReadDouble());
        int sides = r.ReadByte();
        for (int side = 0; side < sides; side++)
        {
            double[][] attack = Levels(r);
            var phase = new double[r.Read7BitEncodedInt()][];
            for (int c = 0; c < phase.Length; c++) phase[c] = Points(r, r.ReadSingle());
            double[][] release = Levels(r);
            // A pipe that takes its shapes from a neighbour with more sides or fewer: its own sides, the last one again if short
            for (int s = side; s < (side == sides - 1 ? m.Channels.Count : Math.Min(side + 1, m.Channels.Count)); s++)
                (m.Channels[s].AttackAmp, m.Channels[s].AttackPhase, m.Channels[s].ReleaseAmp) = (attack, phase, release);
        }
    }

    /// <summary>
    /// Levels against the steady one, written on a dB-like scale: a pipe dying away is a straight line there. The step is
    /// the allowed error at the steady level; under <see cref="SilenceDb"/> below the allowed error it is silence.
    /// </summary>
    private static void Levels(BinaryWriter w, double[][] curves, ChannelCopy ch, int harmonics, double allowed, CompactOptions o)
    {
        int count = Math.Min(harmonics, curves.Length);
        w.Write7BitEncodedInt(count);
        for (int c = 0; c < count; c++)
        {
            double amp = ch.Amp[c];
            double floor = amp > 0 ? Math.Max(allowed * Math.Pow(10, -SilenceDb / 20) / amp, 1e-9) : 0;
            double step = amp > 0 ? Math.Clamp(allowed / (amp * Most(curves, c)), 1e-5, 0.25) : 0.25;
            w.Write((float)step); w.Write((float)floor);
            // Read back as floats: the same numbers on both sides
            double s = (float)step, f = (float)floor;
            Points(w, f > 0 ? curves[c].Select(v => Math.Log(Math.Max(v, f) / f)).ToArray() : new double[curves[c].Length], s, o.Tolerance);
        }
    }

    /// <summary>
    /// The highest a harmonic gets against its steady level, at least 1: one that is weak when steady but strong in the
    /// attack (the chiff) is written as finely as its loudest moment asks. A harmonic beyond the measured curves moves
    /// as the last of them (LiveTable.Make).
    /// </summary>
    internal static double Most(double[][] curves, int c)
    {
        if (curves.Length == 0) return 1;
        var curve = curves[Math.Min(c, curves.Length - 1)];
        return curve.Length > 0 ? Math.Max(1, curve.Max()) : 1;
    }

    private static double[][] Levels(BinaryReader r)
    {
        var curves = new double[r.Read7BitEncodedInt()][];
        for (int c = 0; c < curves.Length; c++)
        {
            double step = r.ReadSingle(), floor = r.ReadSingle();
            var x = Points(r, step);
            for (int i = 0; i < x.Length; i++) x[i] = x[i] <= 0 ? 0 : floor * Math.Exp(x[i]);
            curves[c] = x;
        }
        return curves;
    }

    /// <summary>
    /// A curve as whole steps, and of those only the corners of a broken line that passes within
    /// <paramref name="tolerance"/> steps of every point left out: how far to the next corner, how much it rises.
    /// </summary>
    private static void Points(BinaryWriter w, double[] values, double step, double tolerance)
    {
        w.Write7BitEncodedInt(values.Length);
        if (values.Length == 0) return;
        var q = values.Select(v => (long)Math.Round(v / step)).ToArray();
        w.Write7BitEncodedInt64(Zigzag(q[0]));
        int a = 0;
        while (a < q.Length - 1)
        {
            // The slopes from a that pass within the tolerance of every point seen so far; the farthest point whose own slope is one of them
            double low = double.NegativeInfinity, high = double.PositiveInfinity;
            int best = a + 1;
            for (int b = a + 1; b < q.Length; b++)
            {
                double slope = (q[b] - q[a]) / (double)(b - a);
                if (slope >= low - 1e-9 && slope <= high + 1e-9) best = b;
                low = Math.Max(low, (q[b] - tolerance - q[a]) / (b - a));
                high = Math.Min(high, (q[b] + tolerance - q[a]) / (b - a));
                if (low > high + 1e-9) break;
            }
            w.Write7BitEncodedInt(best - a);
            w.Write7BitEncodedInt64(Zigzag(q[best] - q[a]));
            a = best;
        }
    }

    private static double[] Points(BinaryReader r, double step)
    {
        var values = new double[r.Read7BitEncodedInt()];
        if (values.Length == 0) return values;
        long q = Unzigzag(r.Read7BitEncodedInt64());
        values[0] = q * step;
        int a = 0;
        while (a < values.Length - 1)
        {
            int gap = r.Read7BitEncodedInt();
            long rise = Unzigzag(r.Read7BitEncodedInt64());
            if (gap < 1 || a + gap >= values.Length) throw new InvalidDataException("curva rotta");
            for (int i = 1; i <= gap; i++) values[a + i] = (q + rise * (double)i / gap) * step;
            q += rise; a += gap;
        }
        return values;
    }

    private static long Zigzag(long v) => (v << 1) ^ (v >> 63);
    private static long Unzigzag(long v) => (long)((ulong)v >> 1) ^ -(v & 1);

    /// <summary>
    /// How far the attack and release of <paramref name="made"/> are from those of <paramref name="copy"/>: the worst
    /// and the mean error of a harmonic (level, and phase weighed by its level) in dB under the pipe's strongest harmonic.
    /// </summary>
    public static (double WorstDb, double MeanDb) Error(PipeCopy copy, PipeCopy made, int rate)
    {
        int harmonics = Harmonics(copy, rate);
        double peak = copy.Channels.Max(c => c.Amp.Take(harmonics).Max()), worst = 0, sum = 0;
        long count = 0;
        void Add(double error) { worst = Math.Max(worst, error); sum += error * error; count++; }
        for (int side = 0; side < copy.Channels.Count; side++)
        {
            ChannelCopy a = copy.Channels[side], b = made.Channels[side];
            for (int k = 0; k < harmonics; k++)
            {
                void Each(double[][] x, double[][] y, bool phase)
                {
                    if (x.Length == 0 || y.Length == 0) return;
                    double[] u = x[Math.Min(k, x.Length - 1)], v = y[Math.Min(k, y.Length - 1)];
                    var level = phase ? a.AttackAmp[Math.Min(k, a.AttackAmp.Length - 1)] : null;
                    for (int h = 0; h < Math.Max(u.Length, v.Length); h++)
                        Add(a.Amp[k] * Math.Abs(Synth.Curve(u, h) - Synth.Curve(v, h)) * (level == null ? 1 : Math.Min(1, Synth.Curve(level, h))));
                }
                Each(a.AttackAmp, b.AttackAmp, false);
                Each(a.AttackPhase, b.AttackPhase, true);
                Each(a.ReleaseAmp, b.ReleaseAmp, false);
            }
        }
        double Db(double v) => 20 * Math.Log10(Math.Max(v, 1e-12) / Math.Max(peak, 1e-12));
        return (Db(worst), Db(count > 0 ? Math.Sqrt(sum / count) : 0));
    }
}
