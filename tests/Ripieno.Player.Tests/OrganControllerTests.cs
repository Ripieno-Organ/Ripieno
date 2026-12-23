using Ripieno.Core.Models.Go;
using Ripieno.Player.Engine.Model;

namespace Ripieno.Player.Tests;

public class OrganControllerTests
{
    private sealed class Recorder : IPipeSink
    {
        public HashSet<int> Sounding { get; } = new();
        public List<string> Log { get; } = new();
        public void PipeOn(int pipe) { Assert.True(Sounding.Add(pipe), $"pipe {pipe} started twice"); Log.Add($"+{pipe}"); }
        public void PipeOff(int pipe) { Assert.True(Sounding.Remove(pipe), $"pipe {pipe} stopped while silent"); Log.Add($"-{pipe}"); }
    }

    /// <summary>
    /// Pedal (Manual000, keys 36..65) and two manuals (36..96). Rank 1: 30 pipes, rank 2 and 3: 61 pipes.
    /// Global pipe numbers: rank 1 = 0..29, rank 2 = 30..90, rank 3 = 91..151.
    /// </summary>
    private static GoOrgan TestOrgan()
    {
        var organ = new GoOrgan { HasPedals = true, ChurchName = "Test" };
        organ.WindchestGroups.Add(new GoWindchestGroup());
        organ.Ranks.Add(Rank("Subbass", 30));
        organ.Ranks.Add(Rank("Principal", 61));
        organ.Ranks.Add(Rank("Gedackt", 61));

        var pedal = new GoManual { Name = "Pedal", NumberOfLogicalKeys = 30, NumberOfAccessibleKeys = 30, FirstAccessibleKeyMIDINoteNumber = 36 };
        pedal.Stops.Add(Stop("Subbass 16", 1, 30));
        var great = new GoManual { Name = "Great" };
        great.Stops.Add(Stop("Principal 8", 2, 61));
        var swell = new GoManual { Name = "Swell" };
        swell.Stops.Add(Stop("Gedackt 8", 3, 61));
        organ.Manuals.Add(pedal);
        organ.Manuals.Add(great);
        organ.Manuals.Add(swell);
        return organ;
    }

    private static GoRank Rank(string name, int pipes)
    {
        var r = new GoRank { Name = name, NumberOfLogicalPipes = pipes };
        for (int i = 1; i <= pipes; i++) r.Pipes.Add(new GoPipe { PipeNumber = i, SamplePath = $"p{i}.wav" });
        return r;
    }

    private static GoStop Stop(string name, int rank, int pipes, int firstPipe = 1, int firstKey = 1)
    {
        var s = new GoStop { Name = name, NumberOfAccessiblePipes = pipes };
        s.RankRefs.Add(new GoStopRankRef { RankNumber = rank, FirstPipeNumber = firstPipe, FirstAccessibleKeyNumber = firstKey });
        return s;
    }

    private static GoCoupler Coupler(string name, int destination, int shift = 0, bool unisonOff = false) => new()
    {
        Name = name,
        DestinationManual = destination,
        DestinationKeyshift = shift,
        UnisonOff = unisonOff,
        FirstMIDINoteNumber = 0,
        NumberOfKeys = 127,
    };

    [Fact]
    public void ThePedalPipesAreThoseOfThePedalStopsFromTheLowestKeyUp()
    {
        var odf = TestOrgan();
        odf.Manuals[0].Stops.Add(Stop("Principal 8 (dal Grande)", 2, 30, firstPipe: 13));
        var pipes = new OrganRanks(odf).PedalPipes(odf).ToList();
        Assert.Equal(60, pipes.Count);
        Assert.Equal((0, 0), pipes[0]);          // Subbass, lowest pedal
        Assert.Equal((29, 29), pipes[29]);
        Assert.Equal((30 + 12, 0), pipes[30]);   // the borrowed Principal starts at its 13th pipe
        odf.HasPedals = false;
        Assert.Empty(new OrganRanks(odf).PedalPipes(odf));
    }

    private static (OrganController Organ, Recorder Sink) Build(GoOrgan odf)
    {
        var sink = new Recorder();
        var organ = new OrganController(odf, sink);
        organ.Start();
        return (organ, sink);
    }

    [Fact]
    public void NoisesOfTheSetAreNoKnobs()
    {
        var odf = TestOrgan();
        var keys = Stop("Rumore tasti: Great", 2, 61);
        keys.NoiseKind = GoNoiseKind.KeyAction;
        odf.Manuals[1].Stops.Add(keys);
        var (organ, _) = Build(odf);

        Assert.Equal(["Principal 8"], organ.Manuals[1].PullableDrawstops.Select(d => d.Name));
    }

    [Fact]
    public void A_key_sounds_only_the_drawn_stops()
    {
        var (organ, sink) = Build(TestOrgan());
        var great = organ.Manuals[1];

        great.SetMidiNoteState(60, 100);
        Assert.Empty(sink.Sounding);
        great.SetMidiNoteState(60, 0);

        great.Stops[0].Set(true);
        great.SetMidiNoteState(60, 100);
        Assert.Equal([30 + 24], sink.Sounding); // key 25 of the Great -> pipe 25 of rank 2

        great.SetMidiNoteState(60, 0);
        Assert.Empty(sink.Sounding);
    }

    [Fact]
    public void Drawing_a_stop_while_keys_are_held_sounds_them_and_retiring_it_stops_them()
    {
        var (organ, sink) = Build(TestOrgan());
        var swell = organ.Manuals[2];
        swell.SetMidiNoteState(36, 90);
        swell.SetMidiNoteState(48, 90);

        swell.Stops[0].Set(true);
        Assert.Equal([91, 103], sink.Sounding.Order());

        swell.Stops[0].Set(false);
        Assert.Empty(sink.Sounding);
    }

    [Fact]
    public void A_borrowed_stop_reads_its_rank_from_FirstPipeNumber()
    {
        var odf = TestOrgan();
        // Octave 4' borrowed from the 8' rank: key 1 -> pipe 13, 49 keys
        odf.Manuals[1].Stops.Add(Stop("Octave 4", 2, 49, firstPipe: 13));
        var (organ, sink) = Build(odf);
        var great = organ.Manuals[1];
        great.Stops[1].Set(true);

        great.SetMidiNoteState(36, 100);
        Assert.Equal([30 + 12], sink.Sounding);
        great.SetMidiNoteState(36, 0);

        great.SetMidiNoteState(36 + 50, 100); // beyond the 49 pipes: silent
        Assert.Empty(sink.Sounding);
    }

    [Fact]
    public void Two_stops_on_one_rank_hold_the_pipe_until_both_let_go()
    {
        var odf = TestOrgan();
        odf.Manuals[1].Stops.Add(Stop("Principal 8 bis", 2, 61));
        var (organ, sink) = Build(odf);
        var great = organ.Manuals[1];
        great.Stops[0].Set(true);
        great.Stops[1].Set(true);
        great.SetMidiNoteState(40, 100);

        great.Stops[0].Set(false);
        Assert.Equal([34], sink.Sounding);
        great.Stops[1].Set(false);
        Assert.Empty(sink.Sounding);
    }

    [Fact]
    public void An_intermanual_coupler_plays_the_destination_stops()
    {
        var odf = TestOrgan();
        odf.Manuals[1].Couplers.Add(Coupler("Swell to Great", destination: 2));
        var (organ, sink) = Build(odf);
        organ.Manuals[2].Stops[0].Set(true);
        var coupler = organ.Manuals[1].Couplers[0];

        organ.Manuals[1].SetMidiNoteState(60, 100);
        Assert.Empty(sink.Sounding);

        coupler.Set(true); // engaged while the key is held
        Assert.Equal([91 + 24], sink.Sounding);
        Assert.True(organ.Manuals[2].IsKeyDown(24));

        organ.Manuals[1].SetMidiNoteState(60, 0);
        Assert.Empty(sink.Sounding);
    }

    [Fact]
    public void A_coupler_with_keyshift_plays_an_octave_higher()
    {
        var odf = TestOrgan();
        odf.Manuals[2].Couplers.Add(Coupler("Swell 4", destination: 2, shift: 12));
        var (organ, sink) = Build(odf);
        var swell = organ.Manuals[2];
        swell.Stops[0].Set(true);
        swell.Couplers[0].Set(true);

        swell.SetMidiNoteState(48, 100);

        Assert.Equal([91 + 12, 91 + 24], sink.Sounding.Order());
    }

    [Fact]
    public void Unison_off_keeps_only_the_coupled_keys()
    {
        var odf = TestOrgan();
        odf.Manuals[2].Couplers.Add(Coupler("Swell 4", destination: 2, shift: 12));
        odf.Manuals[2].Couplers.Add(Coupler("Unison off", destination: 0, unisonOff: true));
        var (organ, sink) = Build(odf);
        var swell = organ.Manuals[2];
        swell.Stops[0].Set(true);
        swell.Couplers[0].Set(true);
        swell.Couplers[1].Set(true);

        swell.SetMidiNoteState(48, 100);
        Assert.Equal([91 + 24], sink.Sounding);

        swell.Couplers[1].Set(false);
        Assert.Equal([91 + 12, 91 + 24], sink.Sounding.Order());
    }

    [Fact]
    public void Couplers_chain_only_when_the_first_one_allows_it()
    {
        var odf = TestOrgan();
        // Great -> Swell, Swell -> Pedal. A key on the Great reaches the Pedal only via the flag.
        var gtToSw = Coupler("Great to Swell", destination: 2);
        odf.Manuals[1].Couplers.Add(gtToSw);
        odf.Manuals[2].Couplers.Add(Coupler("Swell to Pedal", destination: 0));
        var (organ, sink) = Build(odf);
        organ.Manuals[0].Stops[0].Set(true);
        organ.Manuals[1].Couplers[0].Set(true);
        organ.Manuals[2].Couplers[0].Set(true);

        organ.Manuals[1].SetMidiNoteState(40, 100);
        Assert.Empty(sink.Sounding);
        organ.Manuals[1].SetMidiNoteState(40, 0);

        odf.Manuals[1].Couplers[0].CoupleToSubsequentUnisonIntermanualCouplers = true;
        (organ, sink) = Build(odf);
        organ.Manuals[0].Stops[0].Set(true);
        organ.Manuals[1].Couplers[0].Set(true);
        organ.Manuals[2].Couplers[0].Set(true);
        organ.Manuals[1].SetMidiNoteState(40, 100);
        Assert.Equal([4], sink.Sounding);
    }

    [Fact]
    public void A_switch_driven_stop_follows_its_switch_and_ignores_the_player()
    {
        var odf = TestOrgan();
        odf.Switches.Add(new GoSwitch { Name = "Principal switch" });
        var stop = odf.Manuals[1].Stops[0];
        stop.Function = "And";
        stop.SwitchRefs.Add(1);
        var (organ, sink) = Build(odf);
        var great = organ.Manuals[1];
        great.SetMidiNoteState(36, 100);

        great.Stops[0].Set(true);
        Assert.Empty(sink.Sounding);

        organ.Switches[0].Set(true);
        Assert.True(great.Stops[0].IsEngaged);
        Assert.Equal([30], sink.Sounding);
    }

    [Fact]
    public void Not_and_Or_logic_drawstops()
    {
        var odf = TestOrgan();
        odf.Switches.Add(new GoSwitch { Name = "A" });
        odf.Switches.Add(new GoSwitch { Name = "B" });
        var not = new GoSwitch { Name = "not A", Function = "Not" };
        not.SwitchRefs.Add(1);
        var or = new GoSwitch { Name = "A or B", Function = "Or" };
        or.SwitchRefs.AddRange([1, 2]);
        odf.Switches.Add(not);
        odf.Switches.Add(or);
        var (organ, _) = Build(odf);

        Assert.True(organ.Switches[2].IsEngaged);
        Assert.False(organ.Switches[3].IsEngaged);
        organ.Switches[1].Set(true);
        Assert.True(organ.Switches[3].IsEngaged);
        organ.Switches[0].Set(true);
        Assert.False(organ.Switches[2].IsEngaged);
    }

    [Fact]
    public void DefaultToEngaged_stops_are_drawn_at_start()
    {
        var odf = TestOrgan();
        odf.Manuals[1].Stops[0].DefaultToEngaged = true;
        var (organ, _) = Build(odf);

        Assert.True(organ.Manuals[1].Stops[0].IsEngaged);
        Assert.False(organ.Manuals[2].Stops[0].IsEngaged);
    }

    [Fact]
    public void Generals_set_what_they_list_and_leave_the_rest()
    {
        var odf = TestOrgan();
        var general = new GoGeneral { Name = "G1" };
        general.StopRefs.Add(new GoGeneralRef { ManualIndex = 1, Index = 1, IsOn = true });
        general.StopRefs.Add(new GoGeneralRef { ManualIndex = 0, Index = 1, IsOn = false });
        odf.Generals.Add(general);
        var (organ, _) = Build(odf);
        organ.Manuals[0].Stops[0].Set(true);
        organ.Manuals[2].Stops[0].Set(true);

        organ.RecallGeneral(1);

        Assert.True(organ.Manuals[1].Stops[0].IsEngaged);   // Great Principal on
        Assert.False(organ.Manuals[0].Stops[0].IsEngaged);  // Pedal Subbass off
        Assert.True(organ.Manuals[2].Stops[0].IsEngaged);   // Swell untouched
    }

    [Fact]
    public void Divisionals_use_numbers_local_to_their_manual()
    {
        var odf = TestOrgan();
        odf.Switches.Add(new GoSwitch { Name = "S1" });
        odf.Switches.Add(new GoSwitch { Name = "S2" });
        odf.Manuals[2].SwitchRefs.Add(2); // the Swell's first switch is global switch 2
        var div = new GoDivisional { Name = "Sw 1" };
        div.SwitchRefs.Add(new GoGeneralRef { Index = 1, IsOn = true });
        odf.Manuals[2].Divisionals.Add(div);
        var (organ, _) = Build(odf);

        organ.RecallDivisional(2, 1);

        Assert.False(organ.Switches[0].IsEngaged);
        Assert.True(organ.Switches[1].IsEngaged);
    }

    [Fact]
    public void General_cancel_retires_every_stop()
    {
        var (organ, sink) = Build(TestOrgan());
        foreach (var m in organ.Manuals) m.Stops[0].Set(true);
        organ.Manuals[1].SetMidiNoteState(50, 100);

        organ.GeneralCancel();

        Assert.All(organ.Manuals, m => Assert.False(m.Stops[0].IsEngaged));
        Assert.Empty(sink.Sounding);
    }

    [Fact]
    public void Enclosures_follow_the_GrandOrgue_attenuation_curve()
    {
        var odf = TestOrgan();
        odf.Enclosures.Add(new GoEnclosure { Name = "Swell box", AmpMinimumLevel = 20 });
        odf.WindchestGroups[0].EnclosureRefs.Add(1);
        var gains = new Dictionary<int, float>();
        var organ = new OrganController(odf, new Recorder(), windchestGainChanged: (w, g) => gains[w] = g);
        organ.Start();

        Assert.Equal(1f, organ.WindchestGain(0), 3);
        organ.SetEnclosure(0, 0);
        Assert.Equal(0.2f, gains[0], 3);
        organ.SetEnclosure(0, 127 / 2);
        Assert.InRange(gains[0], 0.59f, 0.6f);
    }

    [Fact]
    public void Only_real_expression_pedals_close_the_swell_box()
    {
        var odf = TestOrgan();
        odf.Enclosures.Add(new GoEnclosure { Name = "Swell box", AmpMinimumLevel = 20 });
        odf.Enclosures.Add(new GoEnclosure { Name = "Voicing slider Montre", AmpMinimumLevel = 0 });   // a volume control, not a box
        odf.Enclosures.Add(new GoEnclosure { Name = "Crescendo", AmpMinimumLevel = 100 });             // does not attenuate
        odf.WindchestGroups[0].EnclosureRefs.AddRange([1, 2, 3]);
        var closed = new Dictionary<int, float>();
        var organ = new OrganController(odf, new Recorder(), windchestClosedChanged: (w, c) => closed[w] = c);
        organ.Start();

        Assert.Equal(0f, organ.WindchestClosed(0));
        organ.SetEnclosure(1, 0);
        organ.SetEnclosure(2, 0);
        Assert.Equal(0f, closed[0]);
        organ.SetEnclosure(0, 0);
        Assert.Equal(1f, closed[0]);
        organ.SetEnclosure(0, 127 / 2);
        Assert.InRange(closed[0], 0.5f, 0.51f);
    }

    [Fact]
    public void Tremulants_notify_the_sound_engine()
    {
        var odf = TestOrgan();
        odf.Tremulants.Add(new GoTremulant { Name = "Trem" });
        var calls = new List<(int, bool)>();
        var organ = new OrganController(odf, new Recorder(), tremulantChanged: (t, on) => calls.Add((t, on)));
        organ.Start();

        organ.Tremulants[0].Toggle();
        organ.Tremulants[0].Toggle();

        Assert.Equal([(0, true), (0, false)], calls);
    }

    [Fact]
    public void Keys_outside_the_manual_are_ignored_and_ReleaseAllKeys_silences_everything()
    {
        var (organ, sink) = Build(TestOrgan());
        var great = organ.Manuals[1];
        great.Stops[0].Set(true);
        great.SetMidiNoteState(20, 100);
        great.SetMidiNoteState(120, 100);
        Assert.Empty(sink.Sounding);

        great.SetMidiNoteState(40, 100);
        great.SetMidiNoteState(41, 100);
        organ.ReleaseAllKeys();

        Assert.Empty(sink.Sounding);
    }

    [Fact]
    public void A_stop_with_its_own_pipes_and_a_REF_stop_share_one_pipe()
    {
        var odf = TestOrgan();
        // Old-style Great stop: 61 pipes in the [Stop] section -> hidden rank after the ODF ranks and the pedal one
        var own = new GoStop { Name = "Montre 8", NumberOfAccessiblePipes = 61 };
        own.InlineRank = Rank("Montre 8", 61);
        odf.Manuals[1].Stops.Add(own);
        // Pedal stop borrowing it: REF:manual 1 (Great), stop 2, pipe n
        var borrowed = new GoStop { Name = "Montre 8 (ped)", NumberOfAccessiblePipes = 30 };
        borrowed.InlineRank = Rank("Montre 8 (ped)", 30);
        for (int i = 0; i < 30; i++) borrowed.InlineRank.Pipes[i].SamplePath = $"REF:001:002:{i + 1:D3}";
        odf.Manuals[0].Stops.Add(borrowed);
        var (organ, sink) = Build(odf);

        Assert.Equal(152 + 61 + 30, organ.TotalPipes);
        organ.Manuals[1].Stops[1].Set(true);
        organ.Manuals[0].Stops[1].Set(true);

        organ.Manuals[1].SetMidiNoteState(36, 100);
        organ.Manuals[0].SetMidiNoteState(36, 100);
        Assert.Equal([182], sink.Sounding);     // the same Great pipe (pedal hidden rank comes first: 152..181), never the REF pipe

        organ.Manuals[1].SetMidiNoteState(36, 0);
        Assert.Equal([182], sink.Sounding);     // still held by the pedal
        organ.Manuals[0].SetMidiNoteState(36, 0);
        Assert.Empty(sink.Sounding);
    }

    [Fact]
    public void The_blower_drawn_at_start_is_listed_among_the_pipes_to_resend_to_a_new_sound_card()
    {
        var odf = TestOrgan();
        odf.Ranks.Add(Rank("Blower", 1)); // global pipe 152
        odf.Manuals[1].Stops.Add(new GoStop
        {
            Name = "Rumore: mantice", NoiseKind = GoNoiseKind.Blower, NumberOfAccessiblePipes = 1,
            DefaultToEngaged = true, GcState = -1, RankRefs = { new GoStopRankRef { RankNumber = 4, PipeCount = 1 } },
        });
        var (organ, sink) = Build(odf);
        Assert.Equal([152], sink.Sounding); // a one-pipe stop sounds while drawn

        // StartAudio after a driver change: the new engine only learns what is held from here
        organ.ReleaseAllKeys();
        Assert.Equal([152], organ.SoundingPipes());
    }
}
