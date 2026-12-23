using Ripieno.Player.Engine.Midi;

namespace Ripieno.Player.Engine.Liturgy;

/// <summary>
/// The organist's continuation after the singing: variations on the hymn itself, the way an organist fills the
/// time at communion. The tune is never moved to another degree, so it stays the hymn everybody has just sung;
/// what changes is how it is dressed. Each round plays the whole verse in one manner: as written; the tune in
/// the pedal under the file's own harmony; the head motif imitated in sequence and answered by the first phrase;
/// the tune ornamented with passing and neighbour notes over the written accompaniment. Phrases are made one at
/// a time, ahead of the playing, never on the audio thread; a seed keeps a given Sunday repeatable.
/// </summary>
public sealed class Improviser
{
    private enum Manner { AsWritten, TuneInPedal, MotifImitation, Ornamented }

    private readonly HymnMaterial _m;
    private readonly Random _random;
    private readonly Queue<List<WrittenNote>> _pending = new();
    private readonly List<Manner> _cycle = [];
    private int _round;

    public Improviser(MidiSong hymn, double verseStart, double verseEnd, int seed = 0)
        : this(new HymnMaterial(hymn, verseStart, verseEnd), seed) { }

    public Improviser(HymnMaterial material, int seed = 0)
    {
        _m = material;
        _random = new Random(seed == 0 ? DateTime.Now.DayOfYear : seed);
    }

    public MusicalKey Key => _m.Key;
    public double Beat => _m.Beat;
    public int PhraseCount => _m.Phrases.Count;

    /// <summary>The pitches sounding at the end of the last phrase made, for the close that follows it.</summary>
    public IReadOnlyList<int> LastChord { get; private set; } = [];

    /// <summary>The next phrase, about as long as a phrase of the hymn.</summary>
    public MidiSong NextPhrase()
    {
        if (_m.Phrases.Count == 0) return Harmony.Song([new WrittenNote(60 + _m.Key.Tonic, 0, _m.Beat * 2)]);
        if (_pending.Count == 0) foreach (var phrase in Round(NextManner())) _pending.Enqueue(phrase);
        var notes = _pending.Dequeue();
        double end = notes.Max(n => n.Start + n.Length);
        LastChord = notes.Where(n => n.Start + n.Length >= end - 0.1).Select(n => n.Pitch).Distinct().ToList();
        return Harmony.Song(notes, tailSeconds: _m.Beat * 0.25);
    }

    /// <summary>First round as written (the hymn stated once more), then the other manners shuffled, as written again at the end of each cycle.</summary>
    private Manner NextManner()
    {
        if (_cycle.Count == 0)
        {
            var others = new List<Manner> { Manner.TuneInPedal, Manner.MotifImitation, Manner.Ornamented };
            for (int i = others.Count - 1; i > 0; i--) { int j = _random.Next(i + 1); (others[i], others[j]) = (others[j], others[i]); }
            if (_round == 0) _cycle.Add(Manner.AsWritten);
            _cycle.AddRange(others);
            if (_round > 0) _cycle.Add(Manner.AsWritten);
        }
        var manner = _cycle[0];
        _cycle.RemoveAt(0);
        _round++;
        return manner;
    }

    private IEnumerable<List<WrittenNote>> Round(Manner manner) => manner switch
    {
        Manner.TuneInPedal => _m.Phrases.Select(TuneInPedal),
        Manner.MotifImitation => MotifImitation(),
        Manner.Ornamented => _m.Phrases.Select(Ornamented),
        _ => _m.Phrases.Select(p => p.AsWritten.ToList()),
    };

    /// <summary>The tune as a cantus firmus in the pedal, the file's harmony above it on the manual.</summary>
    internal List<WrittenNote> TuneInPedal(PhraseMaterial phrase)
    {
        int high = phrase.Melody.Max(n => n.Pitch);
        int shift = high - 12 <= 55 ? -12 : -24;
        while (phrase.Melody.Min(n => n.Pitch) + shift < 36) shift += 12;
        var hands = phrase.Accompaniment.Select(n => n with { Bass = false }).ToList();
        if (phrase.Accompaniment.Count < phrase.Melody.Count) hands.AddRange(phrase.Melody);   // too thin a file: keep the tune above too
        hands.AddRange(phrase.Melody.Select(n => new WrittenNote(n.Pitch + shift, n.Start, n.Length, Bass: true)));
        return hands;
    }

    /// <summary>The head motif stated, then in sequence a step and a third lower, harmonised; then the first phrase as written answers.</summary>
    internal IEnumerable<List<WrittenNote>> MotifImitation()
    {
        var motif = _m.HeadMotif();
        if (motif.Count < 2) { yield return _m.Phrases[0].AsWritten.ToList(); yield break; }
        double length = motif.Max(n => n.Start + n.Length) + 0.03;
        double gap = Math.Max(0, Math.Round(length / _m.Beat) * _m.Beat - length) + _m.Beat * 0.5;
        var tune = new List<WrittenNote>();
        double at = 0;
        foreach (int shift in new[] { 0, -1, -2, 0 })
        {
            tune.AddRange(motif.Select(n => n with { Pitch = Transpose(n.Pitch, shift), Start = n.Start + at }));
            at += length + gap;
        }
        yield return Harmonise(tune, light: false);
        yield return _m.Phrases[0].AsWritten.ToList();
    }

    /// <summary>The tune with passing notes in its thirds and a neighbour on its long notes, over the written accompaniment.</summary>
    internal List<WrittenNote> Ornamented(PhraseMaterial phrase)
    {
        var tune = phrase.Melody;
        var result = new List<WrittenNote>(phrase.Accompaniment);
        double half = _m.Beat / 2;
        for (int i = 0; i < tune.Count; i++)
        {
            var n = tune[i];
            var next = i + 1 < tune.Count ? tune[i + 1] : (WrittenNote?)null;
            int leap = next.HasValue ? next.Value.Pitch - n.Pitch : 0;
            if (next.HasValue && Math.Abs(leap) is 3 or 4 && n.Length >= _m.Beat * 0.9)
            {
                // A third filled with the scale note between
                result.Add(n with { Length = n.Length - half });
                result.Add(new WrittenNote(Transpose(n.Pitch, Math.Sign(leap)), n.Start + n.Length - half, half - 0.03));
            }
            else if (n.Length >= _m.Beat * 1.9 && next.HasValue)
            {
                // A long note leaves for its neighbour and comes back
                int neighbour = Transpose(n.Pitch, leap >= 0 ? -1 : 1);
                result.Add(n with { Length = n.Length - 2 * half });
                result.Add(new WrittenNote(neighbour, n.Start + n.Length - 2 * half, half - 0.03));
                result.Add(new WrittenNote(n.Pitch, n.Start + n.Length - half, half - 0.03));
            }
            else result.Add(n);
        }
        return result;
    }

    /// <summary>Moves a pitch by <paramref name="degrees"/> steps of the scale (a chromatic note moves with its neighbour).</summary>
    internal int Transpose(int pitch, int degrees)
    {
        if (degrees == 0) return pitch;
        var scale = _m.Key.Scale;
        int rel = ((pitch - _m.Key.Tonic) % 12 + 12) % 12;
        int degree = Array.IndexOf(scale, rel);
        int chroma = 0;
        if (degree < 0)
        {
            // Not in the scale: take the scale note just below and keep the semitone above it
            degree = scale.Count(s => s < rel) - 1;
            chroma = rel - scale[degree];
        }
        int octave = (pitch - _m.Key.Tonic - rel) / 12;
        int target = degree + degrees;
        int octaveShift = (int)Math.Floor(target / 7.0);
        int newDegree = ((target % 7) + 7) % 7;
        return _m.Key.Tonic + (octave + octaveShift) * 12 + scale[newDegree] + chroma;
    }

    /// <summary>
    /// Chords under a tune in the manner of a Bach chorale: one chord per melody note on a beat, kept while the next
    /// notes fit it; alto, tenor and bass led from the previous chord by the smallest motion, with no parallel fifths
    /// or octaves against the tune, the bass in root position or first inversion, the leading note rising to the
    /// tonic, and a dominant seventh when the dominant goes to the final tonic.
    /// </summary>
    internal List<WrittenNote> Harmonise(List<WrittenNote> tune, bool light)
    {
        var result = new List<WrittenNote>(tune);
        if (tune.Count == 0) return result;
        int[] roots = [0, 4, 3, 5, 1];                      // I, V, IV, vi, ii as scale degrees
        int previousRoot = 0;
        int[]? chord = null;
        double chordStart = 0;
        int[] voices = [];                                  // alto, tenor, bass of the chord being held
        int chordTop = 0;
        double beat = _m.Beat;
        var struck = new List<(int Root, int[] Voices, int Top, double Start, double Length)>();
        for (int i = 0; i < tune.Count; i++)
        {
            var n = tune[i];
            bool fits = chord != null && Array.IndexOf(chord, ((n.Pitch % 12) + 12) % 12) >= 0;
            bool onBeat = Math.Abs(n.Start / beat - Math.Round(n.Start / beat)) < 0.1;
            if (chord == null || (!fits && (onBeat || n.Length >= beat * 0.9)) || n.Start - chordStart >= beat * 2 - 0.01)
            {
                if (chord != null) struck.Add((previousRoot, voices, chordTop, chordStart, n.Start - chordStart));
                int root = ChooseRoot(n.Pitch, previousRoot, roots, i == tune.Count - 1);
                chord = Triad(root);
                voices = ChoraleVoices(chord, n.Pitch, voices, chordTop);
                chordTop = n.Pitch;
                chordStart = n.Start;
                previousRoot = root;
            }
        }
        var last = tune[^1];
        if (chord != null) struck.Add((previousRoot, voices, chordTop, chordStart, last.Start + last.Length - chordStart));
        // The dominant before the final tonic carries its seventh, falling by step into the third of the tonic
        if (struck.Count >= 2 && struck[^1].Root == 0 && struck[^2].Root == 4)
        {
            var dom = struck[^2];
            int seventh = Nearest(dom.Voices, (_m.Key.Tonic + 5) % 12, dom.Top);
            if (seventh > 0 && dom.Voices.Length == 3) dom.Voices = Math.Abs(dom.Voices[0] - seventh) <= Math.Abs(dom.Voices[1] - seventh) ? [seventh, dom.Voices[1], dom.Voices[2]] : [dom.Voices[0], seventh, dom.Voices[2]];
            struck[^2] = dom;
        }
        foreach (var c in struck) Lay(result, c.Voices, c.Start, c.Length, light);
        return result;
    }

    /// <summary>A pitch of class <paramref name="pitchClass"/> near one of <paramref name="voices"/> (not the top), or -1.</summary>
    private static int Nearest(int[] voices, int pitchClass, int top)
    {
        foreach (int v in voices.Take(2))
            for (int d = 1; d <= 2; d++)
            {
                if (((v - d) % 12 + 12) % 12 == pitchClass && v - d < top) return v - d;
                if (((v + d) % 12 + 12) % 12 == pitchClass && v + d < top) return v + d;
            }
        return -1;
    }

    /// <summary>
    /// Alto, tenor and bass for <paramref name="chord"/> (root first) under the tune's <paramref name="top"/>: every
    /// complete voicing with the bass on the root or the third is scored by the motion from the previous voices,
    /// parallel fifths/octaves and a leading note that does not rise are punished, and the best one wins.
    /// </summary>
    internal int[] ChoraleVoices(int[] chord, int top, int[] previous, int previousTop)
    {
        int leading = (_m.Key.Tonic + 11) % 12;
        int[] best = Harmony.VoiceUnder(chord, top, 2).Append(Harmony.BassBelow(chord[0], top - 19)).ToArray();
        double bestScore = double.NegativeInfinity;
        for (int alto = top - 1; alto >= top - 9; alto--)
        {
            if (Array.IndexOf(chord, ((alto % 12) + 12) % 12) < 0) continue;
            for (int tenor = alto - 1; tenor >= alto - 9; tenor--)
            {
                if (Array.IndexOf(chord, ((tenor % 12) + 12) % 12) < 0) continue;
                for (int bass = tenor - 1; bass >= Math.Max(36, tenor - 16); bass--)
                {
                    int pc = ((bass % 12) + 12) % 12;
                    if (pc != chord[0] && pc != chord[1]) continue;
                    int[] candidate = [alto, tenor, bass];
                    var classes = candidate.Append(top).Select(p => ((p % 12) + 12) % 12).ToHashSet();
                    double score = classes.Count >= 3 ? 0 : -3;                       // a complete chord
                    if (pc == chord[1]) score -= 0.4;                                // root position preferred
                    if (previous.Length == 3)
                    {
                        for (int v = 0; v < 3; v++) score -= Math.Abs(candidate[v] - previous[v]) * (v == 2 ? 0.08 : 0.2);
                        var all = candidate.Append(top).ToArray();
                        var allBefore = previous.Append(previousTop).ToArray();
                        for (int a = 0; a < 4; a++)
                            for (int b = a + 1; b < 4; b++)
                            {
                                int interval = Math.Abs(all[a] - all[b]) % 12, before = Math.Abs(allBefore[a] - allBefore[b]) % 12;
                                if (interval == before && interval is 0 or 7 && all[a] != allBefore[a]) score -= 2;   // parallel fifths or octaves
                            }
                        for (int v = 0; v < 2; v++)
                            if (((previous[v] % 12) + 12) % 12 == leading && candidate[v] != previous[v] + 1 && candidate[v] != previous[v]) score -= 1.5;
                    }
                    else score -= Math.Abs(alto - (top - 4)) * 0.1 + Math.Abs(bass - (top - 19)) * 0.05;
                    if (score > bestScore) { bestScore = score; best = candidate; }
                }
            }
        }
        return best;
    }

    private static void Lay(List<WrittenNote> into, int[] voices, double start, double length, bool light)
    {
        if (length <= 0.05 || voices.Length == 0) return;
        if (!light) foreach (int p in voices.Take(voices.Length - 1)) into.Add(new WrittenNote(p, start, length - 0.03));
        into.Add(new WrittenNote(voices[^1], start, length - 0.03, Bass: true));
    }

    /// <summary>A scale degree whose triad holds the melody note, preferring I at the end and roots a fourth or fifth away.</summary>
    private int ChooseRoot(int melodyPitch, int previousRoot, int[] candidates, bool final)
    {
        int pc = ((melodyPitch % 12) + 12) % 12;
        int best = -1;
        double bestScore = double.NegativeInfinity;
        foreach (int degree in candidates)
        {
            var triad = Triad(degree);
            if (Array.IndexOf(triad, pc) < 0) continue;
            double score = degree == 0 ? 1.0 : degree == 4 ? 0.8 : degree == 3 ? 0.6 : 0.4;
            int motion = ((degree - previousRoot) % 7 + 7) % 7;
            if (motion is 3 or 4) score += 0.5;          // by fourth or fifth
            if (degree == previousRoot) score -= 0.6;     // a change is better than the same chord again
            if (final && degree == 0) score += 2;
            if (score > bestScore) { bestScore = score; best = degree; }
        }
        return best < 0 ? 0 : best;
    }

    /// <summary>The diatonic triad on a scale degree as pitch classes, root first.</summary>
    internal int[] Triad(int degree)
    {
        var scale = _m.Key.Scale;
        int Pc(int d) => (_m.Key.Tonic + scale[((d % 7) + 7) % 7] + 12 * (int)Math.Floor(d / 7.0)) % 12;
        return [Pc(degree), Pc(degree + 2), Pc(degree + 4)];
    }
}
