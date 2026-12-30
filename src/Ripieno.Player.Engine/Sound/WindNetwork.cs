using System.Runtime.InteropServices;

namespace Ripieno.Player.Engine.Sound;

/// <summary>How a reservoir of the engine answers (wind.rs, <c>WindShape</c>: same layout).</summary>
[StructLayout(LayoutKind.Sequential)]
public struct NativeWindShape
{
    /// <summary>The demand at which the sag is half the greatest, in the unit of the pipes' needs (here kg/s).</summary>
    public float Capacity;
    public float SagSeconds, RecoverSeconds;
    /// <summary>1 = a weighted reservoir that bounces.</summary>
    public int Spring;
}

/// <summary>
/// The wind an organ brings with it, as the engine takes it: for every pipe of <see cref="OrganSound.Pipes"/> the
/// compartment it draws from (-1 = none) and the air it takes, and the shape of each compartment's reservoir.
/// Made by <see cref="WindNetwork.Shapes"/> from the organ's own data.
/// </summary>
/// <param name="PitchShareOfPipe">How much of the wind's pitch each pipe follows (1 = all, 0 = none: the organ says it pipe by pipe).</param>
/// <param name="LevelShareOfPipe">The same for its loudness.</param>
public sealed record OrganWind(int[] CompartmentOfPipe, float[] NeedOfPipe, float[] PitchShareOfPipe, float[] LevelShareOfPipe, NativeWindShape[] Shapes)
{
    /// <summary>
    /// The figures of each reservoir, for a report (RipienoCheck): its capacity and times, how many pipes draw from it and
    /// how much all of them together would ask, in capacities (the sag is half the greatest at 1.1 capacities).
    /// </summary>
    public string Describe()
    {
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        var parts = new List<string>();
        for (int s = 0; s < Shapes.Length; s++)
        {
            int pipes = 0, deaf = 0;
            double all = 0;
            for (int p = 0; p < CompartmentOfPipe.Length; p++)
            {
                if (CompartmentOfPipe[p] != s) continue;
                pipes++;
                all += NeedOfPipe[p];
                if (PitchShareOfPipe[p] == 0) deaf++;
            }
            var shape = Shapes[s];
            parts.Add(string.Create(inv, $"serbatoio {s + 1}: capacità {shape.Capacity:0.####} kg/s, cala in {shape.SagSeconds * 1000:0} ms, torna in {shape.RecoverSeconds * 1000:0} ms{(shape.Spring == 1 ? ", a molla (mantice col peso)" : "")}; {pipes} canne che insieme chiedono {all:0.####} kg/s = {all / shape.Capacity:0.0} capacità{(deaf > 0 ? $"; {deaf} non seguono l'altezza" : "")}"));
        }
        int none = CompartmentOfPipe.Count(c => c < 0);
        return string.Join(" | ", parts) + $" | canne che non seguono il vento: {none}";
    }
}

/// <summary>
/// The wind system a Hauptwerk organ describes (29 Dec 2026): compartments of air joined by linkages, and the air each
/// pipe takes from one of them. The one owner of what Ripieno makes of those data, by the user's decision of that day:
/// «prendi i dati dell'organo ma li usi per regolare il nostro vento». So the data say WHICH pipes share their air, HOW
/// MUCH each takes, how much the blower and the trunks can give and how quickly the pressure follows; the depth, its
/// ceiling (6 cents and 0.6 dB at 0.5) and how pitch and level follow the pressure stay those of wind.rs, whose
/// reservoirs this class only gives a shape to. Nothing here runs while the organ plays.
/// <para>The physics is the textbook one: the pressure of a closed volume follows the mass of air in it (ideal gas at
/// constant temperature); a linkage lets through a flow that goes with the square root of the pressure difference, the
/// figure given being the flow at a reference difference; a speaking pipe is a linkage to the open air. Tried apart
/// first with Giubiasco's figures (docs/prove/vento-rete-giubiasco.rs).</para>
/// </summary>
public sealed class WindNetwork
{
    /// <param name="VolumeM3">Null = without end (the open air, a blower's inlet): its pressure never moves.</param>
    /// <param name="PressureInches">Of a compartment without end: its pressure, in inches of water. Of a weighted one:
    /// the pressure its weight makes, which it holds for as long as air enough comes in and never goes above (its
    /// regulator shuts, or it is full).</param>
    /// <param name="Weighted">A bellows with a weight on it: what it feeds bounces.</param>
    public sealed record Compartment(int Id, double? VolumeM3, double PressureInches = 0, bool Weighted = false);

    /// <param name="FlowKgPerSecond">Through it at a difference of <paramref name="AtInches"/>.</param>
    /// <param name="Open">False = a valve that is shut while the organ plays: nothing goes through.</param>
    public sealed record Linkage(int From, int To, double FlowKgPerSecond, double AtInches = 1, bool Open = true);

    /// <param name="Compartment">The id of the compartment the pipe draws from; 0 or one the organ has not = none.</param>
    /// <param name="FlowKgPerSecond">The air it takes at <paramref name="AtInches"/> (0 = at the pressure its compartment rests at).</param>
    /// <param name="PitchShare">How much of the wind's pitch it follows: Hauptwerk's «pitch modulation depth» over 100 (0 on many organs).</param>
    /// <param name="LevelShare">The same for its loudness: 10^(dB adjust / 20), so 0 dB = all of it, -12 dB a quarter.</param>
    public readonly record struct Pipe(int Compartment, double FlowKgPerSecond, double AtInches, double PitchShare = 1, double LevelShare = 1);

    public List<Compartment> Compartments { get; init; } = [];
    public List<Linkage> Linkages { get; init; } = [];

    /// <summary>
    /// The organ's own figure of how a pipe goes flat: this many cents at this share of its air (Giubiasco: 3.3 cents at
    /// 96.8 %). Read as a straight line from full air; it says at which pressure our sag is half way.
    /// </summary>
    public double FlatCents { get; init; } = 3.3;
    public double FlatAtFlowShare { get; init; } = 0.968;

    /// <summary>Cents of the natural depth's ceiling (wind.rs, CENTS_AT_FULL_SAG at depth 0.5): half of it is where a reservoir is at its capacity.</summary>
    private const double CeilingCents = 6.0;
    /// <summary>Share of the capacity that costs nothing (wind.rs, FREE_SHARE): the sag is half at 1 + this times the capacity.</summary>
    private const double FreeShare = 0.1;
    private const double GasConstantTimesKelvin = 287.05 * 293.15, PascalPerInch = 249.089;

    private double[] _p = [], _old = [];

    /// <summary>
    /// The engine's wind for <paramref name="pipes"/> (one for every pipe of the organ, in its order): null when the data
    /// make no sense for it (no compartment that sags feeds a pipe, the organ at rest has no pressure, figures not
    /// numbers), and then the organ plays with the classic wind as before.
    /// </summary>
    public OrganWind? Shapes(IReadOnlyList<Pipe> pipes)
    {
        if (!pipes.Any(p => p.Compartment > 0)) return null;
        if (Compartments.Count == 0 || !(FlatCents > 0) || !(FlatAtFlowShare > 0 && FlatAtFlowShare < 1)) return null;
        if (Compartments.Any(c => c.VolumeM3 is { } v && !(v > 0)) || Linkages.Any(l => !(l.FlowKgPerSecond >= 0) || !(l.AtInches > 0))) return null;
        var index = new Dictionary<int, int>();
        for (int i = 0; i < Compartments.Count; i++) index[Compartments[i].Id] = i;

        // At rest: blower running, nothing speaking
        _p = Compartments.Select(c => c.VolumeM3 == null ? c.PressureInches : 0.0).ToArray();
        _old = new double[_p.Length];
        FindWays(index);
        Settle(-1, 0, 1);
        var rest = (double[])_p.Clone();

        // The share of its pressure at which a compartment is «at capacity»: where the organ's own figure gives half our ceiling
        double flow = 1 - CeilingCents / 2 * (1 - FlatAtFlowShare) / FlatCents;
        if (!(flow > 0.3 && flow < 1)) return null;
        double share = flow * flow;

        var shapes = new List<NativeWindShape>();
        var shapeOf = new Dictionary<int, int>();
        var of = new int[pipes.Count];
        var need = new float[pipes.Count];
        var pitch = new float[pipes.Count];
        var level = new float[pipes.Count];
        Array.Fill(of, -1);
        for (int p = 0; p < pipes.Count; p++)
        {
            var pipe = pipes[p];
            if (!(pipe.FlowKgPerSecond > 0) || !(pipe.AtInches >= 0) || !index.TryGetValue(pipe.Compartment, out int c)) continue;
            if (Compartments[c].VolumeM3 == null || !(rest[c] > 0.05)) continue;   // without end, or no wind there: it follows nothing
            if (!shapeOf.TryGetValue(c, out int s))
            {
                if (Shape(index, c, rest, share) is not { } shape) { shapeOf[c] = s = -1; }
                else { shapeOf[c] = s = shapes.Count; shapes.Add(shape); }
            }
            if (s < 0) continue;
            of[p] = s;
            // Its air at the pressure the organ rests at
            need[p] = (float)(pipe.AtInches > 0 ? pipe.FlowKgPerSecond * Math.Sqrt(rest[c] / pipe.AtInches) : pipe.FlowKgPerSecond);
            pitch[p] = (float)Math.Clamp(double.IsFinite(pipe.PitchShare) ? pipe.PitchShare : 1, 0, 4);
            level[p] = (float)Math.Clamp(double.IsFinite(pipe.LevelShare) ? pipe.LevelShare : 1, 0, 4);
        }
        return shapes.Count == 0 ? null : new OrganWind(of, need, pitch, level, shapes.ToArray());
    }

    /// <summary>The reservoir of compartment <paramref name="c"/>: its capacity and its times, from the network around it.</summary>
    private NativeWindShape? Shape(Dictionary<int, int> index, int c, double[] rest, double share)
    {
        // The air drawn that brings it to `share` of its rest pressure, once settled: each trial starts from the last one
        // (there is one rest only for a draw), or a net of fifty compartments took ten seconds
        rest.CopyTo(_p, 0);
        double Settled(double draw)
        {
            Settle(c, draw, rest[c]);
            return _p[c] / rest[c];
        }
        double high = 1e-4;
        while (Settled(high) > share && high < 1e3) high *= 2;
        if (high >= 1e3) return null;   // nothing makes it sag
        double low = 0;
        while (high - low > 1e-4 * high)
        {
            double mid = 0.5 * (low + high);
            if (Settled(mid) > share) low = mid; else high = mid;
        }
        double draw = 0.5 * (low + high);
        double bottom = Settled(draw) * rest[c];

        // How quickly: the time to 63 % of the way down when that air is asked at once, and of the way back when it stops
        double Time(double from, double to, double drawn)
        {
            const double step = 0.0005;
            double goal = from + (to - from) * (1 - Math.Exp(-1));
            for (double t = step; t < 3; t += step)
            {
                Step(c, drawn, rest[c], step);
                if (to < from ? _p[c] <= goal : _p[c] >= goal) return t;
            }
            return 3;
        }
        rest.CopyTo(_p, 0);
        double sag = Time(rest[c], bottom, draw);
        Settle(c, draw, rest[c]);
        double recover = Time(_p[c], rest[c], 0);
        bool weighted = Compartments[c].Weighted || Linkages.Any(l => l.Open && index.TryGetValue(l.To, out int to) && to == c
            && index.TryGetValue(l.From, out int from) && Compartments[from].Weighted);
        return new NativeWindShape
        {
            Capacity = (float)(draw / (1 + FreeShare)),
            SagSeconds = (float)Math.Clamp(sag, 0.002, 2),
            RecoverSeconds = (float)Math.Clamp(recover, 0.002, 2),
            Spring = weighted ? 1 : 0,
        };
    }

    /// <summary>A linkage seen from one compartment: the other end, and the flow over the root of its reference difference.</summary>
    private readonly record struct Way(int Other, double Flow);

    /// <summary>The open linkages of each compartment, looked up once: the pressures are solved hundreds of thousands of times.</summary>
    private Way[][] _ways = [];

    private void FindWays(Dictionary<int, int> index)
    {
        var ways = Compartments.Select(_ => new List<Way>()).ToArray();
        foreach (var l in Linkages)
        {
            if (!l.Open || !index.TryGetValue(l.From, out int from) || !index.TryGetValue(l.To, out int to)) continue;
            double flow = l.FlowKgPerSecond / Math.Sqrt(l.AtInches);
            ways[to].Add(new(from, flow));
            ways[from].Add(new(to, flow));
        }
        _ways = ways.Select(w => w.ToArray()).ToArray();
    }

    /// <summary>
    /// The pressure compartment <paramref name="i"/> ends the step with: where p - old - k * (air into it at p) is zero. That
    /// grows with p, so Newton's steps are kept between two pressures known to be under and over it (halving when one
    /// falls outside): a few turns to the last figures, against the 48 halvings of before, seconds at the load of an organ.
    /// </summary>
    private double Solve(int i, double old, double k, int drawn, double draw, double restOfDrawn)
    {
        const double smooth = 1e-4;   // the root of a difference has no slope at zero without it
        double low = -1, high = 400, p = Math.Clamp(_p[i], low, high);
        for (int n = 0; n < 60; n++)
        {
            double into = 0, slope = 0;
            foreach (var way in _ways[i])
            {
                double difference = _p[way.Other] - p, size = Math.Abs(difference) + smooth, root = Math.Sqrt(size);
                into += way.Flow * difference / root;
                slope += way.Flow * (0.5 * Math.Abs(difference) + smooth) / (size * root);
            }
            if (i == drawn && p > 0)
            {
                double asked = draw * Math.Sqrt(p / restOfDrawn);
                into -= asked;
                slope += 0.5 * asked / p;
            }
            double wrong = p - old - k * into;
            if (wrong > 0) high = p; else low = p;
            double next = p - wrong / (1 + k * slope);
            if (!(next > low && next < high)) next = 0.5 * (low + high);
            if (Math.Abs(next - p) < 1e-11) return next;
            p = next;
        }
        return p;
    }

    /// <summary>One implicit step: each closed compartment solved for its own pressure, a few sweeps (stiff volumes are no trouble).</summary>
    private void Step(int drawn, double draw, double restOfDrawn, double seconds)
    {
        _p.CopyTo(_old, 0);
        for (int sweep = 0; sweep < 6; sweep++)
            for (int i = 0; i < Compartments.Count; i++)
            {
                if (Compartments[i].VolumeM3 is not { } volume) continue;
                double k = GasConstantTimesKelvin / (volume * PascalPerInch) * seconds;
                _p[i] = Solve(i, _old[i], k, drawn, draw, restOfDrawn);
                if (Compartments[i].Weighted && Compartments[i].PressureInches > 0) _p[i] = Math.Min(_p[i], Compartments[i].PressureInches);
            }
    }

    /// <summary>
    /// The net at rest: what comes into each closed compartment goes out of it. Each linkage is taken as a plain
    /// resistance, that of the difference found the turn before, and all the pressures are found together: the
    /// error halves at every turn whatever the length of the chain (compartments in a row of fifty, with one pressure
    /// at a time, took ten seconds at the load of an organ). A weighted bellows is held at the pressure of its weight as
    /// long as more air comes than goes. False = it did not close, the pressures are as they were.
    /// </summary>
    private bool Balance(int drawn, double draw, double restOfDrawn)
    {
        const double smooth = 1e-4, hold = 1e-12;   // hold: a compartment linked to nothing keeps its pressure
        int count = _p.Length;
        var start = (double[])_p.Clone();
        var held = new bool[count];
        var a = new double[count, count];
        var b = new double[count];
        for (int turn = 0; turn < 200; turn++)
        {
            Array.Clear(a);
            for (int i = 0; i < count; i++)
            {
                b[i] = start[i];
                a[i, i] = 1;
                if (Compartments[i].VolumeM3 == null) continue;
                double sum = hold, into = 0;
                foreach (var way in _ways[i])
                {
                    double through = way.Flow / Math.Sqrt(Math.Abs(_p[way.Other] - _p[i]) + smooth);
                    a[i, way.Other] -= through;
                    sum += through;
                    into += through * (_p[way.Other] - _p[i]);
                }
                if (i == drawn)
                {
                    double asked = draw / Math.Sqrt(Math.Max(_p[i], smooth) * restOfDrawn);
                    sum += asked;
                    into -= asked * _p[i];
                }
                bool capped = Compartments[i].Weighted && Compartments[i].PressureInches > 0;
                held[i] = capped && _p[i] >= Compartments[i].PressureInches && into >= 0;
                if (held[i])
                {
                    for (int j = 0; j < count; j++) a[i, j] = 0;
                    a[i, i] = 1;
                    b[i] = Compartments[i].PressureInches;
                }
                else
                {
                    a[i, i] = sum;
                    b[i] = hold * start[i];
                }
            }
            Eliminate(a, b);
            double moved = 0;
            for (int i = 0; i < count; i++)
            {
                double p = b[i];
                if (Compartments[i].Weighted && Compartments[i].PressureInches > 0) p = Math.Min(p, Compartments[i].PressureInches);
                if (!double.IsFinite(p)) { start.CopyTo(_p, 0); return false; }
                moved = Math.Max(moved, Math.Abs(p - _p[i]));
                _p[i] = p;
            }
            if (turn > 2 && moved < 1e-8) return true;
        }
        start.CopyTo(_p, 0);
        return false;
    }

    /// <summary>The unknowns of a x = b left in b (each row outweighs its others here: no rows to exchange).</summary>
    private static void Eliminate(double[,] a, double[] b)
    {
        int count = b.Length;
        for (int i = 0; i < count; i++)
            for (int r = i + 1; r < count; r++)
            {
                double times = a[r, i] / a[i, i];
                if (times == 0) continue;
                for (int c = i + 1; c < count; c++) a[r, c] -= times * a[i, c];
                b[r] -= times * b[i];
            }
        for (int i = count - 1; i >= 0; i--)
        {
            for (int c = i + 1; c < count; c++) b[i] -= a[i, c] * b[c];
            b[i] /= a[i, i];
        }
    }

    /// <summary>
    /// Where the pressures come to rest under that draw. Solved as what it is, a net at rest (<see cref="Balance"/>); only
    /// when that does not close, time is let go by in growing steps.
    /// </summary>
    private void Settle(int drawn, double draw, double restOfDrawn)
    {
        if (Balance(drawn, draw, restOfDrawn)) return;
        double seconds = 0.05;
        for (int n = 0; n < 600; n++)
        {
            Step(drawn, draw, restOfDrawn, seconds);
            double moved = 0;
            for (int i = 0; i < _p.Length; i++) moved = Math.Max(moved, Math.Abs(_p[i] - _old[i]));
            if (n > 4 && moved < 1e-7) break;
            seconds = Math.Min(seconds * 1.3, 1e4);
        }
    }
}
