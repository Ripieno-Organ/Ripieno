using Ripieno.ScoreWriter.Model;

namespace Ripieno.ScoreWriter.Editing;

/// <summary>
/// A block of whole bars over several staves (4 Dec 2026, from MuseScore: Maiusc + a touch on another staff): the right
/// hand, the left hand and the pedal of a phrase chosen together, to copy, cut, paste or empty in one go. Every voice of
/// those bars goes with it; pasted, the bars of the block replace the bars from the place chosen down the same staves.
/// </summary>
public sealed partial class Editor
{
    /// <summary>The bars and staves of the block, inclusive.</summary>
    public readonly record struct StaffBlock(int FromMeasure, int ToMeasure, int FromStaff, int ToStaff)
    {
        public int Staves => ToStaff - FromStaff + 1;
        public int Measures => ToMeasure - FromMeasure + 1;
    }

    StaffBlock? _block;
    EventRef? _blockAnchor;
    /// <summary>The block copied: per staff (from the top of the block), its bars.</summary>
    List<List<StaffMeasure>>? _blockClip;

    /// <summary>The block chosen, null = none (any other choice ends it).</summary>
    public StaffBlock? Block => _block is { } b && Selected == _blockAnchor && RangeEnd == null ? b : null;

    /// <summary>The block from the place chosen to <paramref name="r"/> (Maiusc + a touch on another staff or voice).</summary>
    void SelectBlock(EventRef r)
    {
        var a = Selected!.Value;
        _block = new StaffBlock(Math.Min(a.Measure, r.Measure), Math.Max(a.Measure, r.Measure), Math.Min(a.Staff, r.Staff), Math.Max(a.Staff, r.Staff));
        _blockAnchor = a;
        RangeEnd = null; NoteIndex = -1;
    }

    /// <summary>Maiusc + a touch on an empty place of a bar: the block from the place chosen to that bar and staff.</summary>
    public void ExtendBlock(int measure, int staff)
    {
        if (Selected == null) { SelectMeasure(measure, staff); return; }
        SelectBlock(new EventRef(measure, staff, 0, 0));
        Notify();
    }

    /// <summary>Every event of the block, all voices, to show it chosen.</summary>
    IEnumerable<EventRef> BlockRefs(StaffBlock b)
    {
        for (int m = b.FromMeasure; m <= b.ToMeasure && m < Score.Measures.Count; m++)
            for (int s = b.FromStaff; s <= b.ToStaff && s < Score.Staves.Count; s++)
                for (int v = 0; v < StaffMeasure.VoiceCount; v++)
                {
                    int tick = 0;
                    foreach (var e in Score.Measures[m].Staves[s].Voice(v))
                    {
                        yield return new EventRef(m, s, v, tick);
                        tick += e.Ticks;
                    }
                }
    }

    bool CopyBlock(StaffBlock b)
    {
        _blockClip = [];
        for (int s = b.FromStaff; s <= b.ToStaff; s++)
            _blockClip.Add(Enumerable.Range(b.FromMeasure, b.Measures).Select(m => Score.Measures[m].Staves[s].Clone()).ToList());
        _clip = null;
        Notify();
        return true;
    }

    /// <summary>Every bar of the block emptied to a bar rest (its clef changes kept).</summary>
    void ClearBlock(StaffBlock b)
    {
        Checkpoint();
        for (int m = b.FromMeasure; m <= b.ToMeasure; m++)
            for (int s = b.FromStaff; s <= b.ToStaff; s++)
            {
                var old = Score.Measures[m].Staves[s];
                Score.Measures[m].Staves[s] = new StaffMeasure
                {
                    V1 = [MusicEvent.MeasureRest(Score.LengthOf(m))], Clef = old.Clef, MidClef = old.MidClef, MidClefTick = old.MidClefTick,
                };
            }
        Commit();
    }

    /// <summary>The block copied written from the bar and staff of <paramref name="at"/> on; staves beyond the last are left out.</summary>
    void PasteBlock(EventRef at)
    {
        Checkpoint();
        int staves = Math.Min(_blockClip!.Count, Score.Staves.Count - at.Staff), bars = _blockClip[0].Count;
        for (int j = 0; j < bars; j++)
        {
            int m = at.Measure + j;
            EnsureMeasure(m);
            for (int i = 0; i < staves; i++)
            {
                var piece = _blockClip[i][j].Clone();
                FitVoices(piece, Score.LengthOf(m), Score.MeterOf(m));   // a bar of another length takes what fits
                Score.Measures[m].Staves[at.Staff + i] = piece;
            }
        }
        var anchor = new EventRef(at.Measure, at.Staff, 0, 0);
        Selected = anchor;
        _block = new StaffBlock(at.Measure, at.Measure + bars - 1, at.Staff, at.Staff + Math.Max(0, staves - 1));
        _blockAnchor = anchor;
        RangeEnd = null; NoteIndex = -1;
        Commit();
    }
}
