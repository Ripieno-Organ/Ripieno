using System.Text;
using Ripieno.Player.Engine.Liturgy;
using Ripieno.Player.Engine.Midi;

namespace Ripieno.Player.Tests;

/// <summary>The choir's parts for «Prove» (17 Nov 2026): lines split by voice, the guess, the rehearsal's music.</summary>
public sealed class ChoirPartsTests
{
    private static readonly string[] Steps = ["C", "C", "D", "D", "E", "F", "F", "G", "G", "A", "A", "B"];

    private static string Note(int midi, int staff, int voice, int quarters = 1) =>
        $"<note><pitch><step>{Steps[midi % 12]}</step>{(Steps[midi % 12] == Steps[(midi + 11) % 12] ? "<alter>1</alter>" : "")}<octave>{midi / 12 - 1}</octave></pitch>" +
        $"<duration>{quarters}</duration><voice>{voice}</voice><type>quarter</type><staff>{staff}</staff></note>";

    private const string Backup = "<backup><duration>4</duration></backup>";

    /// <summary>One part on two staves, four voices (1, 2 up; 5, 6 down), two bars of 4/4 in quarters.</summary>
    private static byte[] Satb(string partName = "Coro")
    {
        int[][] s = [[72, 74, 76, 77], [79, 77, 76, 74]], a = [[64, 65, 67, 69], [67, 65, 64, 65]],
                t = [[55, 57, 60, 60], [60, 60, 55, 57]], b = [[48, 50, 48, 41], [43, 45, 48, 43]];
        var xml = new StringBuilder($"<?xml version=\"1.0\"?><score-partwise version=\"3.1\"><part-list><score-part id=\"P1\"><part-name>{partName}</part-name></score-part></part-list><part id=\"P1\">");
        for (int m = 0; m < 2; m++)
        {
            xml.Append($"<measure number=\"{m + 1}\">");
            if (m == 0) xml.Append("<attributes><divisions>1</divisions><time><beats>4</beats><beat-type>4</beat-type></time><staves>2</staves></attributes>");
            foreach (var n in s[m]) xml.Append(Note(n, 1, 1));
            xml.Append(Backup);
            foreach (var n in a[m]) xml.Append(Note(n, 1, 2));
            xml.Append(Backup);
            foreach (var n in t[m]) xml.Append(Note(n, 2, 5));
            xml.Append(Backup);
            foreach (var n in b[m]) xml.Append(Note(n, 2, 6));
            xml.Append("</measure>");
        }
        xml.Append("</part></score-partwise>");
        return Encoding.UTF8.GetBytes(xml.ToString());
    }

    /// <summary>A melody for the people over the same four voices written as the organ's two staves.</summary>
    private static byte[] MelodyAndOrgan()
    {
        string satb = Encoding.UTF8.GetString(Satb("Organo"));
        string melody = "<part id=\"P0\"><measure number=\"1\"><attributes><divisions>1</divisions><time><beats>4</beats><beat-type>4</beat-type></time></attributes>"
                        + string.Concat(new[] { 72, 74, 76, 77 }.Select(n => Note(n, 1, 1))) + "</measure><measure number=\"2\">"
                        + string.Concat(new[] { 79, 77, 76, 74 }.Select(n => Note(n, 1, 1))) + "</measure></part>";
        satb = satb.Replace("<part-list>", "<part-list><score-part id=\"P0\"><part-name>Voce</part-name></score-part>")
                   .Replace("<part id=\"P1\">", melody + "<part id=\"P1\">");
        return Encoding.UTF8.GetBytes(satb);
    }

    [Fact]
    public void Two_staves_of_four_voices_are_four_lines_and_the_guess_is_satb()
    {
        var music = Satb();
        var song = MusicXmlSong.Read(music);
        var lines = ChoirParts.Lines(song, music);
        Assert.Equal(["0:1", "0:2", "1:5", "1:6"], lines.Select(l => l.Key));
        Assert.All(lines, l => Assert.Equal(8, l.Notes.Count));
        Assert.Equal(72, lines[0].Notes[0].Midi);
        var guess = ChoirParts.Guess(lines);
        Assert.Equal("0:1", guess[ChoirVoice.Soprano]);
        Assert.Equal("0:2", guess[ChoirVoice.Contralto]);
        Assert.Equal("1:5", guess[ChoirVoice.Tenore]);
        Assert.Equal("1:6", guess[ChoirVoice.Basso]);
    }

    [Fact]
    public void A_melody_over_the_organ_takes_the_lower_parts_from_the_organ()
    {
        var music = MelodyAndOrgan();
        var song = MusicXmlSong.Read(music);
        var lines = ChoirParts.Lines(song, music);
        var guess = ChoirParts.Guess(lines);
        var soprano = lines.Single(l => l.Key == guess[ChoirVoice.Soprano]);
        Assert.False(soprano.OrganStaff);
        Assert.All([ChoirVoice.Contralto, ChoirVoice.Tenore, ChoirVoice.Basso], v => Assert.True(lines.Single(l => l.Key == guess[v]).OrganStaff));
        Assert.Equal(48, lines.Single(l => l.Key == guess[ChoirVoice.Basso]).Notes[0].Midi);
    }

    [Fact]
    public void The_canto_choice_wins_and_a_line_no_longer_there_is_dropped()
    {
        var music = Satb();
        var lines = ChoirParts.Lines(MusicXmlSong.Read(music), music);
        var canto = new Canto { ChoirParts = new(StringComparer.OrdinalIgnoreCase) { ["Soprano"] = "0:2", ["Basso"] = "9:9" } };
        var parts = ChoirParts.Of(canto, lines);
        Assert.Equal("0:2", parts[ChoirVoice.Soprano]);
        Assert.False(parts.ContainsKey(ChoirVoice.Basso));
        Assert.Equal(ChoirParts.Guess(lines), ChoirParts.Of(new Canto(), lines));
    }

    [Fact]
    public void A_rehearsal_of_the_second_bar_with_the_tenor_alone_starts_at_zero()
    {
        var music = Satb();
        var song = MusicXmlSong.Read(music);
        var lines = ChoirParts.Lines(song, music);
        var parts = ChoirParts.Guess(lines);
        var alone = ChoirParts.Rehearsal(song, lines, parts, [ChoirVoice.Tenore], organ: false, fromBar: 2, toBar: 2);
        var ons = alone.Events.Where(e => e.Kind == MidiSongEventKind.NoteOn && e.Data2 > 0).ToList();
        Assert.Equal([60, 60, 55, 57], ons.Select(e => e.Data1));
        Assert.All(ons, e => Assert.Equal(ChoirParts.TrackName(ChoirVoice.Tenore), alone.TrackNames[e.Track]));
        Assert.Equal(0, ons[0].Seconds, 6);
        Assert.Equal(0, ons[0].Tick);
        Assert.Equal(ons.Count, alone.Events.Count(e => e.Kind == MidiSongEventKind.NoteOff || e is { Kind: MidiSongEventKind.NoteOn, Data2: 0 }));

        var withOrgan = ChoirParts.Rehearsal(song, lines, parts, [ChoirVoice.Soprano], organ: true, fromBar: 1, toBar: 2);
        int organNotes = withOrgan.Events.Count(e => e.Kind == MidiSongEventKind.NoteOn && e.Data2 > 0 && !withOrgan.TrackNames[e.Track].StartsWith("Prova", StringComparison.Ordinal));
        Assert.Equal(32, organNotes);
        Assert.Equal(8, withOrgan.Events.Count(e => e.Kind == MidiSongEventKind.NoteOn && e.Data2 > 0 && withOrgan.TrackNames[e.Track] == ChoirParts.TrackName(ChoirVoice.Soprano)));
        Assert.Equal(2, withOrgan.BarStarts.Count);
    }

    [Fact]
    public void A_part_given_its_own_keyboard_is_played_there_even_when_the_score_leaves_it_to_the_singers()
    {
        var music = MelodyAndOrgan();
        var song = MusicXmlSong.Read(music);
        var lines = ChoirParts.Lines(song, music);
        var parts = ChoirParts.Guess(lines);
        var rehearsal = ChoirParts.Rehearsal(song, lines, parts, [ChoirVoice.Soprano], organ: true, fromBar: 1, toBar: 2);
        var plan = HymnVoicing.Plan(rehearsal, ["Pedale", "Grand'Organo", "Positivo"], hasPedals: true, mainManual: 1);
        Assert.True(plan.IsSung(0));   // the people's line: the organ leaves it to them
        int part = rehearsal.TrackNames.Count - 1;
        var voiced = plan.WithManuals(new Dictionary<int, int> { [part] = 2 });
        Assert.Equal([2], voiced.ManualsFor(part));
        Assert.True(voiced.IsSung(0));
        Assert.Equal(plan.ManualsFor(1), voiced.ManualsFor(1));
    }

    /// <summary>A song at 120 to the minute in 4/4 (480 ticks = half a second), from notes given by track, start, end and pitch.</summary>
    private static MidiSong Song(params (int Track, long Tick, long End, int Midi)[] notes)
    {
        var events = new List<(long Tick, int Order, MidiSongEvent Event)>();
        foreach (var n in notes)
        {
            events.Add((n.Tick, 1, new MidiSongEvent(n.Tick / 960.0, MidiSongEventKind.NoteOn, n.Track + 1, n.Midi, 80, n.Track, null, n.Tick)));
            events.Add((n.End, 0, new MidiSongEvent(n.End / 960.0, MidiSongEventKind.NoteOff, n.Track + 1, n.Midi, 0, n.Track, null, n.End)));
        }
        events.Sort((a, b) => a.Tick != b.Tick ? a.Tick.CompareTo(b.Tick) : a.Order.CompareTo(b.Order));
        return new MidiSong { Events = events.Select(e => e.Event).ToList(), TrackNames = ["Donne", "Uomini"], Division = 480, TimeSignatures = [new MidiTimeSignature(0, 4, 4)] };
    }

    private sealed class Quiet : IMidiSongTarget
    {
        public void Note(int track, int channel, int note, int velocity) { }
        public void Controller(int track, int channel, int controller, int value) { }
        public void Stop(string name, bool on) { }
        public void ReleaseAll() { }
    }

    [Fact]
    public void Two_staves_written_in_two_note_chords_give_the_four_parts()
    {
        int[] s = [72, 74, 76, 77], a = [64, 65, 67, 69], t = [55, 57, 60, 60], b = [48, 50, 48, 41];
        var notes = new List<(int, long, long, int)>();
        for (int i = 0; i < 4; i++)
        {
            notes.Add((0, i * 480, (i + 1) * 480, s[i]));
            notes.Add((0, i * 480, (i + 1) * 480, a[i]));
            notes.Add((1, i * 480, (i + 1) * 480, t[i]));
            notes.Add((1, i * 480, (i + 1) * 480, b[i]));
        }
        var lines = ChoirParts.Lines(Song(notes.ToArray()), null);
        Assert.Equal(["0:1", "0:1+", "0:1-", "1:1", "1:1+", "1:1-"], lines.Select(l => l.Key));
        var guess = ChoirParts.Guess(lines);
        Assert.Equal("0:1+", guess[ChoirVoice.Soprano]);
        Assert.Equal("0:1-", guess[ChoirVoice.Contralto]);
        Assert.Equal("1:1+", guess[ChoirVoice.Tenore]);
        Assert.Equal("1:1-", guess[ChoirVoice.Basso]);
        Assert.Equal(a, lines.Single(l => l.Key == "0:1-").Notes.Select(n => n.Midi));
    }

    [Fact]
    public void A_note_alone_in_a_chord_staff_goes_to_the_singer_who_is_not_holding_one()
    {
        // The upper singer holds a half note, the lower one sings two quarters under it
        var lines = ChoirParts.Lines(Song((0, 0, 960, 72), (0, 0, 480, 64), (0, 480, 960, 65)), null);
        Assert.Equal([72], lines.Single(l => l.Key == "0:1+").Notes.Select(n => n.Midi));
        Assert.Equal([64, 65], lines.Single(l => l.Key == "0:1-").Notes.Select(n => n.Midi));
    }

    [Fact]
    public void A_note_held_into_the_first_bar_sounds_from_its_start()
    {
        // Tied over the barline: struck on the third beat of bar 1, held to the third beat of bar 2
        var song = Song((0, 960, 2880, 60), (0, 2880, 5760, 62));
        var lines = ChoirParts.Lines(song, null);
        var bar2 = ChoirParts.Rehearsal(song, lines, ChoirParts.Guess(lines), [ChoirVoice.Soprano], organ: true, fromBar: 2, toBar: 2);
        var held = bar2.Events.Where(e => e.Kind == MidiSongEventKind.NoteOn && e.Data2 > 0 && e.Data1 == 60).ToList();
        Assert.Equal(2, held.Count);   // the organ's and the part's
        Assert.All(held, e => Assert.Equal(0, e.Tick));
        Assert.Equal(2, bar2.Events.Count(e => e.Kind == MidiSongEventKind.NoteOff && e.Data1 == 60 && e.Tick == 960));
    }

    [Fact]
    public void Parts_chosen_on_lines_all_gone_fall_back_to_the_guess()
    {
        var music = Satb();
        var lines = ChoirParts.Lines(MusicXmlSong.Read(music), music);
        var canto = new Canto { ChoirParts = new(StringComparer.OrdinalIgnoreCase) { ["Soprano"] = "9:9" } };
        Assert.Equal(ChoirParts.Guess(lines), ChoirParts.Of(canto, lines));
        Assert.False(ChoirParts.SetInCanto(canto, lines));
        canto.ChoirParts["Basso"] = "1:6";
        Assert.True(ChoirParts.SetInCanto(canto, lines));
    }

    [Fact]
    public void The_lead_gives_the_first_notes_then_a_beat_of_silence_or_only_the_breath()
    {
        var music = Satb();
        var song = MusicXmlSong.Read(music);
        var lines = ChoirParts.Lines(song, music);
        var rehearsal = ChoirParts.Rehearsal(song, lines, ChoirParts.Guess(lines), [ChoirVoice.Soprano], organ: true, fromBar: 1, toBar: 2);
        var chord = ChoirParts.Lead(rehearsal, chord: true)!;
        Assert.Equal([48, 55, 64, 72], chord.Events.Where(e => e.Kind == MidiSongEventKind.NoteOn).Select(e => e.Data1));
        double released = chord.Events.Last(e => e.Kind == MidiSongEventKind.NoteOff).Seconds;
        Assert.True(chord.DurationSeconds > released + 0.2);   // silence before the choir comes in
        var breath = ChoirParts.Lead(rehearsal, chord: false)!;
        Assert.DoesNotContain(breath.Events, e => e.Kind == MidiSongEventKind.NoteOn);
        Assert.True(breath.DurationSeconds > 0.2);
        Assert.Null(ChoirParts.Lead(ChoirParts.Rehearsal(song, lines, ChoirParts.Guess(lines), [], organ: false, fromBar: 1, toBar: 2), chord: true));
    }

    [Fact]
    public void A_rehearsal_is_played_in_time_to_its_end()
    {
        var song = MusicXmlSong.Read(Satb());
        var hymn = new HymnPlayer(song, 1, [0.0]) { BroadenEnd = false };
        Assert.Equal(song.DurationSeconds, hymn.PlannedSeconds, 3);
        var target = new Quiet();
        hymn.Play();
        for (double clock = 0; clock < song.DurationSeconds * 0.95; clock += 0.01)
        {
            hymn.Pump(clock, target);
            Assert.Equal(1, hymn.Inner.Speed, 6);
        }
    }

    [Fact]
    public void A_lead_is_played_before_the_first_bar()
    {
        var song = MusicXmlSong.Read(Satb());
        var hymn = new HymnPlayer(song, 1, [0.0]) { BroadenEnd = false };
        hymn.Intone(ChoirParts.Lead(song, chord: true));
        Assert.Equal(HymnPhase.Intoning, hymn.Phase);
        var target = new Quiet();
        double clock = 0;
        for (; clock < 10 && hymn.Phase == HymnPhase.Intoning; clock += 0.01) hymn.Pump(clock, target);
        Assert.Equal(HymnPhase.Verse, hymn.Phase);
        Assert.True(hymn.Inner.Position < 0.1);
    }

    [Fact]
    public void A_part_that_begins_and_ends_within_a_bar_is_cut_on_its_beats()
    {
        // «Adeste fideles», 24 Dec 2026, user: the refrain from the last beat of a bar gave the stanza's last syllables first
        var music = Satb();
        var song = MusicXmlSong.Read(music);
        var lines = ChoirParts.Lines(song, music);
        MidiSong Soprano(int from, int to, int fromBeat, int toBeat) =>
            ChoirParts.Rehearsal(song, lines, ChoirParts.Guess(lines), [ChoirVoice.Soprano], organ: false, from, to, fromBeat, toBeat);
        static IEnumerable<int> Notes(MidiSong s) => s.Events.Where(e => e.Kind == MidiSongEventKind.NoteOn && e.Data2 > 0).Select(e => e.Data1);

        var refrain = Soprano(1, 2, 4, 0);
        Assert.Equal([77, 79, 77, 76, 74], Notes(refrain));
        Assert.Equal(0, refrain.Events.First(e => e.Kind == MidiSongEventKind.NoteOn).Tick);
        Assert.Equal([0L, song.Division], refrain.BarStarts);   // an upbeat of one beat, then the whole bar
        Assert.Equal([77], ChoirParts.Lead(refrain, chord: true)!.Events.Where(e => e.Kind == MidiSongEventKind.NoteOn).Select(e => e.Data1));

        var stanza = Soprano(1, 1, 1, 4);
        Assert.Equal([72, 74, 76], Notes(stanza));
        Assert.Equal(3L * song.Division, stanza.Events.Max(e => e.Tick));
        Assert.Equal([72, 74, 76, 77], Notes(Soprano(1, 1, 1, 0)));
        Assert.Equal([79, 77, 76, 74], Notes(Soprano(2, 2, 4, 2)));   // beats the score no longer has: the whole bar
    }
}
