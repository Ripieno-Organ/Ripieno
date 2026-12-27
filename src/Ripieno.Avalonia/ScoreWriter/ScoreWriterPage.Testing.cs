using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Ripieno.ScoreWriter.Editing;

namespace Ripieno.Avalonia.ScoreWriter;

/// <summary>
/// What the automatic check of the page (<c>--scatti</c>, Shots.ScoreWriter.cs) reaches: the editor, a touch on a bar
/// as the finger gives it, a key as the keyboard gives it. Nothing here is used by the program itself.
/// </summary>
internal sealed partial class ScoreWriterPage
{
    internal Editor EditorForCheck => _ed;

    /// <summary>A touch on bar <paramref name="measure"/> of staff <paramref name="staff"/>, on its empty place near the bar's end.</summary>
    internal bool TouchBarForCheck(int measure, int staff, bool shift)
    {
        if (_render?.Slots.FirstOrDefault(s => s.Measure == measure && s.Staff == staff) is not { } slot) return false;
        double sp = _render.Sp;
        OnPageClick(slot.Page, new Point(slot.X1 - 0.4 * sp, slot.StaffTop - 2.5 * sp), shift ? KeyModifiers.Shift : KeyModifiers.None);
        return true;
    }

    /// <summary>Where a note of the first voice stands, in points of <paramref name="page"/>, or the empty place near the end of its bar when <paramref name="note"/> is null (the mouse of a guided film goes there).</summary>
    internal Point? PlaceForFilm(int measure, int staff, int? note, Visual page)
    {
        if (_render is not { } r) return null;
        if (note is { } n)
            return r.Hits.Where(h => h.Ref.Measure == measure && h.Ref.Staff == staff && h.Ref.Voice == 0 && h.NoteIndex <= 0).OrderBy(h => h.Ref.Tick).ElementAtOrDefault(n) is { } hit ? _view.TranslatePoint(_view.ToView(hit.Page, hit.Rect).Center, page) : null;
        return r.Slots.FirstOrDefault(s => s.Measure == measure && s.Staff == staff) is { } slot
            ? _view.TranslatePoint(_view.ToView(slot.Page, new Rect(slot.X1 - 0.4 * r.Sp, slot.StaffTop - 2.5 * r.Sp, 0, 0)).Position, page) : null;
    }

    /// <summary>A double click on the words of stanza <paramref name="verse"/> under the note <paramref name="note"/>.</summary>
    internal bool DoubleClickWordsForCheck(EventRef note, int verse)
    {
        if (_render?.LyricPlaces.FirstOrDefault(p => p.Ref == note) is not { } place) return false;
        OnPageDoubleClick(place.Page, new Point(place.CenterX + 0.3 * _render.Sp, place.Top + (verse + 0.5) * place.Line));
        return true;
    }

    /// <summary>The box of the words, to type in it as the keyboard does.</summary>
    internal TextBox? WordsBoxForCheck => _lyricBox;

    /// <summary>A key pressed on the score, through the same handler as the keyboard.</summary>
    internal bool KeyForCheck(Key key, KeyModifiers mods = KeyModifiers.None)
    {
        var e = new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key, KeyModifiers = mods, Source = _view };
        OnKey(_view, e);
        return e.Handled;
    }

    /// <summary>The names of every entry of the menus (to see the new commands are there).</summary>
    internal IEnumerable<string> MenuEntriesForCheck() =>
        global::Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(View).OfType<global::Avalonia.Controls.Menu>()
            .SelectMany(m => m.Items.OfType<global::Avalonia.Controls.MenuItem>())
            .SelectMany(Flatten).Select(i => i.Header?.ToString() ?? "");

    private static IEnumerable<global::Avalonia.Controls.MenuItem> Flatten(global::Avalonia.Controls.MenuItem item) =>
        new[] { item }.Concat(item.Items.OfType<global::Avalonia.Controls.MenuItem>().SelectMany(Flatten));
}
