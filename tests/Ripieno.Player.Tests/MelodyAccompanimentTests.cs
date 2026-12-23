using System.Globalization;
using System.Text;
using Ripieno.Player.Engine.Midi;
using Ripieno.Player.Engine.Score;
using Xunit.Abstractions;

namespace Ripieno.Player.Tests;

/// <summary>The accompaniment Ripieno writes under a bare melody (17 Nov 2026): key, cadences, voice leading, the score it leaves.</summary>
public sealed class MelodyAccompanimentTests(ITestOutputHelper output)
{
    private static readonly string[] Letters = ["C", "C", "D", "D", "E", "F", "F", "G", "G", "A", "A", "B"];
    private static readonly int[] Sharp = [0, 1, 0, 1, 0, 0, 1, 0, 1, 0, 1, 0];

    /// <summary>A one-voice score: notes as (MIDI pitch or 0 for a rest, eighths), bars cut by the time signature after a pickup.</summary>
    internal static byte[] Melody(int fifths, int beats, int beatType, int pickupEighths, params (int Midi, int Eighths)[] notes)
    {
        int bar = beats * 8 / beatType;
        var xml = new StringBuilder("<?xml version=\"1.0\" encoding=\"UTF-8\"?><score-partwise version=\"3.1\"><part-list><score-part id=\"P1\"><part-name>Voce</part-name></score-part></part-list><part id=\"P1\">");
        int number = 1, room = pickupEighths > 0 ? pickupEighths : bar;
        xml.Append(CultureInfo.InvariantCulture, $"<measure number=\"1\"><attributes><divisions>2</divisions><key><fifths>{fifths}</fifths></key><time><beats>{beats}</beats><beat-type>{beatType}</beat-type></time><clef><sign>G</sign><line>2</line></clef></attributes>");
        foreach (var (midi, eighths) in notes)
        {
            if (room == 0)
            {
                xml.Append(CultureInfo.InvariantCulture, $"</measure><measure number=\"{++number}\">");
                room = bar;
            }
            string type = eighths switch { 1 => "eighth", 2 => "quarter", 3 => "quarter", 4 => "half", 6 => "half", _ => "whole" };
            string pitch = midi == 0 ? "<rest/>" : $"<pitch><step>{Letters[midi % 12]}</step>{(Sharp[midi % 12] == 1 ? "<alter>1</alter>" : "")}<octave>{midi / 12 - 1}</octave></pitch>";
            xml.Append(CultureInfo.InvariantCulture, $"<note>{pitch}<duration>{eighths}</duration><voice>1</voice><type>{type}</type>{(eighths is 3 or 6 ? "<dot/>" : "")}</note>");
            room -= eighths;
        }
        xml.Append("</measure></part></score-partwise>");
        return Encoding.UTF8.GetBytes(xml.ToString());
    }

    // «Old Hundredth» in G: four phrases of eight notes, each begun on an upbeat
    internal static byte[] OldHundredth() => Melody(1, 4, 4, 2,
        (67, 2), (67, 2), (66, 2), (64, 2), (62, 2), (67, 2), (69, 2), (71, 4),
        (71, 2), (71, 2), (71, 2), (69, 2), (67, 2), (72, 2), (71, 2), (69, 4),
        (67, 2), (69, 2), (71, 2), (69, 2), (67, 2), (64, 2), (66, 2), (67, 4),
        (74, 2), (71, 2), (67, 2), (69, 2), (72, 2), (71, 2), (69, 2), (67, 6));

    // «God rest you merry» in E minor (its first half): no D sharp sung, the tune falls on E
    private static byte[] GodRest() => Melody(1, 4, 4, 2,
        (64, 2), (64, 2), (71, 2), (71, 2), (69, 2), (67, 2), (66, 2), (64, 2), (62, 2),
        (64, 2), (66, 2), (67, 2), (69, 2), (71, 6),
        (64, 2), (64, 2), (71, 2), (71, 2), (69, 2), (67, 2), (66, 2), (64, 2), (62, 2),
        (64, 2), (66, 2), (67, 2), (69, 2), (71, 6),
        (71, 2), (72, 2), (69, 2), (71, 2), (72, 2), (74, 2), (76, 2), (71, 2), (69, 2), (67, 2), (64, 2), (66, 2), (67, 2), (69, 4),
        (67, 2), (69, 2), (71, 4), (72, 2), (71, 2), (71, 2), (69, 2), (67, 2), (66, 2), (64, 6));

    private void Print(byte[] music)
    {
        var (key, chords) = MelodyAccompaniment.Describe(music);
        output.WriteLine(key + ": " + string.Join(" ", chords));
    }

    [Fact]
    public void A_major_hymn_gets_its_key_and_closes_dominant_to_tonic()
    {
        var music = OldHundredth();
        Print(music);
        var (key, chords) = MelodyAccompaniment.Describe(music);

        Assert.Equal("G", key);
        Assert.Equal("G", chords[^1]);
        Assert.Contains(chords.Last(c => c != "G"), new[] { "D", "D7" });
        Assert.All(chords, c => Assert.Contains(c, new[] { "G", "C", "D", "D7", "Em", "Am", "Bm", "A", "A7", "E", "E7", "B", "B7", "G7" }));
    }

    [Fact]
    public void A_minor_tune_is_heard_as_minor()
    {
        var music = GodRest();
        Print(music);
        var (key, chords) = MelodyAccompaniment.Describe(music);

        Assert.Equal("Em", key);
        Assert.Equal("Em", chords[^1]);
    }

    [Fact]
    public void The_accompaniment_is_a_part_of_its_own_and_the_melody_is_untouched()
    {
        var music = OldHundredth();
        Assert.True(MelodyAccompaniment.IsBareMelody(music));
        var before = MusicXmlSong.Read(music);

        var with = MelodyAccompaniment.Add(music);
        var song = MusicXmlSong.Read(with);

        Assert.True(MelodyAccompaniment.HasAccompaniment(with));
        Assert.True(MelodyAccompaniment.IsBareMelody(with));       // it can be written again
        Assert.Equal(["Voce", "Accordi", "Accordi (rigo 2)"], song.TrackNames);
        Assert.Equal(Notes(before, 0), Notes(song, 0));
        Assert.Equal(before.BarStarts, song.BarStarts);
        Assert.Equal(before.Events.Max(e => e.Tick), song.Events.Max(e => e.Tick));
        // Written twice it is still one accompaniment; taken away, the melody is alone again
        Assert.Equal(Notes(song, 1), Notes(MusicXmlSong.Read(MelodyAccompaniment.Add(with)), 1));
        Assert.Single(MusicXmlSong.Read(MelodyAccompaniment.Remove(with)).TrackNames);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_voices_stay_under_the_melody_and_never_move_in_parallel_fifths_or_octaves(bool minor)
    {
        var song = MusicXmlSong.Read(MelodyAccompaniment.Add(minor ? GodRest() : OldHundredth()));
        var melody = Notes(song, 0);
        var alto = Notes(song, 1);
        var low = Notes(song, 2);
        // At every onset of any voice: what sounds, from the top
        var times = melody.Concat(alto).Concat(low).Select(n => n.Start).Distinct().OrderBy(t => t).ToList();
        List<int>? previous = null;
        foreach (long t in times)
        {
            int? top = melody.Where(n => n.Start <= t && n.End > t).Select(n => (int?)n.Pitch).FirstOrDefault();
            var under = alto.Concat(low).Where(n => n.Start <= t && n.End > t).Select(n => n.Pitch).OrderByDescending(p => p).ToList();
            if (top == null || under.Count != 3) { previous = null; continue; }
            Assert.True(under[0] < top, $"tick {t}: una voce sopra la melodia");
            var now = new List<int> { top.Value, under[0], under[1], under[2] };
            if (previous != null)
                for (int i = 0; i < 4; i++)
                    for (int j = i + 1; j < 4; j++)
                    {
                        int di = now[i] - previous[i], dj = now[j] - previous[j];
                        if (di == 0 || dj == 0 || Math.Sign(di) != Math.Sign(dj)) continue;
                        int a = ((previous[i] - previous[j]) % 12 + 12) % 12, b = ((now[i] - now[j]) % 12 + 12) % 12;
                        Assert.False(a == b && a is 0 or 7, $"tick {t}: quinte o ottave parallele tra le voci {i} e {j}");
                    }
            previous = now;
        }
        // The last chord stands on the tonic
        long end = low.Max(n => n.End);
        Assert.Equal(minor ? 4 : 7, low.Where(n => n.End == end).Min(n => n.Pitch) % 12);
    }

    [Theory]
    [InlineData(6, 8, 1)]    // compound time with an upbeat of one eighth
    [InlineData(3, 4, 0)]
    [InlineData(2, 2, 4)]
    [InlineData(3, 8, 0)]
    public void Any_metre_keeps_the_bars_of_the_melody_and_rests_with_the_singers(int beats, int beatType, int pickup)
    {
        // Eighths, dotted notes, a rest in the middle, a black key that is not of the key (F major)
        int bar = beats * 8 / beatType;
        var notes = new List<(int, int)>();
        if (pickup > 0) notes.Add((60, pickup));
        int[] tune = [65, 67, 69, 70, 72, 69, 65, 64, 62, 66, 67, 60];
        for (int b = 0; b < 8; b++)
        {
            int left = bar, i = b;
            if (b == 4) { notes.Add((0, Math.Min(2, left))); left -= Math.Min(2, left); }
            while (left > 0)
            {
                int length = b == 7 ? left : Math.Min(left, i % 3 == 0 ? 3 : i % 3);
                notes.Add((b == 7 ? 65 : tune[i % tune.Length], length));
                left -= length;
                i++;
            }
        }
        var music = Melody(-1, beats, beatType, pickup, notes.ToArray());
        Print(music);
        var before = MusicXmlSong.Read(music);

        var song = MusicXmlSong.Read(MelodyAccompaniment.Add(music));

        Assert.Equal(before.BarStarts, song.BarStarts);
        Assert.Equal(before.Events.Max(e => e.Tick), song.Events.Max(e => e.Tick));
        var melody = Notes(song, 0);
        var organ = Notes(song, 1).Concat(Notes(song, 2)).ToList();
        Assert.NotEmpty(organ);
        // The organ never sounds where the singers rest, and plays wherever they sing
        Assert.All(organ, n => Assert.Contains(melody, m => m.Start < n.End && m.End > n.Start));
        Assert.All(melody, m => Assert.Contains(organ, n => n.Start <= m.Start && n.End > m.Start));
        Assert.Equal(5, Notes(song, 2).Where(n => n.End == organ.Max(x => x.End)).Min(n => n.Pitch) % 12);
    }

    [Fact]
    public void A_score_with_its_own_accompaniment_is_left_alone()
    {
        var with = MelodyAccompaniment.Add(OldHundredth());
        // Renamed, the written part is somebody's organ part: not a bare melody any more
        var renamed = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(with).Replace(">Accordi<", ">Organo<"));
        Assert.False(MelodyAccompaniment.IsBareMelody(renamed));
        Assert.Throws<InvalidDataException>(() => MelodyAccompaniment.Add(renamed));
    }

    [Fact]
    public void A_staff_for_the_feet_doubles_the_bass_and_the_hands_go_on_playing()
    {
        // A score for the hands alone that is not Ripieno's own accompaniment (there the feet take the bass of the harmony)
        var hands = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(MelodyAccompaniment.Add(OldHundredth())).TrimStart((char)0xFEFF).Replace("<part-name>Accordi</part-name>", "<part-name>Mani</part-name>"));
        Assert.True(MelodyAccompaniment.CanAddPedal(hands));
        Assert.False(MelodyAccompaniment.HasWrittenPedal(hands));

        var with = MelodyAccompaniment.AddPedal(hands);
        var song = MusicXmlSong.Read(with);

        Assert.True(MelodyAccompaniment.HasWrittenPedal(with));
        Assert.Equal(["Voce", "Mani", "Mani (rigo 2)", "Pedale"], song.TrackNames);
        var feet = Notes(song, 3);
        var low = Notes(song, 2);
        Assert.NotEmpty(feet);
        Assert.All(feet, n => Assert.InRange(n.Pitch, 36, 62));
        // Every note of the feet is the bass the left hand plays at that moment (same pitch class), one note at a time
        Assert.All(feet, n => Assert.Equal(low.Where(b => b.Start <= n.Start && b.End > n.Start).Min(b => b.Pitch) % 12, n.Pitch % 12));
        Assert.All(feet.Zip(feet.Skip(1)), pair => Assert.True(pair.First.End <= pair.Second.Start));
        Assert.Equal(MusicXmlSong.Read(hands).BarStarts, song.BarStarts);

        // The organ: the staff named for the feet goes to the pedal, the melody and the chords stay in the hands
        var voicing = Ripieno.Player.Engine.Liturgy.HymnVoicing.Plan(song, ["Pedaliera", "Grand'Organo"], hasPedals: true);
        Assert.Equal(3, voicing.PedalTrack);
        Assert.Equal([1], voicing.ManualsFor(0));
        Assert.Equal([1], voicing.ManualsFor(2));
        Assert.Equal([0], voicing.ManualsFor(3));

        // Written twice it is one staff; removed, the hands are as before
        Assert.Equal(feet, Notes(MusicXmlSong.Read(MelodyAccompaniment.AddPedal(with)), 3));
        Assert.Equal(Notes(MusicXmlSong.Read(hands), 2), Notes(MusicXmlSong.Read(MelodyAccompaniment.RemovePedal(with)), 2));
        Assert.Equal(3, MusicXmlSong.Read(MelodyAccompaniment.RemovePedal(with)).TrackNames.Count);
    }

    [Fact]
    public void A_melody_alone_or_a_score_with_its_own_pedal_gets_no_written_feet()
    {
        Assert.Throws<InvalidDataException>(() => MelodyAccompaniment.AddPedal(OldHundredth()));
        var own = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(MelodyAccompaniment.Add(OldHundredth())).Replace(">Accordi<", ">Pedal<"));
        Assert.False(MelodyAccompaniment.CanAddPedal(own));
    }

    [Theory]
    [InlineData(60, 0, "C", 0)]
    [InlineData(61, -1, "C", 1)]     // D minor's leading note: C sharp, not D flat
    [InlineData(70, -1, "B", -1)]
    [InlineData(66, 1, "F", 1)]
    [InlineData(63, 1, "D", 1)]      // E minor's leading note
    [InlineData(65, 1, "F", 0)]      // the lowered seventh of G
    public void Notes_are_named_as_the_key_writes_them(int midi, int fifths, string step, int alter)
    {
        var spelled = MelodyAccompaniment.Spell(midi, fifths);
        Assert.Equal((step, alter), (spelled.Step, spelled.Alter));
        Assert.Equal(midi, (spelled.Octave + 1) * 12 + "C D EF G A B".IndexOf(step[0]) + alter);
    }

    private static List<(long Start, long End, int Pitch)> Notes(MidiSong song, int track)
    {
        var result = new List<(long, long, int)>();
        var open = new Dictionary<int, long>();
        foreach (var e in song.Events.Where(e => e.Track == track))
            if (e.Kind == MidiSongEventKind.NoteOn) open[e.Data1] = e.Tick;
            else if (e.Kind == MidiSongEventKind.NoteOff && open.Remove(e.Data1, out long start)) result.Add((start, e.Tick, e.Data1));
        return result.OrderBy(n => n.Item1).ThenByDescending(n => n.Item3).ToList();
    }

    // ------------------------------------------------------------------ with the pedalboard, and Gregorian chant (25 Nov 2026)

    private static List<System.Xml.Linq.XElement> PartsOf(byte[] music) =>
        System.Xml.Linq.XDocument.Load(new MemoryStream(music)).Root!.Elements("part").ToList();

    private static List<int> Pitches(System.Xml.Linq.XElement part, string? staff = null) =>
        part.Descendants("note").Where(n => n.Element("pitch") != null && (staff == null || n.Element("staff")?.Value == staff))
            .Select(n => (int.Parse(n.Element("pitch")!.Element("octave")!.Value, CultureInfo.InvariantCulture) + 1) * 12
                + new[] { 9, 11, 0, 2, 4, 5, 7 }[n.Element("pitch")!.Element("step")!.Value[0] - 'A']
                + (int)double.Parse(n.Element("pitch")!.Element("alter")?.Value ?? "0", CultureInfo.InvariantCulture)).ToList();

    [Fact]
    public void With_the_pedal_the_bass_of_the_harmony_goes_to_the_feet_and_leaves_the_hands()
    {
        var hands = MelodyAccompaniment.Add(OldHundredth());
        var both = MelodyAccompaniment.Add(OldHundredth(), pedal: true);

        Assert.False(MelodyAccompaniment.HasWrittenPedal(hands));
        Assert.True(MelodyAccompaniment.HasWrittenPedal(both));
        Assert.True(MelodyAccompaniment.PedalOfAccompaniment(both));
        Assert.Equal(3, PartsOf(both).Count);
        // The same bass, an octave folded into the pedalboard where needed; the hands' lower staff has the tenor alone
        var bass = PartsOf(hands)[1].Descendants("note").Where(n => n.Element("voice")?.Value == "3" && n.Element("pitch") != null).ToList();
        var feet = Pitches(PartsOf(both)[2]);
        Assert.Equal(bass.Count, feet.Count);
        Assert.All(feet, p => Assert.InRange(p, 36, 62));
        Assert.DoesNotContain(PartsOf(both)[1].Descendants("note"), n => n.Element("voice")?.Value == "3");
        Assert.Equal(Pitches(PartsOf(hands)[1], "1"), Pitches(PartsOf(both)[1], "1"));
        // Still a melody alone to Ripieno: it can be written again or taken away, feet included
        Assert.True(MelodyAccompaniment.CanAccompany(both));
        Assert.False(MelodyAccompaniment.CanAddPedal(both));
        Assert.Single(PartsOf(MelodyAccompaniment.Remove(both)));
        Assert.Equal(2, PartsOf(MelodyAccompaniment.Add(both)).Count);
        // The organ reads it: the feet's notes are there
        Assert.NotEmpty(MusicXmlSong.Read(both).Events);
    }

    private const string Chant = "name: Prova;\nmode: 6;\n%%\n(c4) U(f)bi(g) cá(h)ri(g)tas(f) et(f) a(g)mor,(f.) (,) De(f)us(g) i(h)bi(g) est.(f.) (::) Con(h)gre(j)gá(h)vit(g) nos(f) in(g) u(h)num(g.) (;) Chri(g)sti(f) a(g)mor.(f.) (::)";

    private static byte[] Bytes(System.Xml.Linq.XDocument doc)
    {
        using var stream = new MemoryStream();
        doc.Save(stream);
        return stream.ToArray();
    }

    [Fact]
    public void A_chant_is_harmonised_on_its_score_as_at_the_import_and_the_feet_take_the_bass()
    {
        byte[] bare = Bytes(GabcScore.ToMusicXml(Chant, "x"));
        byte[] atImport = Bytes(GabcScore.ToMusicXml(Chant, "x", accompany: true));

        Assert.True(MelodyAccompaniment.CanAccompany(bare));
        Assert.False(MelodyAccompaniment.IsBareMelody(bare));
        var later = MelodyAccompaniment.Add(bare);
        Assert.Equal(Pitches(PartsOf(atImport)[1]), Pitches(PartsOf(later)[1]));
        Assert.Equal(Pitches(PartsOf(atImport)[0]), Pitches(PartsOf(later)[0]));

        var both = MelodyAccompaniment.Add(later, pedal: true);
        Assert.Equal(3, PartsOf(both).Count);
        Assert.Equal(Pitches(PartsOf(later)[1], "2"), Pitches(PartsOf(both)[2]));
        Assert.Equal(Pitches(PartsOf(later)[1], "1"), Pitches(PartsOf(both)[1]));
        Assert.Equal(Pitches(PartsOf(both)[2]), Pitches(PartsOf(Bytes(GabcScore.ToMusicXml(Chant, "x", accompany: true, pedal: true)))[2]));
        Assert.True(MelodyAccompaniment.PedalOfAccompaniment(both));
        Assert.Single(PartsOf(MelodyAccompaniment.Remove(both)));
        // Every part lasts as long as the chant
        int Length(System.Xml.Linq.XElement part) => part.Descendants("note").Where(n => n.Element("chord") == null && n.Element("voice")?.Value == "1").Sum(n => int.Parse(n.Element("duration")!.Value, CultureInfo.InvariantCulture));
        Assert.All(PartsOf(both), p => Assert.Equal(Length(PartsOf(both)[0]), Length(p)));
        Assert.NotEmpty(MusicXmlSong.Read(both).Events);
    }
    [Fact]
    public void Empty_bars_are_written_and_taken_away_anywhere_and_every_part_keeps_its_length()
    {
        var music = MelodyAccompaniment.Add(OldHundredth(), pedal: true);
        var song = MusicXmlSong.Read(music);
        int bars = song.BarStarts.Count;

        // Two empty bars before the hymn: full 4/4 bars before the upbeat, nothing sounds in them
        var with = MusicXmlEdit.InsertEmptyBars(music, 1, 2);
        var longer = MusicXmlSong.Read(with);
        Assert.Equal(bars + 2, longer.BarStarts.Count);
        Assert.Equal(longer.BarStarts[2] - longer.BarStarts[1], longer.BarStarts[1] - longer.BarStarts[0]);
        Assert.All(longer.Events.Where(e => e.Kind == MidiSongEventKind.NoteOn), e => Assert.True(e.Tick >= longer.BarStarts[2]));
        Assert.Equal(song.Events.Count(e => e.Kind == MidiSongEventKind.NoteOn), longer.Events.Count(e => e.Kind == MidiSongEventKind.NoteOn));
        Assert.All(PartsOf(with), p => Assert.Equal(bars + 2, p.Elements("measure").Count()));
        Assert.All(PartsOf(with), p => Assert.NotNull(p.Elements("measure").First().Element("attributes")));
        // One more at the end of the introduction, then the first and the last taken away: the hymn is as it was
        var three = MusicXmlEdit.InsertEmptyBars(with, 3, 1);
        Assert.Equal(bars + 3, MusicXmlSong.Read(three).BarStarts.Count);
        var two = MusicXmlEdit.RemoveBars(three, 3, 1);
        var back = MusicXmlEdit.RemoveBars(MusicXmlEdit.RemoveBars(two, 2, 1), 1, 1);
        var again = MusicXmlSong.Read(back);
        Assert.Equal(song.BarStarts, again.BarStarts);
        Assert.Equal(song.Events.Where(e => e.Kind == MidiSongEventKind.NoteOn).Select(e => (e.Tick, e.Data1)), again.Events.Where(e => e.Kind == MidiSongEventKind.NoteOn).Select(e => (e.Tick, e.Data1)));
        // A chant has no bars to count: left as it is
        byte[] chant = Bytes(GabcScore.ToMusicXml(Chant, "x"));
        Assert.Same(chant, MusicXmlEdit.InsertEmptyBars(chant, 1, 1));
    }
    [Fact]
    public void An_empty_bar_of_the_introduction_takes_notes_from_the_note_editor_on_every_staff()
    {
        var music = MusicXmlEdit.InsertEmptyBars(MelodyAccompaniment.Add(OldHundredth(), pedal: true), 1, 1);
        int bars = MusicXmlSong.Read(music).BarStarts.Count;
        // The whole-bar rests are there for the editor, one per staff, in the voice the staff's notes are written in
        var rests = MusicXmlEdit.Notes(music).Where(n => n.Rest && n.Tick == 0).ToList();
        Assert.Equal(4, rests.Count);   // melody, alto, tenor, feet
        foreach (var r in rests)
        {
            var written = MusicXmlEdit.PutNote(music, r.Part, r.Staff, r.Voice, 480, 480, "G", 3);
            Assert.NotSame(music, written);
            var put = MusicXmlEdit.Notes(written).Single(n => n.Part == r.Part && n.Staff == r.Staff && n.Voice == r.Voice && n.Tick == 480 && !n.Rest);
            Assert.Equal(55, put.Midi);
            // The bar is still whole: the hymn starts where it did
            Assert.Equal(MusicXmlSong.Read(music).BarStarts, MusicXmlSong.Read(written).BarStarts);
            Assert.Equal(bars, MusicXmlSong.Read(written).BarStarts.Count);
        }
    }
}
