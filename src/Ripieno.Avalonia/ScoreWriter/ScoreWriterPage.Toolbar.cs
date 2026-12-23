using Avalonia.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Ripieno.Player;
using Ripieno.ScoreWriter.Model;

namespace Ripieno.Avalonia.ScoreWriter;

/// <summary>The note input bar under the menus, in MuseScore 4's order: input, values, dot, rest, accidentals, ties; the way of writing; play on the right (the voices are on the side bar, ScoreWriterPage.Side).</summary>
internal sealed partial class ScoreWriterPage
{
    /// <summary>The music symbols on the buttons: Noto Music (Bravura's huge line height cuts them inside a button), inside Ripieno.</summary>
    private static readonly FontFamily MusicGlyphs = Ripieno.Player.Controls.RipienoFonts.Family(Ripieno.Player.Controls.RipienoFonts.Music);

    private Button? _inputButton, _dotButton, _playButton;
    private readonly Button[] _durationButtons = new Button[6];

    private Control Toolbar()
    {
        var row = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(8, 4) };
        _inputButton = Tool("✎", L.T("Inserimento note (N)"), _ed.ToggleInputMode, wide: true, key: "N");
        _inputButton.FontSize = 20;
        row.Children.Add(_inputButton);
        row.Children.Add(Separator());
        // From the shortest value to the whole note, as MuseScore; 2..7 on the keyboard
        (int Glyph, DurationType Type, string Tip, string Key)[] values =
        [
            (0x1D162, DurationType.ThirtySecond, L.T("Biscroma (2)"), "2"), (0x1D161, DurationType.Sixteenth, L.T("Semicroma (3)"), "3"),
            (0x1D160, DurationType.Eighth, L.T("Croma (4)"), "4"), (0x1D15F, DurationType.Quarter, L.T("Semiminima (5)"), "5"),
            (0x1D15E, DurationType.Half, L.T("Minima (6)"), "6"), (0x1D15D, DurationType.Whole, L.T("Semibreve (7)"), "7"),
        ];
        foreach (var (glyph, type, tip, vkey) in values)
        {
            var b = Tool(char.ConvertFromUtf32(glyph), tip, () => _ed.SetDuration(type), music: true, key: vkey);
            _durationButtons[(int)type] = b;
            row.Children.Add(b);
        }
        _dotButton = Tool("•", L.T("Punto (.)"), _ed.DotKey, key: ".");
        row.Children.Add(_dotButton);
        row.Children.Add(Tool(char.ConvertFromUtf32(0x1D13D), L.T("Pausa (0 · Ctrl + 2…7 = pausa di quel valore)"), _ed.EnterRest, music: true, key: "0"));
        row.Children.Add(Separator());
        (int Glyph, int Alter, string Tip)[] accidentals =
        [
            // No key of their own: a click changes the chosen notes (the arrows move the orange mark, or a chosen note by a semitone)
            (0x1D12B, -2, L.T("Doppio bemolle sulle note scelte")), (0x266D, -1, L.T("Bemolle sulle note scelte")), (0x266E, 0, L.T("Bequadro sulle note scelte")),
            (0x266F, 1, L.T("Diesis sulle note scelte")), (0x1D12A, 2, L.T("Doppio diesis sulle note scelte")),
        ];
        foreach (var (glyph, alter, tip) in accidentals)
            row.Children.Add(Tool(char.ConvertFromUtf32(glyph), tip, () => _ed.SetAccidental(alter), music: true));
        row.Children.Add(Separator());
        row.Children.Add(Tool("⁀", L.T("Legatura di valore (T): unisce due note della stessa altezza; per note diverse usa la legatura di portamento (S)"), TieKey, key: "T"));
        row.Children.Add(Tool("⌒", L.T("Legatura di portamento (S)"), _ed.ToggleSlur, key: "S"));
        row.Children.Add(Tool("³", L.T("Terzina (Ctrl+Maiusc+3)"), _ed.MakeTriplet, key: "Ctrl⇧3"));
        row.Children.Add(Tool("·", L.T("Staccato (Maiusc+S)"), _ed.ToggleStaccato, key: "⇧S"));
        row.Children.Add(Tool(">", L.T("Accento (Maiusc+V)"), _ed.ToggleAccent, key: "⇧V"));
        row.Children.Add(Separator());
        foreach (var t in TimedTools()) row.Children.Add(t);
        row.Children.Add(Tool("Aa", L.T("Parole sulla partitura: scrivi la sillaba sotto la nota, Spazio = parola finita, - = la parola continua, _ = la sillaba si tiene sulla nota dopo (Ctrl+L)"), StartLyricBox, wide: true, key: "Ctrl L"));
        row.Children.Add(Tool("🎤", L.T("Parole della strofa: dettale, cantale con la musica o incollale; Ripieno le divide in sillabe e le mette sulle note (Ctrl+Maiusc+L)"), () => _ = Dictate(), wide: true));
        row.Children.Add(Separator());
        _playButton = Tool("▶", L.T("Riproduci sull'organo dalla battuta selezionata (Spazio)"), TogglePlay, wide: true);
        row.Children.Add(_playButton);
        return new Border { Background = Look.Panel, BorderBrush = Look.Line, BorderThickness = new Thickness(0, 0, 0, 1), Child = new StackPanel { Children = { row, CommandStrip(), TimedRow() } } };
    }

    private void UpdateToolbar()
    {
        if (_inputButton == null) return;
        Lit(_inputButton, _ed.InputMode);
        for (int i = 0; i < _durationButtons.Length; i++) Lit(_durationButtons[i], (int)_ed.CurDur == i);
        Lit(_dotButton!, _ed.CurDots > 0);
        UpdateSideBar();
        UpdateTimedTools();
        UpdateCommandStrip();
        _playButton!.Content = _player.IsPlaying ? "■" : "▶";
    }

    private bool _restsShown;

    /// <summary>Shift held alone: the next number or letter joins the chord (user, 1 Dec 2026: show it while the key is held).</summary>
    private bool _chordHeld;

    /// <summary>The mark was moved with the arrows while Shift was held: letting Shift go adds that note to the chord.</summary>
    private bool _chordMarkMoved;

    /// <summary>While Ctrl is held the value buttons show rests (the keys write rests), while Shift is held the mark stands on the chord; let go, notes again.</summary>
    private void ShowRestsWhileHeld(KeyModifiers mods)
    {
        // Shift alone held = making a chord: the mark goes onto the chord, the bar below says what Shift + a key does
        bool chord = mods == KeyModifiers.Shift;
        if (chord != _chordHeld)
        {
            // Shift let go after moving the mark = the note is confirmed (user, 1 Dec 2026: «non so come confermarla»)
            if (!chord && _chordMarkMoved) _ed.AddWritePitchToChord();
            _chordHeld = chord; _chordMarkMoved = false;
            if (chord) _ed.StartChordMark();
            Refresh();
        }
        bool rests = mods.HasFlag(KeyModifiers.Control) && !mods.HasFlag(KeyModifiers.Alt);   // Ctrl = rests
        if (rests == _restsShown) return;
        _restsShown = rests;
        for (int i = 0; i < _durationButtons.Length; i++)
            if (_durationButtons[i]?.Content is StackPanel { Children: [TextBlock glyph, ..] })
                // Unicode musical symbols from the whole value down, consecutive: notes 1D15D.., rests 1D13B..
                glyph.Text = char.ConvertFromUtf32((rests ? 0x1D13B : 0x1D15D) + i);
    }

    private static IBrush Brush(string colour) => Look.Brush(colour);

    /// <summary>A square tool button of the bar; <paramref name="music"/> = drawn in the music font.</summary>
    private static Button Tool(string text, string tip, Action clicked, bool music = false, bool wide = false, string? key = null)
    {
        var b = new Button
        {
            Content = text, MinWidth = wide ? 44 : 34, Height = key == null ? 34 : 46, Padding = new Thickness(6, 0),
            FontSize = music ? 22 : 16, FontFamily = music ? MusicGlyphs : Look.Body, Foreground = Look.Ink,
            Background = Brushes.Transparent, BorderThickness = new Thickness(0), Focusable = false,
            HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
            Margin = new Thickness(1, 0), VerticalAlignment = VerticalAlignment.Center,
        };
        // The key that writes the same thing, small under the symbol (the content is the symbol, set again by the callers that change it)
        if (key != null)
            b.Content = new StackPanel
            {
                Spacing = 0, HorizontalAlignment = HorizontalAlignment.Center,
                Children =
                {
                    // Noto Music's line is 1.79 em tall (ascent 1.389, descent 0.398) with the symbol in its middle:
                    // without trimming, symbol + key are taller than the button and the key is cut off (user, 19 Dec 2026)
                    new TextBlock
                    {
                        Text = text, FontSize = b.FontSize, FontFamily = b.FontFamily, Foreground = Look.Ink, HorizontalAlignment = HorizontalAlignment.Center,
                        Margin = music ? new Thickness(0, -b.FontSize * 0.45, 0, -b.FontSize * 0.3) : default,
                    },
                    new TextBlock { Text = key, FontSize = 11, FontFamily = Look.Body, Foreground = Look.Brass, HorizontalAlignment = HorizontalAlignment.Center },
                },
            };
        b.Click += (_, _) => clicked();
        ToolTip.SetTip(b, tip);
        return b;
    }

    private static void Lit(Button b, bool on)
    {
        b.Background = on ? Look.Brass : Brushes.Transparent;
        // The small key under the symbol: brass on the dark bar, dark on the brass of a lit button (else it vanishes)
        if (b.Content is StackPanel { Children: [TextBlock, TextBlock keyText] })
            keyText.Foreground = on ? Look.Ground : Look.Brass;
    }

    private static Control Separator() => new Border { Width = 1, Height = 24, Background = Look.Line, Margin = new Thickness(6, 5), VerticalAlignment = VerticalAlignment.Center };
}
