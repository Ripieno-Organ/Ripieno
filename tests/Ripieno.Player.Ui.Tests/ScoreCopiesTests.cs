using System.IO;
using System.Xml.Linq;
using Ripieno.Player.Services;
using Ripieno.ScoreWriter.IO;
using Ripieno.ScoreWriter.Model;

namespace Ripieno.Player.Ui.Tests;

/// <summary>The score being written copied by itself (30 Dec 2026): there after a Ripieno that ended badly, gone once saved.</summary>
[Collection("Copie di partiture")]
public sealed class ScoreCopiesTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "RipienoScoreCopies-" + Guid.NewGuid().ToString("N"));

    public ScoreCopiesTests() => ScoreCopies.Folder = Path.Combine(_dir, "Partiture non salvate");

    public void Dispose()
    {
        ScoreCopies.Folder = null;
        ScoreCopies.Live.Clear();
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    private static XDocument Music(string title, int bars = 3) => MusicXmlWriter.Build(Score.Create(0, title, "", 0, new TimeSig(), bars));

    /// <summary>Ripieno closed by itself: the next one knows none of the scores that were open.</summary>
    private static void Crash() => ScoreCopies.Live.Clear();

    [Fact]
    public async Task A_score_not_saved_is_found_whole_by_the_next_Ripieno()
    {
        var copy = new ScoreCopy();
        await copy.Keep(Music("Prova"), "Prova", @"X:\mia.musicxml", null);
        await copy.Keep(Music("Prova", 7), "Prova", @"X:\mia.musicxml", null);
        Assert.Empty(ScoreCopies.Left());   // open now: not one that was left
        Crash();
        var kept = Assert.Single(ScoreCopies.Left());
        Assert.Equal(("Prova", @"X:\mia.musicxml", null), (kept.Title, kept.File, kept.Canto));
        Assert.Equal(7, MusicXmlReader.Load(ScoreCopies.MusicOf(kept)).Measures.Count);
    }

    [Fact]
    public async Task Saved_or_let_go_nothing_is_left_not_even_a_copy_still_being_written()
    {
        var copy = new ScoreCopy();
        await copy.Keep(Music("Prova"), "Prova", null, null);
        var late = copy.Keep(Music("Prova", 9), "Prova", null, null);
        copy.Drop();
        await late;
        Crash();
        Assert.Empty(ScoreCopies.Left());
        Assert.Empty(Directory.GetFiles(ScoreCopies.Folder!));
        await copy.Keep(Music("Prova", 9), "Prova", null, null);   // changed again after «Salva»: copied again
        Crash();
        Assert.Single(ScoreCopies.Left());
    }

    [Fact]
    public async Task A_score_taken_up_again_keeps_its_copy_until_it_is_saved()
    {
        await new ScoreCopy().Keep(Music("Santo"), "Santo", null, "Santo");
        Crash();
        var kept = Assert.Single(ScoreCopies.Left());
        Assert.Equal("Santo", kept.Canto);
        var next = new ScoreCopy();
        next.Adopt(kept);
        Assert.Empty(ScoreCopies.Left());
        Crash();                              // closed badly once more, before any change
        Assert.Single(ScoreCopies.Left());
        next.Drop();
        Assert.Empty(ScoreCopies.Left());
    }

    [Fact]
    public async Task The_user_is_told_once_and_a_damaged_card_stops_nothing()
    {
        await new ScoreCopy().Keep(Music("Uno"), "Uno", null, null);
        await new ScoreCopy().Keep(Music("Due"), "Due", null, null);
        File.WriteAllText(Path.Combine(ScoreCopies.Folder!, "rotta.json"), "{ rotta");
        Crash();
        Assert.Equal(["Due", "Uno"], ScoreCopies.TakeUntold().Select(k => k.Title));
        Assert.Empty(ScoreCopies.TakeUntold());
        var left = ScoreCopies.Left();
        Assert.Equal(2, left.Count);          // told, and still there to be taken up
        ScoreCopies.Delete(left[0]);
        Assert.Equal("Uno", Assert.Single(ScoreCopies.Left()).Title);
    }

    [Fact]
    public async Task A_tool_or_a_test_writes_nothing()
    {
        ScoreCopies.Folder = null;
        var copy = new ScoreCopy();
        await copy.Keep(Music("Prova"), "Prova", null, null);
        copy.Drop();
        Assert.Empty(ScoreCopies.Left());
        Assert.False(Directory.Exists(_dir));
    }
}
