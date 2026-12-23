using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Ripieno.Player;

namespace Ripieno.Avalonia.ScoreWriter;

/// <summary>
/// The bar on the left of the score, for the finger (1 Dec 2026, user: «facciamo una barra a sinistra della partitura, che
/// posso anche selezionare con il touch screen»; then «per le cose solo con i tasti, tipo cancella, la battuta, aggiungiamo
/// anche i bottoni sullo schermo»): the organ's voices (1-4 and the pedal: <see cref="ScoreWriterPage"/>.Parts),
/// the bar, what takes notes away, undo, the bars added, and the moves of the cursor that were only on the arrow keys.
/// The owner of these buttons; the keys call the same methods.
/// </summary>
internal sealed partial class ScoreWriterPage
{
    private readonly Button[] _partButtons = new Button[PartCount];

    private Control SideBar()
    {
        var stack = new StackPanel { Spacing = 4, Margin = new Thickness(6, 8) };
        stack.Children.Add(SideTitle(L.T("Voci dell'organo")));
        var parts = new UniformGrid { Columns = 2 };
        for (int i = 0; i < PartCount; i++)
        {
            int part = i;
            var b = SideButton(PartLabel(i), PartTip(i), () => TouchPart(part));
            b.Content = PartLabel(i);
            b.FontSize = 15;
            b.FontWeight = FontWeight.Bold;
            b.BorderBrush = Brush(PartColours[i]);
            b.BorderThickness = new Thickness(3);
            _partButtons[i] = b;
            parts.Children.Add(b);
        }
        stack.Children.Add(parts);
        stack.Children.Add(SideSeparator());
        stack.Children.Add(SideTitle(L.T("Modifica")));
        stack.Children.Add(Pairs(
            (L.T("Scegli battuta"), L.T("Sceglie tutta la battuta della nota scelta (o tocca un punto vuoto della battuta)"), ChooseBar),
            (L.T("Cancella nota"), L.T("Toglie la nota scelta, o l'ultima nota o pausa della battuta scelta (← Backspace); scrivendo a tempo il cursore torna al suo posto"), DeleteNote),
            (L.T("Svuota battuta"), L.T("Toglie tutte le note della battuta su questo rigo: resta la pausa (Canc)"), _ed.ClearMeasure),
            (L.T("Togli battuta"), L.T("Toglie la battuta da tutti i righi (Ctrl+Canc); Ctrl+Z la rimette"), _ed.DeleteMeasures),
            (L.T("Copia"), L.T("Copia le note scelte (Ctrl+C): poi scegli dove metterle e premi Incolla"), CopyChosen),
            (L.T("Incolla"), L.T("Scrive le note copiate dalla nota o battuta scelta in avanti (Ctrl+V); R ripete subito la selezione dopo sé stessa"), PasteHere),
            (L.T("↶ Annulla"), L.T("Annulla l'ultima modifica (Ctrl+Z)"), _ed.Undo),
            (L.T("↷ Ripeti"), L.T("Rifà quello che hai annullato (Ctrl+Y)"), _ed.Redo),
            (L.T("+ Battuta prima"), L.T("Inserisce una battuta vuota prima di quella scelta (Ins)"), _ed.InsertMeasure),
            (L.T("+ Battuta in fondo"), L.T("Aggiunge una battuta vuota alla fine (Ctrl+B)"), () => _ed.AppendMeasures(1))));
        stack.Children.Add(SideSeparator());
        stack.Children.Add(SideTitle(L.T("Sposta")));
        stack.Children.Add(Pairs(
            (L.T("◀ Nota"), L.T("Alla nota prima (freccia sinistra)"), () => MoveCursor(-1, false)),
            (L.T("Nota ▶"), L.T("Alla nota dopo (freccia destra)"), () => MoveCursor(1, false)),
            (L.T("◀ Battuta"), L.T("Alla battuta prima (Ctrl+freccia sinistra)"), () => MoveCursor(-1, true)),
            (L.T("Battuta ▶"), L.T("Alla battuta dopo (Ctrl+freccia destra)"), () => MoveCursor(1, true)),
            (L.T("▲ Rigo"), L.T("Al rigo sopra (PagSu)"), () => MoveStaff(-1)),
            (L.T("▼ Rigo"), L.T("Al rigo sotto (PagGiù)"), () => MoveStaff(1))));
        return new Border { Background = Look.Panel, BorderBrush = Look.Line, BorderThickness = new Thickness(1, 0, 0, 0), Child = stack, Width = 156 };
    }

    private void UpdateSideBar()
    {
        for (int i = 0; i < PartCount; i++)
        {
            bool on = PartShownLit(i), there = PartPlace(i) != null;
            _partButtons[i].IsEnabled = there;
            _partButtons[i].IsVisible = there;   // no pedal staff = no pedal among the parts
            // The part in use filled with its colour (the colour of its notes); the others framed in theirs, the text readable
            _partButtons[i].Background = on ? Brush(PartColours[i]) : Look.PanelHi;
            _partButtons[i].Foreground = on ? Brushes.White : Look.Ink;
        }
    }

    /// <summary>T: a tie of value; said plainly when the note after has not the same pitch (the tie would not show).</summary>
    private void TieKey()
    {
        _ed.ToggleTie();
        if (_ed.TieHasNoTarget())
            _status.Text = L.T("La legatura di valore unisce due note della stessa altezza: la nota dopo è diversa. Per note diverse usa la legatura di portamento (S)");
    }

    private void ChooseBar()
    {
        var r = _ed.Selected ?? _ed.Cursor;
        _ed.SelectMeasure(r.Measure, r.Staff);
    }

    /// <summary>Canc and «Cancella nota»: writing «a tempo» the cursor goes back to the place emptied.</summary>
    private void DeleteNote()
    {
        _ed.DeleteBack();   // writing (any method) the cursor goes back to the place emptied; outside note input = Delete
        if (_timedOn) PartDeletedBack();
    }

    private void MoveCursor(int dir, bool byMeasure)
    {
        _ed.Move(dir, byMeasure, false);
        CursorMovedByHand();
    }

    private void MoveStaff(int dir)
    {
        _ed.MoveStaff(dir);
        CursorMovedByHand();
    }

    private static Control SideSeparator() => new Border { Height = 1, Background = Look.Line, Margin = new Thickness(0, 6) };

    private static TextBlock SideTitle(string text) =>
        new() { Text = text, Foreground = Look.Muted, FontSize = 12, FontFamily = Look.Body, HorizontalAlignment = HorizontalAlignment.Center };

    /// <summary>Buttons two by two.</summary>
    private static Control Pairs(params (string Text, string Tip, Action Clicked)[] buttons)
    {
        var grid = new UniformGrid { Columns = 2 };
        foreach (var (text, tip, clicked) in buttons) grid.Children.Add(SideButton(text, tip, clicked));
        return grid;
    }

    private static Button SideButton(string text, string tip, Action clicked)
    {
        var b = new Button
        {
            Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, FontSize = 12 },
            Height = 38, Margin = new Thickness(2), HorizontalAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(3, 0),
            FontFamily = Look.Body, Foreground = Look.Ink, Background = Look.PanelHi, Focusable = false,
            HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
            CornerRadius = new CornerRadius(6),
        };
        b.Click += (_, _) => clicked();
        ToolTip.SetTip(b, tip);
        return b;
    }
}
