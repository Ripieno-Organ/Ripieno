using Avalonia.Controls;
using Avalonia.Input;
using Ripieno.ScoreWriter.Model;

namespace Ripieno.Avalonia.ScoreWriter;

/// <summary>MuseScore's shortcuts on the computer keyboard (the same as Score Creator's).</summary>
internal sealed partial class ScoreWriterPage
{
    private static readonly Dictionary<Key, int> Steps = new()
    {
        [Key.C] = 0, [Key.D] = 1, [Key.E] = 2, [Key.F] = 3, [Key.G] = 4, [Key.A] = 5, [Key.B] = 6,
    };

    private static int? DurationKey(Key k) => k switch
    {
        Key.D2 or Key.NumPad2 => 5, Key.D3 or Key.NumPad3 => 4, Key.D4 or Key.NumPad4 => 3,
        Key.D5 or Key.NumPad5 => 2, Key.D6 or Key.NumPad6 => 1, Key.D7 or Key.NumPad7 => 0,
        _ => null,
    };

    private static int? PartKey(Key k) => k switch
    {
        Key.D1 or Key.NumPad1 => 0, Key.D2 or Key.NumPad2 => 1, Key.D3 or Key.NumPad3 => 2, Key.D4 or Key.NumPad4 => 3,
        Key.D5 or Key.NumPad5 => 4,
        _ => null,
    };

    private void OnKey(object? sender, KeyEventArgs e)
    {
        // A box over the page, a text field, a list: the keys are theirs
        if (e.Source == _lyricBox && _lyricBox != null && e.Key == Key.S && e.KeyModifiers == KeyModifiers.Control) { _ = Save(); e.Handled = true; return; }
        if (e.Source is TextBox or ComboBox || e.Source is Control c && !IsInside(c)) return;
        var key = e.Key;
        ShowRestsWhileHeld(e.KeyModifiers);
        if (_learning != Learning.None && key == Key.Escape) { _learning = Learning.None; e.Handled = true; UpdateChrome(); return; }
        // F1-F5 = the parts (user, 1 Dec 2026), with every way of writing; the keys stay on the sheet, the bar is not left
        if (e.KeyModifiers == KeyModifiers.None && key is >= Key.F1 and <= Key.F5) { TouchPart(key - Key.F1); e.Handled = true; return; }
        if (e.KeyModifiers == KeyModifiers.None && TimedComputerKey(key)) { e.Handled = true; return; }
        // The voices on 1-4 when the values do not come from the numbers (1 Dec 2026, user: «non con Control+Alt, ma
        // direttamente coi numeri, se non ci sono problemi»); writing the classic way 2-7 stay MuseScore's values
        if (e.KeyModifiers == KeyModifiers.None && Method != WriteMethod.Classic && PartKey(key) is int part) { TouchPart(part); e.Handled = true; return; }
        bool ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control), shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift), alt = e.KeyModifiers.HasFlag(KeyModifiers.Alt);
        e.Handled = true;
        // Voices as MuseScore: Ctrl+Alt+1..4
        if (ctrl && alt && key is >= Key.D1 and <= Key.D4) { _ed.SetVoice(key - Key.D1); return; }
        // The two modifiers of writing (user, 1 Dec 2026; Alt opens the menu bar, so it is not used):
        //   Ctrl  = rests:  Ctrl + a number = a rest of that value (a note chosen becomes a rest). Ctrl + a note letter
        //                   no longer writes a rest (user, 4 Dec 2026: rests come from the numbers), so Ctrl+C copies.
        //   Shift = chords: Shift + a number = the note on the orange mark joins the chord just written, Shift + a letter =
        //                   that note above it (MuseScore's chord key). Let go and numbers and letters write notes again.
        // tuplets as MuseScore's Ctrl+2…5 (with Shift: Ctrl + a number alone is a rest here)
        if (ctrl && shift && key is Key.D2 or Key.D3 or Key.D4 or Key.D5) { Tuplet(key - Key.D0); return; }
        if (ctrl && shift && key is Key.NumPad2 or Key.NumPad3 or Key.NumPad4 or Key.NumPad5) { Tuplet(key - Key.NumPad0); return; }
        // < and > (the key beside the left Shift on Italian keyboards): hairpins, as MuseScore; J = the other spelling
        if (!ctrl && !alt && key == Key.Oem102) { _ed.SetHairpin(shift ? WedgeType.Diminuendo : WedgeType.Crescendo); return; }
        if (!ctrl && !alt && !shift && key == Key.J) { _ed.Respell(); return; }
        if (ctrl && !alt && DurationKey(key) is int restValue) { _ed.EnterValue((DurationType)restValue, true); return; }
        if (shift && !ctrl && !alt && DurationKey(key) != null) { _ed.AddWritePitchToChord(); _chordMarkMoved = false; return; }
        if (shift && !ctrl && !alt && Steps.TryGetValue(key, out int chordStep)) { _ed.EnterStep(chordStep, true); return; }
        // Shift + Backspace: the note last added to the chord goes again (Ctrl+Z too)
        if (shift && !ctrl && !alt && key == Key.Back && _ed.RemoveLastChordNote()) { _chordMarkMoved = false; return; }
        // Shift + up/down: the mark on the chord moves (the chord's notes are not transposed)
        if (shift && !ctrl && !alt && key is Key.Up or Key.Down && _ed.MoveChordMark(key == Key.Up ? 1 : -1)) { _chordMarkMoved = true; return; }
        if (ctrl)
        {
            switch (key)
            {
                case Key.Z: _ed.Undo(); return;
                // Copy as MuseScore (Ctrl+C, user 4 Dec 2026; Ctrl+Ins removed, «non è pratico»)
                case Key.C: CopyChosen(); return;
                case Key.X: if (_ed.Cut()) _status.Text = L.T("Tagliato: scegli dove metterlo e premi Ctrl+V"); return;
                case Key.V: PasteHere(); return;
                case Key.Y: _ed.Redo(); return;
                case Key.N: _ = New(); return;
                case Key.O: _ = Open(); return;
                case Key.P: _ = ExportPdf(); return;
                case Key.S: _ = shift ? SaveAs() : Save(); return;
                case Key.T: _ = TextAbove(); return;
                case Key.D: _ = Dynamic(); return;
                case Key.G: _ = Graces(); return;
                case Key.L: if (shift) _ = Dictate(); else StartLyricBox(); return;
                case Key.B: _ed.AppendMeasures(1); return;
                case Key.Delete: _ed.DeleteMeasures(); return;
                case Key.OemPlus or Key.Add: Zoom(1.15); return;
                case Key.OemMinus or Key.Subtract: Zoom(1 / 1.15); return;
                case Key.Up when shift: _ed.MoveStaff(-1); return;
                case Key.Down when shift: _ed.MoveStaff(1); return;
                case Key.Up when _ed.WritePlace != null: _ed.MoveWritePitch(7); return;
                case Key.Down when _ed.WritePlace != null: _ed.MoveWritePitch(-7); return;
                case Key.Up: _ed.TransposeOctave(1); return;
                case Key.Down: _ed.TransposeOctave(-1); return;
                case Key.Left: _ed.Move(-1, true, shift); return;
                case Key.Right: _ed.Move(1, true, shift); return;
            }
            e.Handled = false;
            return;
        }
        if (Steps.TryGetValue(key, out int step) && !alt) { _ed.EnterStep(step, false); return; }
        // A value number alone writes a note of that value on the orange mark
        if (DurationKey(key) is int d && !alt) { _ed.EnterValue((DurationType)d, false); return; }
        switch (key)
        {
            case Key.N: _ed.ToggleInputMode(); return;
            case Key.R: if (!_ed.RepeatSelection()) _status.Text = L.T("Scegli prima le note o la battuta da ripetere"); return;
            case Key.I: _ = AddVoiceStaff(); return;   // MuseScore's «Strumenti»: the sung staves
            // Esc leaves note input, then the selection; with nothing left it goes on to the window (back to the organ)
            case Key.Escape when _ed.InputMode || _ed.Selected != null: _ed.ExitInput(); return;
            case Key.OemPeriod or Key.Decimal: _ed.DotKey(); return;
            case Key.D0 or Key.NumPad0: _ed.EnterRest(); return;
            case Key.T: TieKey(); return;
            case Key.S: if (shift) _ed.ToggleStaccato(); else _ed.ToggleSlur(); return;
            case Key.V: if (shift) _ed.ToggleAccent(); else _ed.ToggleInvisible(); return;
            case Key.Delete: _ed.ClearMeasure(); return;   // Canc: the bar I am in is emptied (a bar rest is left)
            case Key.Back: DeleteNote(); return;           // Backspace: the last note or rest (a bar chosen: its last one)
            case Key.Insert: _ed.InsertMeasure(); return;
            case Key.Space: TogglePlay(); return;
            // Before a note is written the arrows move the orange mark (the line or space of the next note), not a note
            // (with Shift held too: the mark then stands on the chord a note is added to)
            case Key.Up when !alt && _ed.WritePlace != null: _ed.MoveWritePitch(1); return;
            case Key.Down when !alt && _ed.WritePlace != null: _ed.MoveWritePitch(-1); return;
            case Key.Up when alt: _ed.TransposeDiatonic(1); return;
            case Key.Down when alt: _ed.TransposeDiatonic(-1); return;
            case Key.Up: _ed.TransposeSemitone(1); return;
            case Key.Down: _ed.TransposeSemitone(-1); return;
            case Key.Left: _ed.Move(-1, false, shift); return;
            case Key.Right: _ed.Move(1, false, shift); return;
            case Key.PageUp: _ed.MoveStaff(-1); return;
            case Key.PageDown: _ed.MoveStaff(1); return;
        }
        e.Handled = false;
    }

    private void CopyChosen()
    {
        _status.Text = _ed.Copy() ? L.T("Copiato: scegli la nota o la battuta dove metterlo e premi Incolla (Ctrl+V)")
            : L.T("Scegli prima le note o la battuta da copiare");
    }

    private void PasteHere()
    {
        if (!_ed.CanPaste) { _status.Text = L.T("Niente da incollare: copia prima delle note"); return; }
        if (!_ed.Paste()) _status.Text = L.T("Scegli la nota o la battuta dove incollare");
    }

    private bool IsInside(Control c)
    {
        for (Control? p = c; p != null; p = p.Parent as Control)
            if (ReferenceEquals(p, View)) return true;
        return false;
    }
}
