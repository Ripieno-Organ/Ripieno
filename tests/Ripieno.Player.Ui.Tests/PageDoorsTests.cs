using Ripieno.Player.Services;
using Ripieno.Player.Views;
using Xunit;

namespace Ripieno.Player.Ui.Tests;

/// <summary>The one table of moving between the organ's pages (PageDoors): every button of the window asks it.</summary>
public sealed class PageDoorsTests
{
    private static readonly Door[] Others = [Door.Liturgy, Door.Rehearsal, Door.ReadAlong];

    private static DoorState Work(OpenWork w) => new(w, false, HymnOrigin.Liturgy, false);
    private static DoorState Music(HymnOrigin o, bool started = true) => new(OpenWork.None, started, o, true);

    [Fact]
    public void Nothing_open_opens_every_page()
    {
        foreach (var door in Enum.GetValues<Door>())
            Assert.Equal(Verdict.Open, PageDoors.Decide(new DoorState(OpenWork.None, false, HymnOrigin.Liturgy, false), door).Verdict);
    }

    [Fact]
    public void The_organ_is_always_free()
    {
        foreach (var w in Enum.GetValues<OpenWork>())
            Assert.Equal(Verdict.Open, PageDoors.Decide(Work(w), Door.Console).Verdict);
        Assert.Equal(Verdict.Open, PageDoors.Decide(Music(HymnOrigin.Canti), Door.Console).Verdict);
    }

    [Fact]
    public void The_bar_music_playing_holds_the_organist_to_the_console()
    {
        var playing = new DoorState(OpenWork.None, false, HymnOrigin.Bar, false, BarMusicPlaying: true);
        Assert.Equal(Verdict.Open, PageDoors.Decide(playing, Door.Console).Verdict);
        Assert.Equal(Verdict.Open, PageDoors.Decide(playing, Door.BarMusic).Verdict);
        foreach (var door in new[] { Door.Canti, Door.Liturgy, Door.Rehearsal, Door.Editor, Door.ReadAlong })
        {
            var a = PageDoors.Decide(playing, door);
            Assert.Equal(Verdict.Refuse, a.Verdict);
            Assert.Null(a.GoTo);   // already on the console: only told, one button
        }
    }

    [Fact]
    public void A_canto_open_lets_go_back_only_to_the_Canti()
    {
        Assert.Equal(Verdict.Open, PageDoors.Decide(Work(OpenWork.Canto), Door.Canti).Verdict);
        foreach (var door in Others.Append(Door.Editor))
        {
            var a = PageDoors.Decide(Work(OpenWork.Canto), door);
            Assert.Equal(Verdict.Refuse, a.Verdict);
            Assert.Equal(Door.Canti, a.GoTo);
        }
    }

    [Fact]
    public void The_Canti_editor_with_changes_comes_back_from_Canti_and_Editor()
    {
        Assert.Equal(Verdict.ResumeEditor, PageDoors.Decide(Work(OpenWork.CantiScore), Door.Canti).Verdict);
        Assert.Equal(Verdict.ResumeEditor, PageDoors.Decide(Work(OpenWork.CantiScore), Door.Editor).Verdict);
        foreach (var door in Others)
            Assert.Equal(Door.Canti, PageDoors.Decide(Work(OpenWork.CantiScore), door).GoTo);
    }

    [Fact]
    public void The_Canti_editor_saved_goes_straight_back_to_the_canto()
    {
        var a = PageDoors.Decide(Work(OpenWork.CantiScoreSaved), Door.Canti);
        Assert.Equal(Verdict.Open, a.Verdict);
        Assert.True(a.DropEditor);
        Assert.Equal(Verdict.ResumeEditor, PageDoors.Decide(Work(OpenWork.CantiScoreSaved), Door.Editor).Verdict);
        Assert.Equal(Verdict.Refuse, PageDoors.Decide(Work(OpenWork.CantiScoreSaved), Door.Liturgy).Verdict);
    }

    [Fact]
    public void A_score_being_written_holds_to_the_editor()
    {
        Assert.Equal(Verdict.ResumeEditor, PageDoors.Decide(Work(OpenWork.Score), Door.Editor).Verdict);
        foreach (var door in Others.Append(Door.Canti))
            Assert.Equal(Door.Editor, PageDoors.Decide(Work(OpenWork.Score), door).GoTo);
    }

    [Fact]
    public void Music_of_the_Canti_holds_to_the_Canti_for_every_page()
    {
        Assert.Equal(Verdict.Open, PageDoors.Decide(Music(HymnOrigin.Canti), Door.Canti).Verdict);
        foreach (var door in Others.Append(Door.Editor))
        {
            var a = PageDoors.Decide(Music(HymnOrigin.Canti), door);
            Assert.Equal(Verdict.Refuse, a.Verdict);
            Assert.Equal(Door.Canti, a.GoTo);
        }
    }

    [Fact]
    public void Music_of_the_Liturgia_holds_to_the_Liturgia_and_is_never_stopped_from_another_page()
    {
        Assert.Equal(Verdict.Open, PageDoors.Decide(Music(HymnOrigin.Liturgy), Door.Liturgy).Verdict);
        Assert.Equal(Verdict.Open, PageDoors.Decide(Music(HymnOrigin.Liturgy), Door.Console).Verdict);
        // «Pagina iniziale» too (review #8): from there a touch on an organ closes the one playing
        Assert.Equal(Verdict.Open, PageDoors.Decide(Music(HymnOrigin.Canti), Door.Home).Verdict);
        foreach (var door in new[] { Door.Canti, Door.Rehearsal, Door.Editor, Door.ReadAlong, Door.BarMusic, Door.Home })
        {
            var a = PageDoors.Decide(Music(HymnOrigin.Liturgy), door);
            Assert.Equal(Verdict.Refuse, a.Verdict);
            Assert.Equal(Door.Liturgy, a.GoTo);
        }
    }

    [Fact]
    public void A_canto_open_in_Prove_lets_go_to_the_organ_and_back_to_Prove_only()
    {
        Assert.Equal(Verdict.Open, PageDoors.Decide(Work(OpenWork.Rehearsal), Door.Console).Verdict);
        Assert.Equal(Verdict.Open, PageDoors.Decide(Work(OpenWork.Rehearsal), Door.Rehearsal).Verdict);
        foreach (var door in new[] { Door.Canti, Door.Liturgy, Door.Editor, Door.ReadAlong })
        {
            var a = PageDoors.Decide(Work(OpenWork.Rehearsal), door);
            Assert.Equal(Verdict.Refuse, a.Verdict);
            Assert.Equal(Door.Rehearsal, a.GoTo);
        }
    }

    [Fact]
    public void A_piece_on_the_stand_not_started_closes_only_editor_and_reading()
    {
        var loaded = Music(HymnOrigin.Liturgy, started: false);
        Assert.Equal(Verdict.Open, PageDoors.Decide(loaded, Door.Canti).Verdict);
        Assert.Equal(Verdict.Open, PageDoors.Decide(loaded, Door.Rehearsal).Verdict);
        Assert.Equal(Verdict.Refuse, PageDoors.Decide(loaded, Door.Editor).Verdict);
        Assert.Equal(Door.Rehearsal, PageDoors.Decide(Music(HymnOrigin.Rehearsal, started: false), Door.ReadAlong).GoTo);
    }

    /// <summary>6 Dec 2026, user: a canto open in the Canti and a MIDI loaded from the console's bar «non lo devi permettere».</summary>
    [Fact]
    public void The_bar_plays_its_own_music_only_when_nothing_else_is_open()
    {
        foreach (var w in Enum.GetValues<OpenWork>().Where(w => w != OpenWork.None))
            Assert.Equal(Verdict.Refuse, PageDoors.Decide(Work(w), Door.BarMusic).Verdict);
        foreach (var origin in new[] { HymnOrigin.Canti, HymnOrigin.Liturgy, HymnOrigin.Rehearsal })
            foreach (bool started in new[] { true, false })
            {
                var a = PageDoors.Decide(Music(origin, started), Door.BarMusic);
                Assert.Equal(Verdict.Refuse, a.Verdict);
                Assert.Equal(PageDoors.PageOf(origin), a.GoTo);
            }
        Assert.Equal(Door.Canti, PageDoors.Decide(Work(OpenWork.Canto), Door.BarMusic).GoTo);
    }
}
