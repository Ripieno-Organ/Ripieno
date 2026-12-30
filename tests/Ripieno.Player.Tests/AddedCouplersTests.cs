using System.Text.Json;
using Ripieno.Core.Models.Go;
using Ripieno.Player.Engine.Midi;
using Ripieno.Player.Engine.Model;

namespace Ripieno.Player.Tests;

/// <summary>The couplers' bar (29 Dec 2026): every coupler of the console, the organ's own being one thing with their knobs.</summary>
public class AddedCouplersTests
{
    private sealed class Recorder : IPipeSink
    {
        public HashSet<int> Sounding { get; } = new();
        public void PipeOn(int pipe) => Assert.True(Sounding.Add(pipe), $"pipe {pipe} started twice");
        public void PipeOff(int pipe) => Assert.True(Sounding.Remove(pipe), $"pipe {pipe} stopped while silent");
    }

    /// <summary>Pedal and two manuals, a rank each (30, 61, 61 pipes: 0.., 30.., 91..); the Great has the Swell on it already.</summary>
    /// <param name="knob">null: the coupler is its own knob; 1: a switch works it; 2: the same switch works another coupler too (Norrfjarden).</param>
    private static GoOrgan Odf(int? knob = null, bool own = true)
    {
        var odf = new GoOrgan { HasPedals = true, ChurchName = "Unioni" };
        odf.WindchestGroups.Add(new GoWindchestGroup());
        foreach (var (name, stop, keys) in new[] { ("Pedal", "Subbass 16", 30), ("Hauptwerk", "Prinzipal 8", 61), ("Oberwerk", "Gedackt 8", 61) })
        {
            var rank = new GoRank { Name = stop, NumberOfLogicalPipes = keys };
            for (int i = 1; i <= keys; i++) rank.Pipes.Add(new GoPipe { PipeNumber = i, SamplePath = $"p{i}.wav" });
            odf.Ranks.Add(rank);
            var manual = new GoManual { Name = name, NumberOfLogicalKeys = keys, NumberOfAccessibleKeys = keys, FirstAccessibleKeyMIDINoteNumber = 36 };
            var s = new GoStop { Name = stop, NumberOfAccessiblePipes = keys };
            s.RankRefs.Add(new GoStopRankRef { RankNumber = odf.Ranks.Count, FirstPipeNumber = 1, FirstAccessibleKeyNumber = 1 });
            manual.Stops.Add(s);
            odf.Manuals.Add(manual);
        }
        if (!own) return odf;
        if (knob != null) 
        {
            odf.Switches.Add(new GoSwitch { Name = "Pomello II/I" });
            // the sounds of the knob itself, as GrandOrgue's organs have them: one pipe, nothing that says noise
            foreach (string noise in new[] { "Stop attack noise", "Stop release noise" })
            {
                var rank = new GoRank { Name = noise, NumberOfLogicalPipes = 1 };
                rank.Pipes.Add(new GoPipe { PipeNumber = 1, SamplePath = "n.wav" });
                odf.Ranks.Add(rank);
                var n = new GoStop { Name = noise, NumberOfAccessiblePipes = 1, Function = "And" };
                n.RankRefs.Add(new GoStopRankRef { RankNumber = odf.Ranks.Count, FirstPipeNumber = 1, FirstAccessibleKeyNumber = 1 });
                n.SwitchRefs.Add(1);
                odf.Manuals[1].Stops.Add(n);
            }
        }
        for (int i = 0; i < (knob ?? 1); i++)
        {
            var c = new GoCoupler { Name = "OW/HW" + (i == 0 ? "" : " full compass"), DestinationManual = 2, NumberOfKeys = 127 };
            if (knob != null) { c.Function = "And"; c.SwitchRefs.Add(1); }
            odf.Manuals[1].Couplers.Add(c);
        }
        return odf;
    }

    private static (OrganController Organ, Recorder Sink) Build(GoOrgan odf, bool inUse = true)
    {
        var sink = new Recorder();
        var organ = new OrganController(odf, sink);
        organ.Start();
        organ.AddedCouplersInUse = inUse;
        return (organ, sink);
    }

    private static CouplerChoice Choice(OrganController o, string label) => Assert.Single(o.CouplerChoices, c => c.Label == label);

    [Fact]
    public void Every_keyboard_on_every_other_and_on_itself_an_octave_away()
    {
        var (o, _) = Build(Odf());
        Assert.Equal(["I/P 16'", "I/P", "I/P 4'", "II/P 16'", "II/P", "II/P 4'", "I/I 16'", "I/I 4'", "II/I 16'", "II/I", "II/I 4'",
            "I/II 16'", "I/II", "I/II 4'", "II/II 16'", "II/II 4'"], o.CouplerChoices.Select(c => c.Label));
        Assert.Equal(["II/I"], o.CouplerChoices.Where(c => c.IsOwn).Select(c => c.Label));
        Assert.Equal(["Pedal", "Hauptwerk", "Oberwerk"], o.ConsoleManuals.Select(o.TitleOf));
        // the consoles, Tutti and GrandOrgue's lists do not know them
        Assert.Single(o.AllDrawstops.OfType<CouplerControl>());
        o.Tutti = true;
        Assert.DoesNotContain(o.AddedCouplers, c => c.IsEngaged);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(1)]
    [InlineData(2)]
    public void The_organs_own_coupler_and_the_bar_are_one_thing(int? knob)
    {
        var (o, _) = Build(Odf(knob));
        var choice = Choice(o, "II/I");
        Drawstop own = knob == null ? o.Manuals[1].Couplers[0] : o.Switches[0];
        Assert.True(choice.IsOwn);
        Assert.Same(own, choice.Knob);

        choice.Set(true);
        Assert.True(own.IsEngaged && choice.IsEngaged);
        choice.Set(false);
        Assert.False(own.IsEngaged || choice.IsEngaged);
        own.Set(true);
        Assert.True(choice.IsEngaged);
        own.Set(false);
        Assert.False(choice.IsEngaged);
    }

    [Fact]
    public void On_an_organ_driven_by_switches_the_added_ones_play_beside_its_own()
    {
        var o = ReadyMadeTests.SwitchOrgan();
        o.AddedCouplersInUse = true;
        var own = Choice(o, "II/I");
        Assert.True(own.IsOwn);
        own.Set(true);
        Assert.True(o.Manuals[1].Couplers[0].IsEngaged);
        Assert.True(o.Switches.Single(s => s.Name == "Pomello unione").IsEngaged);
        var added = Choice(o, "I/P");
        Assert.False(added.IsOwn);
        added.Set(true);
        o.GeneralCancel();
        Assert.False(added.IsEngaged || own.IsEngaged);
    }

    [Fact]
    public void A_note_held_by_two_roads_sounds_once_and_stays_until_both_let_it_go()
    {
        var (o, sink) = Build(Odf(own: false));
        o.Manuals[2].Stops[0].Set(true);
        Choice(o, "II/I").Set(true);
        o.Manuals[1].SetMidiNoteState(60, 100);
        Assert.Equal([91 + 24], sink.Sounding);
        o.Manuals[2].SetMidiNoteState(60, 100);   // (the sink refuses a pipe started twice)
        o.Manuals[1].SetMidiNoteState(60, 0);
        Assert.Equal([91 + 24], sink.Sounding);
        o.Manuals[2].SetMidiNoteState(60, 0);
        Assert.Empty(sink.Sounding);
    }

    [Fact]
    public void Octaves_the_pedal_and_a_coupler_pushed_in_under_the_fingers()
    {
        var (o, sink) = Build(Odf());
        o.Manuals[1].Stops[0].Set(true);
        Choice(o, "I/I 4'").Set(true);
        o.Manuals[1].SetMidiNoteState(60, 100);
        Assert.Equal([30 + 24, 30 + 36], sink.Sounding.Order());   // its own octave once, not the octave of the octave
        Choice(o, "I/I 4'").Set(false);
        Assert.Equal([30 + 24], sink.Sounding);
        o.Manuals[1].SetMidiNoteState(60, 0);
        Choice(o, "I/P 16'").Set(true);
        o.Manuals[0].SetMidiNoteState(48, 100);
        Assert.Equal([30], sink.Sounding);
        o.Manuals[0].SetMidiNoteState(48, 0);
        o.Manuals[0].SetMidiNoteState(36, 100);   // an octave under the lowest pipe: nothing, and no fault
        Assert.Empty(sink.Sounding);
    }

    [Fact]
    public void With_the_bar_off_nothing_draws_them()
    {
        var (o, sink) = Build(Odf());
        o.Manuals[2].Stops[0].Set(true);
        var added = Choice(o, "II/P");
        added.Set(true);
        var target = ControlMidi.TargetOf(o, added.Knob);
        o.SetterGenerals.Store(1);
        o.Manuals[0].SetMidiNoteState(48, 100);
        Assert.NotEmpty(sink.Sounding);

        o.AddedCouplersInUse = false;
        Assert.Empty(sink.Sounding);
        added.Set(true);
        o.SetterGenerals.Push(1);
        ControlMidi.Apply(o, target, ControlAction.On);
        Assert.False(added.IsEngaged);
        Assert.Empty(sink.Sounding);

        // on again: the memory still has it
        o.AddedCouplersInUse = true;
        o.SetterGenerals.Push(1);
        Assert.True(added.IsEngaged);
        Assert.NotEmpty(sink.Sounding);
    }

    [Fact]
    public void The_memories_keep_them_and_an_old_memory_pushes_them_in()
    {
        var (first, _) = Build(Odf());
        first.SetterGenerals.Store(1);
        Choice(first, "II/P").Set(true);
        Choice(first, "II/I").Set(true);
        first.SetterGenerals.Store(2);
        first.SetterGenerals.Push(1);
        Assert.False(Choice(first, "II/P").IsEngaged);
        first.Undo();
        Assert.True(Choice(first, "II/P").IsEngaged && Choice(first, "II/I").IsEngaged);

        // saved and read by another start of the program
        var snapshot = JsonSerializer.Deserialize<CombinationSnapshot>(JsonSerializer.Serialize(first.ExportCombinations()))!;
        var (second, _) = Build(Odf());
        second.ImportCombinations(snapshot);
        second.SetterGenerals.Push(2);
        Assert.Equal(["II/P", "II/I"], second.CouplerChoices.Where(c => c.IsEngaged).Select(c => c.Label));

        // as a Ripieno before the bar wrote it
        foreach (var c in snapshot.SetterGenerals) c.Elements.RemoveAll(e => e.Index >= 1000);
        var (third, _) = Build(Odf());
        third.ImportCombinations(snapshot);
        Choice(third, "I/P 4'").Set(true);
        third.SetterGenerals.Push(2);
        Assert.Equal(["II/I"], third.CouplerChoices.Where(c => c.IsEngaged).Select(c => c.Label));
    }

    [Fact]
    public void GrandOrgues_file_does_not_have_them()
    {
        var (with, _) = Build(Odf());
        Choice(with, "II/P").Set(true);
        with.SetterGenerals.Store(1);
        string text = CombinationFile.Format(with);
        Assert.DoesNotContain("100", string.Join("\n", text.Split('\n').Where(l => l.StartsWith("Coupler", StringComparison.Ordinal))));
        // the numbers say how many lines follow: GrandOrgue reads no further
        Assert.Contains("CouplerNumber001=", text);
        Assert.Contains("NumberOfCouplers=1\n", text);
        Assert.DoesNotContain("CouplerNumber002=", text);
    }

    [Fact]
    public void A_MIDI_button_finds_an_added_coupler_again()
    {
        var (o, _) = Build(Odf());
        foreach (var choice in o.CouplerChoices)
        {
            var target = ControlMidi.TargetOf(o, choice.Knob);
            Assert.Same(choice.Knob, ControlMidi.DrawstopOf(o, ControlMidi.Locate(o, target)!));
        }
    }

    [Fact]
    public void A_keyboard_without_stops_of_its_own_plays_through_the_organs_couplers()
    {
        var odf = Odf(own: false);
        odf.Manuals.Add(new GoManual { Name = "Koppel", NumberOfLogicalKeys = 61, NumberOfAccessibleKeys = 61, FirstAccessibleKeyMIDINoteNumber = 36 });
        odf.Manuals[3].Couplers.Add(new GoCoupler { Name = "HW", DestinationManual = 1, NumberOfKeys = 127 });
        var (o, sink) = Build(odf);
        o.Manuals[1].Stops[0].Set(true);
        o.Manuals[3].Couplers[0].Set(true);
        Choice(o, "III/P").Set(true);
        o.Manuals[0].SetMidiNoteState(48, 100);
        Assert.Equal([30 + 12], sink.Sounding);
    }
}
