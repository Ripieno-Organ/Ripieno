namespace Ripieno.Player.Engine.Score.Pdf;

/// <summary>A score read from a PDF: parts, measures and what could not be read, ready to be written as MusicXML.</summary>
public sealed class PdfScore
{
    public string Title { get; set; } = "";
    public string Composer { get; set; } = "";
    public int? Tempo { get; set; }   // quarter notes per minute
    public List<PdfPart> Parts { get; } = new();
    /// <summary>Per measure (index 0 = measure 1): its length in ticks (<see cref="Divisions"/> per quarter), as played.</summary>
    public List<int> MeasureLengths { get; } = new();
    /// <summary>Time signature changes: measure index -> (beats, beat type).</summary>
    public SortedDictionary<int, (int Beats, int BeatType)> Meters { get; } = new();
    /// <summary>Key changes: measure index -> fifths.</summary>
    public SortedDictionary<int, int> Keys { get; } = new();
    /// <summary>Things worth a look by eye, in Italian, for the organist.</summary>
    public List<string> Warnings { get; } = new();

    public const int Divisions = 48;

    public int NoteCount => Parts.Sum(p => p.Notes.Count(n => !n.Rest));
    public bool HasMusic => Parts.Count > 0 && MeasureLengths.Count > 0;
}

public sealed class PdfPart
{
    public string Name { get; set; } = "";
    public int Staves { get; set; } = 1;
    /// <summary>Clef per staff (index 0 = staff 1) at the start: "G", "G8vb", "F", "C3"…</summary>
    public List<string> Clefs { get; } = new();
    public List<PdfNote> Notes { get; } = new();
}

/// <summary>One note (or rest) as written: measure, onset and length in ticks, staff and voice of its part.</summary>
public sealed class PdfNote
{
    public int Measure;          // 0-based
    public int Onset;            // ticks from the measure's start
    public int Duration;         // ticks, dots and tuplets included
    public int Staff = 1;        // 1-based within the part
    public int Voice = 1;
    public bool Rest;
    public bool WholeMeasureRest;
    public bool Chord;           // not the first note of its chord
    public int Step;             // diatonic: C0 = 0, D0 = 1 … (notes only)
    public int Alter;
    public string Type = "quarter";
    public int Dots;
    public int TupletActual, TupletNormal;   // 3 in the time of 2; 0 = none
    public bool TieStart, TieStop;
    public bool StemUp;
    public SortedDictionary<int, (string Syllabic, string Text)> Lyrics = new();   // verse -> syllable

    public int Midi => (Step / 7 + 1) * 12 + new[] { 0, 2, 4, 5, 7, 9, 11 }[Step % 7] + Alter;
}
