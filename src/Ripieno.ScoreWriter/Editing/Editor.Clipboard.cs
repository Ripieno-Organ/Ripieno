using Ripieno.ScoreWriter.Model;

namespace Ripieno.ScoreWriter.Editing;

/// <summary>
/// Copy, cut, paste and «repeat the selection» (5 Dec 2026, from MuseScore: Ctrl+C, Ctrl+X, Ctrl+V, R): a verse or a
/// refrain that comes back is no longer written again by hand. What is copied is the notes and rests chosen on one staff
/// and voice, with their words, ties and marks; it is pasted from the note, rest or cursor chosen, over what is there,
/// going on into the next bars (notes split over a bar line are tied, as when writing).
/// </summary>
public sealed partial class Editor
{
    List<MusicEvent>? _clip;

    public bool CanPaste => _clip is { Count: > 0 } || _blockClip != null;

    /// <summary>The selection copied; false = nothing chosen.</summary>
    public bool Copy()
    {
        if (Block is { } block) return CopyBlock(block);
        var evs = SelectedEvents();
        if (evs.Count == 0) return false;
        _clip = new List<MusicEvent>();
        _blockClip = null;
        foreach (var (r, e) in evs)
        {
            // a bar rest is copied as the rests of its length (it may land in a bar of another length)
            if (e.IsMeasureRest) _clip.AddRange(VoiceOps.RestsFor(0, e.Ticks, Score.MeterOf(r.Measure)));
            else _clip.Add(e.Clone());
        }
        Notify();
        return true;
    }

    /// <summary>Copied, then taken away (rests left in its place).</summary>
    public bool Cut()
    {
        if (!Copy()) return false;
        Delete();
        return true;
    }

    /// <summary>
    /// The copied music written from the place chosen (the note or rest chosen, else the cursor); the music pasted is
    /// chosen afterwards. False = nothing copied or no place to paste.
    /// </summary>
    public bool Paste()
    {
        if (!CanPaste) return false;
        EventRef? at = Selected ?? (InputMode ? Cursor : null);
        if (at is not EventRef start) return false;
        if (_blockClip != null) { PasteBlock(start); return true; }
        Checkpoint();
        PasteAt(start);
        Commit();
        return true;
    }

    /// <summary>R in MuseScore: the selection copied and written again right after itself.</summary>
    public bool RepeatSelection()
    {
        var evs = SelectedEvents();
        if (evs.Count == 0 || !Copy()) return false;
        var last = evs[^1];
        int m = last.Ref.Measure, tick = last.Ref.Tick + last.Ev.Ticks;
        if (tick >= Score.LengthOf(m)) { m++; tick = 0; }
        Checkpoint();
        EnsureMeasure(m);
        PasteAt(new EventRef(m, last.Ref.Staff, last.Ref.Voice, tick));
        Commit();
        return true;
    }

    void PasteAt(EventRef start)
    {
        var c = start;
        EventRef first = start, lastPiece = start;
        bool any = false;
        foreach (var src in _clip!)
        {
            EnsureMeasure(c.Measure);
            int len = Score.LengthOf(c.Measure);
            if (c.Tick >= len) { c = c with { Measure = c.Measure + 1, Tick = 0 }; EnsureMeasure(c.Measure); len = Score.LengthOf(c.Measure); }
            var e = src.Clone();
            EnsureVoice(c.Measure, c.Staff, c.Voice);
            var v = Score.Measures[c.Measure].Staves[c.Staff].Voice(c.Voice);
            if (e.Ticks <= len - c.Tick)
            {
                VoiceOps.Overwrite(v, len, c.Tick, e, Score.MeterOf(c.Measure));
                if (!any) first = c;
                lastPiece = c;
                c = c with { Tick = c.Tick + e.Ticks };
            }
            else if (e.Tuplet != null) break;   // a triplet does not cross a bar line
            else
            {
                if (!any) first = c;
                (c, lastPiece) = PlaceAcrossBarlines(c, e);
            }
            any = true;
        }
        int lm = Score.LengthOf(c.Measure);
        if (c.Tick >= lm) c = new EventRef(c.Measure + 1, c.Staff, c.Voice, 0);
        EnsureMeasure(c.Measure);
        TidyVoice(first.Measure, first.Staff, first.Voice);
        Selected = first;
        RangeEnd = lastPiece == first ? null : lastPiece;
        NoteIndex = -1;
        if (InputMode) Cursor = c;
    }
}
