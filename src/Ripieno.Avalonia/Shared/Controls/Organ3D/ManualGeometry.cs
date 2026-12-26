namespace Ripieno.Player.Controls.Organ3D;

/// <summary>
/// The front of the naturals seen from the side: the four profiles a keyboard maker offers (Organ Supply Industries,
/// Manual Keyboard Check Sheet, 6 Nov 2026).
/// </summary>
public enum KeyFront
{
    /// <summary>A rounded nose over a concave cove that turns back under the key.</summary>
    Standard,
    /// <summary>A plain upright front.</summary>
    Square,
    /// <summary>The front leans back, 70° from the key top.</summary>
    Angled70,
    /// <summary>An S: rounded nose, cove, and a small bead at the foot.</summary>
    Ems,
}

/// <summary>One key of a manual: where it is in millimetres, the front (z = 0) towards the organist, x to the right.</summary>
public sealed record Key3D(int Midi, bool Sharp, double Left, double Right, double TailLeft, double TailRight, double Length);

/// <summary>
/// The measures of an organ manual, from the console norms (AGO and BDO, 6 Nov 2026; confirmed by Organ Supply's sheet:
/// keyboard 36-1/8 in with 1-1/4 in cheeks, manuals 2-1/2 in up and 4-1/16 in back, touch 5/16-3/8 in): octave 165 mm,
/// so a natural is 23.6 mm wide; naturals 140 mm long in sight; sharps 90 mm long and 12 mm above the naturals. Everything is a parameter, so a short Italian or a wide baroque keyboard is the same code.
/// </summary>
public sealed record ManualDimensions
{
    public double Octave { get; init; } = 165.0;
    public double NaturalLength { get; init; } = 140.0;
    /// <summary>Height of a natural's front: the cover and the key under it, the part that overhangs the slip.</summary>
    public double NaturalThickness { get; init; } = 15.0;
    public KeyFront Front { get; init; } = KeyFront.Standard;
    public double NaturalGap { get; init; } = 1.0;
    public double SharpLength { get; init; } = 90.0;
    public double SharpHeight { get; init; } = 12.0;
    /// <summary>Sharp width at the base and at the top, as a share of a natural's width (a sharp tapers upwards).</summary>
    public double SharpBase { get; init; } = 0.56;
    public double SharpTop { get; init; } = 0.42;
    public double CheekWidth { get; init; } = 32.0;
    public double CheekHeight { get; init; } = 40.0;
    public double SlipHeight { get; init; } = 22.0;
    /// <summary>From one manual to the next: up (AGO 2.5 in) and back (the upper one starts where the lower one's sharps end).</summary>
    public double Rise { get; init; } = 63.5;
    public double Setback { get; init; } = 103.0;

    public double NaturalWidth => Octave / 7;
}

/// <summary>The keys of a manual in reading order, left to right (pure arithmetic, tested apart from WPF).</summary>
public static class ManualGeometry
{
    private static readonly bool[] SharpOf = [false, true, false, true, false, false, true, false, true, false, true, false];

    public static bool IsSharp(int midi) => SharpOf[((midi % 12) + 12) % 12];

    /// <summary>
    /// Keys from <paramref name="lowest"/> to <paramref name="highest"/> (36..96 = C to c'''', 61 keys). Sharps sit as on
    /// real keyboards: the C-D-E group shares its width in five, C# and D# on the 2nd and 4th fifth; F-G-A-B in seven,
    /// F#, G#, A# on the 2nd, 4th and 6th. Naturals keep a full front and a narrower tail between the sharps.
    /// </summary>
    public static IReadOnlyList<Key3D> Keys(ManualDimensions d, int lowest = 36, int highest = 96)
    {
        double w = d.NaturalWidth, x = 0;
        var naturalLeft = new Dictionary<int, double>();
        for (int m = lowest; m <= highest; m++)
            if (!IsSharp(m)) { naturalLeft[m] = x; x += w; }

        var sharps = new Dictionary<int, (double L, double R)>();
        for (int m = lowest; m <= highest; m++)
        {
            if (!IsSharp(m)) continue;
            int pc = m % 12;
            // the group's first natural (C or F) and how the group is split
            int groupStart = pc is 1 or 3 ? m - pc : m - (pc - 5);
            int naturalsInGroup = pc is 1 or 3 ? 3 : 4, parts = naturalsInGroup * 2 - 1;
            int slot = pc switch { 1 => 1, 3 => 3, 6 => 1, 8 => 3, _ => 5 };
            double groupLeft = naturalLeft.TryGetValue(groupStart, out double gl) ? gl : naturalLeft[m - 1] - w * ((pc is 1 or 3 ? pc : pc - 5) / 2);
            double part = naturalsInGroup * w / parts;
            double centre = groupLeft + part * (slot + 0.5);
            double width = w * d.SharpBase;
            sharps[m] = (centre - width / 2, centre + width / 2);
        }

        var keys = new List<Key3D>();
        for (int m = lowest; m <= highest; m++)
        {
            if (sharps.TryGetValue(m, out var s))
            {
                keys.Add(new Key3D(m, true, s.L, s.R, s.L, s.R, d.SharpLength));
                continue;
            }
            double left = naturalLeft[m] + d.NaturalGap / 2, right = naturalLeft[m] + w - d.NaturalGap / 2;
            double tailLeft = sharps.TryGetValue(m - 1, out var below) ? below.R + d.NaturalGap / 2 : left;
            double tailRight = sharps.TryGetValue(m + 1, out var above) ? above.L - d.NaturalGap / 2 : right;
            keys.Add(new Key3D(m, false, left, right, tailLeft, tailRight, d.NaturalLength));
        }
        return keys;
    }

    /// <summary>Width of the keys alone, from the left of the lowest natural to the right of the highest.</summary>
    public static double Width(IReadOnlyList<Key3D> keys) => keys.Max(k => k.Right) - keys.Min(k => k.Left);
}

/// <summary>The pedals of a pedalboard across its width (pure arithmetic, shared with the phone app).</summary>
public static class PedalGeometry
{
    /// <summary>The wider gap at E-F and B-C, as a share of the pitch.</summary>
    public const double OctaveGap = 0.45;

    /// <summary>Where each pedal stands across the pedalboard, in pitches from the left edge, and the whole width.</summary>
    public static (double[] Centres, double Width) Slots(int first, int last, double gap = OctaveGap)
    {
        var centres = new double[last - first + 1];
        double x = 0.5;
        for (int note = first; note <= last; note++)
        {
            if (note > first && note % 12 is 0 or 5) x += gap;
            centres[note - first] = x;
            x += 1;
        }
        return (centres, x - 0.5);
    }
}
