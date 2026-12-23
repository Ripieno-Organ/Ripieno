using System.Xml.Linq;
using Ripieno.Player.Engine.Midi;
using Ripieno.Player.Engine.Score;

namespace Ripieno.Player.Tests;

public class GabcScoreTests
{
    // The start of «Ubi caritas» (Cantus selecti 1957) as GregoBase gives it
    internal const string UbiCaritas = """
        name:Ubi caritas et amor;
        mode:6;
        %%
        (c4) U(f)bi(f) cá(gh)ri(hg)tas(h) et(ixi) a(hg)mor,(h_g) (,) De(f')us(f) i(f')bi(g) est.(g.) (::)
        <sp>V/</sp>. Con(f)gre(f)gá(gh)vit(hg) nos(h) in(ixi) u(hg)num(h_g) (,) Chri(f)sti(f') a(g)mor.(g.) (::)
        <i>Ant.</i>() U(f)bi(f) cá(gh)ri(hg)tas(h) (::)
        """;

    private static List<XElement> Notes(XDocument doc) => doc.Descendants("note").Where(n => n.Element("pitch") != null).ToList();

    private static string Name(XElement note)
    {
        var p = note.Element("pitch")!;
        string alter = p.Element("alter")?.Value switch { "-1" => "b", "1" => "#", _ => "" };
        return p.Element("step")!.Value + alter + p.Element("octave")!.Value;
    }

    [Fact]
    public void UbiCaritasReadsAsSixthModeWithItsWords()
    {
        var doc = GabcScore.ToMusicXml(UbiCaritas, "x");
        var notes = Notes(doc);
        // U-bi cá-ri-tas et a-mor: F F GA AG A Bb-B(flat held in the word) ...
        Assert.Equal(["F4", "F4", "G4", "A4", "A4", "G4", "A4", "Bb4", "A4", "G4", "A4", "G4"], notes.Take(12).Select(Name));
        Assert.Equal("Ubi caritas et amor", doc.Descendants("work-title").Single().Value);
        var words = doc.Descendants("lyric").Select(l => (l.Element("syllabic")!.Value, l.Element("text")!.Value)).Take(6).ToList();
        Assert.Equal([("begin", "U"), ("end", "bi"), ("begin", "cá"), ("middle", "ri"), ("end", "tas"), ("single", "et")], words);
        // The verse marker and the rubric are not words; the dotted note is a quarter
        Assert.DoesNotContain(doc.Descendants("text"), t => t.Value.Contains("V/") || t.Value.Contains("Ant"));
        Assert.Contains(notes, n => n.Element("type")!.Value == "quarter");
        // Bars make measures, «::» leaves a breath
        Assert.True(doc.Descendants("measure").Count() >= 5);
        Assert.Contains(doc.Descendants("note"), n => n.Element("rest") != null);
    }

    [Fact]
    public void TheScoreIsReadByRipienoWithItsWords()
    {
        string folder = Directory.CreateTempSubdirectory("gabc").FullName;
        try
        {
            string gabc = Path.Combine(folder, "ubi.gabc"), xml = Path.Combine(folder, "ubi.musicxml");
            File.WriteAllText(gabc, UbiCaritas);
            GabcScore.Convert(gabc, xml);
            var song = MusicXmlSong.LoadAny(xml);
            Assert.True(song.Events.Count(e => e.Kind == MidiSongEventKind.NoteOn && e.Data2 > 0) >= 30);
            Assert.Contains(song.Events, e => e.Kind == MidiSongEventKind.Lyric && e.Text!.Contains("cá"));
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public void FClefAndAccidentalEndAtTheWord()
    {
        // f3: F on the third line (h), so i is G; «ix» flat holds in the word only; moved up to the singing octave
        var doc = GabcScore.ToMusicXml("%%\n(f3) A(h)ve(ixi) Ma(i)ri(h)a(h) (::)", "x");
        Assert.Equal(["F4", "Gb4", "G4", "F4", "F4"], Notes(doc).Select(Name));
    }

    [Fact]
    public void TheEpisemaDoublesItsNoteAndTheNeumeIt()
    {
        // a(hg)mor,(h_g): the clivis with the episema lasts double, both notes; (hg) without it stays short
        var doc = GabcScore.ToMusicXml("%%\n(c4) a(hg)mor(h_g) (,) est(g.) (::) nos(g_/h) (::)", "x");
        Assert.Equal(["1", "1", "2", "2", "2", "2", "1"], Notes(doc).Select(n => n.Element("duration")!.Value));
    }
}

public class GabcAccompanimentTests
{
    private static int Midi(XElement note)
    {
        var p = note.Element("pitch")!;
        int step = "CDEFGAB".IndexOf(p.Element("step")!.Value[0]);
        return (int.Parse(p.Element("octave")!.Value) + 1) * 12 + new[] { 0, 2, 4, 5, 7, 9, 11 }[step] + int.Parse(p.Element("alter")?.Value ?? "0");
    }

    [Fact]
    public void UbiCaritasGetsModalChordsUnderTheMelody()
    {
        // The real file when it is on this PC (GregoBase, licence not checked: never in the repo), else the excerpt above
        string real = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", "va--ubi_caritas_et_amor--solesmes_1957.1.gabc");
        string gabc = File.Exists(real) ? File.ReadAllText(real) : GabcScoreTests.UbiCaritas;
        var doc = GabcScore.ToMusicXml(gabc, "x", accompany: true);
        string? dump = Environment.GetEnvironmentVariable("RIPIENO_GABC_DUMP");
        if (dump != null) doc.Save(dump);
        // The chant is a part of its own (drawn in square notation), the chords another on two staves
        var parts = doc.Descendants("part").ToList();
        Assert.Equal(2, parts.Count);
        Assert.Equal([GabcScore.ChantPartName, GabcScore.ChordsPartName], doc.Descendants("part-name").Select(p => p.Value));
        static List<XElement> Pitched(XElement part) => part.Descendants("note").Where(n => n.Element("pitch") != null).ToList();
        var melody = Pitched(parts[0]);
        var bass = Pitched(parts[1]).Where(n => n.Element("staff")?.Value == "2").ToList();
        var inner = Pitched(parts[1]).Where(n => n.Element("staff")?.Value == "1").ToList();
        Assert.NotEmpty(bass);
        Assert.NotEmpty(inner);
        // Mode 6: it starts and ends on F major (bass F)
        Assert.Equal(5, Midi(bass[0]) % 12);
        Assert.Equal(5, Midi(bass[^1]) % 12);
        // No inner voice above the melody's lowest note; the bass is the lowest
        Assert.True(inner.Max(Midi) < melody.Max(Midi));
        Assert.True(bass.Max(Midi) < inner.Min(Midi));
        // Few chords: far fewer bass attacks than melody notes (held chords, ties do not count)
        int attacks = bass.Count(n => n.Elements("tie").All(t => t.Attribute("type")!.Value != "stop"));
        Assert.InRange(attacks, 3, melody.Count / 3);
        // Measures still add up: every voice of the chords fills the chant's measure
        var chant = parts[0].Elements("measure").ToList();
        var chords = parts[1].Elements("measure").ToList();
        Assert.Equal(chant.Count, chords.Count);
        static int Sum(XElement measure, string voice) =>
            measure.Elements("note").Where(n => n.Element("voice")!.Value == voice && n.Element("chord") == null).Sum(n => int.Parse(n.Element("duration")!.Value));
        for (int m = 0; m < chant.Count; m++)
        {
            Assert.Equal(Sum(chant[m], "1"), Sum(chords[m], "1"));
            Assert.Equal(Sum(chant[m], "1"), Sum(chords[m], "2"));
        }
        // Ripieno reads it with the words
        string file = Path.Combine(Path.GetTempPath(), $"gabc-acc-{Guid.NewGuid():N}.musicxml");
        try
        {
            doc.Save(file);
            var song = Ripieno.Player.Engine.Midi.MusicXmlSong.LoadAny(file);
            Assert.Contains(song.Events, e => e.Kind == Ripieno.Player.Engine.Midi.MidiSongEventKind.Lyric);
        }
        finally { File.Delete(file); }
    }
}
