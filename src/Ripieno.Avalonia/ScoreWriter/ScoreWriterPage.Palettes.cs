using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Ripieno.Player;
using Ripieno.ScoreWriter.Model;

namespace Ripieno.Avalonia.ScoreWriter;

/// <summary>
/// The palettes on the left, as MuseScore's: open a group, click a cell, it goes on the selection (or from the selected
/// bar on). An organ's own group, «Registrazione», writes the usual registration words over the staff.
/// </summary>
internal sealed partial class ScoreWriterPage
{
    private Control Palettes()
    {
        var list = new StackPanel { Margin = new Thickness(6) };
        list.Children.Add(new TextBlock { Text = L.T("Tavolozze"), FontSize = 16, FontFamily = Look.Display, Foreground = Look.Ink, Margin = new Thickness(4, 2, 0, 8) });

        list.Children.Add(Palette(L.T("Chiavi"), true,
            Cell(char.ConvertFromUtf32(0x1D11E), L.T("Chiave di violino"), () => _ed.SetClef(ClefType.Treble), music: true),
            Cell(char.ConvertFromUtf32(0x1D122), L.T("Chiave di basso"), () => _ed.SetClef(ClefType.Bass), music: true),
            Cell(char.ConvertFromUtf32(0x1D120), L.T("Chiave di violino un'ottava sotto (tenore)"), () => _ed.SetClef(ClefType.Treble8vb), music: true)));

        var keys = Enumerable.Range(-7, 15).Select(f => Cell(KeyLabel(f), Score.KeyName(f), () => _ed.SetKey(f), small: true)).ToArray();
        list.Children.Add(Palette(L.T("Armature di chiave"), false, keys));

        list.Children.Add(Palette(L.T("Indicazioni di tempo"), false,
            TimeCells().Select(t => Cell(t.Label, L.F("Tempo {0}", t.Label), () => _ed.SetTime(t.Time), small: true)).ToArray()));

        list.Children.Add(Palette(L.T("Stanghette"), false,
            Cell("|", L.T("Stanghetta normale"), () => _ed.SetBarline(BarlineType.Normal)),
            Cell("‖", L.T("Doppia stanghetta (di nuovo per toglierla)"), () => _ed.SetBarline(BarlineType.Double)),
            Cell("‖♪", L.T("Doppia stanghetta all'inizio della battuta scelta: dove comincia la strofa o il ritornello, anche a inizio riga (di nuovo per toglierla)"), _ed.ToggleDoubleBefore),
            Cell("|▌", L.T("Stanghetta finale (di nuovo per toglierla)"), () => _ed.SetBarline(BarlineType.Final))));

        list.Children.Add(Palette(L.T("Ripetizioni e volte"), false,
            Cell("‖:", L.T("Inizio ritornello (di nuovo per toglierlo)"), _ed.ToggleRepeatStart),
            Cell(":‖", L.T("Fine ritornello (di nuovo per toglierlo)"), () => _ed.SetBarline(BarlineType.RepeatEnd)),
            Cell("1.", L.T("Prima volta"), () => _ed.SetEnding(1)),
            Cell("2.", L.T("Seconda volta"), () => _ed.SetEnding(2)),
            Cell("×", L.T("Togli la volta"), () => _ed.SetEnding(null)),
            Cell("D.C.", L.T("Da capo, alla fine della battuta (di nuovo per toglierlo)"), () => _ed.SetJump(JumpType.DaCapo)),
            Cell("D.S.", L.T("Dal segno, alla fine della battuta (di nuovo per toglierlo)"), () => _ed.SetJump(JumpType.DalSegno)),
            Cell("𝄋", L.T("Segno, dove torna il D.S. (di nuovo per toglierlo)"), _ed.ToggleSegno, music: true, size: 30),
            Cell("𝄌", L.T("Coda, dove salta «Al Coda» (di nuovo per toglierla)"), _ed.ToggleCoda, music: true, size: 44),
            Cell("Fine", L.T("Fine: dopo il D.C. o il D.S. il brano finisce qui"), _ed.ToggleFine),
            Cell("Al Coda", L.T("Al Coda: dopo il D.C. o il D.S. da qui si salta alla Coda"), _ed.ToggleToCoda)));

        list.Children.Add(Palette(L.T("Articolazioni"), false,
            Cell("•", L.T("Staccato"), _ed.ToggleStaccato, size: 22),
            Cell(">", L.T("Accento"), _ed.ToggleAccent, size: 24),
            Cell(char.ConvertFromUtf32(0x1D110), L.T("Corona"), _ed.ToggleFermata, music: true, size: 44),
            Cell(char.ConvertFromUtf32(0x1D112), L.T("Respiro dopo la nota (i cantori respirano, l'organo stacca un poco)"), _ed.ToggleBreath, music: true, size: 32)));

        list.Children.Add(Palette(L.T("Abbellimenti"), false,
            Cell("tr", L.T("Trillo"), _ed.ToggleTrill),
            Cell("♪♩", L.T("Appoggiature e acciaccature…"), () => _ = Graces())));

        list.Children.Add(Palette(L.T("Dinamiche"), false,
            new[] { "ppp", "pp", "p", "mp", "mf", "f", "ff", "fff", "sfz", "cresc.", "dim." }
                .Select(d => Cell(d, d, () => _ed.SetDynamic(d), small: true)).Append(Cell("×", L.T("Togli la dinamica"), () => _ed.SetDynamic(null))).ToArray()));

        // Hairpins, rit. and a tempo (4 Dec 2026): the organ follows rit. and a tempo when it plays
        list.Children.Add(Palette(L.T("Forcelle e tempo"), false,
            Cell("𝆒", L.T("Forcella crescendo sulle note scelte (di nuovo sulla prima nota per toglierla)"), () => _ed.SetHairpin(WedgeType.Crescendo), music: true, size: 30),
            Cell("𝆓", L.T("Forcella diminuendo sulle note scelte (di nuovo sulla prima nota per toglierla)"), () => _ed.SetHairpin(WedgeType.Diminuendo), music: true, size: 30),
            Cell("rit.", L.T("Rallentando da questa nota: l'organo rallenta piano piano"), () => _ed.SetText("rit."), small: true),
            Cell("a tempo", L.T("Torna alla velocità di prima"), () => _ed.SetText("a tempo"), small: true),
            Cell("♩=", L.T("Metronomo…"), () => _ = Metronome(), small: true)));

        list.Children.Add(Palette(L.T("Linee d'ottava"), false,
            Cell("8va", L.T("Ottava sopra: le note scelte si scrivono un'ottava più in basso di come suonano (di nuovo per toglierla)"), () => _ed.ToggleOttava(1), small: true),
            Cell("8vb", L.T("Ottava sotto: le note scelte si scrivono un'ottava più in alto di come suonano (di nuovo per toglierla)"), () => _ed.ToggleOttava(-1), small: true)));

        list.Children.Add(Palette(L.T("Gruppi irregolari"), false,
            Cell("²", L.T("Duina su un valore puntato (Ctrl+Maiusc+2)"), () => Tuplet(2)),
            Cell("³", L.T("Terzina (Ctrl+Maiusc+3)"), () => Tuplet(3)),
            Cell("⁴", L.T("Quartina su un valore puntato (Ctrl+Maiusc+4)"), () => Tuplet(4)),
            Cell("⁵", L.T("Quintina (Ctrl+Maiusc+5)"), () => Tuplet(5))));

        list.Children.Add(Palette(L.T("Lettere di chiamata"), false,
            Cell("[A]", L.T("La lettera che segue (A, B, C…) sopra la battuta scelta"), () => _ed.SetRehearsal(_ed.NextRehearsalLetter()), small: true),
            Cell("[Rit.]", L.T("«Rit.» sopra la battuta scelta"), () => _ed.SetRehearsal("Rit."), small: true),
            Cell("[Strofa]", L.T("«Strofa» sopra la battuta scelta"), () => _ed.SetRehearsal("Strofa"), small: true),
            Cell("…", L.T("Altro testo…"), () => _ = Rehearsal(), small: true),
            Cell("×", L.T("Togli la lettera di chiamata"), () => _ed.SetRehearsal(null), small: true)));

        // The organ's pedal: toe ∧ and heel ∪, over the staff for the right foot, under it for the left; then fingering
        list.Children.Add(Palette(L.T("Pedale e diteggiatura"), false,
            Cell("∧ˢ", L.T("Punta del piede destro (sopra il rigo)"), () => _ed.SetPedalMark(PedalMark.RightToe), small: true),
            Cell("∪ˢ", L.T("Tacco del piede destro (sopra il rigo)"), () => _ed.SetPedalMark(PedalMark.RightHeel), small: true),
            Cell("∧ᵢ", L.T("Punta del piede sinistro (sotto il rigo)"), () => _ed.SetPedalMark(PedalMark.LeftToe), small: true),
            Cell("∪ᵢ", L.T("Tacco del piede sinistro (sotto il rigo)"), () => _ed.SetPedalMark(PedalMark.LeftHeel), small: true),
            Cell("1", L.T("Dito 1 (pollice)"), () => _ed.SetFingering("1"), small: true),
            Cell("2", L.T("Dito 2"), () => _ed.SetFingering("2"), small: true),
            Cell("3", L.T("Dito 3"), () => _ed.SetFingering("3"), small: true),
            Cell("4", L.T("Dito 4"), () => _ed.SetFingering("4"), small: true),
            Cell("5", L.T("Dito 5"), () => _ed.SetFingering("5"), small: true),
            Cell("…", L.T("Diteggiatura di un accordo…"), () => _ = Fingering(), small: true),
            Cell("×", L.T("Togli la diteggiatura"), () => _ed.SetFingering(null), small: true)));

        // The organ's own: registration words over the staff (SetText)
        list.Children.Add(Palette(L.Pick("Registrazione", "Registration"), true,
            (L.IsEnglish ? new[] { "Principal 8'", "Octave 4'", "Ripieno", "Tutti", "Flute 8'", "Vox humana", "Tremulant", "Reeds", "Man. I", "Man. II", "Ped.", "No ped." }
                : new[] { "Principale 8'", "Ottava 4'", "Ripieno", "Tutti", "Flauto 8'", "Voce umana", "Tremolo", "Ance", "Man. I", "Man. II", "Ped.", "Senza ped." }.Select(L.T).ToArray())
                .Select(t => Cell(t, L.F("Scrive «{0}» sopra la nota selezionata", t), () => _ed.SetText(t), small: true))
                .Append(Cell("…", L.T("Altro testo…"), () => _ = TextAbove())).ToArray()));

        list.Children.Add(Palette(L.T("Interruzioni"), false,
            Cell("↵", L.T("A capo dopo questa battuta"), _ed.ToggleSystemBreak)));

        return new Border
        {
            Background = Look.Panel, BorderBrush = Look.Line, BorderThickness = new Thickness(0, 0, 1, 0),
            Child = new ScrollViewer { Content = list, HorizontalScrollBarVisibility = global::Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled },
        };
    }

    private static Control Palette(string title, bool open, params Button[] cells)
    {
        var wrap = new WrapPanel { Orientation = Orientation.Horizontal };
        foreach (var c in cells) wrap.Children.Add(c);
        return new Expander
        {
            Header = new TextBlock { Text = title, Foreground = Look.Ink, FontSize = 14 }, IsExpanded = open, Content = wrap,
            HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0, 0, 0, 4),
        };
    }

    private static Button Cell(string text, string tip, Action clicked, bool music = false, bool small = false, double size = 0)
    {
        var b = new Button
        {
            Content = text, MinWidth = small ? 0 : 52, Height = 44, Padding = new Thickness(8, 0), Margin = new Thickness(2),
            FontSize = size > 0 ? size : music ? 26 : small ? 13 : 18, FontFamily = music ? MusicGlyphs : Look.Body, Foreground = Look.Ink,
            Background = Look.PanelHi, BorderBrush = Look.Line, BorderThickness = new Thickness(1), Focusable = false,
            HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
        };
        b.Click += (_, _) => clicked();
        ToolTip.SetTip(b, tip);
        return b;
    }

    /// <summary>A key signature shown as its sharps or flats («3♯», «2♭», «—» for none).</summary>
    private static string KeyLabel(int fifths) => fifths switch
    {
        0 => "—",
        > 0 => $"{fifths}♯",
        _ => $"{-fifths}♭",
    };

    private static IEnumerable<(string Label, TimeSig Time)> TimeCells() =>
        new[] { "2/4", "3/4", "4/4", "2/2", "3/2", "3/8", "6/8", "9/8", "12/8", "5/4" }
            .Select(t => (t, ParseTime(t)!))
            .Append(("C", new TimeSig { Beats = 4, BeatType = 4, Symbol = TimeSymbol.Common }))
            .Append(("¢", new TimeSig { Beats = 2, BeatType = 2, Symbol = TimeSymbol.Cut }));
}
