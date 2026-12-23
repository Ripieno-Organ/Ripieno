using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Ripieno.ScoreWriter.Editing;

using RenderOptions = Ripieno.ScoreWriter.Engraving.RenderOptions;

namespace Ripieno.ScoreWriter.Engraving;

public sealed class RenderOptions
{
    /// <summary>The syllable being typed in the box (note and stanza): not drawn, the box shows it over the page.</summary>
    public (EventRef Note, int Verse)? TypedLyric { get; set; }

    /// <summary>Spazio fra due linee del rigo, in DIP (1/96 di pollice). 7 DIP ~ 1,85 mm.</summary>
    public double Sp { get; set; } = 7.0;
    public double PageWidth { get; set; } = 793.7;   // A4
    public double PageHeight { get; set; } = 1122.5;
    public double MarginLeft { get; set; } = 60;
    public double MarginRight { get; set; } = 50;
    public double MarginTop { get; set; } = 50;
    public double MarginBottom { get; set; } = 60;

    /// <summary>Mostra in grigio le pause invisibili (a schermo si', in stampa no).</summary>
    public bool ShowInvisible { get; set; }
    public EventRef? Cursor { get; set; }
    /// <summary>The line or space (diatonic step) of the next note, drawn as a small marker at the cursor.</summary>
    public int? CursorDiatonic { get; set; }
    /// <summary>The colour of the notes of a part in the editor, by staff and voice (null = black).</summary>
    public Func<int, int, global::Avalonia.Media.IBrush?>? PartBrush { get; set; }
    public HashSet<EventRef>? Selection { get; set; }
    public EventRef? SingleSelected { get; set; }
    public int SelectedNote { get; set; } = -1;
}

public sealed class HitItem
{
    public int Page { get; init; }
    public Rect Rect { get; init; }
    public EventRef Ref { get; init; }
    public int NoteIndex { get; init; }
}

public sealed class MeasureSlot
{
    public int Page { get; init; }
    public int Measure { get; init; }
    public int Staff { get; init; }
    public double X0 { get; init; }
    public double X1 { get; init; }
    public double StaffTop { get; init; }
    public int TopDiatonic { get; init; }
    /// <summary>Tick del cambio di chiave a meta' battuta (int.MaxValue se non c'e') e nuova linea superiore.</summary>
    public int MidTick { get; init; } = int.MaxValue;
    public int MidTopDiatonic { get; init; }
    public int TopDiatonicAt(int tick) => tick >= MidTick ? MidTopDiatonic : TopDiatonic;
    public List<(int Tick, double X)> Segs { get; init; } = new();
}

/// <summary>
/// The place of a note's words, in page units: <see cref="CenterX"/> under the note head, the first stanza's line from
/// <see cref="Top"/>, each next stanza <see cref="Line"/> lower.
/// </summary>
public sealed record LyricPlace(int Page, EventRef Ref, double CenterX, double Top, double Line);

public sealed class RenderResult
{
    public List<DrawingGroup> Pages { get; } = new();
    public double PageWidth { get; init; }
    public double PageHeight { get; init; }
    public List<HitItem> Hits { get; } = new();
    public List<MeasureSlot> Slots { get; } = new();
    public (int Page, Rect Rect)? CursorRect { get; set; }
    /// <summary>Where the syllables of each note go (the box that types words on the score stands there).</summary>
    public List<LyricPlace> LyricPlaces { get; } = new();
    public double Sp { get; init; }
}
