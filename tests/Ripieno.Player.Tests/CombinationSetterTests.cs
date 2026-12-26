using System.Text.Json;
using Ripieno.Core.Models.Go;
using Ripieno.Player.Engine.Model;

namespace Ripieno.Player.Tests;

/// <summary>
/// GO's setter beyond the ODF pistons: sequencer, banked generals, crescendo, setter types,
/// plus Tutti, undo/redo and the memory lock. The organ has no generals or divisionals in its ODF.
/// </summary>
public class CombinationSetterTests
{
    private sealed class NullSink : IPipeSink
    {
        public void PipeOn(int pipe) { }
        public void PipeOff(int pipe) { }
    }

    /// <summary>Pedal (Subbass), Great (Principal, Octave, Sw/Gt, Unison Off, tremulant), Swell (Gedackt, Oboe). No generals.</summary>
    internal static GoOrgan TestOrgan()
    {
        var organ = new GoOrgan { HasPedals = true, ChurchName = "Prova" };
        organ.WindchestGroups.Add(new GoWindchestGroup());
        var rank = new GoRank { Name = "R", NumberOfLogicalPipes = 61 };
        for (int i = 1; i <= 61; i++) rank.Pipes.Add(new GoPipe { PipeNumber = i, SamplePath = $"p{i}.wav" });
        organ.Ranks.Add(rank);

        var pedal = new GoManual { Name = "Pedale" };
        pedal.Stops.Add(Stop("Subbasso 16"));
        var great = new GoManual { Name = "Grand'Organo" };
        great.Stops.Add(Stop("Principale 8"));
        great.Stops.Add(Stop("Ottava 4"));
        great.Couplers.Add(new GoCoupler { Name = "Sw/Gt", DestinationManual = 2, NumberOfKeys = 127 });
        great.Couplers.Add(new GoCoupler { Name = "Unison Off", UnisonOff = true, NumberOfKeys = 127 });
        great.TremulantRefs.Add(1);
        var swell = new GoManual { Name = "Espressivo" };
        swell.Stops.Add(Stop("Bordone 8"));
        swell.Stops.Add(Stop("Oboe 8"));
        organ.Manuals.Add(pedal);
        organ.Manuals.Add(great);
        organ.Manuals.Add(swell);
        organ.Tremulants.Add(new GoTremulant { Name = "Tremolo" });
        return organ;
    }

    private static GoStop Stop(string name)
    {
        var s = new GoStop { Name = name, NumberOfAccessiblePipes = 61 };
        s.RankRefs.Add(new GoStopRankRef { RankNumber = 1, FirstPipeNumber = 1, FirstAccessibleKeyNumber = 1 });
        return s;
    }

    internal static OrganController Build(GoOrgan? odf = null)
    {
        var organ = new OrganController(odf ?? TestOrgan(), new NullSink());
        organ.Start();
        return organ;
    }

    private static Drawstop Subbass(OrganController o) => o.Manuals[0].Stops[0];
    private static Drawstop Principal(OrganController o) => o.Manuals[1].Stops[0];
    private static Drawstop Octave(OrganController o) => o.Manuals[1].Stops[1];
    private static Drawstop Gedackt(OrganController o) => o.Manuals[2].Stops[0];
    private static Drawstop Oboe(OrganController o) => o.Manuals[2].Stops[1];

    /// <summary>Exactly these drawstops on, all the others off.</summary>
    private static void Draw(OrganController o, params Drawstop[] on)
    {
        foreach (var d in o.AllDrawstops) d.Set(on.Contains(d));
    }

    private static string[] Drawn(OrganController o) => o.AllDrawstops.Where(d => d.IsEngaged).Select(d => d.Name).ToArray();

    private static void WithSet(OrganController o, Action press)
    {
        o.SetMode = true;
        press();
        o.SetMode = false;
    }

    // ------------------------------------------------------------------ banked generals

    [Fact]
    public void Set_serves_one_memory_and_goes_off_after_the_store()
    {
        var o = Build();
        Draw(o, Principal(o));
        o.SetMode = true;
        o.SetterGenerals.Push(1);
        Assert.False(o.SetMode);   // 8 Nov 2026: Set then 1, 2, 3 must not store the same stops in all three
        Draw(o, Octave(o));
        o.SetterGenerals.Push(2);  // Set is off: this recalls the (empty) memory 2, it does not store
        Assert.True(o.SetterGenerals.IsEmpty(2));
        Assert.False(o.SetterGenerals.IsEmpty(1));
    }

    [Fact]
    public void Setter_generals_work_on_an_organ_without_ODF_generals()
    {
        var o = Build();
        Draw(o, Subbass(o), Gedackt(o), o.Manuals[1].Couplers[0], o.Tremulants[0]);
        WithSet(o, () => o.SetterGenerals.Push(1));

        Draw(o, Principal(o));
        o.SetterGenerals.Push(1);

        Assert.Equal(["Subbasso 16", "Sw/Gt", "Bordone 8", "Tremolo"], Drawn(o));
        Assert.True(o.SetterGenerals.IsLit(1));
        Assert.False(o.SetterGenerals.IsEmpty(1));
        Assert.True(o.SetterGenerals.IsEmpty(2));
    }

    [Fact]
    public void Each_bank_has_its_own_generals()
    {
        var o = Build();
        Draw(o, Principal(o));
        WithSet(o, () => o.SetterGenerals.Push(1));
        o.SetterGenerals.NextBank();
        Draw(o, Oboe(o));
        WithSet(o, () => o.SetterGenerals.Push(1));

        Assert.Equal("B", o.SetterGenerals.BankLetter);
        o.SetterGenerals.PreviousBank();
        o.SetterGenerals.Push(1);
        Assert.Equal(["Principale 8"], Drawn(o));

        o.SetterGenerals.PreviousBank();
        Assert.Equal(0, o.SetterGenerals.Bank);
        o.SetterGenerals.SetBank(99);
        Assert.Equal("T", o.SetterGenerals.BankLetter);
    }

    // ------------------------------------------------------------------ sequencer

    [Fact]
    public void Next_in_set_mode_stores_and_Next_later_recalls()
    {
        var o = Build();
        Draw(o, Principal(o));
        WithSet(o, () => o.Sequencer.Next());
        Draw(o, Principal(o), Octave(o));
        WithSet(o, () => o.Sequencer.Next());
        Assert.Equal(2, o.Sequencer.Position);

        Draw(o, Gedackt(o));
        o.Sequencer.Home();
        Assert.Equal(["Bordone 8"], Drawn(o)); // Home only moves
        Assert.Equal("000", o.Sequencer.DisplayText);

        o.Sequencer.Next();
        Assert.Equal(["Principale 8"], Drawn(o));
        o.Sequencer.Next();
        Assert.Equal(["Principale 8", "Ottava 4"], Drawn(o));
    }

    [Fact]
    public void Positions_wrap_round_and_steps_only_move()
    {
        var o = Build();
        o.Sequencer.Previous();
        Assert.Equal(999, o.Sequencer.Position);
        o.Sequencer.Move(+1);
        Assert.Equal(0, o.Sequencer.Position);
        o.Sequencer.Move(+100);
        o.Sequencer.Move(-10);
        Assert.Equal(90, o.Sequencer.Position);
        Assert.Equal(0, o.Sequencer.Bank);
        o.Sequencer.Move(+25);
        Assert.Equal(1, o.Sequencer.Bank);
    }

    [Fact]
    public void A_digit_replaces_the_last_digit_and_recalls()
    {
        var o = Build();
        o.Sequencer.Move(15);
        Draw(o, Oboe(o));
        WithSet(o, () => o.Sequencer.Current());

        o.Sequencer.Move(-3);
        Draw(o);
        o.Sequencer.Digit(5);

        Assert.Equal(15, o.Sequencer.Position);
        Assert.Equal(["Oboe 8"], Drawn(o));
    }

    [Fact]
    public void N_then_three_digits_goes_to_that_position()
    {
        var o = Build();
        Draw(o, Subbass(o));
        WithSet(o, () => o.Sequencer.Recall(123));
        o.Sequencer.Home();
        Draw(o);

        o.Sequencer.ToggleNumberEntry();
        Assert.Equal("___", o.Sequencer.DisplayText);
        o.Sequencer.Digit(1);
        o.Sequencer.Digit(2);
        Assert.Equal("12_", o.Sequencer.DisplayText);
        o.Sequencer.Digit(3);

        Assert.Equal(123, o.Sequencer.Position);
        Assert.False(o.Sequencer.IsEnteringNumber);
        Assert.Equal(["Subbasso 16"], Drawn(o));
    }

    private static OrganController WithThreeFrames()
    {
        var o = Build();
        Draw(o, Subbass(o));
        WithSet(o, () => o.Sequencer.Recall(0));
        Draw(o, Principal(o));
        WithSet(o, () => o.Sequencer.Recall(1));
        Draw(o, Gedackt(o));
        WithSet(o, () => o.Sequencer.Recall(2));
        return o;
    }

    private static string[] FrameAt(OrganController o, int position)
    {
        o.Sequencer.Recall(position);
        return Drawn(o);
    }

    [Fact]
    public void Insert_shifts_the_frames_up_and_stores_into_the_hole_in_set_mode()
    {
        var o = WithThreeFrames();
        o.Sequencer.Home();
        o.Sequencer.Move(1);
        Draw(o, Oboe(o));
        WithSet(o, () => o.Sequencer.Insert());

        Assert.Equal(["Subbasso 16"], FrameAt(o, 0));
        Assert.Equal(["Oboe 8"], FrameAt(o, 1));
        Assert.Equal(["Principale 8"], FrameAt(o, 2));
        Assert.Equal(["Bordone 8"], FrameAt(o, 3));
    }

    [Fact]
    public void Delete_shifts_the_frames_down()
    {
        var o = WithThreeFrames();
        o.Sequencer.Home();
        o.Sequencer.Move(1);
        o.Sequencer.Delete();

        Assert.Equal(["Subbasso 16"], FrameAt(o, 0));
        Assert.Equal(["Bordone 8"], FrameAt(o, 1));
        Assert.True(o.Sequencer.IsEmpty(2));
    }

    // ------------------------------------------------------------------ setter types

    [Fact]
    public void Scope_stores_only_what_is_drawn_and_leaves_the_rest_alone()
    {
        var o = Build();
        o.SetterType = SetterType.Scope;
        Draw(o, Principal(o));
        WithSet(o, () => o.SetterGenerals.Push(1));

        o.SetterType = SetterType.Regular;
        Draw(o, Oboe(o));
        o.SetterGenerals.Push(1);

        Assert.Equal(["Principale 8", "Oboe 8"], Drawn(o));
    }

    [Fact]
    public void Scoped_stores_again_only_the_drawstops_in_the_scope()
    {
        var o = Build();
        o.SetterType = SetterType.Scope;
        Draw(o, Principal(o), Octave(o));
        WithSet(o, () => o.SetterGenerals.Push(1));

        o.SetterType = SetterType.Scoped;
        Draw(o, Principal(o), Oboe(o)); // Octave out of a scoped element, Oboe not in the scope
        WithSet(o, () => o.SetterGenerals.Push(1));

        Draw(o, Octave(o), Gedackt(o));
        o.SetterGenerals.Push(1);
        Assert.Equal(["Principale 8", "Bordone 8"], Drawn(o));
    }

    // ------------------------------------------------------------------ crescendo

    private static OrganController WithCrescendo(bool overrideMode)
    {
        var o = Build();
        o.Crescendo.OverrideMode = overrideMode;
        Draw(o, Principal(o));
        WithSet(o, () => o.Crescendo.Next()); // step 1
        Draw(o, Principal(o), Octave(o));
        WithSet(o, () => o.Crescendo.Next()); // step 2
        o.Crescendo.SetStep(0);
        return o;
    }

    [Fact]
    public void Crescendo_in_add_mode_lays_its_steps_over_the_registration()
    {
        var o = WithCrescendo(overrideMode: false);
        Draw(o, Gedackt(o));

        o.Crescendo.SetStep(2);
        Assert.Equal(["Principale 8", "Ottava 4", "Bordone 8"], Drawn(o));
        Principal(o).Set(false); // held by the crescendo
        Assert.True(Principal(o).IsEngaged);
        Assert.True(Principal(o).IsHeldByLayer);

        o.Crescendo.SetStep(1);
        Assert.Equal(["Principale 8", "Bordone 8"], Drawn(o));
        o.Crescendo.SetStep(0);
        Assert.Equal(["Bordone 8"], Drawn(o));
    }

    [Fact]
    public void Crescendo_in_override_mode_replaces_the_registration()
    {
        var o = WithCrescendo(overrideMode: true);
        Draw(o, Gedackt(o));

        o.Crescendo.SetStep(2);
        Assert.Equal(["Principale 8", "Ottava 4"], Drawn(o));
        o.Crescendo.SetStep(1);
        Assert.Equal(["Principale 8"], Drawn(o));
    }

    [Fact]
    public void The_crescendo_pedal_is_ignored_while_Set_is_on_and_maps_0_127()
    {
        var o = WithCrescendo(overrideMode: true);
        o.SetMode = true;
        o.Crescendo.SetStep(2);
        Assert.Equal(0, o.Crescendo.Step);
        o.SetMode = false;

        o.Crescendo.SetFromPedal(127);
        Assert.Equal(CrescendoControl.Steps, o.Crescendo.Step);
        o.Crescendo.SetFromPedal(0);
        Assert.Equal(0, o.Crescendo.Step);
    }

    [Fact]
    public void General_cancel_also_drops_what_the_crescendo_adds()
    {
        var o = WithCrescendo(overrideMode: false);
        o.Crescendo.SetStep(2);
        o.GeneralCancel();
        Assert.Empty(Drawn(o));
    }

    // ------------------------------------------------------------------ tutti

    [Fact]
    public void Tutti_draws_stops_and_couplers_and_gives_the_registration_back()
    {
        var o = Build();
        Draw(o, Gedackt(o), o.Tremulants[0]);

        o.Tutti = true;
        Assert.Equal(["Subbasso 16", "Principale 8", "Ottava 4", "Sw/Gt", "Bordone 8", "Oboe 8", "Tremolo"], Drawn(o));

        o.Tutti = false;
        Assert.Equal(["Bordone 8", "Tremolo"], Drawn(o));
    }

    // ------------------------------------------------------------------ undo / redo

    [Fact]
    public void Undo_gives_back_the_registration_before_a_recall_and_redo_reapplies_it()
    {
        var o = Build();
        Draw(o, Principal(o));
        WithSet(o, () => o.SetterGenerals.Push(1));
        Draw(o, Oboe(o));
        Assert.False(o.CanUndo);

        o.SetterGenerals.Push(1);
        Assert.True(o.CanUndo);
        o.Undo();
        Assert.Equal(["Oboe 8"], Drawn(o));
        Assert.True(o.CanRedo);
        o.Redo();
        Assert.Equal(["Principale 8"], Drawn(o));
    }

    /// <summary>24 Dec 2026, seen in the film of the memories: undo brought back the stops of 1 and left 2 lit.</summary>
    [Fact]
    public void Undo_and_redo_light_the_memory_of_the_stops_they_bring_back()
    {
        var o = Build();
        Draw(o, Principal(o));
        WithSet(o, () => o.SetterGenerals.Push(1));
        Draw(o, Oboe(o));
        WithSet(o, () => o.SetterGenerals.Push(2));
        o.SetterGenerals.Push(1);
        o.SetterGenerals.Push(2);

        o.Undo();
        Assert.Equal((true, false), (o.SetterGenerals.IsLit(1), o.SetterGenerals.IsLit(2)));
        o.Redo();
        Assert.Equal((false, true), (o.SetterGenerals.IsLit(1), o.SetterGenerals.IsLit(2)));
        o.GeneralCancel();
        Assert.False(o.SetterGenerals.IsLit(2));
        o.Undo();
        Assert.True(o.SetterGenerals.IsLit(2));
    }

    [Fact]
    public void General_cancel_is_undoable_and_a_crescendo_sweep_is_one_step()
    {
        var o = WithCrescendo(overrideMode: true);
        Draw(o, Oboe(o));
        o.GeneralCancel();
        o.Undo();
        Assert.Equal(["Oboe 8"], Drawn(o));

        o.Crescendo.SetStep(1);
        o.Crescendo.SetStep(2);
        o.Undo();
        Assert.Equal(["Oboe 8"], Drawn(o));
    }

    // ------------------------------------------------------------------ lock

    [Fact]
    public void Locked_memories_cannot_be_stored()
    {
        var o = Build();
        Draw(o, Principal(o));
        WithSet(o, () => o.SetterGenerals.Push(1));
        o.CombinationsLocked = true;

        o.SetMode = true;
        Assert.False(o.SetMode);
        Draw(o, Oboe(o));
        Assert.False(o.Sequencer.Store());
        Assert.False(o.SetterGenerals.Store(1));
        o.SetterGenerals.Push(1);

        Assert.Equal(["Principale 8"], Drawn(o));
        Assert.True(o.Sequencer.IsEmpty(0));
    }

    // ------------------------------------------------------------------ persistence

    [Fact]
    public void Setter_memories_survive_the_json_snapshot()
    {
        var first = Build();
        Draw(first, Principal(first));
        first.Sequencer.Recall(7);
        first.Sequencer.Store();
        first.SetterGenerals.SetBank(3);
        Draw(first, Oboe(first));
        first.SetterGenerals.Store(50);
        first.Crescendo.SetBank(2);
        first.Crescendo.OverrideMode = false;
        Draw(first, Subbass(first));
        first.Crescendo.Store(5);
        first.CombinationsLocked = true;

        string json = JsonSerializer.Serialize(first.ExportCombinations());
        var second = Build();
        second.ImportCombinations(JsonSerializer.Deserialize<CombinationSnapshot>(json)!);

        Assert.True(second.CombinationsLocked);
        second.Sequencer.Recall(7);
        Assert.Equal(["Principale 8"], Drawn(second));
        second.SetterGenerals.SetBank(3);
        second.SetterGenerals.Push(50);
        Assert.Equal(["Oboe 8"], Drawn(second));
        second.Crescendo.SetBank(2);
        Assert.False(second.Crescendo.OverrideMode);
        Assert.False(second.Crescendo.IsEmpty(5));
        Assert.True(second.Crescendo.IsEmpty(4));
    }

    [Fact]
    public void A_snapshot_saved_before_the_setter_existed_still_loads()
    {
        const string old = """{"Combinations":[]}""";
        var o = Build();
        o.ImportCombinations(JsonSerializer.Deserialize<CombinationSnapshot>(old)!);

        Assert.False(o.CombinationsLocked);
        Assert.True(o.Crescendo.OverrideMode);
        Assert.True(o.Sequencer.IsEmpty(0));
    }

    [Fact]
    public void Storing_into_the_setter_raises_CombinationStored()
    {
        var o = Build();
        int stored = 0;
        o.CombinationStored += () => stored++;
        o.Sequencer.Store();
        WithSet(o, () => o.SetterGenerals.Push(2));
        o.Crescendo.Store(1);
        Assert.Equal(3, stored);
    }

    [Fact]
    public void Confirming_a_typed_number_goes_to_the_digits_typed_so_far()
    {
        var o = Build();
        o.Sequencer.ToggleNumberEntry();
        o.Sequencer.Digit(1);
        o.Sequencer.Digit(2);
        Assert.Equal("12_", o.Sequencer.DisplayText);
        o.Sequencer.ConfirmNumber();
        Assert.Equal(12, o.Sequencer.Position);
        Assert.False(o.Sequencer.IsEnteringNumber);

        // Nothing typed: stays where it is, and outside number mode it does nothing
        o.Sequencer.ToggleNumberEntry();
        o.Sequencer.ConfirmNumber();
        Assert.Equal(12, o.Sequencer.Position);
        Assert.False(o.Sequencer.IsEnteringNumber);
        o.Sequencer.ConfirmNumber();
        Assert.Equal(12, o.Sequencer.Position);
    }
}
