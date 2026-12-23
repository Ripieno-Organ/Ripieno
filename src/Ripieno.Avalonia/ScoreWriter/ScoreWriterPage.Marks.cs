using System.Globalization;
using Ripieno.Avalonia.Pages;
using Ripieno.Player;
using Ripieno.ScoreWriter.Model;

namespace Ripieno.Avalonia.ScoreWriter;

/// <summary>The boxes of the marks taken from MuseScore on 4 Dec 2026: rehearsal mark, fingering, metronome, tuplets.</summary>
internal sealed partial class ScoreWriterPage
{
    private async Task Rehearsal()
    {
        int m = _ed.SelectionMeasure;
        var d = new ScoreForm(L.T("Lettera di chiamata"));
        var c = d.AddCombo(L.T("Testo"), [_ed.NextRehearsalLetter(), "Rit.", "Strofa", "Intro", "Coda", "Finale"], -1, editable: true);
        c.Text = _ed.Score.Measures[m].Rehearsal ?? _ed.NextRehearsalLetter();
        d.AddNote(L.F("Scritto in un riquadro sopra la battuta {0}: una lettera (A, B…) o il nome della parte. Vuoto per togliere.", _ed.Score.MeasureNumber(m)));
        if (await d.Ask(Owner)) _ed.SetRehearsal(c.Text);
    }

    private async Task Fingering()
    {
        if (_ed.SelectedEvent is not MusicEvent ev || ev.IsRest) { await Hint(); return; }
        var d = new ScoreForm(L.T("Diteggiatura"));
        var t = d.AddText(L.T("Dita"), ev.Fingering ?? "");
        d.AddNote(L.T("Un numero da 1 a 5 sopra la nota; per un accordo più numeri separati da spazi, dalla nota più bassa in su («1 3 5»). Vuoto per togliere."));
        if (await d.Ask(Owner)) _ed.SetFingering(t.Text);
    }

    private async Task Metronome()
    {
        var ts = _ed.Score.TimeAt(0);
        bool compound = ts.Symbol == TimeSymbol.Normal && ts.BeatType == 8 && ts.Beats % 3 == 0 && ts.Beats >= 6;
        int shown = (int)Math.Round(compound ? _ed.Score.Tempo / 1.5 : _ed.Score.Tempo);
        var d = new ScoreForm(L.T("Metronomo"));
        var t = d.AddText(compound ? L.T("Semiminime puntate al minuto") : L.T("Semiminime al minuto"), shown.ToString(CultureInfo.InvariantCulture));
        d.AddNote(L.T("È la velocità che l'organo suona e che si stampa sopra la prima battuta (♩ = …). Per rallentare in un punto scrivi «rit.» sopra la nota, per tornare a tempo «a tempo»."));
        if (!await d.Ask(Owner)) return;
        if (int.TryParse(t.Text?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int bpm) && bpm is >= 20 and <= 300)
            _ed.SetTempo((int)Math.Round(compound ? bpm * 1.5 : bpm));
        else await TouchChoice.Tell(Owner, L.T("Metronomo"), L.T("Scrivi un numero fra 20 e 300."));
    }

    /// <summary>A tuplet on the note chosen or at the cursor; when it cannot be made, says why.</summary>
    private void Tuplet(int actual)
    {
        if (_ed.MakeTuplet(actual)) return;
        _status.Text = actual is 2 or 4
            ? L.T("Duina e quartina si fanno su un valore puntato (per esempio la semiminima puntata del 6/8)")
            : L.T("Terzina e quintina si fanno su un valore senza punto: scegli una nota o una pausa");
    }
}
