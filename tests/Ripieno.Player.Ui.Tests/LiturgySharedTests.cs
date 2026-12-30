using System.IO;
using Ripieno.Player.Engine.Liturgy;
using Ripieno.Player.Engine.Model;
using Ripieno.Player.Services;
using Ripieno.Player.Views;
using Xunit;

namespace Ripieno.Player.Ui.Tests;

/// <summary>
/// What the Liturgia and «Prove» decide without drawing (OrganistStand, RehearsalModel, the shared halves of the boxes in
/// LiturgyChoices.cs): the one source of the WPF pages and the Avalonia ones (19 Nov 2026).
/// </summary>
public class LiturgySharedTests
{
    private static OrganSession NewSession() =>
        TestSupport.Session(new OrganController(TestSupport.TestOrgan(), new TestSupport.Silent()));

    private static Repertoire Sample() => Celebrations.NewRepertoire("Prova", Celebrations.Find("Avvento")!);

    [Fact]
    public void A_stanza_chip_leaves_out_and_back_but_one_always_stays_sung()
    {
        var stand = new OrganistStand(NewSession(), Sample());
        var item = new RepertoireItem { Moment = "Ingresso" };
        Assert.True(stand.ToggleStanza(item, 1, 3));
        Assert.Equal([1], item.SkipStanzas);
        Assert.Equal(2, item.Verses);
        Assert.True(stand.ToggleStanza(item, 3, 3));
        Assert.Equal([1, 3], item.SkipStanzas);
        Assert.Equal(1, item.Verses);
        Assert.False(stand.ToggleStanza(item, 2, 3));   // the last one sung stays
        Assert.Equal([1, 3], item.SkipStanzas);
        Assert.True(stand.ToggleStanza(item, 1, 3));    // lit again
        Assert.Equal([3], item.SkipStanzas);
        Assert.Equal(2, item.Verses);
    }

    [Fact]
    public void A_song_archive_on_another_computer_is_warned_about()
    {
        // review #14: in the Liturgia every canto is read from the archive when it goes on the stand
        Assert.Null(GeneralSettings.NetworkSongsNotice(null));
        Assert.Null(GeneralSettings.NetworkSongsNotice(Path.GetTempPath()));
        if (OperatingSystem.IsWindows())   // a path of Windows: elsewhere it is no network folder
            Assert.NotNull(GeneralSettings.NetworkSongsNotice(@"\\server\canti\Archivio"));
    }

    [Fact]
    public void A_canto_a_risposta_that_waits_is_still_open_for_the_whole_program()
    {
        // 19 Dec 2026: while the psalm waited for the reading the bar and the other pages took it for closed
        string folder = Path.Combine(Path.GetTempPath(), "ripieno-answer-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            string file = Path.Combine(folder, "Salmo.musicxml");
            File.WriteAllBytes(file, TestSupport.Satb());
            var session = NewSession();
            var repertoire = Sample();
            var item = repertoire.Items[0];
            item.Path = file;
            item.Moment = "Salmo";
            var stand = new OrganistStand(session, repertoire);
            Assert.Null(stand.PutOnStand(item));
            Assert.True(session.HymnAnswers);
            Assert.False(session.StandPieceStarted);
            session.HymnSpeed = 1.5;
            stand.Intone();
            SpinWait.SpinUntil(() => session.HymnUnderway, 3000);
            stand.Look();   // the page sees it playing
            Assert.True(SpinWait.SpinUntil(() => session.Hymn is { Finished: true }, 60000));
            Assert.True(session.HymnAwaitsAnswer);
            Assert.True(session.StandPieceStarted);   // the bar stays locked, «Liturgia» red, Canti and Prove ask first
            Assert.True(stand.Answering);
            Assert.True(stand.Holding);
            Assert.False(stand.Look().RowsChanged);   // not counted yet
            stand.StopNow();
            Assert.False(session.HymnAwaitsAnswer);
            Assert.False(session.StandPieceStarted);
            Assert.True(stand.Look().RowsChanged);    // «Ferma ora» counts it
            Assert.False(stand.Holding);
        }
        finally { try { Directory.Delete(folder, true); } catch (IOException) { } }
    }

    [Fact]
    public void A_canto_playing_holds_the_repertoire_and_delete_does_not_stop_it()
    {
        // Liturgia review #2 (19 Dec 2026): changing or deleting the repertoire mid canto emptied the stand or stopped the music
        string folder = Path.Combine(Path.GetTempPath(), "ripieno-held-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            string file = Path.Combine(folder, "Lodate-Dio.musicxml");
            File.WriteAllBytes(file, TestSupport.Satb());
            var session = NewSession();
            session.Settings.TransposeSemitones = 2;
            Assert.Equal(2, session.SongTranspose);   // nothing on the stand: a file of the bar follows the transposer
            var repertoire = Sample();
            var item = repertoire.Items[0];
            item.Path = file;
            var stand = new OrganistStand(session, repertoire);
            Assert.False(stand.Holding);
            Assert.Null(stand.PutOnStand(item));
            Assert.False(stand.Holding);       // on the stand, not started: the repertoire may still change
            // review #5: the transposer of the top bar never moves a canto, and cannot change while one is under way
            Assert.Equal(0, session.SongTranspose);
            Assert.False(stand.Look().LastOn);   // review #10: «Ultima strofa» and «Ancora una strofa» only once it has started
            stand.Intone();
            SpinWait.SpinUntil(() => session.HymnUnderway, 3000);
            Assert.True(session.HymnUnderway);
            Assert.True(session.TransposeHeld);
            Assert.False(session.SetTranspose(3));
            // reviews #6 and #7: the speed of the stand is for this performance, never saved; no reset while it plays
            stand.ChangeSpeed(-0.1);
            Assert.Equal(0.9, session.HymnSpeed, 2);
            Assert.Equal(1, item.Speed, 2);
            stand.ResetSpeed();
            Assert.Equal(0.9, session.HymnSpeed, 2);
            Assert.Equal(2, session.Settings.TransposeSemitones);
            Assert.True(stand.Holding);
            stand.Delete();
            Assert.True(session.HymnUnderway); // nothing stopped
            Assert.False(stand.MomentsChanged());
            Assert.Same(item, stand.OnStand);
            // review #3: «Ferma ora» is there at the very start only, and a canto stopped there is not played
            var playing = stand.Look();
            Assert.True(playing.StopOn);
            stand.StopNow();
            SpinWait.SpinUntil(() => !stand.Holding, 3000);
            Assert.False(stand.Holding);
            var stopped = stand.Look();
            Assert.False(stopped.RowsChanged);
            Assert.Equal(0, item.PlayedToday(DateTime.Today));
            Assert.True(stopped.IntoneOn);     // it can start again at once
            Assert.False(stopped.StopOn);
        }
        finally { try { Directory.Delete(folder, true); } catch (IOException) { } }
    }

    [Fact]
    public void Leaving_out_every_stanza_keeps_the_first()
    {
        var stand = new OrganistStand(NewSession(), Sample());
        var item = new RepertoireItem { Moment = "Ingresso" };
        stand.SetSkipped(item, [1, 2, 3], 3);
        Assert.Equal([2, 3], item.SkipStanzas);
        Assert.Equal(1, item.Verses);
    }

    [Fact]
    public void Repeats_go_round_one_to_four_and_the_usual_count_is_not_written()
    {
        var stand = new OrganistStand(NewSession(), Sample());
        var item = new RepertoireItem { Moment = "Ingresso" };
        int usual = RepertoireItem.DefaultRepeats("Ingresso");
        var seen = new List<int>();
        for (int i = 0; i < RepertoireItem.MaxRepeats; i++)
        {
            stand.NextRepeats(item);
            seen.Add(item.EffectiveRepeats);
            Assert.Equal(item.EffectiveRepeats == usual ? null : item.EffectiveRepeats, item.Repeats);
        }
        Assert.Equal(Enumerable.Range(1, RepertoireItem.MaxRepeats).OrderBy(n => n), seen.OrderBy(n => n));
        Assert.Equal("1 volta", OrganistStand.RepeatsText(new RepertoireItem { Moment = "Ingresso", Repeats = 1 }));
    }

    [Fact]
    public void A_row_says_what_is_chosen_and_how_far_it_was_played_today()
    {
        var stand = new OrganistStand(NewSession(), Sample());
        var empty = stand.Row(new RepertoireItem { Moment = "Salmo" });
        Assert.False(empty.Has);
        Assert.Equal("—", empty.Title);
        Assert.Equal("Scegli canto…", empty.Choose);

        var item = new RepertoireItem { Moment = "Alleluia", Path = Path.Combine(Path.GetTempPath(), "nessuno.mid"), Repeats = 2 };
        item.MarkPlayed(DateTime.Today);
        var half = stand.Row(item);
        Assert.Equal("1/2", half.Tick);
        Assert.False(half.Done);
        Assert.True(half.InfoWarns);   // not a confirmed canto: to set up in «Canti»
        stand.ToggleDone(item);
        Assert.Equal("✓", stand.Row(item).Tick);
        stand.ToggleDone(item);
        Assert.Equal("", stand.Row(item).Tick);
    }

    [Fact]
    public void An_empty_stand_offers_one_start_when_some_canto_is_chosen()
    {
        var repertoire = Sample();
        var stand = new OrganistStand(NewSession(), repertoire);
        var look = stand.Look();
        Assert.True(look.Empty);
        Assert.False(look.StartShown);
        Assert.False(look.IntoneOn);   // nothing chosen yet
        Assert.NotEqual("", look.State);
        repertoire.Items[0].Path = "x.mid";
        look = stand.Look();
        Assert.True(look.IntoneOn);
        Assert.False(look.MoreOn || look.LastOn || look.CloseOn || look.StopOn);
        Assert.Same(repertoire.Items[0], stand.FirstToPlay());
    }

    [Fact]
    public void A_sample_repertoire_is_renamed_in_memory_with_a_safe_name()
    {
        var stand = new OrganistStand(NewSession(), Sample());
        Assert.Equal("Natale24", stand.Rename("  Natale/24 "));   // trimmed, no character a file name cannot hold
        Assert.Equal("Natale24", stand.Repertoire.Name);
        Assert.Null(stand.Rename("Natale24"));   // nothing changed
        Assert.Null(stand.Create("  ", Celebrations.All[0]));
        Assert.Equal("2:05", OrganistStand.Clock(125.2));
    }

    [Fact]
    public void The_catalogue_offers_only_the_celebrations_moments_once()
    {
        var advent = Celebrations.Find("Avvento")!;
        var repertoire = Celebrations.NewRepertoire("Prova", advent);
        var offers = MomentsEditor.Catalogue(advent, repertoire.Items).SelectMany(p => p.Offers).ToList();
        Assert.DoesNotContain(offers, o => o.Moment == "Gloria");   // Advent: no Gloria
        var ingresso = offers.Single(o => o.Moment == "Ingresso");
        Assert.False(ingresso.Can);
        Assert.StartsWith("✓", ingresso.Text);
        Assert.False(MomentsEditor.AddOther(advent, repertoire.Items, "  "));
        Assert.True(MomentsEditor.AddOther(advent, repertoire.Items, "Benedizione delle corone"));
        Assert.Contains(repertoire.Items, i => i.Moment == "Benedizione delle corone");
        var same = advent;
        Assert.Null(MomentsEditor.ChangeTo(repertoire, ref same, advent, out bool changed));
        Assert.False(changed);
    }
    [Fact]
    public void Prove_bars_push_each_other_and_speed_stays_between_half_and_six_fifths()
    {
        string folder = Path.Combine(Path.GetTempPath(), "ripieno-prove-model-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            string loose = Path.Combine(folder, "Lodate-Dio.musicxml");
            File.WriteAllBytes(loose, TestSupport.Satb());
            var session = NewSession();
            var model = new RehearsalModel(session);
            Assert.Equal(RehearsalModel.PlayResult.NoCanto, model.Play());
            Assert.Null(model.Open(CantoPackage.FromLooseFile(loose)));
            Assert.True(model.HasCanto);
            Assert.Equal(6, model.BarCount);
            Assert.Equal((1, 6), (model.From, model.To));
            model.Bars(5, 6);
            model.Bars(5, 3);          // the last bar moved before the first: the first follows it
            Assert.Equal((3, 3), (model.From, model.To));
            model.Bars(4, 3);          // the first bar moved after the last: the last follows it
            Assert.Equal((4, 4), (model.From, model.To));
            for (int i = 0; i < 20; i++) model.StepSpeed(-0.05);
            Assert.Equal("50%", model.SpeedText);
            for (int i = 0; i < 30; i++) model.StepSpeed(0.05);
            Assert.Equal("120%", model.SpeedText);
            model.ResetSpeed();
            Assert.Equal("100%", model.SpeedText);
            Assert.True(model.Part(ChoirVoice.Soprano).Has);
            Assert.Equal("Do3", RehearsalModel.PitchName(60));   // the middle C, as in Italy
            model.Close();
            Assert.False(model.HasCanto);   // «Chiudi il canto» frees the other pages
        }
        finally { try { Directory.Delete(folder, true); } catch (IOException) { } }
    }
}
