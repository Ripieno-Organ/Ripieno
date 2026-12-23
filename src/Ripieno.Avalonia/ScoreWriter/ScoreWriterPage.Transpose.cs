using Ripieno.ScoreWriter.Editing;
using Ripieno.ScoreWriter.Model;

namespace Ripieno.Avalonia.ScoreWriter;

/// <summary>«Trasporta tutta la partitura…» (5 Dec 2026, from MuseScore): higher or lower, the new key said in words.</summary>
internal sealed partial class ScoreWriterPage
{
    /// <summary>The choices from an octave lower to an octave higher, nearest first.</summary>
    private static readonly int[] TransposeSteps = [2, -2, 1, -1, 3, -3, 4, -4, 5, -5, 7, -7, 12, -12];

    private static string StepWords(int s) => Math.Abs(s) switch
    {
        1 => L.T("un semitono"), 2 => L.T("un tono"), 3 => L.T("una terza minore (3 semitoni)"),
        4 => L.T("una terza maggiore (4 semitoni)"), 5 => L.T("una quarta (5 semitoni)"), 7 => L.T("una quinta (7 semitoni)"),
        _ => L.T("un'ottava"),
    };

    private async Task TransposeAll()
    {
        int key = _ed.Score.KeyAt(0);
        var d = new ScoreForm(L.T("Trasporta tutta la partitura"));
        var items = TransposeSteps.Select(s => L.F(s > 0 ? "Più in alto di {0} → {1}" : "Più in basso di {0} → {1}",
            StepWords(s), Score.KeyName(Editor.KeyAfter(key, s)))).ToList();
        var pick = d.AddCombo(L.T("Di quanto"), items, 0);
        d.AddNote(L.F("Ora è in {0}. Tutte le note e le armature si spostano insieme; Ctrl+Z la riporta com'era.", Score.KeyName(key)));
        if (!await d.Ask(Owner)) return;
        _ed.TransposeScore(TransposeSteps[Math.Max(0, pick.SelectedIndex)]);
    }
}
