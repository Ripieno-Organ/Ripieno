using Ripieno.Player.Engine.Liturgy;

namespace Ripieno.Player.Tests;

/// <summary>«A risposta» (19 Dec 2026): the Salmo and the Preghiera dei fedeli wait after each pass unless the canto says otherwise.</summary>
public class CantoResponsorialTests
{
    [Fact]
    public void The_psalm_and_the_prayer_of_the_faithful_answer_by_default_other_moments_do_not()
    {
        Assert.True(Canto.Answers(new Canto(), "Salmo"));
        Assert.True(Canto.Answers(new Canto(), "preghiera dei fedeli"));
        Assert.True(Canto.Answers(null, "Salmo"));   // a file without a canto follows its moment too
        Assert.False(Canto.Answers(new Canto(), "Ingresso"));
        Assert.False(Canto.Answers(new Canto(), null));
    }

    [Fact]
    public void The_canto_choice_wins_and_an_organ_piece_never_answers()
    {
        Assert.False(Canto.Answers(new Canto { Responsorial = false }, "Salmo"));
        Assert.True(Canto.Answers(new Canto { Responsorial = true }, "Agnello di Dio"));
        Assert.False(Canto.Answers(new Canto { Responsorial = true, MusicOnly = true }, "Salmo"));
    }

    [Fact]
    public void The_choice_is_saved_in_the_canto()
    {
        var read = Canto.FromJson(new Canto { Responsorial = true }.ToJson());
        Assert.True(read!.Responsorial);
        Assert.Null(Canto.FromJson(new Canto().ToJson())!.Responsorial);
    }
}
