namespace Ripieno.ScoreWriter.Model;

public enum DurationType { Whole, Half, Quarter, Eighth, Sixteenth, ThirtySecond }
/// <summary>Treble8vb (4 Dec 2026): the tenor's treble clef with the small 8 under it, sounding an octave lower.</summary>
public enum ClefType { Treble, Bass, Alto, Tenor, Treble8vb }
public enum BarlineType { Normal, Double, Final, RepeatEnd }
public enum TimeSymbol { Normal, Common, Cut }
/// <summary>Where the music goes back at the end of a bar (5 Dec 2026, from MuseScore): to the start (D.C.) or to the sign (D.S.).</summary>
public enum JumpType { None, DaCapo, DalSegno }
/// <summary>A hairpin (4 Dec 2026, from MuseScore): opening (crescendo) or closing (diminuendo), from its note to the note with WedgeStop.</summary>
public enum WedgeType { None, Crescendo, Diminuendo }
/// <summary>An organ pedal mark (4 Dec 2026): toe ∧ or heel ∪, over the staff for the right foot, under it for the left.</summary>
public enum PedalMark { None, LeftToe, LeftHeel, RightToe, RightHeel }

/// <summary>Durate in tick: 480 tick = una semiminima.</summary>
public static class Dur
{
    public const int Divisions = 480;

    public static int Base(DurationType t) => 1920 >> (int)t;

    public static int Ticks(DurationType t, int dots, Tuplet? tup = null)
    {
        int b = Base(t), total = b;
        for (int i = 0; i < dots; i++) { b /= 2; total += b; }
        return tup == null ? total : total * tup.Normal / tup.Actual;
    }

    public static int Beams(DurationType t) => Math.Max(0, (int)t - 2);

    /// <summary>Scompone una durata in valori semplici (con al massimo un punto), dal piu' lungo al piu' corto.</summary>
    public static List<(DurationType Type, int Dots)> Decompose(int ticks)
    {
        var r = new List<(DurationType, int)>();
        while (ticks >= Base(DurationType.ThirtySecond))
        {
            var t = DurationType.Whole;
            while (Base(t) > ticks) t++;
            int dots = t < DurationType.ThirtySecond && Ticks(t, 1) <= ticks ? 1 : 0;
            r.Add((t, dots));
            ticks -= Ticks(t, dots);
        }
        return r;
    }

    /// <summary>
    /// A length split at a place of the bar as notation wants it (5 Dec 2026, audit: rests and split notes ignored the beats;
    /// in 4/4 a quarter left a dotted half rest, in 6/8 a half rest): every piece stands on the grid of its own value, so the
    /// middle of a 4/4 bar and every beat of 6/8 are always seen. Rests never dotted in simple time, in compound time a beat
    /// is one dotted rest; notes join a piece and the next half-size one into a dotted value. A whole bar of rest stays one.
    /// </summary>
    public static List<(DurationType Type, int Dots)> SplitAt(int start, int ticks, Meter meter, bool rest)
    {
        var res = new List<(DurationType, int)>();
        if (ticks <= 0) return res;
        if (rest && start + meter.Offset == 0 && ticks == meter.Time.MeasureTicks) return Decompose(ticks);
        bool compound = meter.Time.BeatType == 8 && meter.Time.Beats % 3 == 0;
        int p = start + meter.Offset, end = p + ticks, min = Base(DurationType.ThirtySecond);
        var pieces = new List<(int Len, bool Dotted)>();
        while (end - p >= min)
        {
            int len = 0; bool dotted = false;
            if (compound && p % 720 == 0)
                for (int v = rest ? 720 : 2880; v >= 720; v /= 2)
                    if (p % v == 0 && p + v <= end) { len = v; dotted = true; break; }
            if (len == 0)
            {
                // the largest plain value on its own grid, never across a beat of compound time
                int beatEnd = compound ? (p / 720 + 1) * 720 : int.MaxValue, inBeat = compound ? p % 720 : p;
                for (int v = 1920; v >= min; v /= 2)
                    if (inBeat % v == 0 && p + v <= end && p + v <= beatEnd) { len = v; break; }
                if (len == 0) len = min;
            }
            pieces.Add((len, dotted));
            p += len;
        }
        for (int i = 0; i < pieces.Count; i++)
        {
            var (len, dotted) = pieces[i];
            if (dotted) { res.Add(((DurationType)Log2(1920 / (len * 2 / 3)), 1)); continue; }
            if (!rest && i + 1 < pieces.Count && !pieces[i + 1].Dotted && pieces[i + 1].Len * 2 == len && len > min)
            {
                res.Add(((DurationType)Log2(1920 / len), 1));
                i++;
                continue;
            }
            res.Add(((DurationType)Log2(1920 / len), 0));
        }
        return res;
    }

    static int Log2(int x) { int n = 0; while (x > 1) { x >>= 1; n++; } return n; }

    /// <summary>The name shown, in the language of the program.</summary>
    public static string Name(DurationType t) => Named(ItalianName(t));

    /// <summary>The Italian name of a length in the language of the program: «Minima» is also a quality level on the loading page (Minimum), so it has its own word.</summary>
    public static string Named(string italian) => italian == "Minima" ? L.Pick(italian, "Minim") : L.T(italian);

    static string ItalianName(DurationType t) => t switch
    {
        DurationType.Whole => "Semibreve",
        DurationType.Half => "Minima",
        DurationType.Quarter => "Semiminima",
        DurationType.Eighth => "Croma",
        DurationType.Sixteenth => "Semicroma",
        _ => "Biscroma",
    };
}

/// <summary>
/// The metre a bar is read in: its time signature and, for a pickup bar, how far into the full bar it starts (so its beats
/// are where they would be in a whole bar).
/// </summary>
public readonly record struct Meter(TimeSig Time, int Offset = 0)
{
    public static readonly Meter Plain = new(new TimeSig());
}

public readonly record struct Pitch(int Step, int Alter, int Octave)
{
    static readonly int[] Semis = { 0, 2, 4, 5, 7, 9, 11 };
    static readonly int[] SharpOrder = { 3, 0, 4, 1, 5, 2, 6 }; // F C G D A E B
    public const string Letters = "CDEFGAB";
    static readonly string[] Italian = { "Do", "Re", "Mi", "Fa", "Sol", "La", "Si" };

    public int Diatonic => Octave * 7 + Step;
    public int Midi => 12 * (Octave + 1) + Semis[Step] + Alter;

    public static int KeyAlter(int fifths, int step)
    {
        if (fifths > 0) { for (int i = 0; i < fifths && i < 7; i++) if (SharpOrder[i] == step) return 1; }
        else if (fifths < 0) { for (int i = 0; i < -fifths && i < 7; i++) if (SharpOrder[6 - i] == step) return -1; }
        return 0;
    }

    public static Pitch FromDiatonic(int diatonic, int alter)
    {
        int oct = (int)Math.Floor(diatonic / 7.0);
        return new Pitch(diatonic - oct * 7, alter, oct);
    }

    /// <summary>Sceglie la grafia di una nota MIDI: prima le note della tonalita', poi naturali, poi diesis o bemolle.</summary>
    public static Pitch FromMidi(int midi, int fifths, bool preferSharp)
    {
        int pc = ((midi % 12) + 12) % 12;
        for (int s = 0; s < 7; s++)
        {
            int a = KeyAlter(fifths, s);
            if (((Semis[s] + a) % 12 + 12) % 12 == pc) return Make(midi, s, a);
        }
        for (int s = 0; s < 7; s++) if (Semis[s] == pc) return Make(midi, s, 0);
        if (preferSharp)
        {
            int s = Array.IndexOf(Semis, (pc + 11) % 12);
            return Make(midi, s, 1);
        }
        else
        {
            int s = Array.IndexOf(Semis, (pc + 1) % 12);
            return Make(midi, s, -1);
        }
    }

    /// <summary>
    /// The spelling of a note played (5 Dec 2026 audit: in F major C♯, the leading note of D minor, was written D♭; in C major
    /// B♭ was written A♯): the name nearest to the key on the circle of fifths, as MuseScore; a tie goes to the sharp
    /// (C major G♯, F major C♯, B♭ major F♯: the leading notes of the relative minors).
    /// </summary>
    public static Pitch InKey(int midi, int fifths)
    {
        int pc = ((midi % 12) + 12) % 12;
        Pitch? best = null;
        int bestDist = int.MaxValue;
        for (int s = 0; s < 7; s++)
            for (int a = -2; a <= 2; a++)
            {
                if (((Semis[s] + a) % 12 + 12) % 12 != pc) continue;
                int tpc = LineOfFifths[s] + 7 * a;   // place on the circle of fifths, C = 0
                int dist = tpc < fifths - 1 ? fifths - 1 - tpc : tpc > fifths + 5 ? tpc - fifths - 5 : 0;
                dist = dist * 2 + (a < 0 ? 1 : 0) + Math.Abs(a) / 2 * 10;   // ties to the sharp, doubles last
                if (dist < bestDist) { bestDist = dist; best = Make(midi, s, a); }
            }
        return best ?? FromMidi(midi, fifths, true);
    }

    static readonly int[] LineOfFifths = { 0, 2, 4, -1, 1, 3, 5 };   // C D E F G A B

    static Pitch Make(int midi, int step, int alter) => new(step, alter, (midi - Semis[step] - alter) / 12 - 1);

    public string ItalianName() => Written(Italian[Step]);

    /// <summary>The name shown: «Sol4», in English "G4".</summary>
    public string Name() => Alter is 1 or -1
        ? NoteName(Italian[Step] + (Alter == 1 ? "♯" : "♭")) + Octave   // with its sharp or flat: the German B flat is one word
        : Written(NoteName(Italian[Step]));

    string Written(string note) => note + Alter switch { 1 => "♯", 2 => "𝄪", -1 => "♭", -2 => "𝄫", _ => "" } + Octave;

    /// <summary>
    /// An Italian note name with its accidental («Sol♯») in the language of the program: "G♯" in English, «Sol♯» in French
    /// and Spanish. The names are the ones every language file gives for «Do», «Re»… (the same the other pages show):
    /// the whole name first, since «Si♭» is «B» in German and Hungarian, where «Si» is «H».
    /// </summary>
    public static string NoteName(string italian)
    {
        if (L.TryTranslate(italian, out string whole)) return whole;
        string bare = italian.TrimEnd('♯', '♭');
        return L.T(bare) + italian[bare.Length..];
    }
}

public sealed class Tuplet
{
    public int Actual { get; set; } = 3;
    public int Normal { get; set; } = 2;
    public Tuplet Clone() => new() { Actual = Actual, Normal = Normal };
}

public sealed class Note
{
    public Pitch Pitch { get; set; }
    public bool Tie { get; set; }
    public Note Clone() => new() { Pitch = Pitch, Tie = Tie };
}

public sealed class MusicEvent
{
    public DurationType Type { get; set; } = DurationType.Quarter;
    public int Dots { get; set; }
    public Tuplet? Tuplet { get; set; }
    /// <summary>Valorizzato solo per la pausa di battuta intera.</summary>
    public int? FixedTicks { get; set; }
    public List<Note> Notes { get; set; } = new();
    public bool SlurStart { get; set; }
    public bool SlurStop { get; set; }
    public bool Fermata { get; set; }
    public bool Staccato { get; set; }
    public bool Accent { get; set; }
    public bool Trill { get; set; }
    /// <summary>A breath mark (comma) after the note: the singers breathe, the organ lets go a little before the next one.</summary>
    public bool Breath { get; set; }
    /// <summary>Pausa invisibile (segnaposto in una voce): non viene stampata.</summary>
    public bool Invisible { get; set; }
    public string? Text { get; set; }
    public string? Dynamic { get; set; }
    /// <summary>A hairpin starting on this event; it ends on the next event of the voice with <see cref="WedgeStop"/>.</summary>
    public WedgeType Wedge { get; set; }
    public bool WedgeStop { get; set; }
    /// <summary>
    /// An octave line starting here: +1 = 8va (written an octave lower than it sounds), -1 = 8vb. The pitches stay the sounding
    /// ones (playing, transposing and copying never see it, as MuseScore); only the drawing moves the notes.
    /// </summary>
    public int Ottava { get; set; }
    public bool OttavaStop { get; set; }
    /// <summary>Fingering over the note («1», «2 4» for a chord, from the bottom note up).</summary>
    public string? Fingering { get; set; }
    /// <summary>The organ pedal's toe or heel mark.</summary>
    public PedalMark Pedal { get; set; }
    /// <summary>Note d'abbellimento prima di questo evento (in ordine). Non occupano tempo nella battuta.</summary>
    public List<MusicEvent> Graces { get; set; } = new();
    /// <summary>Solo per un abbellimento: acciaccatura (croma barrata) invece di appoggiatura.</summary>
    public bool Slash { get; set; }
    /// <summary>
    /// Testo cantato, una sillaba per strofa (indice 0 = strofa 1; vuoto = nessuna sillaba).
    /// Una sillaba che finisce con '-' prosegue nella successiva (trattino).
    /// </summary>
    public List<string> Lyrics { get; set; } = new();

    public string LyricAt(int verse) => verse < Lyrics.Count ? Lyrics[verse] : "";

    public void SetLyric(int verse, string text)
    {
        while (Lyrics.Count <= verse) Lyrics.Add("");
        Lyrics[verse] = text;
        while (Lyrics.Count > 0 && Lyrics[^1].Length == 0) Lyrics.RemoveAt(Lyrics.Count - 1);
    }

    public bool IsRest => Notes.Count == 0;
    public bool IsMeasureRest => FixedTicks.HasValue;
    public int Ticks => FixedTicks ?? Dur.Ticks(Type, Dots, Tuplet);

    public static MusicEvent Rest(DurationType t, int dots = 0) => new() { Type = t, Dots = dots };
    public static MusicEvent MeasureRest(int ticks) => new() { Type = DurationType.Whole, FixedTicks = ticks };

    public MusicEvent Clone() => new()
    {
        Type = Type, Dots = Dots, Tuplet = Tuplet?.Clone(), FixedTicks = FixedTicks,
        Notes = Notes.Select(n => n.Clone()).ToList(),
        SlurStart = SlurStart, SlurStop = SlurStop, Fermata = Fermata, Text = Text, Dynamic = Dynamic,
        Staccato = Staccato, Accent = Accent, Trill = Trill, Breath = Breath, Invisible = Invisible,
        Wedge = Wedge, WedgeStop = WedgeStop, Ottava = Ottava, OttavaStop = OttavaStop, Fingering = Fingering, Pedal = Pedal,
        Graces = Graces.Select(g => g.Clone()).ToList(), Slash = Slash, Lyrics = Lyrics.ToList(),
    };
}

public sealed class StaffMeasure
{
    public List<MusicEvent> V1 { get; set; } = new();
    public List<MusicEvent> V2 { get; set; } = new();
    /// <summary>Voices 3 and 4 (30 Nov 2026, as MuseScore): 3 with the stems up like 1, 4 down like 2.</summary>
    public List<MusicEvent> V3 { get; set; } = new();
    public List<MusicEvent> V4 { get; set; } = new();
    /// <summary>Cambio di chiave all'inizio di questa battuta (null = nessun cambio).</summary>
    public ClefType? Clef { get; set; }
    /// <summary>Cambio di chiave a meta' battuta, dal tick <see cref="MidClefTick"/> in poi.</summary>
    public ClefType? MidClef { get; set; }
    public int MidClefTick { get; set; }
    public const int VoiceCount = 4;
    public List<MusicEvent> Voice(int v) => v switch { 0 => V1, 1 => V2, 2 => V3, _ => V4 };
    /// <summary>Voices 1 and 3 have their stems up, 2 and 4 down, when a staff has more than one voice.</summary>
    public static bool StemsUp(int v) => v % 2 == 0;
    /// <summary>Something written beside voice 1.</summary>
    public bool HasOtherVoices => V2.Count > 0 || V3.Count > 0 || V4.Count > 0;
    public StaffMeasure Clone() => new()
    {
        V1 = V1.Select(e => e.Clone()).ToList(),
        V2 = V2.Select(e => e.Clone()).ToList(),
        V3 = V3.Select(e => e.Clone()).ToList(),
        V4 = V4.Select(e => e.Clone()).ToList(),
        Clef = Clef, MidClef = MidClef, MidClefTick = MidClefTick,
    };
}

public sealed class TimeSig
{
    public int Beats { get; set; } = 4;
    public int BeatType { get; set; } = 4;
    public TimeSymbol Symbol { get; set; }
    public int MeasureTicks => Beats * 1920 / BeatType;
    public TimeSig Clone() => new() { Beats = Beats, BeatType = BeatType, Symbol = Symbol };
    public override string ToString() => Symbol switch
    {
        TimeSymbol.Common => "C (4/4)",
        TimeSymbol.Cut => L.T("C tagliato (2/2)"),
        _ => $"{Beats}/{BeatType}",
    };
}

public sealed class Measure
{
    public List<StaffMeasure> Staves { get; set; } = new();
    public int? KeyFifths { get; set; }
    public TimeSig? Time { get; set; }
    public BarlineType Barline { get; set; }
    public bool RepeatStart { get; set; }
    /// <summary>
    /// A double bar line at the START of the bar (3 Dec 2026, user: the start of a stanza or refrain on the first bar of a line
    /// could not be marked: a bar line always went to the end of the bar chosen, at the end of the line above).
    /// </summary>
    public bool DoubleBefore { get; set; }
    /// <summary>Lunghezza diversa dal metro (es. battuta in levare).</summary>
    public int? LengthOverride { get; set; }
    public bool SystemBreak { get; set; }
    /// <summary>Numero di volta (1, 2...): battute consecutive con lo stesso numero formano una parentesi.</summary>
    public int? Ending { get; set; }
    /// <summary>At the end of this bar the music goes back (D.C. / D.S.), once; then it stops at «Fine» or leaves for the coda.</summary>
    public JumpType Jump { get; set; }
    /// <summary>The sign 𝄋 at the start of this bar: where D.S. goes back to.</summary>
    public bool Segno { get; set; }
    /// <summary>The coda 𝄌 starts with this bar.</summary>
    public bool Coda { get; set; }
    /// <summary>«Fine» at the end of this bar: after the jump back the piece ends here.</summary>
    public bool Fine { get; set; }
    /// <summary>«Al Coda» at the end of this bar: after the jump back the music goes on from the coda.</summary>
    public bool ToCoda { get; set; }
    /// <summary>A rehearsal mark over the start of this bar, in a box: a letter («A», «B») or a section's name («Rit.», «Strofa»).</summary>
    public string? Rehearsal { get; set; }

    public Measure Clone() => new()
    {
        Staves = Staves.Select(s => s.Clone()).ToList(),
        KeyFifths = KeyFifths, Time = Time?.Clone(), Barline = Barline,
        RepeatStart = RepeatStart, DoubleBefore = DoubleBefore, LengthOverride = LengthOverride, SystemBreak = SystemBreak, Ending = Ending,
        Jump = Jump, Segno = Segno, Coda = Coda, Fine = Fine, ToCoda = ToCoda, Rehearsal = Rehearsal,
    };
}

public sealed class StaffDef
{
    public string Name { get; set; } = "";
    /// <summary>The name of the part this staff came with in the file read («Soprano», «Organo»): kept when it is written back.</summary>
    public string PartName { get; set; } = "";
    public ClefType Clef { get; set; } = ClefType.Treble;
    public bool BraceWithNext { get; set; }
    public bool BarlineToNext { get; set; }

    /// <summary>Indice diatonico della nota sulla linea superiore del rigo.</summary>
    public static int TopLine(ClefType clef) => clef switch
    {
        ClefType.Bass => 3 * 7 + 5,   // La3
        ClefType.Alto => 4 * 7 + 4,   // Sol4
        ClefType.Tenor => 4 * 7 + 2,  // Mi4
        ClefType.Treble8vb => 4 * 7 + 3,  // Fa4
        _ => 5 * 7 + 3,               // Fa5
    };

    public StaffDef Clone() => new() { Name = Name, PartName = PartName, Clef = Clef, BraceWithNext = BraceWithNext, BarlineToNext = BarlineToNext };
}

public sealed class Score
{
    public string Title { get; set; } = "Senza titolo";
    public string Subtitle { get; set; } = "";
    public string Composer { get; set; } = "";
    public string PartName { get; set; } = "Organo";
    /// <summary>Crediti / diritti, stampati in fondo alla prima pagina.</summary>
    public string Rights { get; set; } = "";
    /// <summary>Note di esecuzione su piu' righe (es. registrazione), stampate sotto il titolo.</summary>
    public string Notes { get; set; } = "";
    public int Tempo { get; set; } = 80;
    /// <summary>Dimensione del rigo rispetto allo standard (1 = 100%): piu' piccolo = piu' musica per pagina.</summary>
    public double StaffScale { get; set; } = 1.0;
    /// <summary>Programma General MIDI (0-based) per la riproduzione. 19 = organo da chiesa.</summary>
    public int MidiProgram { get; set; } = 19;
    public List<StaffDef> Staves { get; set; } = new();
    public List<Measure> Measures { get; set; } = new();

    public int KeyAt(int m)
    {
        for (int i = Math.Min(m, Measures.Count - 1); i >= 0; i--)
            if (Measures[i].KeyFifths is int k) return k;
        return 0;
    }

    public TimeSig TimeAt(int m)
    {
        for (int i = Math.Min(m, Measures.Count - 1); i >= 0; i--)
            if (Measures[i].Time is TimeSig t) return t;
        return new TimeSig();
    }

    public int LengthOf(int m) => Measures[m].LengthOverride ?? TimeAt(m).MeasureTicks;

    /// <summary>The metre of bar <paramref name="m"/>: a short first bar (pickup) sits at the end of a full bar.</summary>
    public Meter MeterOf(int m)
    {
        var t = TimeAt(m);
        return new Meter(t, m == 0 && LengthOf(0) < t.MeasureTicks ? t.MeasureTicks - LengthOf(0) : 0);
    }

    /// <summary>Chiave in vigore sul rigo <paramref name="s"/> alla fine della battuta <paramref name="m"/>.</summary>
    public ClefType ClefAt(int m, int s)
    {
        for (int i = Math.Min(m, Measures.Count - 1); i >= 0; i--)
        {
            var sm = Measures[i].Staves[s];
            if (sm.MidClef is ClefType mc) return mc;
            if (sm.Clef is ClefType c) return c;
        }
        return Staves[s].Clef;
    }

    /// <summary>Chiave all'inizio della battuta.</summary>
    public ClefType ClefAtStart(int m, int s) =>
        Measures[m].Staves[s].Clef ?? (m > 0 ? ClefAt(m - 1, s) : Staves[s].Clef);

    /// <summary>Chiave in vigore in un punto preciso della battuta.</summary>
    public ClefType ClefAtTick(int m, int s, int tick)
    {
        var sm = Measures[m].Staves[s];
        return sm.MidClef is ClefType mc && tick >= sm.MidClefTick ? mc : ClefAtStart(m, s);
    }

    /// <summary>Vero se la chiave del rigo cambia proprio all'inizio di questa battuta.</summary>
    public bool ClefChangesAt(int m, int s) =>
        m > 0 && Measures[m].Staves[s].Clef is ClefType c && c != ClefAt(m - 1, s);

    public Measure NewMeasure(int ticks)
    {
        var m = new Measure();
        for (int s = 0; s < Staves.Count; s++)
        {
            var sm = new StaffMeasure();
            sm.V1.Add(MusicEvent.MeasureRest(ticks));
            m.Staves.Add(sm);
        }
        return m;
    }

    /// <summary>An empty staff put at <paramref name="at"/>: a bar rest in every bar.</summary>
    public void InsertStaff(int at, StaffDef def)
    {
        Staves.Insert(at, def);
        for (int m = 0; m < Measures.Count; m++)
        {
            var sm = new StaffMeasure();
            sm.V1.Add(MusicEvent.MeasureRest(LengthOf(m)));
            Measures[m].Staves.Insert(at, sm);
        }
    }

    /// <summary>Staff <paramref name="s"/> taken away with its music; a brace or bar line reaching down to it now stops above it.</summary>
    public void RemoveStaff(int s)
    {
        if (s > 0 && !(s + 1 < Staves.Count && Staves[s].BraceWithNext))
        {
            Staves[s - 1].BraceWithNext &= Staves[s].BraceWithNext;
            Staves[s - 1].BarlineToNext &= Staves[s].BarlineToNext;
        }
        Staves.RemoveAt(s);
        foreach (var m in Measures) m.Staves.RemoveAt(s);
    }

    public bool HasPickup => Measures.Count > 0 && Measures[0].LengthOverride is int l && l < TimeAt(0).MeasureTicks;

    bool IsShort(int m) => LengthOf(m) < TimeAt(m).MeasureTicks;

    /// <summary>
    /// Battuta non contata nella numerazione: il levare iniziale, o la seconda meta' di una battuta
    /// spezzata in due (es. ritornello a meta' battuta).
    /// </summary>
    bool Uncounted(int m) =>
        IsShort(m) && (m == 0 || (IsShort(m - 1) && !Uncounted(m - 1) && LengthOf(m - 1) + LengthOf(m) <= TimeAt(m).MeasureTicks));

    public int MeasureNumber(int m)
    {
        int n = HasPickup ? 0 : 1;
        for (int i = 1; i <= m && i < Measures.Count; i++) if (!Uncounted(i)) n++;
        return n;
    }

    public Score Clone() => new()
    {
        Title = Title, Subtitle = Subtitle, Composer = Composer, PartName = PartName, Rights = Rights, Notes = Notes,
        Tempo = Tempo, MidiProgram = MidiProgram, StaffScale = StaffScale,
        Staves = Staves.Select(s => s.Clone()).ToList(),
        Measures = Measures.Select(m => m.Clone()).ToList(),
    };

    /// <summary>Organ only (Ripieno plays nothing else): with or without the pedal, with the sung line on top or not.</summary>
    public static readonly string[] Presets =
    {
        "Organo (3 righi: M.D., M.S., Pedale)",
        "Organo senza pedale (2 righi: M.D., M.S.)",
        "Canto e organo (canto, M.D., M.S., Pedale)",
        "Canto e organo senza pedale (canto, M.D., M.S.)",
        "Rigo singolo - chiave di violino",
        "Rigo singolo - chiave di basso",
    };

    /// <summary>The staff names that say what a staff is for (the organ's keyboards find their staff by them).</summary>
    public const string RightHand = "M.D.", LeftHand = "M.S.", Pedal = "Ped.", Voice = "Canto";

    /// <summary>The choir's staves (4 Dec 2026, user: «vorrei aggiungere le voci del canto, soprano contralto tenore basso»).</summary>
    public const string Soprano = "Soprano", Alto = "Contralto", Tenor = "Tenore", Bass = "Basso",
        SopranoAlto = "Soprano e Contralto", TenorBass = "Tenore e Basso";

    /// <summary>A staff's name as shown: those above in the language of the program, any other as the user wrote it.</summary>
    public static string ShownName(string name) => name.Trim() switch
    {
        RightHand => L.Pick(name, "R.H."), LeftHand => L.Pick(name, "L.H."), Voice => L.Pick(name, "Voice"),
        "Organo" or Soprano or Alto or Tenor or Bass or SopranoAlto or TenorBass => L.T(name.Trim()),
        _ => name,
    };

    /// <summary>Every name of a sung staff, from the top: each one is a part of its own when saved.</summary>
    public static readonly string[] SungNames = [Voice, Soprano, Alto, SopranoAlto, Tenor, Bass, TenorBass];

    /// <summary>The clef a sung staff is written in (the tenor in the treble clef an octave lower, as hymnals and MuseScore).</summary>
    public static ClefType SungClef(string name) => name switch
    {
        Tenor => ClefType.Treble8vb,
        Bass or TenorBass => ClefType.Bass,
        _ => ClefType.Treble,
    };

    /// <summary>Whether staff <paramref name="s"/> is sung (the line, or a choir voice).</summary>
    public bool IsSung(int s) => IsSungName(Staves[s].Name);

    public static bool IsSungName(string name) => SungNames.Contains(name.Trim(), StringComparer.OrdinalIgnoreCase);

    /// <summary>The first sung staff from the top, -1 when the score is for the organ alone.</summary>
    public int FirstSung => Enumerable.Range(0, Staves.Count).FirstOrDefault(IsSung, -1);

    public static Score Create(int preset, string title, string composer, int fifths, TimeSig time, int measures)
    {
        var sc = new Score { Title = title, Composer = composer, PartName = "Organo", MidiProgram = 19 };
        bool voice = preset is 2 or 3, pedal = preset is 0 or 2;
        switch (preset)
        {
            case 4:
                sc.PartName = "";
                sc.Staves.Add(new StaffDef { Clef = ClefType.Treble });
                break;
            case 5:
                sc.PartName = "";
                sc.Staves.Add(new StaffDef { Clef = ClefType.Bass });
                break;
            default:
                if (voice) sc.Staves.Add(new StaffDef { Name = Voice, Clef = ClefType.Treble });
                sc.Staves.Add(new StaffDef { Name = RightHand, Clef = ClefType.Treble, BraceWithNext = true, BarlineToNext = true });
                sc.Staves.Add(new StaffDef { Name = LeftHand, Clef = ClefType.Bass });
                if (pedal) sc.Staves.Add(new StaffDef { Name = Pedal, Clef = ClefType.Bass });
                break;
        }
        for (int i = 0; i < Math.Max(1, measures); i++) sc.Measures.Add(sc.NewMeasure(time.MeasureTicks));
        sc.Measures[0].KeyFifths = fifths;
        sc.Measures[0].Time = time.Clone();
        return sc;
    }

    /// <summary>
    /// The staves by what they are for: by their names (M.D., M.S., Ped., Canto) or, for a score without them, by place
    /// among the organ's staves (the first the right hand, the second the left hand, a third the pedal; a sung staff on top
    /// is never the right hand, user 4 Dec 2026). -1 = none. The one owner of this rule (the editor, the MIDI export).
    /// </summary>
    public (int Right, int Left, int Pedal, int Voice) OrganStaves()
    {
        int right = StaffNamed(RightHand), left = StaffNamed(LeftHand), pedal = StaffNamed(Pedal), voice = FirstSung;
        if (right < 0 && left < 0 && pedal < 0)
        {
            var organ = Enumerable.Range(0, Staves.Count).Where(s => !IsSung(s)).ToList();
            if (organ.Count == 0) organ = [0];
            (right, left, pedal) = (organ[0], organ.Count >= 2 ? organ[1] : -1, organ.Count >= 3 ? organ[2] : -1);
        }
        return (right, left, pedal, voice);
    }

    /// <summary>The staff named <paramref name="name"/> (<see cref="RightHand"/>…), -1 when none.</summary>
    public int StaffNamed(string name) => Staves.FindIndex(s => string.Equals(s.Name.Trim(), name, StringComparison.OrdinalIgnoreCase));

    /// <summary>«D.C. al Fine», «D.S. al Coda»…: the words of a jump, from the marks the score has (saving and drawing use it).</summary>
    public string JumpWords(JumpType jump)
    {
        string j = jump == JumpType.DaCapo ? "D.C." : "D.S.";
        return Measures.Any(x => x.ToCoda) ? j + " al Coda" : Measures.Any(x => x.Fine) ? j + " al Fine" : j;
    }

    public static string KeyName(int fifths)
    {
        string[] maj = { "Do♭", "Sol♭", "Re♭", "La♭", "Mi♭", "Si♭", "Fa", "Do", "Sol", "Re", "La", "Mi", "Si", "Fa♯", "Do♯" };
        string[] min = { "La♭", "Mi♭", "Si♭", "Fa", "Do", "Sol", "Re", "La", "Mi", "Si", "Fa♯", "Do♯", "Sol♯", "Re♯", "La♯" };
        int i = fifths + 7;
        string acc = fifths == 0 ? L.T("nessuna alterazione") : fifths > 0 ? $"{fifths}♯" : $"{-fifths}♭";
        return L.F("{0} maggiore / {1} minore ({2})", Pitch.NoteName(maj[i]), Pitch.NoteName(min[i]), acc);
    }
}
