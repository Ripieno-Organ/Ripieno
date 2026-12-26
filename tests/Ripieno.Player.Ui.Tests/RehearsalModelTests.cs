using System.IO;
using Ripieno.Player.Engine.Liturgy;
using Ripieno.Player.Engine.Model;
using Ripieno.Player.Services;
using Ripieno.Player.Views;
using Xunit;

namespace Ripieno.Player.Ui.Tests;

/// <summary>
/// «Prove» as a choir uses it (19 Dec 2026, the review of the page): the starting chord, pause and resume, the stops the
/// organist draws by hand, the bars moved in a row, the parts of the canto, the range as it sounds.
/// </summary>
public class RehearsalModelTests
{
    private static OrganSession NewSession() =>
        TestSupport.Session(new OrganController(TestSupport.TestOrgan(), new TestSupport.Silent()));

    /// <summary>A four-voice canto of six bars in a folder of its own; the caller deletes the folder.</summary>
    private static (string Folder, string Package) NewCanto(Canto? canto = null)
    {
        string folder = Path.Combine(Path.GetTempPath(), "ripieno-prove-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        string loose = Path.Combine(folder, "Lodate-Dio.musicxml");
        File.WriteAllBytes(loose, TestSupport.Satb());
        return (folder, CantoPackage.FromLooseFile(loose, canto));
    }

    private static void Delete(string folder)
    {
        try { Directory.Delete(folder, true); } catch (IOException) { }
    }

    private static Canto WithSections() => new()
    {
        Sections =
        [
            new CantoSection { Name = "Ritornello", Kind = CantoSectionKind.Ritornello, FromBar = 3, ToBar = 4 },
            new CantoSection { Name = "Strofa", FromBar = 5, ToBar = 6 },
        ],
    };

    [Fact]
    public void Play_pauses_resumes_and_stops_and_the_attack_comes_first()
    {
        var (folder, package) = NewCanto();
        var session = NewSession();
        var model = new RehearsalModel(session);
        try
        {
            Assert.Null(model.Open(package));
            model.SetOrgan(true);
            model.Attack = false;
            Assert.Equal(RehearsalModel.PlayText, model.PlayLabel);
            Assert.Equal(RehearsalModel.PlayResult.Played, model.Play());
            Assert.True(model.Playing);
            Assert.Equal(RehearsalModel.PauseText, model.PlayLabel);
            Thread.Sleep(400);
            model.Pause();
            Assert.False(model.Playing);
            Assert.True(model.Paused);
            Assert.Equal(RehearsalModel.ResumeText, model.PlayLabel);
            double place = session.Hymn!.Inner.Position;
            model.Play();   // «Riprendi»
            Assert.True(model.Playing);
            Assert.True(session.Hymn!.Inner.Position >= place - 0.01);
            model.Stop();
            Assert.False(model.Playing);
            Assert.False(model.Paused);

            model.Attack = true;
            model.Play();
            Assert.Equal(HymnPhase.Intoning, session.Hymn!.Phase);   // the starting chord, then the music
            model.Stop();
        }
        finally { model.Close(); Delete(folder); }
    }

    [Fact]
    public void A_stop_drawn_by_hand_stays_at_the_next_start()
    {
        // A canto with a sound of its own: drawing it pushes every other stop in
        var canto = WithSections();
        canto.Sound = HymnSound.Flauti;
        var (folder, package) = NewCanto(canto);
        var session = NewSession();
        var model = new RehearsalModel(session);
        try
        {
            Assert.Null(model.Open(package));
            model.SetOrgan(true);
            model.Attack = false;
            model.Play();
            model.Stop();
            var trumpet = session.Organ!.Manuals[1].Stops[3];
            trumpet.Engage(true);
            model.Play();
            Assert.True(trumpet.IsEngaged);
            model.SetOn(ChoirVoice.Basso, !model.IsOn(ChoirVoice.Basso));   // a change while it plays
            Assert.True(trumpet.IsEngaged);
            model.Stop();
        }
        finally { model.Close(); Delete(folder); }
    }

    [Fact]
    public void The_whole_canto_is_laid_out_as_in_the_liturgy_with_the_parts_and_a_bar_moved_goes_back_to_the_bars()
    {
        var canto = WithSections();
        canto.Round = ["Ritornello", "Strofa"];
        var (folder, package) = NewCanto(canto);
        var session = NewSession();
        var model = new RehearsalModel(session);
        try
        {
            Assert.Null(model.Open(package));
            model.SetOrgan(true);
            model.SetOn(ChoirVoice.Soprano, true);
            Assert.True(model.ChooseSection(1));   // the refrain, bars 3-4
            static int SopranoNotes(Ripieno.Player.Engine.Midi.MidiSong song) => song.Events.Count(e =>
                e.Kind == Ripieno.Player.Engine.Midi.MidiSongEventKind.NoteOn && e.Data2 > 0 && song.TrackNames[e.Track] == ChoirParts.TrackName(ChoirVoice.Soprano));
            var refrain = session.Hymn!.Inner.Song;
            int inRefrain = SopranoNotes(refrain);
            Assert.True(inRefrain > 0);

            Assert.True(model.ChooseSection(3));   // «Il canto intero, come in Liturgia»
            Assert.True(model.Whole);
            Assert.Equal("–", model.FromText);
            var whole = session.Hymn!.Inner.Song;
            // Refrain then stanza: four bars of the six, the soprano in both
            Assert.True(whole.DurationSeconds >= refrain.DurationSeconds * 2 - 0.01);
            Assert.True(whole.DurationSeconds < refrain.DurationSeconds * 3);
            Assert.True(SopranoNotes(whole) > inRefrain);
            Assert.Equal(RehearsalModel.PlayResult.Played, model.Play());
            Assert.True(model.Playing);
            model.Stop();

            model.SetOrgan(false);                 // the parts alone: nothing of the organ is left
            var alone = session.Hymn!.Inner.Song;
            Assert.All(alone.Events.Where(e => e.Kind == Ripieno.Player.Engine.Midi.MidiSongEventKind.NoteOn), e => Assert.True(ChoirParts.IsPartTrack(alone.TrackNames[e.Track])));
            model.SetOrgan(true);

            model.Bars(3, 6);
            Assert.False(model.Whole);
            Assert.Equal((3, 6), (model.From, model.To));
        }
        finally { model.Close(); Delete(folder); }
    }

    [Fact]
    public void Bars_moved_in_a_row_reach_the_stand_once_and_a_part_of_the_canto_sets_both()
    {
        var canto = WithSections();
        canto.Transpose = 2;
        var (folder, package) = NewCanto(canto);
        var session = NewSession();
        var model = new RehearsalModel(session);
        try
        {
            Assert.Null(model.Open(package));
            var stand = session.Hymn;
            model.Bars(2, 6, apply: false);
            model.Bars(3, 6, apply: false);
            Assert.Same(stand, session.Hymn);   // nothing built yet
            Assert.Equal((3, 6), (model.From, model.To));
            model.ApplyBars();
            Assert.NotSame(stand, session.Hymn);
            stand = session.Hymn;
            model.ApplyBars();
            Assert.Same(stand, session.Hymn);   // nothing moved since

            Assert.True(model.HasSections);
            Assert.Equal(5, model.SectionAnswers().Length);   // every bar, two parts, the whole canto as in the Liturgia, «Annulla»
            Assert.True(model.ChooseSection(2));
            Assert.Equal((5, 6), (model.From, model.To));
            Assert.True(model.ChooseSection(1));
            Assert.Equal((3, 4), (model.From, model.To));
            Assert.False(model.ChooseSection(4));
            Assert.True(model.ChooseSection(0));
            Assert.Equal((1, 6), (model.From, model.To));

            // The range as it sounds, two semitones above the written notes
            Assert.Equal($"{RehearsalModel.PitchName(74)}–{RehearsalModel.PitchName(81)}", model.Part(ChoirVoice.Soprano).Detail);
            // A part sounds on another manual than the accompaniment's (the great, with its principal)
            // (which other one is not told here: the test session has no organ file, so no keyboard is known as the pedal)
            Assert.NotEqual("Great", model.Part(ChoirVoice.Soprano).Keyboard);
        }
        finally { model.Close(); Delete(folder); }
    }

    [Fact]
    public void A_part_starts_and_ends_on_its_beats_and_a_bar_moved_by_hand_goes_back_to_whole_bars()
    {
        var canto = WithSections();
        (canto.Sections[0].FromBeat, canto.Sections[0].ToBeat) = (4, 4);   // the refrain from the last beat of bar 3 to before that of bar 4
        canto.Sections[1].FromBar = 4;
        canto.Sections[1].FromBeat = 4;
        var (folder, package) = NewCanto(canto);
        var session = NewSession();
        var model = new RehearsalModel(session);
        try
        {
            Assert.Null(model.Open(package));
            model.SetOrgan(true);
            double Beats() { var song = session.Hymn!.Inner.Song; return song.Events.Max(e => e.Tick) / (double)song.Division; }
            Assert.Equal(24, Beats());
            Assert.True(model.ChooseSection(1));
            Assert.Equal((3, 4), (model.From, model.To));
            Assert.Equal(4, Beats());        // one beat of bar 3, three of bar 4
            Assert.Equal(4, session.ScoreShown!.Value.Song.Events.Max(e => e.Tick) / (double)session.ScoreShown.Value.Song.Division);
            Assert.True(model.ChooseSection(2));
            Assert.Equal(9, Beats());
            Assert.True(model.ChooseSection(1));
            model.Bars(3, 4);                // the same bars by hand: whole
            Assert.Equal(8, Beats());
        }
        finally { model.Close(); Delete(folder); }
    }
}
