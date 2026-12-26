using Ripieno.Player.Engine.Liturgy;
using Ripieno.Player.Engine.Midi;
using Ripieno.Player.Engine.Recording;

namespace Ripieno.Player.Tests;

/// <summary>
/// The stops a part of a canto has of its own (26 Dec 2026): the refrain and the last round. What the canto keeps, which
/// part rules, and the hymn player saying each part before its first note.
/// </summary>
public class CantoPartsTests
{
    private sealed class Target : IMidiSongTarget
    {
        public List<int> Downs { get; } = new();
        public void Note(int track, int channel, int note, int velocity) { if (velocity > 0) Downs.Add(note); }
        public void Controller(int track, int channel, int controller, int value) { }
        public void Stop(string name, bool on) { }
        public void ReleaseAll() { }
    }

    /// <summary>Four bars of 4/4 at 60 BPM, a quarter note a beat: bars 1-2 the stanza (60..67), bars 3-4 the refrain (72..79).</summary>
    private static MidiSong Song()
    {
        var notes = Enumerable.Range(0, 16).Select(i => new NoteEvent(1, "Grand'Organo", (i < 8 ? 60 : 72) + i % 8, i, i + 0.9)).ToList();
        var builder = new MidiFileBuilder().AddTempoTrack(60, 4, 4, "Inno");
        builder.AddNoteTrack("Grand'Organo", 1, notes, 16);
        return MidiSong.Read(builder.Build());
    }

    private static Canto Sample() => new()
    {
        Sections =
        [
            new() { Name = "Strofa", Kind = CantoSectionKind.Strofa, FromBar = 1, ToBar = 2 },
            new() { Name = "Ritornello", Kind = CantoSectionKind.Ritornello, FromBar = 3, ToBar = 4 },
        ],
        Before = ["Ritornello"],
        Round = ["Strofa", "Ritornello"],
    };

    [Fact]
    public void A_part_keeps_its_sound_and_its_stops_in_the_canto()
    {
        var canto = Sample();
        canto.SetSoundOf(CantoPart.Ritornello, HymnSound.Ripieno, "Azzio");
        canto.SetRegistration(CantoPart.UltimaStrofa, "Azzio", ["Grand'Organo|Principale 8", "Grand'Organo|Ripieno"]);
        var read = Canto.FromJson(canto.ToJson())!;
        Assert.Equal(HymnSound.Ripieno, read.SoundOf(CantoPart.Ritornello));
        Assert.Null(read.SoundOf(CantoPart.UltimaStrofa));
        Assert.Equal(["Grand'Organo|Principale 8", "Grand'Organo|Ripieno"], read.RegistrationFor(CantoPart.UltimaStrofa, "azzio"));   // whatever the capitals
        Assert.Null(read.RegistrationFor(CantoPart.UltimaStrofa, "Giubiasco"));
        Assert.True(read.HasOwn(CantoPart.Ritornello, "Giubiasco"));    // a sound is for every organ
        Assert.False(read.HasOwn(CantoPart.UltimaStrofa, "Giubiasco")); // memorised stops for one only

        // A sound chosen for a part forgets the stops memorised for it on that organ; «as the rest» forgets both
        read.SetSoundOf(CantoPart.UltimaStrofa, HymnSound.Principale, "Azzio");
        Assert.Null(read.RegistrationFor(CantoPart.UltimaStrofa, "Azzio"));
        read.SetSoundOf(CantoPart.UltimaStrofa, null, "Azzio");
        Assert.False(read.HasOwn(CantoPart.UltimaStrofa, "Azzio"));
        Assert.Empty(read.PartRegistrations);

        // A canto of before the parts, or one written by hand with nulls, has none
        var old = Canto.FromJson("""{"File":"x.mid","PartSounds":null,"PartRegistrations":{"Ritornello":null}}""")!;
        Assert.Empty(old.PartSounds);
        Assert.Empty(old.PartRegistrations);
        Assert.Null(old.PartAt(CantoSectionKind.Ritornello, true, "Azzio"));
    }

    [Fact]
    public void The_last_round_wins_over_the_refrain_and_the_other_sections_never_change_the_stops()
    {
        var canto = Sample();
        Assert.Null(canto.PartAt(CantoSectionKind.Ritornello, false, "Azzio"));   // nothing of its own: nothing changes, as before
        canto.SetSoundOf(CantoPart.Ritornello, HymnSound.PrincipaleOttava, "Azzio");
        Assert.Equal(CantoPart.Ritornello, canto.PartAt(CantoSectionKind.Ritornello, false, "Azzio"));
        Assert.Equal(CantoPart.Ritornello, canto.PartAt(CantoSectionKind.Ritornello, true, "Azzio"));    // no last round of its own
        Assert.Null(canto.PartAt(CantoSectionKind.Strofa, true, "Azzio"));
        canto.SetRegistration(CantoPart.UltimaStrofa, "Azzio", ["Grand'Organo|Ripieno"]);
        Assert.Equal(CantoPart.UltimaStrofa, canto.PartAt(CantoSectionKind.Strofa, true, "Azzio"));
        Assert.Equal(CantoPart.UltimaStrofa, canto.PartAt(CantoSectionKind.Ritornello, true, "Azzio"));  // and the refrain after it
        Assert.Null(canto.PartAt(CantoSectionKind.Strofa, false, "Azzio"));
        Assert.Equal(CantoPart.Ritornello, canto.PartAt(CantoSectionKind.Ritornello, true, "Giubiasco")); // the stops were for Azzio only
        foreach (var kind in new[] { CantoSectionKind.Introduzione, CantoSectionKind.Interludio, CantoSectionKind.Coda })
            Assert.Null(canto.PartAt(kind, true, "Azzio"));
        canto.MusicOnly = true;
        Assert.Null(canto.PartAt(CantoSectionKind.Strofa, true, "Azzio"));
    }

    [Fact]
    public void The_laid_out_canto_says_where_each_kind_of_section_begins()
    {
        var p = CantoRender.Render(Song(), Sample(), stanzas: 2);
        // Refrain first, then stanza and refrain twice: 8 s each
        Assert.Equal([CantoSectionKind.Ritornello, CantoSectionKind.Strofa, CantoSectionKind.Ritornello, CantoSectionKind.Strofa, CantoSectionKind.Ritornello], p.Parts!.Select(x => x.Kind));
        Assert.Equal([0, 8, 16, 24, 32], p.Parts!.Select(x => Math.Round(x.Seconds, 2)));
    }

    [Fact]
    public void The_player_says_each_part_before_its_first_note_and_only_at_its_start()
    {
        var hymn = new HymnPlayer(CantoRender.Render(Song(), Sample(), stanzas: 3), verses: 2);
        var target = new Target();
        var seen = new List<(CantoSectionKind? Kind, bool Last, int Downs)>();
        int turn = -1;
        hymn.Changed += () =>
        {
            if (hymn.PartTurn == turn) return;
            turn = hymn.PartTurn;
            seen.Add((hymn.PartKind, hymn.LastRound, target.Downs.Count));
        };
        hymn.Play();
        bool more = true;
        for (double t = 0; more && t < 80; t += 0.004)
        {
            // «Ancora una strofa» and back, half way through the first stanza: no new turn, the stops stay under the choir
            if (Math.Abs(t - 12) < 0.002) { hymn.OneMoreVerse(); hymn.SetVersesWanted(2); }
            more = hymn.Pump(t, target);
        }
        // Each part is said when none of its eight notes has been sent yet; the second round is the last
        Assert.Equal(
        [
            (CantoSectionKind.Ritornello, false, 0), (CantoSectionKind.Strofa, false, 8), (CantoSectionKind.Ritornello, false, 16),
            (CantoSectionKind.Strofa, true, 24), (CantoSectionKind.Ritornello, true, 32),
        ], seen.Select(s => (s.Kind!.Value, s.Last, s.Downs)));
        Assert.Equal(40, target.Downs.Count);   // nothing lost, nothing of the third round laid out for «Ancora una strofa»
        Assert.Null(hymn.PartKind);             // over: no part
    }
}
