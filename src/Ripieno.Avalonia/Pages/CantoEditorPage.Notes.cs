using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Threading;
using Ripieno.Player;
using Ripieno.Player.Services;
using Ripieno.Player.Views;

namespace Ripieno.Avalonia.Pages;

/// <summary>
/// The note tools of the canto editor and the syllable boxes (WPF CantoEditor.Notes.cs and .Words.cs; 8-10 Nov 2026, the
/// user: «un editor proprio qua su canti, aggiungere note come in MuseScore»; «l'editor delle parole dobbiamo farlo
/// direttamente nella partitura»). With «Note» on they take the place of the rows of parts, order and sound. One thing is
/// chosen at a time: a note, or a stanza's syllable; a box emptied by mistake deletes nothing. What a touch or a key does
/// is <see cref="CantoEditing"/> (CantoEditing.Notes.cs and .Words.cs), the same as the WPF editor.
/// </summary>
internal sealed partial class CantoEditorPage
{
    private Control _noteBar = null!;
    private Control _wordsRow = null!;
    private Button[] _pickedButtons = [];
    private Button _undo = null!, _acceptBar = null!, _dotted = null!;
    private readonly List<(Button Button, int Ticks)> _lengths = [];
    private readonly TextBlock _noteHint = new() { FontSize = 14, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
    private readonly StackPanel _wordBoxes = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
    private int _boxesSlot = -1;       // the slot the boxes shown belong to: a box of another slot writes nothing
    private int _scrolledSlot = -1;    // the slot the score was last brought into sight for

    private Control NoteBar()
    {
        var bar = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        bar.Children.Add(Label(L.T("Nota scelta:")));
        _pickedButtons =
        [
            Tool(L.T("▲ Semitono"), L.T("La nota sale di un semitono (freccia su)"), () => _ed.MovePicked(1)),
            Tool(L.T("▼ Semitono"), L.T("La nota scende di un semitono (freccia giù)"), () => _ed.MovePicked(-1)),
            Tool(L.T("▲ Ottava"), L.T("La nota sale di un'ottava (Maiusc + freccia su)"), () => _ed.MovePicked(12)),
            Tool(L.T("▼ Ottava"), L.T("La nota scende di un'ottava (Maiusc + freccia giù)"), () => _ed.MovePicked(-12)),
            RestTool(),
        ];
        foreach (var b in _pickedButtons) bar.Children.Add(b);
        _undo = Tool(L.T("↶ Annulla"), L.T("Annulla l'ultima modifica, alle note o alle parole; premuto ancora annulla quelle prima, fino alla prima (Ctrl+Z)"), _ed.Undo);
        _undo.Margin = new Thickness(12, 0, 6, 0);
        // The turning arrow of «Annulla» (Segoe icons: Undo), as in every program (24 Nov 2026, the user)
        _undo.Content = Look.IconText("\uF19A", L.T("Annulla"));
        bar.Children.Add(_undo);
        _acceptBar = Tool(L.T("✓ Battuta giusta"), L.T("La battuta scelta è giusta come sulla pagina: il «?» sparisce"), _ed.AcceptChosenBars);
        bar.Children.Add(_acceptBar);
        var add = Label(L.T("Aggiungi:"));
        add.Margin = new Thickness(18, 0, 10, 0);
        bar.Children.Add(add);
        foreach (var (name, ticks) in CantoEditing.Lengths)
        {
            string shown = CantoEditing.LengthName(name);
            var b = Toggle(shown, L.F("Scegli la durata, poi tocca un punto del rigo: la nota nuova prende il posto di quello che c'era ({0})", shown.ToLowerInvariant()),
                () => ChooseLength(ticks));
            b.Content = WithSymbol(NoteSymbol(ticks), shown);
            _lengths.Add((b, ticks));
            bar.Children.Add(b);
        }
        _dotted = Toggle(L.T("Punto"), L.T("La nota nuova dura una volta e mezza (puntata)"), ToggleDot);
        _dotted.Content = WithSymbol("", L.T("Punto"));
        bar.Children.Add(_dotted);
        bar.Children.Add(_noteHint);
        _noteBar = new StackPanel { IsVisible = false, Children = { bar, WordsRow() } };
        return _noteBar;
    }

    private Button RestTool()
    {
        var b = Tool(L.T("Pausa"), L.T("Toglie il suono alla nota: la sua durata resta, la battuta torna (Canc). Senza nota scelta scrive una pausa al cursore."), _ed.RestPicked);
        b.Content = WithSymbol("", L.T("Pausa"));
        return b;
    }

    /// <summary>The note's own sign in Bravura (SMuFL: whole, half, quarter, eighth, sixteenth with the stem up), for the length buttons.</summary>
    private static string NoteSymbol(int ticks) => ticks switch
    {
        1920 => "", 960 => "", 480 => "", 240 => "", 120 => "", _ => "",
    };

    /// <summary>A button's content: the music sign, then the name (24 Nov 2026, the user: «mettici anche il simbolo della nota»).</summary>
    private static Control WithSymbol(string symbol, string text) => new StackPanel
    {
        Orientation = Orientation.Horizontal,
        Spacing = 6,
        Children =
        {
            new TextBlock { Text = symbol, FontFamily = new global::Avalonia.Media.FontFamily("avares://Ripieno/Fonts#Bravura"), FontSize = 22, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 0, 10) },
            new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center },
        },
    };

    private Control WordsRow()
    {
        var row = new DockPanel { Margin = new Thickness(0, 8, 0, 0), IsVisible = false };
        var label = Label(L.T("Parole su questa nota:"));
        DockPanel.SetDock(label, Dock.Left);
        row.Children.Add(label);
        var prev = Tool(L.T("◀ Sillaba"), L.T("La sillaba prima (la nota cantata prima)"), () => _ed.GoToSlot(_ed.Slot - 1));
        prev.MinWidth = 100;
        DockPanel.SetDock(prev, Dock.Left);
        row.Children.Add(prev);
        var next = Tool(L.T("Sillaba ▶"), L.T("La sillaba dopo (Invio scrive e va avanti)"), () => _ed.GoToSlot(_ed.Slot + 1));
        next.MinWidth = 100;
        DockPanel.SetDock(next, Dock.Right);
        row.Children.Add(next);
        // 24 Nov 2026, the user: «come si fa a fare quel simbolo di legatura della parola? non c'è un pulsante»: the
        // elision tie ‿ (two words on one note) is «_» in the box; the button puts it where the caret is
        var tie = Tool(L.T("‿ Unisci parole"), L.T("Due parole sulla stessa nota (pio‿a): mette il segno dove c'è il cursore nella casella. Si scrive anche con _"), InsertElision);
        tie.Focusable = false;
        tie.MinWidth = 150;
        DockPanel.SetDock(tie, Dock.Right);
        row.Children.Add(tie);
        row.Children.Add(_wordBoxes);
        _wordsRow = row;
        return row;
    }

    /// <summary>A note tool (WPF NoteButton): 44 high, 110 wide.</summary>
    private static Button Tool(string text, string tip, Action clicked)
    {
        var button = Plain(text, 44, clicked, tip);
        button.MinWidth = 110;
        button.Margin = new Thickness(0, 0, 6, 0);
        return button;
    }

    /// <summary>
    /// «Note» on or off: the tools appear, a touch on a note head picks it instead of a bar; while editing notes the rows of
    /// sections, order and sound give their place to them and come back when «Note» is off (WPF, 15 Nov 2026).
    /// </summary>
    private void SetNotes(bool on)
    {
        on &= !s_tiles;
        bool was = _notesOn;
        _notesOn = on;
        BarToggle.Set(_editNotes, on);
        _score.EditNotes = on;
        _noteBar.IsVisible = on;
        _markBar.IsVisible = _orderBar.IsVisible = _soundBar.IsVisible = !on;
        if (on != was) _ed.NotesShown(on, _score.SecondsInView);
        ShowAdding();
        QueueFit();
    }

    /// <summary>
    /// The keys while «Note» is on: arrows walk the notes (Ctrl = semitone, Ctrl+Shift = octave), Canc = rest, ⌫ = rest and
    /// back, 2-6 the lengths as in MuseScore (2 semiquaver … 6 semibreve), «.» the dot.
    /// </summary>
    private bool NotesKey(KeyEventArgs e)
    {
        bool ctrl = (e.KeyModifiers & KeyModifiers.Control) != 0, shift = (e.KeyModifiers & KeyModifiers.Shift) != 0;
        var action = e.Key switch
        {
            Key.Left => CantoEditing.NoteKeyAction.Previous,
            Key.Right => CantoEditing.NoteKeyAction.Next,
            Key.Up => ctrl ? (shift ? CantoEditing.NoteKeyAction.OctaveUp : CantoEditing.NoteKeyAction.SemitoneUp) : CantoEditing.NoteKeyAction.Above,
            Key.Down => ctrl ? (shift ? CantoEditing.NoteKeyAction.OctaveDown : CantoEditing.NoteKeyAction.SemitoneDown) : CantoEditing.NoteKeyAction.Below,
            Key.Delete => CantoEditing.NoteKeyAction.Rest,
            Key.Back => CantoEditing.NoteKeyAction.Back,
            _ => CantoEditing.NoteKeyAction.None,
        };
        if (action != CantoEditing.NoteKeyAction.None) return _ed.NoteKey(action);
        int ticks = e.Key switch
        {
            Key.D2 or Key.NumPad2 => 120, Key.D3 or Key.NumPad3 => 240, Key.D4 or Key.NumPad4 => 480,
            Key.D5 or Key.NumPad5 => 960, Key.D6 or Key.NumPad6 => 1920, _ => 0,
        };
        if (ticks > 0) { ChooseLength(ticks); return true; }
        if (e.Key is Key.OemPeriod or Key.Decimal) { ToggleDot(); return true; }
        return false;
    }

    private int _lengthTicks;
    private bool _dottedOn;

    /// <summary>The lengths are a group: choosing one lets go of the others, choosing it again goes back to picking notes.</summary>
    private void ChooseLength(int ticks)
    {
        // A note picked: the length is given to it at once (and stays chosen for the next keys)
        if (_ed.Picked != null && _lengthTicks != ticks)
        {
            _lengthTicks = ticks;
            ShowAdding();
            _ed.LengthOfPicked(ticks, _dottedOn);
            return;
        }
        _lengthTicks = _lengthTicks == ticks ? 0 : ticks;
        ShowAdding();
    }

    /// <summary>«Punto»: the next notes are dotted; a note picked with a length chosen gets the dot (or loses it) at once.</summary>
    private void ToggleDot()
    {
        _dottedOn = !_dottedOn;
        ShowAdding();
        if (_ed.Picked != null && _lengthTicks > 0) _ed.LengthOfPicked(_lengthTicks, _dottedOn);
    }

    private void ShowAdding()
    {
        foreach (var (button, ticks) in _lengths) BarToggle.Set(button, ticks == _lengthTicks);
        if (_dotted != null) BarToggle.Set(_dotted, _dottedOn);
        _ed.ChooseLength(_notesOn ? _lengthTicks : 0, _dottedOn);
        _score.AddNotes = _ed.AddLength > 0;
    }

    private void ShowPicked()
    {
        foreach (var b in _pickedButtons) b.IsEnabled = _ed.Picked != null;
        // «Pausa» also writes a rest at the cursor when no note is picked
        if (_pickedButtons.Length > 0) _pickedButtons[^1].IsEnabled = _ed.Picked != null || _ed.Cursor != null;
        _score.Pick(_ed.Picked?.Seconds, _ed.Picked?.Midi ?? 0);
        // MusicXML staves count from 1, the score's rows from 0
        _score.CursorAt(_ed.CursorSeconds, _ed.Cursor?.Part ?? 0, (_ed.Cursor?.Staff ?? 1) - 1);
        // The arrows walk past the edge of the view: the score follows the cursor
        if (_ed.CursorSeconds is { } at) _score.ShowSeconds(at);
    }

    private void ShowNotesState()
    {
        if (_undo == null) return;
        _undo.IsEnabled = _ed.CanUndo;
        _acceptBar.IsVisible = _ed.DoubtfulBars.Count > 0;
        _noteHint.Text = _ed.NoteHint;
    }

    /// <summary>A key played on the organ's keyboards while a note is picked puts the picked note on that pitch (15 Nov 2026). Arrives on the MIDI thread.</summary>
    private void OnKeyboardNote(MidiMessage m)
    {
        if (m.Kind != MidiKind.NoteOn) return;
        Dispatcher.UIThread.Post(() => { if (_notesOn) _ed.KeyboardNote(m.Data1); });   // the editor itself holds the keys while a question of its own is open
    }

    // ------------------------------------------------------------------ the syllable boxes

    /// <summary>The boxes of the slot shown: made again for another slot, else only their texts follow the file.</summary>
    private void ShowWords()
    {
        if (_ed.Slot < 0)
        {
            _boxesSlot = -1;
            _wordBoxes.Children.Clear();
            _score.PickWords(null);
            _wordsRow.IsVisible = false;
            return;
        }
        var boxes = _wordBoxes.Children.OfType<TextBox>().ToList();
        if (_ed.Slot != _boxesSlot || boxes.Count != _ed.Syllables.Count)
        {
            _boxesSlot = -1;   // before the boxes go: one that loses the keyboard now writes nothing
            _wordBoxes.Children.Clear();
            for (int s = 1; s <= _ed.Syllables.Count; s++)
            {
                _wordBoxes.Children.Add(new TextBlock { Text = $"{s}.", FontSize = 14, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 4, 0) });
                var box = new TextBox
                {
                    Text = _ed.Syllables[s - 1], Tag = s, FontSize = 18, MinWidth = 90, MinHeight = 40,
                    VerticalContentAlignment = VerticalAlignment.Center,
                };
                ToolTip.SetTip(box, L.F("Sillaba della strofa {0} su questa nota. «quan-» = la parola continua. Invio = scrivi e vai alla sillaba dopo; Invio sulla casella vuota toglie la sillaba.", s));
                box.KeyDown += (_, e) => WordKey(box, e);
                box.GotFocus += (_, _) => { if (Current(box) && _ed.ChosenStanza != (int)box.Tag!) _ed.ChooseWord((int)box.Tag!); };
                box.LostFocus += (_, _) => LeaveWord(box);
                _wordBoxes.Children.Add(box);
            }
            _boxesSlot = _ed.Slot;
            boxes = _wordBoxes.Children.OfType<TextBox>().ToList();
        }
        else
            for (int i = 0; i < boxes.Count; i++)
                if (!boxes[i].IsFocused) boxes[i].Text = _ed.Syllables[i];
        _wordsRow.IsVisible = true;
        if (_ed.ChosenStanza <= 0) { _score.PickWords(null); return; }
        _score.PickWords(_ed.SlotSeconds, _ed.ChosenStanza - 1);
        if (_scrolledSlot != _ed.Slot) { _scrolledSlot = _ed.Slot; _score.ShowSeconds(_ed.SlotSeconds); }
        var focus = boxes[_ed.ChosenStanza - 1];
        // The caret at the end and nothing selected: a key typed adds to the syllable instead of wiping it
        if (!focus.IsFocused) Dispatcher.UIThread.Post(() => { focus.Focus(); focus.CaretIndex = focus.Text?.Length ?? 0; focus.ClearSelection(); });
    }

    /// <summary>
    /// «‿ Unisci parole»: the elision tie at the caret of the syllable box being written (the box keeps the keyboard). 3 Dec 2026,
    /// user: it wrote «_», which stayed an underscore in the words; the tie itself had to be copied from elsewhere.
    /// </summary>
    private void InsertElision()
    {
        var box = _wordBoxes.Children.OfType<TextBox>().FirstOrDefault(b => b.IsFocused)
            ?? (_ed.ChosenStanza > 0 ? _wordBoxes.Children.OfType<TextBox>().ElementAtOrDefault(_ed.ChosenStanza - 1) : null);
        if (box == null) return;
        string text = box.Text ?? "";
        int at = Math.Clamp(box.CaretIndex, 0, text.Length);
        // Between two words the space goes: «pio a» -> «pio‿a»
        if (at > 0 && text[at - 1] == ' ') { text = text.Remove(at - 1, 1); at--; }
        box.Text = text.Insert(at, "‿");
        box.Focus();
        box.CaretIndex = at + 1;
    }

    private bool Current(TextBox box) => _boxesSlot >= 0 && _boxesSlot == _ed.Slot && box.Parent == _wordBoxes;

    private void WordKey(TextBox box, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) { e.Handled = true; if (Current(box)) _ed.EnterWord((int)box.Tag!, box.Text ?? ""); }
        else if (e.Key == Key.Escape && Current(box)) { box.Text = _ed.Written((int)box.Tag!); e.Handled = true; }
    }

    /// <summary>The box loses the keyboard: what was typed is written; an emptied box gets its syllable back.</summary>
    private void LeaveWord(TextBox box)
    {
        if (Current(box) && _ed.LeaveWord((int)box.Tag!, box.Text ?? "") is { } back) box.Text = back;
    }
}
