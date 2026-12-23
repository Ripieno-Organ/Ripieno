using Ripieno.Core.Models.Go;
using Ripieno.Player.Engine.Samples;
using Ripieno.Player.Engine.Sound;

namespace Ripieno.Player.Tests;

/// <summary>The level of an organ measured on its own full organ (<see cref="OrganLevel"/>).</summary>
public class OrganLevelTests
{
    /// <summary>One manual from middle C, <paramref name="stops"/> stops whose every pipe is the same sine of this amplitude.</summary>
    private static (GoOrgan Odf, OrganSound Sound) Organ(int stops, double amplitude)
    {
        var sample = WavLoader.Decode(TestWav.Sine(480, 1.0, amplitude: amplitude, loops: [(4800, 43199)]));
        var organ = new GoOrgan { ChurchName = "Level test", HasPedals = false };
        organ.WindchestGroups.Add(new GoWindchestGroup { Name = "Main" });
        var manual = new GoManual { Name = "Great", NumberOfLogicalKeys = 13, NumberOfAccessibleKeys = 13, FirstAccessibleKeyMIDINoteNumber = 60 };
        var pipes = new List<PipeSound?>();
        for (int s = 1; s <= stops; s++)
        {
            var rank = new GoRank { Name = "R" + s, NumberOfLogicalPipes = 13 };
            for (int p = 1; p <= 13; p++)
            {
                rank.Pipes.Add(new GoPipe { PipeNumber = p, SamplePath = "a.wav" });
                pipes.Add(new PipeSound { Attacks = [new AttackSection { Sample = sample }], Releases = [], Gain = 1, MidiKey = 59 + p });
            }
            organ.Ranks.Add(rank);
            var stop = new GoStop { Name = "Stop " + s, NumberOfAccessiblePipes = 13 };
            stop.RankRefs.Add(new GoStopRankRef { RankNumber = s });
            manual.Stops.Add(stop);
        }
        organ.Manuals.Add(manual);
        return (organ, new OrganSound { Pipes = pipes.ToArray(), WindchestCount = 1, WindchestTremulants = [[]] });
    }

    [Fact]
    public void The_correction_only_ever_lowers_and_brings_the_full_organ_under_the_limiter()
    {
        // A full organ peaking at 8 with the volume at 1 is at 2 (+6 dBFS) at the normal volume: down to -3 dBFS
        Assert.Equal(-9.0, OrganLevel.TrimDb(8), 1);
        // One that stays under the target is left alone, however soft
        Assert.Equal(0, OrganLevel.TrimDb(2));
        Assert.Equal(0, OrganLevel.TrimDb(0.01));
        // Never more than the limit, and nothing when it could not be measured
        Assert.Equal(-OrganLevel.MaxTrimDb, OrganLevel.TrimDb(1e6));
        Assert.Equal(0, OrganLevel.TrimDb(double.NaN));
        Assert.Equal(0, OrganLevel.TrimDb(0));
    }

    [Fact]
    public void The_same_level_raises_a_quiet_organ_and_lowers_a_loud_one_with_the_peak_kept_clear()
    {
        double target = OrganLevel.TargetRmsDb;
        // A quiet organ comes up to the target loudness, a loud one comes down to it
        Assert.Equal(6, OrganLevel.EvenTrimDb(target - 6 + 8, target - 6), 1);
        Assert.Equal(-5, OrganLevel.EvenTrimDb(target + 5 + 8, target + 5), 1);
        // Raising stops where the full organ's peak would pass the ceiling
        Assert.Equal(2, OrganLevel.EvenTrimDb(OrganLevel.PeakCeilingDb - 2, target - 10), 1);
        // An organ already at the target loudness, or louder, comes down as far as its peak asks: the tutti stays under the limiter
        Assert.Equal(-4, OrganLevel.EvenTrimDb(OrganLevel.PeakCeilingDb + 4, target), 1);
        Assert.Equal(-9, OrganLevel.EvenTrimDb(OrganLevel.PeakCeilingDb + 9, target + 5), 1);
        // Never more than the limits either way
        Assert.Equal(OrganLevel.MaxRaiseDb, OrganLevel.EvenTrimDb(-80, -90));
        Assert.Equal(-OrganLevel.MaxTrimDb, OrganLevel.EvenTrimDb(40, 30));
        // The older way (switch off) and an organ not measured yet
        Assert.Equal(-4, OrganLevel.PlayTrimDb(false, 1, target - 10, -4));
        Assert.Equal(-4, OrganLevel.PlayTrimDb(false, OrganLevel.TargetDb + 4, null, null));
        Assert.Equal(0, OrganLevel.PlayTrimDb(true, null, null, null));
        Assert.Equal(6, OrganLevel.PlayTrimDb(true, target - 6 + 8, target - 6, 0), 1);
    }

    [Fact]
    public void The_Principale_alone_counts_for_half_of_the_level()
    {
        double target = OrganLevel.TargetRmsDb, stopTarget = OrganLevel.TargetStopRmsDb;
        // Full organ on target, Principale 8 dB under its own: raised by half of it
        Assert.Equal(4, OrganLevel.EvenTrimDb(-30, target, stopTarget - 8), 1);
        // Principale too loud for its organ: lowered by half
        Assert.Equal(-3, OrganLevel.EvenTrimDb(-30, target, stopTarget + 6), 1);
        // A yardstick far under the full organ (a half stop) is ignored
        Assert.Equal(0, OrganLevel.EvenTrimDb(-30, target, target - 50), 1);
        // The peak ceiling still rules
        Assert.Equal(2, OrganLevel.EvenTrimDb(OrganLevel.PeakCeilingDb - 2, target, stopTarget - 10), 1);
    }

    [Theory]
    [InlineData("Principal 8' Bas", true)]
    [InlineData("PRINCIPAL 8 fot Bass", true)]
    [InlineData("Ped Octavbass 8", false)]
    [InlineData("Subbass 16", false)]
    [InlineData("Principal 8' Diskant", false)]
    public void A_bass_half_is_told_by_the_word_after_the_footage(string name, bool bassHalf) =>
        Assert.Equal(bassHalf, Ripieno.Player.Engine.Liturgy.HymnRegistration.IsBassHalf(name));

    [Fact]
    public void The_full_organ_is_every_stop_under_a_chord_on_each_manual()
    {
        // Two stops, a four-note chord, every pipe the same sine in step: 8 pipes of 0.9 add up (the wind sags a little)
        var loud = Organ(stops: 2, amplitude: 0.9);
        double peak = OrganLevel.FullOrganPeak(loud.Odf, loud.Sound, 48000);
        Assert.InRange(peak, 8 * 0.9 * 0.9, 8 * 0.9 * 1.02);
        // On every core, as at the end of a loading, it is the same measure
        Assert.Equal(peak, OrganLevel.FullOrganPeak(loud.Odf, loud.Sound, 48000, mixThreads: 0), 3);
        Assert.InRange(OrganLevel.TrimDb(peak), -8.2, -7.2);
    }

    [Fact]
    public void The_reference_stop_is_the_principal_alone_under_the_same_chord()
    {
        // Three stops; the second is the Principale 8': four pipes of it, whatever the others are
        var organ = Organ(stops: 3, amplitude: 0.5);
        organ.Odf.Manuals[0].Stops[0].Name = "Flauto 4";
        organ.Odf.Manuals[0].Stops[1].Name = "Principale 8";
        organ.Odf.Manuals[0].Stops[2].Name = "Bordone 8";
        var (level, stop) = OrganLevel.ReferenceStopLevel(organ.Odf, organ.Sound, 48000);
        Assert.Equal("Principale 8", stop);
        Assert.InRange(level.Peak, 4 * 0.5 * 0.9, 4 * 0.5 * 1.02);
        Assert.InRange(level.Rms, level.Peak / 2, level.Peak);
        // A third of the full organ (twelve pipes)
        Assert.Equal(3, OrganLevel.FullOrganLevel(organ.Odf, organ.Sound, 48000).Peak / level.Peak, 1);

        // No principal: any 8' flue; only a reed at 8': no yardstick
        organ.Odf.Manuals[0].Stops[1].Name = "Ottava 4";
        Assert.Equal("Bordone 8", OrganLevel.ReferenceStopLevel(organ.Odf, organ.Sound, 48000).Stop);
        organ.Odf.Manuals[0].Stops[2].Name = "Tromba 8";
        var none = OrganLevel.ReferenceStopLevel(organ.Odf, organ.Sound, 48000);
        Assert.Null(none.Stop);
        Assert.False(none.Level.Measured);
    }

    [Fact]
    public void A_soft_organ_keeps_its_level()
    {
        var soft = Organ(stops: 1, amplitude: 0.2);
        double peak = OrganLevel.FullOrganPeak(soft.Odf, soft.Sound, 48000);
        Assert.InRange(peak, 4 * 0.2 * 0.9, 4 * 0.2 * 1.02);
        Assert.Equal(0, OrganLevel.TrimDb(peak));
    }

    [Fact]
    public void A_measure_told_to_stop_gives_nothing()
    {
        var organ = Organ(stops: 1, amplitude: 0.5);
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();
        Assert.True(double.IsNaN(OrganLevel.FullOrganPeak(organ.Odf, organ.Sound, 48000, cancel: cancel.Token)));
    }
}
