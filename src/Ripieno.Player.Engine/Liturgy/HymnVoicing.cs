using Ripieno.Player.Engine.Midi;

namespace Ripieno.Player.Engine.Liturgy;

/// <summary>
/// Which keyboard each voice of a hymn file plays on. Choir files carry one track per voice on channels 1..4, which
/// the plain MIDI player would send to manual 1..4 (channel 1 = the pedal): an organist instead plays every voice on
/// one manual, and the feet only when the score has a staff for them. A track named like a manual (Ripieno's own recordings) keeps its
/// manual; a track whose name is a manual's name is never moved.
/// </summary>
public sealed class HymnVoicing
{
    private readonly int[][] _byTrack;      // manuals per track; empty = not a voice
    private readonly bool[] _sung;          // the choir's part, shown in the score but not played
    private readonly int _fallback;

    private HymnVoicing(int[][] byTrack, bool[] sung, int fallback)
    {
        _byTrack = byTrack;
        _sung = sung;
        _fallback = fallback;
    }

    /// <summary>The manuals (indices) a note of <paramref name="track"/> goes to (none for the sung part); never null, no allocation.</summary>
    public int[] ManualsFor(int track) =>
        (uint)track < (uint)_sung.Length && _sung[track] ? [] :
        (uint)track < (uint)_byTrack.Length && _byTrack[track].Length > 0 ? _byTrack[track] : _fallbackArray ??= [_fallback];

    /// <summary>True when <paramref name="track"/> is the singers' line of a song for voice and organ: the organ leaves it to them.</summary>
    public bool IsSung(int track) => (uint)track < (uint)_sung.Length && _sung[track];

    private int[]? _fallbackArray;

    /// <summary>Index of the manual a note of every unnamed voice goes to (the first manual above the pedal).</summary>
    public int MainManual => _fallback;

    /// <summary>The track played on the pedal, -1 when the pedal is silent.</summary>
    public int PedalTrack { get; private init; } = -1;

    /// <summary>The tracks the organ plays (with notes, not the singers'), in file order: the staves the pedal may take.</summary>
    public IReadOnlyList<int> PlayedTracks { get; private init; } = [];

    /// <summary>
    /// Plans the voicing: <paramref name="manualNames"/> in organ order (pedal first when <paramref name="hasPedals"/>).
    /// Every voice plays on the main manual, the pedal only when the score has a pedal part (6 Nov 2026, user: "solo se
    /// nella partitura c'è anche la parte della pedaliera devi suonare la pedaliera, come farebbe un organista"): a staff
    /// named «Pedale»/«Ped.», or the lowest of three or more organ staves (two hands and the feet). Treble and bass
    /// staves alone are both hands on one keyboard. <paramref name="pedalTrack"/> is the organist's own choice saved in
    /// the canto: null = this automatic rule, -1 = no pedal, otherwise the track that goes to the pedal.
    /// </summary>
    public static HymnVoicing Plan(MidiSong song, IReadOnlyList<string> manualNames, bool hasPedals, int? mainManual = null, int? pedalTrack = null)
    {
        int main = mainManual ?? (hasPedals && manualNames.Count > 1 ? 1 : 0);
        int tracks = song.TrackNames.Count;
        var sum = new long[tracks];
        var count = new int[tracks];
        foreach (var e in song.Events)
        {
            if (e.Kind != MidiSongEventKind.NoteOn || (uint)e.Track >= (uint)tracks) continue;
            sum[e.Track] += e.Data1;
            count[e.Track]++;
        }
        var sung = SungTracks(song, count, manualNames);
        var byTrack = new int[tracks][];
        var played = new List<int>();
        var organStaves = new List<int>();
        int namedPedal = -1;
        for (int t = 0; t < tracks; t++)
        {
            byTrack[t] = [];
            if (count[t] == 0 || sung[t]) continue;
            played.Add(t);
            int named = NamedManual(song.TrackNames[t], manualNames);
            if (named >= 0) { byTrack[t] = [named]; continue; }
            byTrack[t] = [main];
            if (IsPedalName(song.TrackNames[t])) { if (namedPedal < 0) namedPedal = t; }
            else if (IsOrganName(song.TrackNames[t])) organStaves.Add(t);
        }
        bool canPedal = hasPedals && manualNames.Count > 1;
        int pedal = pedalTrack switch
        {
            null when namedPedal >= 0 => namedPedal,
            null when organStaves.Count >= 3 => organStaves.MinBy(t => (double)sum[t] / count[t]),
            >= 0 when played.Contains(pedalTrack.Value) => pedalTrack.Value,
            _ => -1,
        };
        if (!canPedal) pedal = -1;
        if (pedal >= 0) byTrack[pedal] = [0];
        return new HymnVoicing(byTrack, sung, main) { PedalTrack = pedal, PlayedTracks = played };
    }

    /// <summary>The manual the second hand plays in a trio (-1 when both hands share the main manual).</summary>
    public int SecondManual { get; private init; } = -1;

    /// <summary>
    /// An organ piece played as written (7 Nov 2026, user: Bach needs the manuals and the pedal, not one keyboard): the
    /// feet take the staff named for them, else the lowest of three or more staves; the hands play on the main manual,
    /// and a trio (two hands over the pedal, the title says «Trio», or the organist's choice in the canto) puts the lower
    /// hand on <paramref name="secondManual"/>. <paramref name="secondTrack"/>: null = automatic, -1 = one manual,
    /// otherwise the track that goes to the second manual. Run <see cref="OrganPiece.Clean"/> first.
    /// </summary>
    public static HymnVoicing PlanOrganPiece(MidiSong song, int manuals, bool hasPedals, int main, int secondManual,
                                             int? pedalTrack = null, int? secondTrack = null, bool trio = false)
    {
        int tracks = song.TrackNames.Count;
        var sum = new long[tracks];
        var count = new int[tracks];
        foreach (var e in song.Events)
            if (e.Kind == MidiSongEventKind.NoteOn && e.Data2 > 0 && (uint)e.Track < (uint)tracks) { sum[e.Track] += e.Data1; count[e.Track]++; }
        var played = Enumerable.Range(0, tracks).Where(t => count[t] > 0).ToList();
        double Mean(int t) => (double)sum[t] / count[t];
        // an unnamed lowest staff is the feet only when it fits a pedalboard (C 36 to g' 67): a manualiter bass going higher
        // stays on the hands, its top notes would be lost on the pedal (18 Dec 2026, Suzuki's BWV 701, Art of Fugue)
        bool FitsPedalboard(int t) => song.Events.Where(e => e.Track == t && e.Kind == MidiSongEventKind.NoteOn && e.Data2 > 0).All(e => e.Data1 <= 67);

        bool canPedal = hasPedals && manuals > 1;
        int pedal = pedalTrack switch
        {
            >= 0 when played.Contains(pedalTrack.Value) => pedalTrack.Value,
            < 0 => -1,
            _ => played.FirstOrDefault(t => OrganPiece.IsFeetName(song.TrackNames[t]), -1) is var named and >= 0 ? named
                 : played.Count >= 3 && played.MinBy(Mean) is var low && FitsPedalboard(low) ? low : -1,
        };
        if (!canPedal) pedal = -1;
        var hands = played.Where(t => t != pedal).ToList();
        bool hasSecond = secondManual >= 0 && secondManual != main && secondManual < manuals;
        int second = secondTrack switch
        {
            >= 0 when hands.Contains(secondTrack.Value) => secondTrack.Value,
            < 0 => -1,
            // A trio: two hands over the pedal that play in the same range (they cross, as in BWV 676 or the trio
            // sonatas), or the title says so; a prelude's right and left hand lie an octave apart and share the great
            _ => hands.Count == 2 && (trio || Math.Abs(Mean(hands[0]) - Mean(hands[1])) <= 8) ? hands.MinBy(Mean) : -1,
        };
        if (!hasSecond) second = -1;

        var byTrack = new int[tracks][];
        for (int t = 0; t < tracks; t++)
            byTrack[t] = count[t] == 0 ? [] : t == pedal ? [0] : t == second ? [secondManual] : [main];
        return new HymnVoicing(byTrack, new bool[tracks], main) { PedalTrack = pedal, PlayedTracks = played, SecondManual = second >= 0 ? secondManual : -1 };
    }

    /// <summary>
    /// The same voicing with some tracks sent to a manual of their own choice and always played (17 Nov 2026, «Prove»: a
    /// choir part on the keyboard the organist picks, even when the score's sung line is left to the singers).
    /// </summary>
    public HymnVoicing WithManuals(IReadOnlyDictionary<int, int> manualOfTrack)
    {
        int tracks = Math.Max(_byTrack.Length, manualOfTrack.Count == 0 ? 0 : manualOfTrack.Keys.Max() + 1);
        var byTrack = new int[tracks][];
        var sung = new bool[tracks];
        for (int t = 0; t < tracks; t++)
        {
            byTrack[t] = t < _byTrack.Length ? _byTrack[t] : [];
            sung[t] = t < _sung.Length && _sung[t];
            if (manualOfTrack.TryGetValue(t, out int m)) (byTrack[t], sung[t]) = ([m], false);
        }
        return new HymnVoicing(byTrack, sung, _fallback)
        {
            PedalTrack = PedalTrack, SecondManual = SecondManual,
            PlayedTracks = PlayedTracks.Concat(manualOfTrack.Keys.Where(t => !PlayedTracks.Contains(t))).ToList(),
        };
    }

    /// <summary>A staff written for the feet: «Pedale», «Ped.», «Pedal», «Pédale», also as a later word: «Organ Pedal» (Suzuki's files, 18 Dec 2026).</summary>
    public static bool IsPedalName(string name)
    {
        foreach (string word in name.ToLowerInvariant().Split([' ', '-', '_', '(', '/'], StringSplitOptions.RemoveEmptyEntries))
            if (word.StartsWith("ped") || word.StartsWith("péd")) return true;
        return false;
    }

    private static readonly string[] OrganWords = ["organ", "orgel", "rgano", "piano", "tastier", "manual", "pedal", "accomp", "org.", "org "];

    /// <summary>A part named as the organ's (Organo, Org., Piano, Pedale..., also as OMR misreads them: "rgano").</summary>
    public static bool IsOrganName(string name)
    {
        string n = name.ToLowerInvariant() + " ";
        return OrganWords.Any(n.Contains);
    }

    /// <summary>
    /// The singers' tracks of a song for voices and organ (4 Nov 2026, the user: "devi suonare la parte dell'organo"): when
    /// some part is named as the organ's, every other part with notes is sung - shown in the score, left to the singers.
    /// A file with no organ part (a choir file, four lines) keeps every voice on the organ, as before.
    /// </summary>
    internal static bool[] SungTracks(MidiSong song, int[] notes, IReadOnlyList<string> manualNames)
    {
        int tracks = song.TrackNames.Count;
        var sung = new bool[tracks];
        bool organ = false;
        for (int t = 0; t < tracks; t++)
            if (notes[t] > 0 && Plays(t) && !FeetOnly(t)) organ = true;
        // A staff for the feet alone is not «the organ's part»: with only that one (the pedal part Ripieno writes under a
        // melody and its chords, 17 Nov 2026) the hands still play every other staff
        if (!organ) return sung;
        for (int t = 0; t < tracks; t++) sung[t] = notes[t] > 0 && !Plays(t);
        return sung;

        // The organ's part: named so, or named like one of its manuals (Ripieno's own recordings)
        bool Plays(int t) => IsOrganName(song.TrackNames[t]) || IsPedalName(song.TrackNames[t]) || NamedManual(song.TrackNames[t], manualNames) >= 0;
        bool FeetOnly(int t) => IsPedalName(song.TrackNames[t]) && NamedManual(song.TrackNames[t], manualNames) < 0;
    }

    private static int NamedManual(string trackName, IReadOnlyList<string> manualNames)
    {
        if (trackName.Length == 0) return -1;
        for (int i = 0; i < manualNames.Count; i++)
            if (string.Equals(manualNames[i], trackName, StringComparison.OrdinalIgnoreCase)) return i;
        return -1;
    }
}
