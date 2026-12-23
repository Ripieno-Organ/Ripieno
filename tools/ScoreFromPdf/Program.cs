using System.Text;
using Ripieno.Player.Engine.Midi;
using Ripieno.Player.Engine.Score.Pdf;
using Ripieno.Player.Engine.Score;
using Ripieno.Player.Engine.Score.Omr;

// ScoreFromPdf <file.pdf | folder> [--out folder] [--confronta reference.mxl]
//   Reads PDFs exported by MuseScore and writes .mxl beside them (or in --out), with a report of what to check.
//   --confronta compares the result with a MusicXML known to be right: notes per measure and words.
// ScoreFromPdf [--out folder] [--traccia] [--confronta reference.mxl] --lettore <page.png> [page2.png ...]
//   The pages of one piece read by Ripieno's own reader, cleaned, checked and given their words as the app does it.
Console.OutputEncoding = Encoding.UTF8;
string? outDir = null, reference = null;
var inputs = new List<string>();
for (int i = 0; i < args.Length; i++)
{
    if (args[i] == "--out" && i + 1 < args.Length) outDir = args[++i];
    else if (args[i] == "--confronta" && i + 1 < args.Length) reference = args[++i];
    else if (args[i] == "--descrivi" && i + 1 < args.Length) { Console.WriteLine(PdfScoreReader.Describe(args[++i])); return 0; }
    else if (args[i] == "--lettore" && i + 1 < args.Length) return Own(args.Skip(i + 1).TakeWhile(a => !a.StartsWith("--", StringComparison.Ordinal)).ToList(), outDir, reference);
    else inputs.Add(args[i]);
}
var files = inputs.SelectMany(p => Directory.Exists(p) ? Directory.EnumerateFiles(p, "*.pdf", SearchOption.AllDirectories) : [p]).ToList();
int failed = 0;
foreach (string pdf in files)
{
    PdfScore score;
    try { score = PdfScoreReader.Read(pdf); }
    catch (Exception ex) { Console.WriteLine($"✗ {Path.GetFileName(pdf)}: {ex.Message}"); failed++; continue; }
    if (!score.HasMusic)
    {
        Console.WriteLine($"– {Path.GetFileName(pdf)}: {string.Join(" ", score.Warnings)}");
        continue;
    }
    string target = Path.Combine(outDir ?? Path.GetDirectoryName(pdf)!, Path.GetFileNameWithoutExtension(pdf) + ".mxl");
    if (outDir != null) Directory.CreateDirectory(outDir);
    PdfScoreXml.Save(score, target);
    var song = MusicXmlSong.Load(target);
    var words = song.Events.Where(e => e.Kind == MidiSongEventKind.Lyric).GroupBy(e => e.Data1).OrderBy(g => g.Key)
        .Select(g => $"  strofa {g.Key}: {string.Concat(g.Select(e => e.Text)).Trim()}").ToList();
    Console.WriteLine($"✓ {Path.GetFileName(pdf)} → {Path.GetFileName(target)}: {score.MeasureLengths.Count} battute, {score.NoteCount} note, " +
                      $"parti {string.Join(", ", score.Parts.Select(p => $"{p.Name} ({p.Staves} righi)"))}, tempo {score.Tempo?.ToString() ?? "-"}");
    foreach (var w in words) Console.WriteLine(w);
    foreach (var w in score.Warnings) Console.WriteLine($"  ! {w}");
    if (reference != null) Compare(target, reference);
}
return failed;

static void Compare(string mine, string reference)
{
    var a = MusicXmlSong.LoadAny(mine);
    var b = MusicXmlSong.LoadAny(reference);
    Console.WriteLine($"  confronto con {Path.GetFileName(reference)}: battute {a.BarStarts.Count} / {b.BarStarts.Count}");
    static List<(int Bar, long Tick, int Pitch)> Notes(MidiSong s)
    {
        var bars = s.BarStarts.ToList();
        return s.Events.Where(e => e.Kind == MidiSongEventKind.NoteOn && e.Data2 > 0)
            .Select(e => { int bar = bars.FindLastIndex(t => t <= e.Tick); return (bar + 1, (e.Tick - bars[Math.Max(bar, 0)]) * 480 / s.Division, e.Data1); })
            .OrderBy(n => n.Item1).ThenBy(n => n.Item2).ThenBy(n => n.Item3).ToList();
    }
    var na = Notes(a);
    var nb = Notes(b);
    int bars = Math.Max(a.BarStarts.Count, b.BarStarts.Count), wrong = 0;
    for (int bar = 1; bar <= bars; bar++)
    {
        var x = na.Where(n => n.Bar == bar).Select(n => (n.Tick, n.Pitch)).ToList();
        var y = nb.Where(n => n.Bar == bar).Select(n => (n.Tick, n.Pitch)).ToList();
        var extra = x.Except(y).ToList();
        var missing = y.Except(x).ToList();
        if (extra.Count == 0 && missing.Count == 0) continue;
        wrong++;
        Console.WriteLine($"    battuta {bar}: in più {string.Join(" ", extra.Select(n => $"{n.Pitch}@{n.Tick}"))} | mancano {string.Join(" ", missing.Select(n => $"{n.Pitch}@{n.Tick}"))}");
    }
    string Words(MidiSong s) => string.Concat(s.Events.Where(e => e.Kind == MidiSongEventKind.Lyric).OrderBy(e => e.Data1).ThenBy(e => e.Tick).Select(e => e.Text)).Trim();
    bool sameWords = Words(a) == Words(b);
    Console.WriteLine($"  note: {(wrong == 0 ? "tutte uguali" : $"{wrong} battute diverse")}; parole: {(sameWords ? "uguali" : "diverse")}");
    if (!sameWords) { Console.WriteLine($"    pdf: {Words(a)}"); Console.WriteLine($"    rif: {Words(b)}"); }
}

// --lettore <image> [image...]: the pages of one piece read by Ripieno's own reader, then cleaned, checked and given
//   their words like the app does it (no Audiveris).
static int Own(IReadOnlyList<string> images, string? outDir, string? reference)
{
    string title = Path.GetFileNameWithoutExtension(images[0]);
    string work = Path.Combine(Path.GetTempPath(), "RipienoOmr", title + "-lettore");
    var reading = OwnReader.Read(images, work, title);
    Console.WriteLine($"lettore: {reading.Seconds:0.0} s, {reading.Bars} battute, {reading.OddBars} non tornano, {reading.Repairs} durate corrette");
    string target = Path.Combine(outDir ?? work, title + ".mxl");
    if (outDir != null) Directory.CreateDirectory(outDir);
    var report = OmrScoreCheck.CleanAndCheck(reading.MusicXmlPath, target);
    Console.WriteLine($"✓ {target}: {report.Summary()}");
    foreach (var r in report.Repairs) Console.WriteLine($"  ✓ {r}");
    foreach (var d in report.Doubts) Console.WriteLine($"  ? {d}");
    var clock = System.Diagnostics.Stopwatch.StartNew();
    if (Environment.GetCommandLineArgs().Contains("--traccia")) PageLyrics.Trace = Console.WriteLine;
    if (OwnReader.ReadWords(reading, target) is { } words)
    {
        Console.WriteLine($"  parole lette dalla pagina in {clock.Elapsed.TotalSeconds:0.0} s");
        foreach (var d in words.Doubts) Console.WriteLine($"  ? {d}");
    }
    else Console.WriteLine("  parole non lette: mancano i modelli Paddle (cartella OCR)");
    var now = StanzaWords.Read(StanzaWords.LoadMusic(target));
    for (int s = 0; s < now.Count; s++) Console.WriteLine($"  strofa {s + 1}: {now[s]}");
    if (reference != null) Compare(target, reference);
    return 0;
}
