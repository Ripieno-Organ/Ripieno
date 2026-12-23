using Avalonia.Controls;
using Ripieno.Avalonia.ScoreWriter;
using Ripieno.Player.Services;
using Ripieno.ScoreWriter.Editing;
using Ripieno.ScoreWriter.Model;

namespace Ripieno.Avalonia;

/// <summary>«Scrivi» in the page shots: a short organ piece written as the organist would (chords, a rest, a tie, words).</summary>
internal static partial class Shots
{
    private static (string Name, Func<Control> Make)[] ScoreWriterPages(OrganSession session) =>
    [
        ("scrivi", () =>
        {
            var page = new ScoreWriterPage(session);
            // RIPIENO_SCATTI_PARTITURA=<file.musicxml>: the editor drawn on a real score (a drawing checked on a real piece)
            page.Load(Environment.GetEnvironmentVariable("RIPIENO_SCATTI_PARTITURA") is { Length: > 0 } real && File.Exists(real)
                ? Ripieno.ScoreWriter.IO.MusicXmlReader.Load(real) : SampleScore());
            return new PageHost(page.View);
        }),
        ("scrivi - coro", () =>
        {
            // the choir on four staves over the organ (4 Dec 2026), a melody with words on the soprano
            var ed = new Editor(SampleScore());
            ed.AddSungStaves([Score.Soprano, Score.Alto, Score.Tenor, Score.Bass]);
            ed.Select(new EventRef(0, 0, 0, 0), -1, false);
            foreach (int step in new[] { 3, 4, 5, 4 }) ed.EnterStep(step, false);
            ed.ExitInput();
            ed.Select(new EventRef(0, 0, 0, 0), -1, false);
            ed.SetLyricsFromSelection(0, "San-to, San-to");
            var page = new ScoreWriterPage(session);
            page.Load(ed.Score);
            return new PageHost(page.View);
        }),
        ("scrivi - parole", () =>
        {
            // words typed on the score (5 Dec 2026): «Glo-ri-a» with a held «Glo» (melisma line), the box open on the next note
            var ed = new Editor(SampleScore());
            ed.AddSungStaves([Score.Voice]);
            ed.Select(new EventRef(0, 0, 0, 0), -1, false);
            foreach (int step in new[] { 3, 4, 5, 4, 3, 2, 3, 4, 5 }) ed.EnterStep(step, false);
            ed.ExitInput();
            ed.Select(new EventRef(0, 0, 0, 0), -1, false);
            ed.StartLyricEntry();
            ed.CommitLyric("Glo", '-');
            ed.CommitLyric("", '_');
            ed.CommitLyric("ri", '-');
            ed.CommitLyric("a", '_');
            ed.CommitLyric("in", ' ');
            ed.CommitLyric("ex", '-');
            var page = new ScoreWriterPage(session);
            page.Load(ed.Score);
            page.OpenWordsForShot(ed.LyricNote!.Value);
            return new PageHost(page.View);
        }),
        ("scrivi - segni", () =>
        {
            // the marks of 4 Dec 2026: hairpin, 8va, rehearsal letter, fingering, pedal marks, rit., a quintuplet; also printed
            var ed = new Editor(SampleScore());
            ed.Select(new EventRef(0, 0, 0, 0), -1, false);
            ed.Select(new EventRef(1, 0, 0, 0), -1, true);
            ed.SetHairpin(WedgeType.Crescendo);
            ed.Select(new EventRef(2, 0, 0, 0), -1, false);
            ed.Select(new EventRef(3, 0, 0, 0), -1, true);
            ed.ToggleOttava(1);
            ed.SelectMeasure(4, 0);
            ed.SetRehearsal("A");
            ed.Select(new EventRef(4, 0, 0, 0), -1, false);
            ed.SetFingering("1 3 5");
            ed.SetText("rit.");
            ed.Select(new EventRef(0, 2, 0, 0), -1, false);
            ed.SetPedalMark(PedalMark.LeftToe);
            ed.Select(new EventRef(1, 2, 0, 0), -1, false);
            ed.SetPedalMark(PedalMark.RightHeel);
            ed.Select(new EventRef(5, 1, 0, 0), -1, false);
            ed.MakeTuplet(5);
            ed.ExitInput();
            string folder = Path.Combine(Path.GetTempPath(), "ripieno-stampa");
            Directory.CreateDirectory(folder);
            var printed = global::Ripieno.ScoreWriter.Engraving.Engraver.Render(ed.Score, new global::Ripieno.ScoreWriter.Engraving.RenderOptions());
            ScoreWriterPage.WritePdf(printed, Path.Combine(folder, "partitura.pdf"));
            ScoreWriterPage.WriteWordsPdf("Prova", ["Santo, santo, santo il Signore Dio dell'universo.", "I cieli e la terra sono pieni della tua gloria."], Path.Combine(folder, "parole.pdf"));
            var page = new ScoreWriterPage(session);
            page.Load(ed.Score);
            return new PageHost(page.View);
        }),
        ("scrivi - a tempo", () =>
        {
            var page = new ScoreWriterPage(session);
            page.Load(SampleScore());
            page.ShowHeldForShot(1.4);
            return new PageHost(page.View);
        }),
    ];

    private static Score SampleScore()
    {
        var ed = new Editor(Score.Create(0, "Prova di scrittura", "Ripieno", -1, new TimeSig { Beats = 3, BeatType = 4 }, 8));
        // right hand: chords; left hand: a bass line; pedal: long notes
        int[][] right = [[65, 69, 72], [67, 70, 74], [65, 69, 72], [64, 67, 72], [65, 69, 72], [62, 65, 70], [64, 67, 72], [65, 69, 72]];
        foreach (var chord in right) ed.EnterTimed(new TimedValue(0, chord, DurationType.Half, 1));
        ed.Load(ed.Score, null);
        foreach (int bass in new[] { 53, 55, 53, 48, 53, 46, 48, 53 })
        {
            ed.EnterTimed(new TimedValue(1, [bass], DurationType.Half, 0));
            ed.EnterTimed(new TimedValue(1, [bass + 7], DurationType.Quarter, 0));
        }
        ed.Load(ed.Score, null);
        foreach (int pedal in new[] { 41, 43, 41, 36, 41, 34, 36, 41 }) ed.EnterTimed(new TimedValue(2, [pedal], DurationType.Half, 1));
        return ed.Score;
    }
}
