using Ripieno.Player;
using Ripieno.ScoreWriter.Editing;

namespace Ripieno.Avalonia.ScoreWriter;

/// <summary>
/// The parts of the organ on the side bar: 1 and 2 the right hand's voices, 3 and 4 the left hand's (called soprano … basso
/// until 4 Dec 2026), 5 pedale (1 Dec 2026, user: «accendi la 1 e la 2, e scrivi sia il soprano che il contralto
/// insieme … e volendo anche la pedaliera, la 5»). Writing «a tempo» parts are lit and unlit: one part lit = every key
/// writes in it; two or more = they are written together (<see cref="PartsEntry"/>), each at its own place in the score;
/// none = each keyboard writes on its staff, as before. With the other ways a part touched = the cursor goes to its staff
/// and voice. A score of one staff: parts 1-4 = its voices. The owner of the parts' places.
/// </summary>
internal sealed partial class ScoreWriterPage
{
    private const int PartCount = 5;

    /// <summary>
    /// The ONE colour of each part, the same on its button and on its notes (user, 1 Dec 2026): dark enough to read on the
    /// white page. Voice 1 dark blue, 2 dark green, 3 dark red, 4 dark purple, pedale dark brown.
    /// </summary>
    private static readonly string[] PartColours = ["#1B4FBF", "#1E7A3A", "#B3202A", "#6A2C9E", "#6B4216"];

    private readonly bool[] _partsLit = new bool[PartCount];
    private readonly EventRef?[] _partPlace = new EventRef?[PartCount];
    private PartsEntry? _partsEntry;
    private int _lastPart = -1;

    // The organ's voices are numbered, not called soprano/contralto/tenore/basso (4 Dec 2026, user: «abbiamo erroneamente
    // chiamato s c t b … in realtà sono solo parti dell'accompagnamento organo»): the singers' voices are the choir staves
    private static string PartName(int i) => i switch
    {
        0 => L.T("Voce 1 (mano destra, sopra)"),
        1 => L.T("Voce 2 (mano destra, sotto)"),
        2 => L.T("Voce 3 (mano sinistra, sopra)"),
        3 => L.T("Voce 4 (mano sinistra, sotto)"),
        _ => L.T("Pedale"),
    };

    private static string PartLabel(int i) => i == PartsEntry.Pedal ? L.T("F5 Ped.") : $"F{i + 1} · {i + 1}";

    private static string PartTip(int i) => L.F(
        "{0} (tasto F{1}; scrivendo a tempo o con la tastiera rapida anche il numero {1}). Scrivendo a tempo puoi accendere più parti: si scrivono insieme, i tasti premuti insieme vanno alle parti per altezza, ognuna col suo tempo",
        PartName(i), i + 1);

    /// <summary>The staff and voice of part <paramref name="i"/> in this score, null = not there (no pedal staff).</summary>
    private (int Staff, int Voice)? PartPlace(int i)
    {
        var (right, left, pedal, _) = Roles();
        if (i == PartsEntry.Pedal) return pedal >= 0 ? (pedal, 0) : null;
        if (right < 0 || left < 0) return (Math.Clamp(_ed.Cursor.Staff, 0, Math.Max(0, _ed.Score.Staves.Count - 1)), i);
        return i < 2 ? (right, i) : (left, i - 2);
    }

    private readonly global::Avalonia.Media.IBrush?[] _partBrushes = new global::Avalonia.Media.IBrush?[PartCount];

    /// <summary>The brush of the part that writes on this staff and voice (the same colours as the part buttons), null = none.</summary>
    private global::Avalonia.Media.IBrush? PartBrushOf(int staff, int voice)
    {
        for (int i = 0; i < PartCount; i++)
            if (PartPlace(i) is var (s, v) && s == staff && v == voice) return _partBrushes[i] ??= new global::Avalonia.Media.Immutable.ImmutableSolidColorBrush(global::Avalonia.Media.Color.Parse(PartColours[i]));
        return null;
    }

    private List<int> LitParts() => Enumerable.Range(0, PartCount).Where(i => _partsLit[i] && PartPlace(i) != null).ToList();

    /// <summary>Two or more parts written together.</summary>
    private bool PartsMode => _timedOn && _partsEntry != null && LitParts().Count >= 2;

    /// <summary>The staff the one part lit writes on, null = none or several.</summary>
    private int? SinglePartStaff() => _timedOn && LitParts() is [int only] && PartPlace(only) is var (staff, _) ? staff : null;

    /// <summary>Lit on the side bar: writing «a tempo» the parts lit, else the part where the cursor is.</summary>
    private bool PartShownLit(int i)
    {
        if (_timedOn) return _partsLit[i];
        var at = _ed.InputMode ? _ed.Cursor : _ed.Selected ?? _ed.Cursor;
        return PartPlace(i) is var (staff, voice) && staff == at.Staff && voice == _ed.Voice;
    }

    private void SetUpParts()
    {
        _partsEntry = new PartsEntry(_timed);
        _partsEntry.Written += (i, v) =>
        {
            if (PartPlace(i) is not var (staff, voice)) return;
            var at = _partPlace[i] ?? new EventRef(_ed.Cursor.Measure, staff, voice, _ed.Cursor.Tick);
            _partPlace[i] = _ed.EnterTimedAt(at, v);
            _lastPart = i;
        };
        _partsEntry.Dotted += (i, v) => { if (_ed.DotLastTimed(v)) _partPlace[i] = _ed.Cursor; };
    }

    /// <summary>A part touched (or its number key): lit/unlit writing «a tempo», else the cursor goes to it.</summary>
    private void TouchPart(int i)
    {
        if (PartPlace(i) is not var (staff, voice)) return;
        if (_timedOn)
        {
            FlushParts();
            _partsLit[i] = !_partsLit[i];
            ApplyParts();
        }
        else
        {
            _ed.SetVoice(voice);
            if (_ed.InputMode) _ed.SetCursorAt(_ed.Cursor.Measure, staff, _ed.Cursor.Tick);
        }
        UpdateChrome();
    }

    /// <summary>The parts lit take their places from the cursor: one part = the cursor goes to it, several = all start there.</summary>
    private void ApplyParts()
    {
        var lit = LitParts();
        if (lit is [int only] && PartPlace(only) is var (staff, voice))
        {
            _ed.SetVoice(voice);
            _ed.SetCursorAt(_ed.Cursor.Measure, staff, _ed.Cursor.Tick);
        }
        if (lit.Count >= 2)
        {
            _partsEntry?.Start(lit);
            PlaceParts();
        }
    }

    /// <summary>Every part lit starts at the cursor's bar and beat.</summary>
    private void PlaceParts()
    {
        var c = _ed.Cursor;
        for (int i = 0; i < PartCount; i++)
            _partPlace[i] = PartPlace(i) is var (staff, voice) ? new EventRef(c.Measure, staff, voice, c.Tick) : null;
    }

    /// <summary>The cursor moved by a touch or a button: the parts written together start again from it.</summary>
    private void CursorMovedByHand()
    {
        if (!PartsMode) return;
        FlushParts();
        PlaceParts();
    }

    /// <summary>Canc writing parts together: only the part written last goes back.</summary>
    private void PartDeletedBack()
    {
        if (PartsMode && _lastPart >= 0) _partPlace[_lastPart] = _ed.Cursor;
    }

    private void FlushParts()
    {
        if (PartsMode) _partsEntry!.Flush(_clock.Elapsed.TotalMilliseconds);
    }
}
