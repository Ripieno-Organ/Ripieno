using System.Text.Json;
using Ripieno.Core.Models.Go;
using Ripieno.Player.Engine.Model;

namespace Ripieno.Player.Tests;

/// <summary>The setter: Set + piston stores, export/import keeps what was stored across runs.</summary>
public class CombinationMemoryTests
{
    private sealed class NullSink : IPipeSink
    {
        public void PipeOn(int pipe) { }
        public void PipeOff(int pipe) { }
    }

    /// <summary>
    /// Pedal (Subbass), Great (Principal, Octave, coupler Sw/Gt, coupler Gt 4', tremulant 1), Swell (Gedackt);
    /// one general and one divisional per manual, all empty in the ODF.
    /// </summary>
    private static GoOrgan TestOrgan()
    {
        var organ = new GoOrgan { HasPedals = true, ChurchName = "Test" };
        organ.WindchestGroups.Add(new GoWindchestGroup());
        var rank = new GoRank { Name = "R", NumberOfLogicalPipes = 61 };
        for (int i = 1; i <= 61; i++) rank.Pipes.Add(new GoPipe { PipeNumber = i, SamplePath = $"p{i}.wav" });
        organ.Ranks.Add(rank);

        var pedal = new GoManual { Name = "Pedal" };
        pedal.Stops.Add(Stop("Subbass 16"));
        var great = new GoManual { Name = "Great" };
        great.Stops.Add(Stop("Principal 8"));
        great.Stops.Add(Stop("Octave 4"));
        great.Couplers.Add(new GoCoupler { Name = "Sw/Gt", DestinationManual = 2, NumberOfKeys = 127 });
        great.Couplers.Add(new GoCoupler { Name = "Gt 4", DestinationManual = 1, DestinationKeyshift = 12, NumberOfKeys = 127 });
        great.TremulantRefs.Add(1);
        var swell = new GoManual { Name = "Swell" };
        swell.Stops.Add(Stop("Gedackt 8"));
        organ.Manuals.Add(pedal);
        organ.Manuals.Add(great);
        organ.Manuals.Add(swell);
        organ.Tremulants.Add(new GoTremulant { Name = "Tremulant" });

        organ.Generals.Add(new GoGeneral { Name = "G1" });
        organ.Generals.Add(new GoGeneral { Name = "G2" });
        foreach (var m in organ.Manuals) m.Divisionals.Add(new GoDivisional { Name = "D1" });
        return organ;
    }

    private static GoStop Stop(string name)
    {
        var s = new GoStop { Name = name, NumberOfAccessiblePipes = 61 };
        s.RankRefs.Add(new GoStopRankRef { RankNumber = 1, FirstPipeNumber = 1, FirstAccessibleKeyNumber = 1 });
        return s;
    }

    private static OrganController Build(GoOrgan odf)
    {
        var organ = new OrganController(odf, new NullSink());
        organ.Start();
        return organ;
    }

    private static void Store(OrganController organ, Action press)
    {
        organ.SetMode = true;
        press();
        organ.SetMode = false;
    }

    private static void ClearAll(OrganController organ)
    {
        foreach (var d in organ.AllDrawstops) d.Set(false);
    }

    [Fact]
    public void A_piston_pressed_in_set_mode_stores_and_does_not_recall()
    {
        var odf = TestOrgan();
        odf.Generals[0].StopRefs.Add(new GoGeneralRef { ManualIndex = 1, Index = 1, IsOn = true });
        var organ = Build(odf);
        organ.Manuals[2].Stops[0].Set(true);

        organ.SetMode = true;
        organ.RecallGeneral(1);

        Assert.False(organ.Manuals[1].Stops[0].IsEngaged); // the ODF general was not recalled
        Assert.True(organ.Manuals[2].Stops[0].IsEngaged);
    }

    [Fact]
    public void A_stored_general_replaces_the_ODF_one_with_the_whole_registration()
    {
        var odf = TestOrgan();
        odf.Generals[0].StopRefs.Add(new GoGeneralRef { ManualIndex = 1, Index = 1, IsOn = true });
        var organ = Build(odf);
        organ.Manuals[0].Stops[0].Set(true);
        organ.Manuals[2].Stops[0].Set(true);
        organ.Manuals[1].Couplers[0].Set(true);
        organ.Tremulants[0].Set(true);
        Store(organ, () => organ.RecallGeneral(1));

        ClearAll(organ);
        organ.Manuals[1].Stops[0].Set(true);
        organ.RecallGeneral(1);

        Assert.True(organ.Manuals[0].Stops[0].IsEngaged);
        Assert.False(organ.Manuals[1].Stops[0].IsEngaged); // a general stores the "off" too
        Assert.True(organ.Manuals[2].Stops[0].IsEngaged);
        Assert.True(organ.Manuals[1].Couplers[0].IsEngaged);
        Assert.True(organ.Tremulants[0].IsEngaged);
    }

    [Fact]
    public void A_divisional_stores_only_its_manual()
    {
        var organ = Build(TestOrgan());
        organ.Manuals[1].Stops[1].Set(true);
        organ.Manuals[2].Stops[0].Set(true);
        Store(organ, () => organ.RecallDivisional(1, 1));

        ClearAll(organ);
        organ.Manuals[2].Stops[0].Set(true);
        organ.Manuals[1].Stops[0].Set(true);
        organ.RecallDivisional(1, 1);

        Assert.False(organ.Manuals[1].Stops[0].IsEngaged);
        Assert.True(organ.Manuals[1].Stops[1].IsEngaged);
        Assert.True(organ.Manuals[2].Stops[0].IsEngaged); // Swell untouched
    }

    [Fact]
    public void Divisionals_follow_the_ODF_coupler_and_tremulant_flags()
    {
        var odf = TestOrgan();
        odf.DivisionalsStoreIntermanualCouplers = false;
        odf.DivisionalsStoreTremulants = false;
        var organ = Build(odf);
        Store(organ, () => organ.RecallDivisional(1, 1)); // everything off

        organ.Manuals[1].Couplers[0].Set(true); // Sw/Gt: intermanual
        organ.Manuals[1].Couplers[1].Set(true); // Gt 4': intramanual
        organ.Tremulants[0].Set(true);
        organ.RecallDivisional(1, 1);

        Assert.True(organ.Manuals[1].Couplers[0].IsEngaged);
        Assert.False(organ.Manuals[1].Couplers[1].IsEngaged);
        Assert.True(organ.Tremulants[0].IsEngaged);
    }

    [Fact]
    public void Drawstops_kept_out_of_generals_are_stored_only_in_full_mode()
    {
        var odf = TestOrgan();
        odf.Manuals[2].Stops[0].StoreInGeneral = false;
        var organ = Build(odf);
        Store(organ, () => organ.RecallGeneral(1)); // all off
        organ.StoreInvisible = true;
        Store(organ, () => organ.RecallGeneral(2)); // all off, Gedackt included

        organ.Manuals[2].Stops[0].Set(true);
        organ.RecallGeneral(1);
        Assert.True(organ.Manuals[2].Stops[0].IsEngaged);
        organ.RecallGeneral(2);
        Assert.False(organ.Manuals[2].Stops[0].IsEngaged);
    }

    [Fact]
    public void Protected_combinations_are_not_overwritten()
    {
        var odf = TestOrgan();
        odf.Generals[0].Protected = true;
        odf.Generals[0].StopRefs.Add(new GoGeneralRef { ManualIndex = 1, Index = 1, IsOn = true });
        var organ = Build(odf);
        int stored = 0;
        organ.CombinationStored += () => stored++;
        organ.Manuals[2].Stops[0].Set(true);

        Store(organ, () => organ.RecallGeneral(1));
        ClearAll(organ);
        organ.RecallGeneral(1);

        Assert.Equal(0, stored);
        Assert.True(organ.Manuals[1].Stops[0].IsEngaged);
        Assert.False(organ.Manuals[2].Stops[0].IsEngaged);
    }

    [Fact]
    public void Storing_raises_CombinationStored()
    {
        var organ = Build(TestOrgan());
        int stored = 0;
        organ.CombinationStored += () => stored++;

        Store(organ, () => organ.RecallDivisional(2, 1));
        organ.RecallDivisional(2, 1);

        Assert.Equal(1, stored);
    }

    [Fact]
    public void Nothing_is_exported_until_something_is_stored()
    {
        var odf = TestOrgan();
        odf.Generals[0].StopRefs.Add(new GoGeneralRef { ManualIndex = 1, Index = 1, IsOn = true });
        var organ = Build(odf);

        Assert.Empty(organ.ExportCombinations().Combinations);
    }

    [Fact]
    public void Stored_combinations_survive_export_json_and_import_into_a_new_organ()
    {
        var first = Build(TestOrgan());
        first.Manuals[1].Stops[0].Set(true);
        first.Manuals[1].Couplers[0].Set(true);
        first.Tremulants[0].Set(true);
        Store(first, () => first.RecallGeneral(2));
        ClearAll(first);
        first.Manuals[2].Stops[0].Set(true);
        Store(first, () => first.RecallDivisional(2, 1));

        string json = JsonSerializer.Serialize(first.ExportCombinations());
        var second = Build(TestOrgan());
        second.ImportCombinations(JsonSerializer.Deserialize<CombinationSnapshot>(json)!);

        second.Manuals[0].Stops[0].Set(true);
        second.RecallGeneral(2);
        Assert.False(second.Manuals[0].Stops[0].IsEngaged);
        Assert.True(second.Manuals[1].Stops[0].IsEngaged);
        Assert.True(second.Manuals[1].Couplers[0].IsEngaged);
        Assert.True(second.Tremulants[0].IsEngaged);
        Assert.False(second.Manuals[2].Stops[0].IsEngaged);

        second.RecallDivisional(2, 1);
        Assert.True(second.Manuals[2].Stops[0].IsEngaged);
        Assert.Equal(2, second.ExportCombinations().Combinations.Count);
    }

    [Fact]
    public void Import_finds_a_stop_by_name_when_the_organ_was_reordered()
    {
        var first = Build(TestOrgan());
        first.Manuals[1].Stops[1].Set(true); // Octave 4 is Great stop 2
        Store(first, () => first.RecallGeneral(1));
        var snapshot = first.ExportCombinations();

        var reordered = TestOrgan();
        reordered.Manuals[1].Stops.Move(1, 0); // now Octave 4 is stop 1
        var second = Build(reordered);
        second.ImportCombinations(snapshot);
        second.RecallGeneral(1);

        Assert.True(second.Manuals[1].Stops[0].IsEngaged);
        Assert.Equal("Octave 4", second.Manuals[1].Stops[0].Name);
        Assert.False(second.Manuals[1].Stops[1].IsEngaged);
    }

    [Fact]
    public void Imported_combinations_switch_off_drawstops_they_do_not_mention()
    {
        // GOCombination::FromYaml: a stop added to the organ after the save must not stay on
        var first = Build(TestOrgan());
        first.Manuals[1].Stops[0].Set(true);
        Store(first, () => first.RecallGeneral(1));
        var snapshot = first.ExportCombinations();

        var grown = TestOrgan();
        grown.Manuals[2].Stops.Add(Stop("Oboe 8"));
        var second = Build(grown);
        second.ImportCombinations(snapshot);
        second.Manuals[2].Stops[1].Set(true);
        second.RecallGeneral(1);

        Assert.False(second.Manuals[2].Stops[1].IsEngaged);
        Assert.True(second.Manuals[1].Stops[0].IsEngaged);
    }
}
