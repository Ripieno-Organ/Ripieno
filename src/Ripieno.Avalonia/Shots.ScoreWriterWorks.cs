using Avalonia.Controls;
using Avalonia.Input;
using Ripieno.Avalonia.ScoreWriter;
using Ripieno.Player.Services;
using Ripieno.ScoreWriter.Editing;
using Ripieno.ScoreWriter.IO;
using Ripieno.ScoreWriter.Model;
using Ripieno.ScoreWriter.Playback;

namespace Ripieno.Avalonia;

/// <summary>
/// The «Editor partiture» worked as the organist works it (4 Dec 2026, user: «puoi fare tu i test … con le cose che hai
/// aggiunto?»): in a window nobody sees, bars touched with Maiusc over three staves, Ctrl+C / Ctrl+V / Canc / Ctrl+Z
/// pressed, J, < and Ctrl+Maiusc+3 on notes, the menus read, then the PDF, the parts, the words and the MIDI written
/// into <c>RIPIENO_SCATTI_EDITOR</c> (or %TEMP%\ripieno-stampa) and read back.
/// </summary>
internal static partial class Shots
{
    private static int[] Midis(Score sc, int m, int s) =>
        Enumerable.Range(0, StaffMeasure.VoiceCount).SelectMany(v => sc.Measures[m].Staves[s].Voice(v))
            .SelectMany(e => e.IsRest ? [-e.Ticks] : e.Notes.Select(n => n.Pitch.Midi)).ToArray();

    private static void Say(string what, bool ok, string detail = "") =>
        Console.WriteLine($"editor partiture - {what}{(detail.Length > 0 ? ": " + detail : "")}: {(ok ? "ok" : "SBAGLIATO")}");

    /// <summary>Where the checks print their PDFs: a folder of this run, so two checks at once do not write over each other
    /// (28 Dec 2026: three languages checked together on Linux, all in the one /tmp/ripieno-stampa).</summary>
    private static string PrintFolder { get; } = Path.Combine(Path.GetTempPath(), "ripieno-stampa-" + Environment.ProcessId);

    private static async Task ScoreWriterWorks(OrganSession session)
    {
        string folder = Environment.GetEnvironmentVariable("RIPIENO_SCATTI_EDITOR") is { Length: > 0 } f ? f : PrintFolder;
        Directory.CreateDirectory(folder);
        var page = new ScoreWriterPage(session);
        var window = new Window
        {
            Width = 1600, Height = 1000, ShowInTaskbar = false, ShowActivated = false,
            WindowStartupLocation = WindowStartupLocation.Manual, Position = Away, Opacity = 0,   // never seen: the office PC is the user's desktop
            Content = new PageHost(page.View),
        };
        window.Show();
        page.Load(SampleScore());
        await Task.Delay(300);
        var ed = page.EditorForCheck;

        // 1. Maiusc + a touch on the pedal two bars on: the bars of the three staves together, copied, pasted, emptied, undone
        bool touched = page.TouchBarForCheck(0, 0, false) & page.TouchBarForCheck(1, 2, true);
        var block = ed.Block;
        Say("Maiusc + tocco su un altro rigo", touched && block == new Editor.StaffBlock(0, 1, 0, 2), block?.ToString() ?? "nessun blocco");
        var before = Enumerable.Range(0, 2).SelectMany(m => Enumerable.Range(0, 3).Select(s => Midis(ed.Score, m, s))).ToList();
        bool copied = page.KeyForCheck(Key.C, KeyModifiers.Control);
        page.TouchBarForCheck(4, 0, false);
        bool pasted = page.KeyForCheck(Key.V, KeyModifiers.Control);
        var after = Enumerable.Range(4, 2).SelectMany(m => Enumerable.Range(0, 3).Select(s => Midis(ed.Score, m, s))).ToList();
        Say("Ctrl+C e Ctrl+V di tre righi", copied && pasted && before.Zip(after).All(x => x.First.SequenceEqual(x.Second)),
            $"incollato in battuta 5 su {ed.Block?.Staves ?? 0} righi");
        page.KeyForCheck(Key.Delete);
        bool emptied = Enumerable.Range(4, 2).All(m => Enumerable.Range(0, 3).All(s => ed.Score.Measures[m].Staves[s].V1 is [{ IsMeasureRest: true }]));
        bool othersKept = Midis(ed.Score, 0, 2).SequenceEqual(before[2]);
        Say("Canc svuota il blocco", emptied && othersKept);
        page.KeyForCheck(Key.Z, KeyModifiers.Control);
        var undone = Enumerable.Range(4, 2).SelectMany(m => Enumerable.Range(0, 3).Select(s => Midis(ed.Score, m, s))).ToList();
        Say("Ctrl+Z rimette le note", before.Zip(undone).All(x => x.First.SequenceEqual(x.Second)));

        // 2. Keys on a chosen note: J, <, Ctrl+Maiusc+3
        ed.Select(new EventRef(1, 0, 0, 0), -1, false);
        var spelled = ed.Score.Measures[1].Staves[0].V1[0].Notes.Select(n => n.Pitch).ToList();
        page.KeyForCheck(Key.J);
        var respelled = ed.Score.Measures[1].Staves[0].V1[0].Notes.Select(n => n.Pitch).ToList();
        Say("J nota enarmonica", respelled.Select(p => p.Midi).SequenceEqual(spelled.Select(p => p.Midi)) && !respelled.SequenceEqual(spelled),
            string.Join(" ", respelled.Select(p => p.ItalianName())));
        ed.Select(new EventRef(2, 0, 0, 0), -1, false);
        page.KeyForCheck(Key.Oem102);
        Say("< forcella crescendo", ed.Score.Measures[2].Staves[0].V1[0].Wedge == WedgeType.Crescendo
            && ed.Score.Measures[2].Staves[0].V1.Concat(ed.Score.Measures[3].Staves[0].V1).Any(e => e.WedgeStop));
        page.KeyForCheck(Key.Oem102, KeyModifiers.Shift);
        Say("Maiusc+< forcella diminuendo", ed.Score.Measures[2].Staves[0].V1[0].Wedge == WedgeType.Diminuendo);
        ed.Select(new EventRef(3, 1, 0, 0), -1, false);   // the left hand's half note
        page.KeyForCheck(Key.D3, KeyModifiers.Control | KeyModifiers.Shift);
        var bar = ed.Score.Measures[3].Staves[1].V1;
        Say("Ctrl+Maiusc+3 terzina", bar.Count(e => e.Tuplet?.Actual == 3) == 3 && VoiceOps.Total(bar) == ed.Score.LengthOf(3));
        ed.Select(new EventRef(0, 0, 0, 0), -1, false);
        page.KeyForCheck(Key.D5, KeyModifiers.Control | KeyModifiers.Shift);   // refused: the chord is a dotted half
        bool refused = ed.Score.Measures[0].Staves[0].V1.All(e => e.Tuplet == null);
        page.KeyForCheck(Key.D4, KeyModifiers.Control | KeyModifiers.Shift);
        Say("Ctrl+Maiusc+5 rifiutata e Ctrl+Maiusc+4 quartina su una minima puntata", refused && ed.Score.Measures[0].Staves[0].V1.Count(e => e.Tuplet?.Actual == 4) == 4);

        // 3. The menus carry the new commands
        var entries = page.MenuEntriesForCheck().ToHashSet();
        string[] wanted = ["Stampa / PDF…", "Parte del canto e del coro in PDF…", "Parte dell'organo in PDF…", "Parole per il coro in PDF…",
            "Esporta in MIDI…", "Esporta il suono dell'organo…", "Forcella crescendo", "Ottava sopra (8va)", "Lettera di chiamata…",
            "Diteggiatura…", "Quintina", "Metronomo…"];
        var lacking = wanted.Select(L.T).Where(w => !entries.Contains(w)).ToList();
        Say("voci dei menu", lacking.Count == 0, lacking.Count == 0 ? $"{wanted.Length} trovate" : "mancano " + string.Join(", ", lacking));
        window.Close();

        // 4. PDF of the score, of each part, the words; a choir score with words and a rit. to have something in each
        var choir = new Editor(SampleScore());
        choir.AddSungStaves([Score.Voice]);
        choir.Select(new EventRef(0, 0, 0, 0), -1, false);
        foreach (int step in new[] { 3, 4, 5, 4, 3, 2, 3, 4 }) choir.EnterStep(step, false);
        choir.ExitInput();
        choir.Select(new EventRef(0, 0, 0, 0), -1, false);
        choir.SetLyricsFromSelection(0, "San-to, San-to il Si-gno-re");
        choir.SetLyricsFromSelection(1, "Pie-ni so-no i cie-li e");
        var sc = choir.Score;
        sc.Measures[5].Staves[1].V1[0].Text = "rit.";
        sc.Measures[2].Rehearsal = "Strofa";
        foreach (var (name, part) in new (string, Score)[]
        {
            ("partitura", sc),
            ("canto", ScoreExport.Part(sc, ScoreExport.StavesOf(sc, ScoreExport.PartKind.Voices))!),
            ("organo", ScoreExport.Part(sc, ScoreExport.StavesOf(sc, ScoreExport.PartKind.Organ))!),
        })
        {
            string pdf = Path.Combine(folder, name + ".pdf");
            ScoreWriterPage.WritePdf(global::Ripieno.ScoreWriter.Engraving.Engraver.Render(part, new global::Ripieno.ScoreWriter.Engraving.RenderOptions()), pdf);
            byte[] bytes = File.ReadAllBytes(pdf);
            int pages = System.Text.RegularExpressions.Regex.Matches(System.Text.Encoding.Latin1.GetString(bytes), @"/Type\s*/Page\b").Count;
            Say($"PDF {name}", bytes.Length > 10_000 && bytes.AsSpan(0, 4).SequenceEqual("%PDF"u8) && pages >= 1, $"{part.Staves.Count} righi, {pages} pagine, {bytes.Length / 1024} KB, {pdf}");
        }
        var stanzas = ScoreExport.Stanzas(sc);
        string words = Path.Combine(folder, "parole.pdf");
        ScoreWriterPage.WriteWordsPdf(sc.Title, stanzas, words);
        Say("parole per il coro", stanzas is ["Santo, Santo il Signore", "Pieni sono i cieli e"] && new FileInfo(words).Length > 1000,
            string.Join(" / ", stanzas));

        // 4b. The score of a «Registra» take (6 Dec 2026: no more Score Creator): its MusicXML printed by the editor, from the
        // background thread the take's files are made on
        var played = new List<Ripieno.Player.Engine.Recording.NoteEvent>();
        for (int i = 0; i < 16; i++)
        {
            played.Add(new(0, "Grand'Organo", 60 + i % 8, i * 0.75, i * 0.75 + 0.7));
            played.Add(new(1, "Pedale", 36 + i % 4, i * 0.75, i * 0.75 + 0.7));
        }
        string takeXml = Path.Combine(folder, "registrazione.musicxml"), takePdf = Path.Combine(folder, "registrazione.pdf");
        File.WriteAllText(takeXml, Ripieno.Player.Engine.Score.ScoreBuilder.ToMusicXml(played, ["Grand'Organo", "Pedale"],
            new Ripieno.Player.Engine.Score.ScoreOptions(Title: "Prova", PedalManual: 1)));
        File.Delete(takePdf);
        await Task.Run(() => ScoreWriterPage.WritePdfOf(takeXml, takePdf));
        byte[] takeBytes = File.ReadAllBytes(takePdf);
        Say("PDF della registrazione", takeBytes.Length > 10_000 && takeBytes.AsSpan(0, 4).SequenceEqual("%PDF"u8), $"{takeBytes.Length / 1024} KB, {takePdf}");

        // 5. The MIDI file, read back by a real MIDI reader (NAudio): a track per staff, every key, the rit. longer
        string mid = Path.Combine(folder, "partitura.mid");
        File.WriteAllBytes(mid, ScoreExport.Midi(sc));
        var file = new NAudio.Midi.MidiFile(mid, false);
        int ons = file.Events.SelectMany(t => t).Count(e => e is NAudio.Midi.NoteOnEvent { Velocity: > 0 });
        int expected = ScorePlayer.Timeline(sc, 0, out _).Count(k => k.On);
        long end = file.Events.SelectMany(t => t).Max(e => e.AbsoluteTime);
        var plain = sc.Clone();
        plain.Measures[5].Staves[1].V1[0].Text = null;
        long plainEnd = ScorePlayer.Timeline(plain, 0, out _).Max(k => k.Tick);
        bool organSound = file.Events.SelectMany(t => t).OfType<NAudio.Midi.PatchChangeEvent>().All(p => p.Patch == 19);
        Say("MIDI", file.Tracks == sc.Staves.Count + 1 && ons == expected && end > plainEnd && organSound,
            $"{file.Tracks} tracce, {ons} note, rit. {end - plainEnd} tick più lungo, {mid}");

        // 6. A double click on the words of stanza 2 under the third note: the box opens there, a new word typed and kept
        var wordsPage = new ScoreWriterPage(session);
        var wordsWindow = new Window
        {
            Width = 1600, Height = 1000, ShowInTaskbar = false, ShowActivated = false,
            WindowStartupLocation = WindowStartupLocation.Manual, Position = Away, Opacity = 0,
            Content = new PageHost(wordsPage.View),
        };
        wordsWindow.Show();
        wordsPage.Load(sc.Clone());
        await Task.Delay(300);
        var we = wordsPage.EditorForCheck;
        var third = new EventRef(0, 0, 0, 960);
        bool opened = wordsPage.DoubleClickWordsForCheck(third, 1);
        await Task.Delay(100);
        bool onIt = we.LyricNote == third && we.LyricVerse == 1;
        string shownText = wordsPage.WordsBoxForCheck?.Text ?? "";
        we.FinishLyricEntry("ver", emptyDeletes: false);
        string kept = we.Score.Measures[0].Staves[0].V1[2].LyricAt(1);
        Say("doppio clic sulle parole", opened && onIt && shownText == "so" && kept.StartsWith("ver"),
            $"riquadro su {we.LyricNote?.ToString() ?? "nota scritta"}, c'era «{shownText}», ora «{kept}»");
        wordsPage.DoubleClickWordsForCheck(new EventRef(0, 0, 0, 0), 2);   // under the last stanza: a third one starts
        await Task.Delay(100);
        Say("doppio clic sotto l'ultima strofa", we.LyricVerse == 2 && we.LyricNote == new EventRef(0, 0, 0, 0));
        wordsWindow.Close();
    }
}
