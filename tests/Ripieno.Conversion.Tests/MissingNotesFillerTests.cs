using Ripieno.Conversion.Mapping;
using Ripieno.Core.Models.Go;

namespace Ripieno.Conversion.Tests;

/// <summary>Stop keys the rank has no pipe for, and pipes beyond GrandOrgue's ±1800 cents.</summary>
public class MissingNotesFillerTests
{
    /// <summary>A rank of real pipes on MIDI first..last, sample file named after the note.</summary>
    private static GoRank Rank(int first, int last)
    {
        var rank = new GoRank { Name = "Principal 8", FirstMidiNoteNumber = first };
        for (int m = first; m <= last; m++)
        {
            var pipe = new GoPipe { SamplePath = $"{m:D3}.wav" };
            pipe.Releases.Add(new GoPipeRelease { SamplePath = $"rel{m:D3}.wav" });
            rank.Pipes.Add(pipe);
        }
        rank.NumberOfLogicalPipes = rank.Pipes.Count;
        return rank;
    }

    private static GoPipe At(GoRank rank, int midi) => rank.Pipes[midi - rank.FirstMidiNoteNumber];

    [Fact]
    public void Off_LeavesTheRankAsItIs()
    {
        var rank = Rank(36, 91);
        var r = MissingNotesFiller.Complete(rank, 36, 96, MissingNotesMode.Off);

        Assert.Equal(0, r.FilledNotes);
        Assert.Equal(56, rank.Pipes.Count);
        Assert.Empty(r.Twins);
    }

    [Fact]
    public void Transpose_RetunesTheNearestPipe()
    {
        var rank = Rank(36, 91);
        var r = MissingNotesFiller.Complete(rank, 36, 96, MissingNotesMode.Transpose);

        Assert.Equal(5, r.FilledNotes);
        Assert.Equal(61, rank.NumberOfLogicalPipes);
        Assert.Equal("091.wav", At(rank, 96).SamplePath);
        Assert.Equal(500f, At(rank, 96).PitchTuning);
        Assert.Equal(61, rank.Pipes[^1].PipeNumber);
        // A copy, not the same object: tuning the new note must not retune the real one
        Assert.Equal(0f, At(rank, 91).PitchTuning);
        Assert.NotSame(At(rank, 91).Releases, At(rank, 96).Releases);
    }

    [Fact]
    public void Transpose_NeverGoesBeyondAnOctave()
    {
        var rank = Rank(36, 60);
        MissingNotesFiller.Complete(rank, 36, 96, MissingNotesMode.Transpose);

        Assert.Equal(1200f, At(rank, 72).PitchTuning);           // an octave above the last pipe
        Assert.Equal("060.wav", At(rank, 73).SamplePath);        // then it repeats note 61 (= 60 + 100)
        Assert.Equal(100f, At(rank, 73).PitchTuning);
        Assert.All(rank.Pipes, p => Assert.InRange(p.PitchTuning, -1200f, 1200f));
    }

    [Fact]
    public void OctaveRepeat_PlaysThePipeAnOctaveBelowForTheTreble_AndAboveForTheBass()
    {
        var rank = Rank(41, 91);
        var r = MissingNotesFiller.Complete(rank, 36, 96, MissingNotesMode.OctaveRepeat);

        Assert.Equal(10, r.FilledNotes);
        Assert.Equal(36, rank.FirstMidiNoteNumber);
        Assert.Equal("084.wav", At(rank, 96).SamplePath);
        Assert.Equal(0f, At(rank, 96).PitchTuning);
        Assert.Equal("048.wav", At(rank, 36).SamplePath);
        Assert.Equal(0f, At(rank, 36).PitchTuning);
    }

    [Fact]
    public void PipeBeyond1800Cents_MovesToATwinRankThatCarriesTheRest()
    {
        // SP Modern: Hauptwerk plays MIDI 79 from sample 60, +1900 cents
        var rank = Rank(36, 79);
        At(rank, 79).PitchTuning = 1900f;
        var r = MissingNotesFiller.Complete(rank, 36, 79, MissingNotesMode.Transpose);

        Assert.True(At(rank, 79).IsDummy);
        var twin = Assert.Single(r.Twins);
        Assert.Equal(1800f, twin.PitchTuning);
        Assert.Equal(79, twin.FirstMidiNoteNumber);
        Assert.Equal(100f, twin.Pipes[0].PitchTuning);
        Assert.Equal("Principal 8 (+18)", twin.Name);
        Assert.Equal(1, r.MovedPipes);
    }

    [Fact]
    public void PipeBeyond1800Cents_IsRescuedAlsoWithMissingNotesOff()
    {
        // 8 Nov 2026: composite organs (SP Great Romantic) extend ranks this way and Hauptwerk plays those pipes
        var rank = Rank(36, 79);
        At(rank, 79).PitchTuning = 1900f;
        var r = MissingNotesFiller.Complete(rank, 36, 96, MissingNotesMode.Off);

        Assert.Equal(0, r.FilledNotes);
        Assert.Equal(1, r.MovedPipes);
        Assert.Equal(1800f, Assert.Single(r.Twins).PitchTuning);
    }

    [Fact]
    public void PipeBeyond3600Cents_StaysSilent()
    {
        var rank = Rank(36, 60);
        At(rank, 60).PitchTuning = 3700f;
        var r = MissingNotesFiller.Complete(rank, 36, 60, MissingNotesMode.Transpose);

        Assert.True(At(rank, 60).IsDummy);
        Assert.Equal(1, r.LostPipes);
        Assert.Empty(r.Twins);
    }
}
