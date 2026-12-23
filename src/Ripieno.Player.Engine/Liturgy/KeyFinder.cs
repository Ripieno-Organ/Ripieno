using Ripieno.Player.Engine.Midi;

namespace Ripieno.Player.Engine.Liturgy;

/// <summary>A key: tonic pitch class (0 = C) and mode.</summary>
public readonly record struct MusicalKey(int Tonic, bool Minor)
{
    private static readonly string[] Names = ["Do", "Do♯", "Re", "Mi♭", "Mi", "Fa", "Fa♯", "Sol", "La♭", "La", "Si♭", "Si"];

    public override string ToString() => Minor ? L.F("{0} minore", L.T(Names[((Tonic % 12) + 12) % 12])) : L.F("{0} maggiore", L.T(Names[((Tonic % 12) + 12) % 12]));

    /// <summary>The scale degrees as semitones above the tonic (natural minor with the raised leading note).</summary>
    public int[] Scale => Minor ? [0, 2, 3, 5, 7, 8, 11] : [0, 2, 4, 5, 7, 9, 11];

    /// <summary>True when <paramref name="pitch"/> belongs to the scale.</summary>
    public bool Contains(int pitch) => Array.IndexOf(Scale, ((pitch - Tonic) % 12 + 12) % 12) >= 0;
}

/// <summary>
/// The key of a hymn from its notes: a Krumhansl-Schmuckler fit of the duration-weighted pitch-class profile against
/// the major and minor key profiles, with the last bass note of the piece as a tie-breaker (hymns end on the tonic).
/// </summary>
public static class KeyFinder
{
    private static readonly double[] Major = [6.35, 2.23, 3.48, 2.33, 4.38, 4.09, 2.52, 5.19, 2.39, 3.66, 2.29, 2.88];
    private static readonly double[] Minor = [6.33, 2.68, 3.52, 5.38, 2.60, 3.53, 2.54, 4.75, 3.98, 2.69, 3.34, 3.17];

    /// <summary>
    /// The key of a song; when the file writes a key signature (a score always does) only its two keys are weighed - a
    /// Santo in G that ends on the Osanna's D chord is in G, not in D (4 Nov 2026, Bonfitto).
    /// </summary>
    public static MusicalKey Find(MidiSong song)
    {
        var notes = new SongNotes(song);
        if (song.KeySignatures.Count == 0) return Find(notes);
        int fifths = song.KeySignatures[0].Fifths;
        int major = ((fifths * 7) % 12 + 12) % 12;
        return Find(notes, [new MusicalKey(major, false), new MusicalKey((major + 9) % 12, true)]);
    }

    public static MusicalKey Find(SongNotes notes) => Find(notes, null);

    private static MusicalKey Find(SongNotes notes, MusicalKey[]? only)
    {
        var profile = new double[12];
        foreach (var n in notes.Notes) profile[n.Pitch % 12] += Math.Max(0.05, n.End - n.Start);
        int finalBass = FinalBass(notes);
        double best = double.NegativeInfinity;
        var key = new MusicalKey(0, false);
        for (int tonic = 0; tonic < 12; tonic++)
            foreach (bool minor in new[] { false, true })
            {
                if (only != null && !only.Contains(new MusicalKey(tonic, minor))) continue;
                double score = Correlation(profile, minor ? Minor : Major, tonic);
                if (finalBass >= 0 && finalBass % 12 == tonic) score += 0.1;
                if (score > best) { best = score; key = new MusicalKey(tonic, minor); }
            }
        return key;
    }

    /// <summary>The lowest note sounding at the last onset of the piece, or -1.</summary>
    private static int FinalBass(SongNotes notes)
    {
        if (notes.Notes.Count == 0) return -1;
        double lastStart = notes.Notes[^1].Start;
        int bass = 128;
        for (int i = notes.Notes.Count - 1; i >= 0 && notes.Notes[i].Start > lastStart - 0.05; i--) bass = Math.Min(bass, notes.Notes[i].Pitch);
        return bass == 128 ? -1 : bass;
    }

    /// <summary>How well a pitch-class profile (weights by pitch class) fits the key on <paramref name="tonic"/>.</summary>
    internal static double Fit(double[] profile, int tonic, bool minor) => Correlation(profile, minor ? Minor : Major, tonic);

    private static double Correlation(double[] x, double[] profile, int rotation)
    {
        double mx = x.Average(), my = profile.Average(), sxy = 0, sxx = 0, syy = 0;
        for (int i = 0; i < 12; i++)
        {
            double a = x[i] - mx, b = profile[((i - rotation) % 12 + 12) % 12] - my;
            sxy += a * b; sxx += a * a; syy += b * b;
        }
        return sxx <= 0 || syy <= 0 ? 0 : sxy / Math.Sqrt(sxx * syy);
    }
}
