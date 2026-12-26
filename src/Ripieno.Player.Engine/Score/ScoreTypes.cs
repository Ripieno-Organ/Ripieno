namespace Ripieno.Player.Engine.Score;

// Notes come in as Ripieno.Player.Engine.Recording.NoteEvent, the type the MIDI recorder produces.


/// <summary>
/// How a performance becomes a score. <paramref name="Division"/> is the grid per quarter note
/// (4 = sixteenths); <paramref name="PedalManual"/> is the index of the manual that is the
/// pedalboard (bass clef, last staff), null = none. <paramref name="DetectTriplets"/> lets a beat
/// whose attacks fall on thirds be written as a triplet; <paramref name="DetectKey"/> guesses the
/// key (Krumhansl-Schmuckler) and spells sharps or flats to match, otherwise C major.
/// <paramref name="KeepOrigin"/> keeps time zero as the start of bar one (a MIDI file, whose bars
/// start at its first tick) instead of the first attack (a live recording);
/// <paramref name="KeyFifths"/> imposes the key (the file's own key signature) instead of guessing it.
/// <paramref name="WrittenStaves"/>: parts that are one staff of a written score, drawn on one staff as written, never
/// split into a grand staff (3 Dec 2026, user: «basta fare uguale alla partitura originale»).
/// <paramref name="LowerHands"/>: those written for the left hand under the right one's, in bass clef when most of their
/// notes lie below middle C (24 Dec 2026, user: the left hand of Bach's MIDI files stood in treble clef on ledger lines).
/// </summary>
public sealed record ScoreOptions(double Bpm = 80, int BeatsPerBar = 4, int BeatUnit = 4, string Title = "", int Division = 4, int? PedalManual = null,
    bool DetectTriplets = true, bool DetectKey = true, bool KeepOrigin = false, int? KeyFifths = null, bool KeyMinor = false,
    IReadOnlySet<int>? WrittenStaves = null, IReadOnlySet<int>? LowerHands = null);

/// <summary>The accidental printed before a note: what the key signature and the earlier notes of the bar do not already say.</summary>
public enum Accidental { None, Sharp, Flat, Natural }

/// <summary>A pitch as written: letter, alteration and octave (Db4 and C#4 are the same key, different notes).</summary>
public readonly record struct ScorePitch(int Midi, string Step, int Alter, int Octave, Accidental Shown)
{
    /// <summary>Steps from C0: the line or space the note sits on, whatever its alteration.</summary>
    public int Diatonic => Octave * 7 + "CDEFGAB".IndexOf(Step[0]);
}

/// <summary>
/// One written value of a voice: a chord (or single note) or a rest when <see cref="Pitches"/> is empty.
/// <see cref="Start"/> and <see cref="Units"/> are grid units (<see cref="ScoreModel.Units"/> per quarter) from the
/// start of bar one. A held note longer than one value, or crossing a bar line, is several elements tied.
/// </summary>
public sealed record ScoreElement(int Start, int Units, string Type, int Dots, bool Tuplet, bool TupletStart, bool TupletStop,
    IReadOnlyList<ScorePitch> Pitches, bool TieStart, bool TieStop, bool MeasureRest)
{
    public bool IsRest => Pitches.Count == 0;
}

/// <summary>A voice of a staff, bar by bar (every bar adds up to the full bar).</summary>
public sealed record ScoreVoice(int Number, IReadOnlyList<IReadOnlyList<ScoreElement>> Bars);

public sealed record ScoreStaff(bool Bass, IReadOnlyList<ScoreVoice> Voices);

/// <summary>A manual (or the pedalboard): one staff, or two for a manual that spans both clefs.</summary>
public sealed record ScorePart(string Name, int Manual, bool Pedal, IReadOnlyList<ScoreStaff> Staves);

/// <summary>
/// A score ready to write or draw. <see cref="OriginQuarters"/> is where bar one starts in the performance's own
/// quarters (time in seconds times BPM / 60), so a position in the score maps back to the time it sounds.
/// </summary>
public sealed record ScoreModel(string Title, int Units, int BarUnits, int Bars, int Fifths, bool Minor, int BeatsPerBar, int BeatUnit,
    double Bpm, double OriginQuarters, IReadOnlyList<ScorePart> Parts)
{
    /// <summary>The words sung, syllable by syllable (a MIDI file's lyric events); empty when there are none.</summary>
    public IReadOnlyList<ScoreLyric> Lyrics { get; init; } = [];

    /// <summary>Bars (0-based) a written repeat «‖:» begins at (3 Dec 2026, user: the editor's repeat signs shown in the canto too).</summary>
    public IReadOnlySet<int> RepeatStarts { get; init; } = new HashSet<int>();

    /// <summary>Bars (0-based) ending with a written «:‖».</summary>
    public IReadOnlySet<int> RepeatEnds { get; init; } = new HashSet<int>();

    /// <summary>The first endings «1.» as bars (0-based, both included).</summary>
    public IReadOnlyList<(int From, int To)> FirstEndings { get; init; } = [];
}

/// <summary>
/// A syllable under the notes: of part <paramref name="Part"/> (index into <see cref="ScoreModel.Parts"/>), at grid unit
/// <paramref name="Units"/>, on line <paramref name="Verse"/> (0 = first verse). <paramref name="Hyphen"/>: the word goes on
/// in the next syllable of the same line, so a dash joins them. <paramref name="Held"/>: the syllable is held over the next
/// notes (melisma), so a line runs under them.
/// </summary>
public sealed record ScoreLyric(int Part, int Units, int Verse, string Text, bool Hyphen, bool Held = false);
