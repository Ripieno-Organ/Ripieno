using Ripieno.Core.Models.Go;
using Ripieno.Player.Engine.Midi;
using Ripieno.Player.Engine.Model;

namespace Ripieno.Player.Tests;

public class ControlMidiBindingTests
{
    private static readonly ControlTarget Principal = new(ControlKind.Stop, 1, 1, "Principal 8");
    private static readonly ControlTarget General1 = new(ControlKind.General, -1, 1, "G1");

    private static ControlMidiBinding Bind(ControlTarget t, MidiTrigger trigger, int number, ControlMidiMode mode = ControlMidiMode.Toggle,
        string? device = "Tabs", int channel = 5) => new(t, device, channel, trigger, number, mode);

    // ------------------------------------------------------------------ matching

    [Fact]
    public void A_note_on_toggles_a_stop_and_its_note_off_does_nothing()
    {
        var b = Bind(Principal, MidiTrigger.Note, 40);
        Assert.Equal(ControlAction.Toggle, b.Match("Tabs", 5, MidiTrigger.Note, 40, 100));
        Assert.Equal(ControlAction.None, b.Match("Tabs", 5, MidiTrigger.Note, 40, 0));
    }

    [Fact]
    public void Another_note_channel_device_or_kind_of_message_does_not_match()
    {
        var b = Bind(Principal, MidiTrigger.Note, 40);
        Assert.Equal(ControlAction.None, b.Match("Tabs", 5, MidiTrigger.Note, 41, 100));
        Assert.Equal(ControlAction.None, b.Match("Tabs", 6, MidiTrigger.Note, 40, 100));
        Assert.Equal(ControlAction.None, b.Match("Keys", 5, MidiTrigger.Note, 40, 100));
        Assert.Equal(ControlAction.None, b.Match("Tabs", 5, MidiTrigger.Controller, 40, 100));
    }

    [Fact]
    public void Without_device_and_channel_the_binding_listens_everywhere()
    {
        var b = Bind(Principal, MidiTrigger.Controller, 20, device: null, channel: 0);
        Assert.Equal(ControlAction.Toggle, b.Match("usb", 16, MidiTrigger.Controller, 20, 127));
        Assert.Equal(ControlAction.Toggle, Bind(Principal, MidiTrigger.Controller, 20).Match("tabs", 5, MidiTrigger.Controller, 20, 1));
    }

    [Fact]
    public void On_off_mode_follows_the_value_for_real_stop_tabs()
    {
        var note = Bind(Principal, MidiTrigger.Note, 40, ControlMidiMode.OnOff);
        Assert.Equal(ControlAction.On, note.Match("Tabs", 5, MidiTrigger.Note, 40, 64));
        Assert.Equal(ControlAction.Off, note.Match("Tabs", 5, MidiTrigger.Note, 40, 0));
        var cc = Bind(Principal, MidiTrigger.Controller, 80, ControlMidiMode.OnOff);
        Assert.Equal(ControlAction.On, cc.Match("Tabs", 5, MidiTrigger.Controller, 80, 127));
        Assert.Equal(ControlAction.Off, cc.Match("Tabs", 5, MidiTrigger.Controller, 80, 0));
    }

    [Fact]
    public void A_program_change_toggles_a_stop_and_presses_a_piston()
    {
        Assert.Equal(ControlAction.Toggle, Bind(Principal, MidiTrigger.Program, 3).Match("Tabs", 5, MidiTrigger.Program, 3, 0));
        Assert.Equal(ControlAction.Press, Bind(General1, MidiTrigger.Program, 3).Match("Tabs", 5, MidiTrigger.Program, 3, 0));
        Assert.Equal(ControlAction.None, Bind(General1, MidiTrigger.Program, 3).Match("Tabs", 5, MidiTrigger.Program, 4, 0));
    }

    [Fact]
    public void A_piston_fires_on_press_only_even_in_on_off_mode()
    {
        var b = Bind(General1, MidiTrigger.Controller, 30, ControlMidiMode.OnOff);
        Assert.Equal(ControlAction.Press, b.Match("Tabs", 5, MidiTrigger.Controller, 30, 127));
        Assert.Equal(ControlAction.None, b.Match("Tabs", 5, MidiTrigger.Controller, 30, 0));
    }

    [Fact]
    public void Control_bindings_survive_the_settings_file_with_readable_names()
    {
        var b = Bind(new ControlTarget(ControlKind.Divisional, 2, 3, "3"), MidiTrigger.Controller, 22, ControlMidiMode.OnOff);
        var json = System.Text.Json.JsonSerializer.Serialize(new List<ControlMidiBinding> { b });
        Assert.Contains("\"Divisional\"", json);
        Assert.Contains("\"OnOff\"", json);
        Assert.Equal(b, System.Text.Json.JsonSerializer.Deserialize<List<ControlMidiBinding>>(json)![0]);
    }

    [Fact]
    public void The_text_says_what_is_bound()
    {
        Assert.Equal("Tabs · canale 5 · nota 40 · accende/spegne",
            Bind(Principal, MidiTrigger.Note, 40).ToString());
        Assert.Equal("qualsiasi dispositivo · ogni canale · CC 20 · acceso/spento secondo il valore",
            Bind(Principal, MidiTrigger.Controller, 20, ControlMidiMode.OnOff, null, 0).ToString());
        Assert.Equal("Tabs · canale 5 · program change 3", Bind(General1, MidiTrigger.Program, 3).ToString());
    }

    // ------------------------------------------------------------------ targets on an organ

    private static OrganController Organ(GoOrgan? odf = null) => new(odf ?? TestOrgan(), new NullSink());

    private sealed class NullSink : IPipeSink
    {
        public void PipeOn(int pipe) { }
        public void PipeOff(int pipe) { }
    }

    private static GoOrgan TestOrgan(bool swapGreatStops = false)
    {
        var organ = new GoOrgan { HasPedals = true, ChurchName = "Test" };
        organ.WindchestGroups.Add(new GoWindchestGroup());
        var rank = new GoRank { Name = "R", NumberOfLogicalPipes = 1 };
        rank.Pipes.Add(new GoPipe { PipeNumber = 1, SamplePath = "p.wav" });
        organ.Ranks.Add(rank);
        GoStop Stop(string name)
        {
            var s = new GoStop { Name = name, NumberOfAccessiblePipes = 1 };
            s.RankRefs.Add(new GoStopRankRef { RankNumber = 1, FirstPipeNumber = 1, FirstAccessibleKeyNumber = 1 });
            return s;
        }
        var pedal = new GoManual { Name = "Pedale", NumberOfLogicalKeys = 1, NumberOfAccessibleKeys = 1 };
        pedal.Stops.Add(Stop("Subbasso 16"));
        var great = new GoManual { Name = "Grand'Organo", NumberOfLogicalKeys = 1, NumberOfAccessibleKeys = 1 };
        if (swapGreatStops) { great.Stops.Add(Stop("Ottava 4")); great.Stops.Add(Stop("Principale 8")); }
        else { great.Stops.Add(Stop("Principale 8")); great.Stops.Add(Stop("Ottava 4")); }
        great.Couplers.Add(new GoCoupler { Name = "Unione", DestinationManual = 0, NumberOfKeys = 1 });
        organ.Manuals.Add(pedal);
        organ.Manuals.Add(great);
        organ.Tremulants.Add(new GoTremulant { Name = "Tremolo" });
        organ.Switches.Add(new GoSwitch { Name = "Ventilabro" });
        organ.Generals.Add(new GoGeneral { Name = "Ripieno" });
        return organ;
    }

    [Fact]
    public void Each_drawstop_gets_a_target_by_kind_manual_and_number()
    {
        var organ = Organ();
        Assert.Equal(new ControlTarget(ControlKind.Stop, 1, 2, "Ottava 4"), ControlMidi.TargetOf(organ, organ.Manuals[1].Stops[1]));
        Assert.Equal(new ControlTarget(ControlKind.Coupler, 1, 1, "Unione"), ControlMidi.TargetOf(organ, organ.Manuals[1].Couplers[0]));
        Assert.Equal(new ControlTarget(ControlKind.Tremulant, -1, 1, "Tremolo"), ControlMidi.TargetOf(organ, organ.Tremulants[0]));
        Assert.Equal(new ControlTarget(ControlKind.Switch, -1, 1, "Ventilabro"), ControlMidi.TargetOf(organ, organ.Switches[0]));
    }

    [Fact]
    public void Pistons_get_their_target_from_manual_and_number()
    {
        var organ = Organ();
        Assert.Equal(new ControlTarget(ControlKind.General, -1, 1, "Ripieno"), ControlMidi.PistonTarget(organ, -1, 1));
        Assert.Equal(ControlKind.Divisional, ControlMidi.PistonTarget(organ, 1, 2).Kind);
        Assert.Equal(new ControlTarget(ControlKind.GeneralCancel, -1, 0, "Annulla generale (GC)"), ControlMidi.PistonTarget(organ, -1, 0));
        Assert.Equal(ControlKind.Set, ControlMidi.PistonTarget(organ, -1, -2).Kind);
    }

    [Fact]
    public void A_stop_is_found_by_name_when_the_organ_file_moved_it()
    {
        var original = Organ();
        var saved = ControlMidi.TargetOf(original, original.Manuals[1].Stops[0]);   // Principale 8 = stop 1
        var reordered = Organ(TestOrgan(swapGreatStops: true));
        var located = ControlMidi.Locate(reordered, saved);
        Assert.Equal(new ControlTarget(ControlKind.Stop, 1, 2, "Principale 8"), located);
        Assert.Null(ControlMidi.Locate(reordered, saved with { Name = "Bordone 8", Index = 9 }));
    }

    [Fact]
    public void Actions_reach_the_drawstop()
    {
        var organ = Organ();
        organ.Start();
        var target = ControlMidi.TargetOf(organ, organ.Manuals[1].Stops[0]);
        Assert.True(ControlMidi.Apply(organ, target, ControlAction.Toggle));
        Assert.True(organ.Manuals[1].Stops[0].IsEngaged);
        Assert.False(ControlMidi.Apply(organ, target, ControlAction.On));   // already on: nothing changes
        Assert.True(ControlMidi.Apply(organ, target, ControlAction.Off));
        Assert.False(organ.Manuals[1].Stops[0].IsEngaged);
        Assert.False(ControlMidi.Apply(organ, target, ControlAction.None));
    }

    [Fact]
    public void Pistons_recall_cancel_and_set()
    {
        var organ = Organ();
        organ.Start();
        organ.Manuals[1].Stops[0].Set(true);
        Assert.True(ControlMidi.Apply(organ, ControlMidi.PistonTarget(organ, -1, -2), ControlAction.Press));
        Assert.True(organ.SetMode);
        ControlMidi.Apply(organ, ControlMidi.PistonTarget(organ, -1, -2), ControlAction.Press);
        Assert.False(organ.SetMode);
        ControlMidi.Apply(organ, ControlMidi.PistonTarget(organ, -1, 0), ControlAction.Press);
        Assert.False(organ.Manuals[1].Stops[0].IsEngaged);
    }

    [Fact]
    public void Setter_generals_follow_the_current_bank_when_the_message_arrives()
    {
        var organ = Organ();
        organ.Start();
        var target = ControlMidi.SetterTarget("General03")!;
        Assert.Equal(ControlMidi.SetterGeneralTarget(3), target);
        Assert.True(target.IsPiston);

        organ.Manuals[1].Stops[0].Set(true);
        organ.SetMode = true;
        ControlMidi.Apply(organ, target, ControlAction.Press);   // stores into button 3 of bank A
        organ.SetMode = false;
        organ.GeneralCancel();
        organ.SetterGenerals.NextBank();
        ControlMidi.Apply(organ, target, ControlAction.Press);   // button 3 of bank B is empty
        Assert.False(organ.Manuals[1].Stops[0].IsEngaged);
        organ.SetterGenerals.PreviousBank();
        ControlMidi.Apply(organ, target, ControlAction.Press);
        Assert.True(organ.Manuals[1].Stops[0].IsEngaged);
        Assert.True(organ.SetterGenerals.IsLit(3));
    }

    [Fact]
    public void Sequencer_buttons_are_bindable_and_move_the_sequence()
    {
        var organ = Organ();
        organ.Start();
        ControlMidi.Apply(organ, ControlMidi.SetterTarget("Next")!, ControlAction.Press);
        ControlMidi.Apply(organ, ControlMidi.SetterTarget("NEXT")!, ControlAction.Press);
        Assert.Equal(2, organ.Sequencer.Position);
        ControlMidi.Apply(organ, ControlMidi.SetterTarget("Prev")!, ControlAction.Press);
        Assert.Equal(1, organ.Sequencer.Position);
        ControlMidi.Apply(organ, ControlMidi.SetterTarget("Home")!, ControlAction.Press);
        Assert.Equal(0, organ.Sequencer.Position);
        Assert.NotNull(ControlMidi.SetterTarget("Current"));
        Assert.Null(ControlMidi.SetterTarget("Full"));
        // A note-on presses them, a note-off does not
        var b = Bind(ControlMidi.SetterTarget("Next")!, MidiTrigger.Note, 60);
        Assert.Equal(ControlAction.Press, b.Match("Tabs", 5, MidiTrigger.Note, 60, 90));
        Assert.Equal(ControlAction.None, b.Match("Tabs", 5, MidiTrigger.Note, 60, 0));
    }

    [Fact]
    public void Old_settings_files_still_load_and_the_new_kinds_round_trip()
    {
        var old = """[{"Target":{"Kind":"General","Manual":-1,"Index":2,"Name":"G2"},"Device":null,"Channel":0,"Trigger":"Note","Number":40,"Mode":"Toggle"}]""";
        Assert.Equal(ControlKind.General, System.Text.Json.JsonSerializer.Deserialize<List<ControlMidiBinding>>(old)![0].Target.Kind);
        var b = Bind(ControlMidi.SetterGeneralTarget(7), MidiTrigger.Program, 12);
        var json = System.Text.Json.JsonSerializer.Serialize(new List<ControlMidiBinding> { b });
        Assert.Contains("\"SetterGeneral\"", json);
        Assert.Equal(b, System.Text.Json.JsonSerializer.Deserialize<List<ControlMidiBinding>>(json)![0]);
    }
}
