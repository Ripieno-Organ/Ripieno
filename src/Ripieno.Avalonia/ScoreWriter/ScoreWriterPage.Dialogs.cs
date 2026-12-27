using System.Globalization;
using Avalonia.Controls;
using Ripieno.Avalonia.Pages;
using Ripieno.Player;
using Ripieno.ScoreWriter.Editing;
using Ripieno.ScoreWriter.Model;

namespace Ripieno.Avalonia.ScoreWriter;

/// <summary>The boxes that ask something: text, dynamic, lyrics, graces, key, time, pickup, properties, shortcuts.</summary>
internal sealed partial class ScoreWriterPage
{
    private static readonly string CutTime = new TimeSig { Beats = 2, BeatType = 2, Symbol = TimeSymbol.Cut }.ToString();
    private static readonly string[] TimeChoices = ["4/4", "3/4", "2/4", "2/2", "3/2", "6/8", "9/8", "12/8", "3/8", "5/4", "C (4/4)", CutTime];

    private static TimeSig? ParseTime(string text)
    {
        text = text.Trim();
        if (text.StartsWith("C tagliato", StringComparison.OrdinalIgnoreCase) || text.Equals(CutTime, StringComparison.OrdinalIgnoreCase)) return new TimeSig { Beats = 2, BeatType = 2, Symbol = TimeSymbol.Cut };
        if (text.StartsWith('C')) return new TimeSig { Beats = 4, BeatType = 4, Symbol = TimeSymbol.Common };
        var parts = text.Split('/');
        if (parts.Length == 2 && int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int b)
            && int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int t)
            && b is > 0 and <= 32 && t is 1 or 2 or 4 or 8 or 16 or 32)
            return new TimeSig { Beats = b, BeatType = t };
        return null;
    }

    private static IEnumerable<string> KeyChoices() => Enumerable.Range(-7, 15).Select(Score.KeyName);

    private Task Hint() => TouchChoice.Tell(Owner, L.T("Niente di selezionato"), L.T("Seleziona prima una nota o una pausa (clic sulla partitura)."));

    private async Task TextAbove()
    {
        if (_ed.SelectedEvent is not MusicEvent ev) { await Hint(); return; }
        var d = new ScoreForm(L.T("Testo sopra il rigo"));
        var t = d.AddText(L.T("Testo"), ev.Text ?? "");
        d.AddNote(L.T("Per esempio la registrazione («Tutti», «Principale 8'») o un'indicazione («rit.», «a tempo»). Vuoto per togliere."));
        if (await d.Ask(Owner)) _ed.SetText(t.Text);
    }

    private async Task Dynamic()
    {
        if (_ed.SelectedEvent is not MusicEvent ev) { await Hint(); return; }
        var d = new ScoreForm(L.T("Dinamica"));
        var c = d.AddCombo(L.T("Dinamica"), ["", "ppp", "pp", "p", "mp", "mf", "f", "ff", "fff", "sf", "sfz", "fp", "cresc.", "dim."], -1, editable: true);
        c.Text = ev.Dynamic ?? "";
        if (await d.Ask(Owner)) _ed.SetDynamic(c.Text);
    }

    private static readonly (string Label, DurationType Type)[] GraceTypes =
        [("Crome", DurationType.Eighth), ("Semicrome", DurationType.Sixteenth), ("Biscrome", DurationType.ThirtySecond)];

    private async Task Graces()
    {
        if (_ed.SelectedEvent is not MusicEvent ev || ev.IsRest || _ed.Selected is not EventRef r) { await Hint(); return; }
        var first = ev.Graces.FirstOrDefault();
        string text = GraceText.Format(ev.Graces);
        int typeIndex = Math.Max(0, Array.FindIndex(GraceTypes, t => t.Type == (first?.Type ?? DurationType.Sixteenth)));
        bool slash = first?.Slash ?? false;
        while (true)
        {
            var d = new ScoreForm(L.T("Abbellimenti"));
            var t = d.AddText(L.T("Note"), text);
            var ty = d.AddCombo(L.T("Valore"), GraceTypes.Select(x => L.T(x.Label)), typeIndex);
            var sl = d.AddCheck(L.T("Acciaccatura (barrata)"), slash);
            d.AddNote(L.T("Esempi: «si do» · «fa#4 sol4» · «do+mi» (accordo). Senza ottava si prende la più vicina alla nota. Vuoto per togliere."));
            if (!await d.Ask(Owner)) return;
            (text, typeIndex, slash) = (t.Text ?? "", Math.Max(0, ty.SelectedIndex), sl.IsChecked == true);
            var graces = GraceText.Parse(text, ev.Notes.Max(n => n.Pitch.Diatonic), _ed.Score.KeyAt(r.Measure), GraceTypes[typeIndex].Type, slash, out var err);
            if (graces != null) { _ed.SetGraces(graces); return; }
            await TouchChoice.Tell(Owner, L.T("Abbellimenti"), err);
        }
    }

    private async Task Lyrics()
    {
        if (_ed.SelectedEvent is not MusicEvent ev || ev.IsRest) { await Hint(); return; }
        var d = new ScoreForm(L.T("Testo cantato"));
        var verse = d.AddCombo(L.T("Strofa"), ["1", "2", "3", "4"], 0);
        var text = d.AddMultiline(L.T("Testo"), _ed.LyricsTextFromSelection(0));
        verse.SelectionChanged += (_, _) => text.Text = _ed.LyricsTextFromSelection(Math.Max(0, verse.SelectedIndex));
        d.AddNote(L.T("Parte dalla nota selezionata e va avanti nota per nota (salta pause e note legate). Sillabe con il trattino: «A-ve Ma-ri-a». «_» = nota senza sillaba. Vuoto = cancella la strofa da qui in poi."));
        if (!await d.Ask(Owner)) return;
        _ed.SetLyricsFromSelection(Math.Max(0, verse.SelectedIndex), (text.Text ?? "").Replace("\r", " ").Replace("\n", " "));
    }

    /// <summary>Every word away, one stanza or all (a dictation gone wrong): Editor.ClearAllLyrics, Ctrl+Z gives them back.</summary>
    private async Task ClearWords()
    {
        int stanzas = _ed.StanzaCount();
        if (stanzas == 0) { await TouchChoice.Tell(Owner, L.T("Cancella tutte le parole"), L.T("Nel canto non ci sono parole.")); return; }
        var d = new ScoreForm(L.T("Cancella tutte le parole"));
        var choices = new List<string> { L.T("Tutte le strofe") };
        choices.AddRange(Enumerable.Range(1, stanzas).Select(n => L.F("Solo la strofa {0}", n)));
        var which = d.AddCombo(L.T("Cosa cancello"), choices, 0);
        d.AddNote(L.T("Le parole vanno via da tutto il canto, su ogni rigo; le note restano. Ctrl+Z le rimette."));
        if (!await d.Ask(Owner)) return;
        int i = Math.Max(0, which.SelectedIndex);
        int taken = _ed.ClearAllLyrics(i == 0 ? null : i - 1);
        _status.Text = L.F("Tolte {0} sillabe (Ctrl+Z le rimette)", taken);
    }

    private async Task KeySignature()
    {
        int m = _ed.SelectionMeasure;
        var d = new ScoreForm(L.T("Armatura di chiave"));
        var k = d.AddCombo(L.T("Tonalità"), KeyChoices(), _ed.Score.KeyAt(m) + 7);
        d.AddNote(L.F("Vale dalla battuta {0} in poi.", _ed.Score.MeasureNumber(m)));
        if (await d.Ask(Owner)) _ed.SetKey(Math.Max(0, k.SelectedIndex) - 7);
    }

    private async Task TimeSignature()
    {
        int m = _ed.SelectionMeasure;
        var d = new ScoreForm(L.T("Indicazione di tempo"));
        var cur = _ed.Score.TimeAt(m);
        var t = d.AddCombo(L.T("Metro"), TimeChoices, -1, editable: true);
        t.Text = cur.Symbol switch { TimeSymbol.Common => TimeChoices[10], TimeSymbol.Cut => TimeChoices[11], _ => $"{cur.Beats}/{cur.BeatType}" };
        d.AddNote(L.F("Vale dalla battuta {0} in poi. Le battute vengono adattate (accorciate o completate con pause).", _ed.Score.MeasureNumber(m)));
        if (!await d.Ask(Owner)) return;
        if (ParseTime(t.Text ?? "") is TimeSig ts) _ed.SetTime(ts);
        else await TouchChoice.Tell(Owner, L.T("Indicazione di tempo"), L.T("Formato non valido. Esempi: 3/4, 6/8, C."));
    }

    /// <summary>Length in ticks (480 = one quarter) written in quarters, e.g. "1 1/2 quarti".</summary>
    private static string QuarterLabel(int ticks)
    {
        int whole = ticks / 480, rest = ticks % 480;
        string frac = rest switch { 120 => "1/4", 240 => "1/2", 360 => "3/4", _ => "" };
        string num = whole == 0 ? frac : frac == "" ? $"{whole}" : $"{whole} {frac}";
        return ticks <= 480 ? $"{num} {L.T("quarto")}" : $"{num} {L.T("quarti")}";
    }

    private Task Pickup() => AskLength(0, L.T("Battuta in levare"), L.T("Nessuna (prima battuta completa)"), L.T("Durata della prima battuta (in quarti)"), _ed.SetPickup);

    /// <summary>«Durata della battuta…»: the chosen bar shorter than the metre without a new time signature (a hymn's last bar).</summary>
    private Task MeasureLength()
    {
        int m = _ed.ChosenMeasure;
        return AskLength(m, L.F("Durata della battuta {0}", _ed.Score.MeasureNumber(m)), L.T("Completa (come dice il tempo)"),
            L.T("Durata della battuta (in quarti): più corta senza scrivere un'altra indicazione di tempo, come l'ultima battuta di un canto"),
            _ed.SetMeasureLength);
    }

    private async Task AskLength(int m, string title, string full, string label, Action<int?> set)
    {
        // Every length from a 16th up to just under a full bar, in 16th steps (480 ticks = a quarter). A bar that carries a
        // metre of its own (a 2/4 written to shorten the last bar) is measured against the metre before it
        var sc = _ed.Score;
        int whole = (m > 0 && sc.Measures[m].Time != null ? sc.TimeAt(m - 1) : sc.TimeAt(m)).MeasureTicks;
        var list = new List<(string Label, int? Ticks)> { (full, null) };
        for (int t = 120; t < whole; t += 120) list.Add((QuarterLabel(t), t));
        var options = list.ToArray();
        int now = m > 0 && sc.Measures[m].Time != null ? sc.LengthOf(m) : sc.Measures[m].LengthOverride ?? whole;
        var d = new ScoreForm(title);
        int cur = Array.FindIndex(options, o => o.Ticks == now);
        var c = d.AddCombo(label, options.Select(o => o.Label), Math.Max(0, cur));
        if (await d.Ask(Owner)) set(options[Math.Max(0, c.SelectedIndex)].Ticks);
    }

    private async Task Properties()
    {
        var sc = _ed.Score;
        var d = new ScoreForm(L.T("Proprietà della partitura"));
        var title = d.AddText(L.T("Titolo"), sc.Title);
        var sub = d.AddText(L.T("Sottotitolo"), sc.Subtitle);
        var comp = d.AddText(L.T("Compositore / arrangiatore"), sc.Composer);
        var part = d.AddText(L.T("Nome strumento"), sc.PartName);
        var rights = d.AddText(L.T("Crediti (piè di pagina)"), sc.Rights);
        var notes = d.AddMultiline(L.T("Note / registrazione (sotto il titolo)"), sc.Notes);
        var tempo = d.AddText(L.T("Tempo (semiminime al minuto)"), sc.Tempo.ToString(CultureInfo.InvariantCulture));
        double[] scales = [1.2, 1.1, 1.0, 0.9, 0.85, 0.8, 0.75, 0.7];
        int si = Array.FindIndex(scales, x => Math.Abs(x - sc.StaffScale) < 0.01);
        var scale = d.AddCombo(L.T("Dimensione del rigo"), scales.Select(x => $"{x * 100:0}%"), si >= 0 ? si : 2);
        string[] clefNames = [L.T("Violino"), L.T("Basso"), L.T("Contralto"), L.T("Tenore"), L.T("Violino un'ottava sotto (tenore)")];
        var staffNames = new List<TextBox>();
        var staffClefs = new List<ComboBox>();
        for (int s = 0; s < sc.Staves.Count; s++)
        {
            staffNames.Add(d.AddText(L.F("Rigo {0}: nome", s + 1), sc.Staves[s].Name));
            staffClefs.Add(d.AddCombo(L.F("Rigo {0}: chiave", s + 1), clefNames, (int)sc.Staves[s].Clef));
        }
        d.AddNote(L.T("Cambiare la chiave non sposta le note: cambia solo come sono scritte sul rigo."));
        if (!await d.Ask(Owner)) return;
        _ed.Apply(s =>
        {
            s.Title = title.Text ?? ""; s.Subtitle = sub.Text ?? ""; s.Composer = comp.Text ?? ""; s.PartName = part.Text ?? "";
            s.Rights = rights.Text ?? ""; s.Notes = notes.Text ?? "";
            if (int.TryParse(tempo.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int bpm)) s.Tempo = Math.Clamp(bpm, 20, 300);
            s.StaffScale = scales[Math.Max(0, scale.SelectedIndex)];
            for (int i = 0; i < s.Staves.Count; i++)
            {
                s.Staves[i].Name = staffNames[i].Text ?? "";
                s.Staves[i].Clef = (ClefType)Math.Max(0, staffClefs[i].SelectedIndex);
            }
        });
    }

    private Task Help() => TouchChoice.Tell(Owner, L.T("Scorciatoie da tastiera (come MuseScore)"), L.T(
        "N inserimento note · 2 3 4 5 6 7 durata (biscroma … semibreve) · . punto · 0 pausa\n" +
        "C D E F G A B nota · 2…7 nota del valore sul pallino · Maiusc + numero = la nota del pallino nell'accordo · Maiusc + lettera = quella nota nell'accordo · Maiusc + frecce e lascia Maiusc = la nota del pallino nell'accordo · Maiusc + Backspace = toglie l'ultima nota aggiunta (al massimo 5 note, una decima) · Ctrl + numero = pausa ·T legatura di valore · S legatura di portamento\n" +
        "F1…F5 voce dell'organo (1 2 3 4 Ped.) · Ctrl+Alt+1…4 voce · frecce su/giù spostano il pallino (Ctrl di un'ottava); su una nota scelta: semitono (Ctrl ottava, Alt grado)\n" +
        "Frecce sinistra/destra nota (Ctrl battuta, Maiusc estende) · PagSu/PagGiù rigo · Backspace (←) toglie l'ultima nota o pausa · Canc svuota la battuta\n" +
        "Ctrl+T testo · Ctrl+D dinamica · Ctrl+L parole · Ctrl+G abbellimenti · Ins / Ctrl+B battute\n" +
        "Ctrl+C / Ctrl+X / Ctrl+V copia / taglia / incolla · R ripete la selezione · Ctrl+Z / Ctrl+Y annulla / ripeti · Spazio riproduci sull'organo · Ctrl+S salva · Ctrl+O apri · Ctrl+P stampa / PDF\n" +
        "Ctrl+Maiusc+2…5 duina, terzina, quartina, quintina · < forcella crescendo (Maiusc+< diminuendo) · J nota enarmonica (Do♯ ↔ Re♭) · Maiusc + tocco su un altro rigo = le battute di più righi insieme\n\n" +
        "Dall'organo: in inserimento note ogni tasto scrive una nota del valore scelto; i tasti premuti insieme fanno un accordo. " +
        "Ogni tastiera scrive sul suo rigo: la più alta sulla mano destra, le altre sulla mano sinistra, la pedaliera sul pedale.\n\n" +
        "Metodo a tempo e tastiera rapida: 1 2 3 4 voce. A tempo: 0 tenuto = pausa, 9 = gruppo di valori, ripremere subito il tasto = punto, " +
        "Backspace toglie l'ultima nota e il cursore torna al suo posto. Un tocco su un punto vuoto di una battuta la sceglie tutta.") + "\n\n" + L.T(
        "Parole sulla partitura (Ctrl+L o doppio clic su una sillaba): Spazio parola finita · Tab / Maiusc+Tab sillaba dopo / prima · Ctrl+Tab / Ctrl+Maiusc+Tab tutto il testo da qui avanti / indietro di una nota · " +
        "- la parola continua · _ sillaba tenuta sulla nota dopo · Ctrl+Spazio ‿ due parole sulla stessa nota · ↑↓ strofa · Invio/Esc fine"));
}
