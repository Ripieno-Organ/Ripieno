using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Ripieno.ScoreWriter.Editing;

namespace Ripieno.Avalonia.ScoreWriter;

/// <summary>
/// The box that types the words straight on the score, under the note they are sung on (5 Dec 2026, user: «sarebbe meglio
/// poterlo inserire direttamente nella partitura perché almeno so dove si inserisce e so quando mettere le legature e lo
/// stacco sillabe»). MuseScore's Ctrl+L: space = word ended, «-» = the word goes on, «_» = the syllable is held on the next
/// note, Backspace on an empty box = back, up/down = stanza, Invio/Esc = done. The commands are the Editor's (tested there).
/// </summary>
internal sealed partial class ScoreWriterPage
{
    private readonly Canvas _overlay = new();
    private TextBox? _lyricBox;
    private (EventRef Note, int Verse)? _lyricBoxAt;   // where the box was last filled
    private bool _elisionTyped;   // Ctrl+Space just wrote «‿»: its own space input is swallowed
    private string? _carryText;   // the part after the caret of a split syllable, for the next note's box

    private enum SingAlong { Part, Organ, All }
    /// <summary>What sounds under «Canta con la musica», kept while the page is open.</summary>
    private SingAlong _singAlong = SingAlong.Part;

    /// <summary>The pages with a layer over them for the box (the box moves and scrolls with the sheet).</summary>
    private Control PagesWithOverlay() => new Grid { Children = { _view, _overlay } };

    /// <summary>What is typed in the words' box goes on its note before the score is saved or left (30 Dec 2026: the last syllable was lost).</summary>
    private void KeepTypedWords()
    {
        if (_lyricBox is { IsVisible: true } box && _lyricBoxAt == (_ed.LyricNote, _ed.LyricVerse)) _ed.WriteLyricHere(box.Text ?? "");
    }

    private void StartLyricBox()
    {
        if (!_ed.StartLyricEntry())
        {
            _status.Text = L.T("Non c'è una nota su cui scrivere le parole: scrivi prima la melodia");
            return;
        }
        // Refresh (called by the Editor) has placed the box
    }

    /// <summary>For the page shots: the box open on <paramref name="at"/>.</summary>
    internal void OpenWordsForShot(EventRef at)
    {
        _ed.Select(at, -1, false);
        _ed.StartLyricEntry();
    }

    private TextBox LyricBox()
    {
        if (_lyricBox != null) return _lyricBox;
        var box = new TextBox
        {
            Background = Brushes.Transparent, Foreground = Brushes.Black, BorderBrush = new SolidColorBrush(Color.FromRgb(0xF0, 0x8A, 0x00)),
            BorderThickness = new Thickness(2), Padding = new Thickness(2, 0), MinHeight = 0, MinWidth = 0,
            TextAlignment = TextAlignment.Center, HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center, AcceptsReturn = false,
            FontFamily = Ripieno.Player.Controls.RipienoFonts.Family(Ripieno.Player.Controls.RipienoFonts.Titles),
        };
        // The three keys that move on come as text (any keyboard layout): «_» is Shift + «-» on the Italian one
        box.AddHandler(InputElement.TextInputEvent, OnLyricText, RoutingStrategies.Tunnel);
        box.AddHandler(InputElement.KeyDownEvent, OnLyricKey, RoutingStrategies.Tunnel);
        // white paper and black ink also when touched or focused (the dark theme would paint the box black)
        foreach (var state in new[] { "", "PointerOver", "Focused", "Disabled" })
        {
            box.Resources["TextControlBackground" + state] = Brushes.Transparent;   // the hyphens beside it stay in sight
            box.Resources["TextControlForeground" + state] = Brushes.Black;
            box.Resources["TextControlBorderBrush" + state] = box.BorderBrush;
        }
        box.Resources["TextControlSelectionHighlightColor"] = new SolidColorBrush(Color.FromRgb(0xFF, 0xD5, 0x99));
        box.SelectionForegroundBrush = Brushes.Black;
        box.CaretBrush = Brushes.Black;
        // as wide as what is typed: the hyphens and words beside it stay in sight (user, 4 Dec 2026)
        box.TextChanged += (_, _) => FitLyricBox();
        _overlay.Children.Add(box);
        return _lyricBox = box;
    }

    private void OnLyricText(object? sender, TextInputEventArgs e)
    {
        // the space that comes with Ctrl+Space is the elision written by OnLyricKey, not «word ended»
        if (_elisionTyped && e.Text == " ") { _elisionTyped = false; e.Handled = true; return; }
        _elisionTyped = false;
        char how = e.Text switch { " " => ' ', "-" => '-', "_" => '_', _ => '\0' };
        if (how == '\0' || _lyricBox == null) return;
        e.Handled = true;
        string text = _lyricBox.Text ?? "";
        // The caret inside the syllable (user, 4 Dec 2026: «spera» to become «spe-ra»): what is before it stays on this
        // note, what is after it goes into the box on the next note, written there when that box is left
        int caret = _lyricBox.CaretIndex;
        bool split = how != '_' && _lyricBox.SelectionStart == _lyricBox.SelectionEnd && caret > 0 && caret < text.Length;
        _carryText = split ? text[caret..] : null;
        if (!_ed.CommitLyric(split ? text[..caret] : text, how)) _carryText = null;
    }

    private void OnLyricKey(object? sender, KeyEventArgs e)
    {
        if (_lyricBox == null) return;
        string text = _lyricBox.Text ?? "";
        switch (e.Key)
        {
            case Key.Back when text.Length == 0:
                _ed.LyricBack(); break;
            case Key.Up: _ed.WriteLyricHere(text); _ed.LyricVerseMove(-1); break;
            case Key.Down: _ed.WriteLyricHere(text); _ed.LyricVerseMove(1); break;
            case Key.Enter: _ed.FinishLyricEntry(text, emptyDeletes: true); break;
            case Key.Escape: _ed.FinishLyricEntry(text, emptyDeletes: false); break;
            // Ctrl+Tab / Ctrl+Shift+Tab: every syllable from here one note later / earlier (Editor.LyricShift.cs)
            case Key.Tab when e.KeyModifiers.HasFlag(KeyModifiers.Control):
                _ed.WriteLyricHere(text);
                bool slid = _ed.ShiftLyrics(e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? -1 : 1);
                _lyricBoxAt = null;   // same note, new syllable in it: the box is filled again
                PlaceLyricBox();
                if (!slid)
                    _status.Text = L.T("Non sposto: l'ultima sillaba non avrebbe più una nota. Aggiungi prima una nota o togli una sillaba.");
                break;
            // Ctrl+Space: two words on one note joined by the low curved tie «‿» (MuseScore's key; user, 4 Dec 2026)
            case Key.Space when e.KeyModifiers.HasFlag(KeyModifiers.Control):
                {
                    int at = Math.Clamp(_lyricBox.CaretIndex, 0, text.Length);
                    _lyricBox.Text = text[..at] + "‿" + text[at..];
                    _lyricBox.CaretIndex = at + 1;
                    _elisionTyped = true;   // for the space input that may follow; gone soon if none comes
                    DispatcherTimer.RunOnce(() => _elisionTyped = false, TimeSpan.FromMilliseconds(80));
                    break;
                }
            // Shift+Tab: back to the syllable before, what is typed here kept (user, 4 Dec 2026)
            case Key.Tab when e.KeyModifiers.HasFlag(KeyModifiers.Shift): _ed.WriteLyricHere(text); _ed.LyricBack(); break;
            case Key.Tab: _ed.LyricNext(text); break;   // moves on, the word left as it is
            default: return;
        }
        e.Handled = true;
    }

    /// <summary>After every drawing: the box under the note being typed, at its stanza's line, or hidden.</summary>
    private void PlaceLyricBox()
    {
        if (_ed.LyricNote is not EventRef r || _render?.LyricPlaces.FirstOrDefault(p => p.Ref == r) is not { } place)
        {
            if (_lyricBox is { IsVisible: true })
            {
                _lyricBox.IsVisible = false;
                _lyricBoxAt = null;
                _view.Focus();
            }
            return;
        }
        var box = LyricBox();
        double z = _view.Zoom, w = 4 * place.Line;
        var rect = _view.ToView(place.Page, new Rect(place.CenterX - w / 2, place.Top + _ed.LyricVerse * place.Line - 0.25 * place.Line, w, 1.5 * place.Line));
        box.FontSize = 12 * z;
        box.Height = rect.Height;
        _lyricBoxCenter = rect.Center.X;
        _lyricBoxMin = 1.1 * place.Line * z;
        Canvas.SetTop(box, rect.Y);
        _status.Text = LyricHint();
        // text and focus only when the box comes to another note or stanza: any other redraw leaves what is being typed
        if (box.IsVisible && _lyricBoxAt == (r, _ed.LyricVerse)) { FitLyricBox(); return; }
        _lyricBoxAt = (r, _ed.LyricVerse);
        box.Text = _ed.LyricBoxText;
        box.IsVisible = true;
        FitLyricBox();
        if (_carryText is { } carried)
        {
            // the rest of a split syllable: shown here, caret at its end, to type on or leave with space or Tab
            _carryText = null;
            box.Text = carried;
            FitLyricBox();
            Dispatcher.UIThread.Post(() => { box.Focus(); box.CaretIndex = carried.Length; box.ClearSelection(); }, DispatcherPriority.Input);
            return;
        }
        Dispatcher.UIThread.Post(() => { box.Focus(); box.SelectAll(); }, DispatcherPriority.Input);
    }

    private double _lyricBoxCenter, _lyricBoxMin;   // the note's centre and the narrowest box, in view pixels

    /// <summary>The box only as wide as its syllable (a little room to type), centred on the note.</summary>
    private void FitLyricBox()
    {
        if (_lyricBox is not { } box) return;
        var text = new FormattedText(string.IsNullOrEmpty(box.Text) ? "M" : box.Text, System.Globalization.CultureInfo.CurrentCulture,
            FlowDirection.LeftToRight, new Typeface(box.FontFamily), box.FontSize, Brushes.Black);
        double w = Math.Max(_lyricBoxMin, text.Width + box.FontSize * 0.4 + 10);
        box.Width = w;
        Canvas.SetLeft(box, _lyricBoxCenter - w / 2);
    }

    private string LyricHint() => L.F("Parole, strofa {0} · Spazio: parola finita · Tab / Maiusc+Tab: sillaba dopo / prima · Ctrl+Tab / Ctrl+Maiusc+Tab: tutto il testo da qui avanti / indietro di una nota · Ctrl+Spazio: ‿ due parole sulla stessa nota · -: la parola continua · _: sillaba tenuta sulla nota dopo · ↑↓: strofa · Invio/Esc: fine",
        _ed.LyricVerse + 1);

    /// <summary>
    /// A double click on the words under a note (user, 4 Dec 2026: «premo due volte con il mouse sul testo e posso editare
    /// il testo direttamente lì»): the box opens on that syllable of that stanza; under the last stanza it starts the next
    /// one. A double click on a note of a sung staff opens the box under it on stanza 1.
    /// </summary>
    private void OnPageDoubleClick(int page, Point pt)
    {
        if (_render is not { } r) return;
        var sc = _ed.Score;
        double sp = r.Sp;
        int Verses(int staff) => Math.Max(1, sc.Measures.SelectMany(m => m.Staves[staff].V1.Concat(m.Staves[staff].V2))
            .Select(e => e.Lyrics.Count).DefaultIfEmpty(0).Max());
        bool HasWords(int staff) => sc.Measures.Any(m => m.Staves[staff].V1.Any(e => e.Lyrics.Count > 0));
        var verses = new Dictionary<int, int>();
        (global::Ripieno.ScoreWriter.Engraving.LyricPlace Place, int Verse)? best = null;
        double bestScore = double.MaxValue;
        foreach (var p in r.LyricPlaces)
        {
            if (p.Page != page || p.Ref.Staff >= sc.Staves.Count) continue;
            if (!verses.TryGetValue(p.Ref.Staff, out int n)) verses[p.Ref.Staff] = n = Verses(p.Ref.Staff);
            double dx = Math.Abs(pt.X - p.CenterX);
            if (dx > 3 * sp || pt.Y < p.Top - 0.4 * p.Line || pt.Y > p.Top + (n + 0.6) * p.Line) continue;
            // words already there or a sung staff first: under an organ staff only when nothing else is near
            double score = dx + (HasWords(p.Ref.Staff) || sc.IsSung(p.Ref.Staff) ? 0 : 6 * sp);
            if (score < bestScore) { bestScore = score; best = (p, Math.Clamp((int)Math.Floor((pt.Y - p.Top) / p.Line), 0, Math.Min(n, Editor.MaxVerses - 1))); }
        }
        if (_ed.LyricNote != null) _ed.FinishLyricEntry(_lyricBox?.Text ?? "", emptyDeletes: false);
        if (best is var (place, verse))
        {
            _ed.Select(place.Ref, -1, false);
            _ed.StartLyricEntry(verse);
            return;
        }
        if (_ed.Selected is EventRef chosen && chosen.Staff < sc.Staves.Count && sc.IsSung(chosen.Staff) && _ed.SelectedEvent is { IsRest: false })
            _ed.StartLyricEntry(0);
    }
}
