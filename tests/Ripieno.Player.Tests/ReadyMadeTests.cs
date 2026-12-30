using Ripieno.Core.Models.Go;
using Ripieno.Player.Engine.Model;
using Xunit;

namespace Ripieno.Player.Tests;

/// <summary>
/// «Registrazioni pronte» (25 Dec 2026): on the organist's press the empty generals 1-5 and the empty crescendo are
/// filled from the stop names; what the organist stored is never touched.
/// </summary>
public sealed class ReadyMadeTests
{
    private sealed class NullSink : IPipeSink
    {
        public void PipeOn(int pipe) { }
        public void PipeOff(int pipe) { }
    }

    private static GoStop Stop(string name)
    {
        var s = new GoStop { Name = name, NumberOfAccessiblePipes = 61 };
        s.RankRefs.Add(new GoStopRankRef { RankNumber = 1, FirstPipeNumber = 1, FirstAccessibleKeyNumber = 1 });
        return s;
    }

    private static OrganController Organ()
    {
        var odf = new GoOrgan { HasPedals = true, ChurchName = "Prova" };
        odf.WindchestGroups.Add(new GoWindchestGroup());
        var rank = new GoRank { Name = "R", NumberOfLogicalPipes = 61 };
        for (int i = 1; i <= 61; i++) rank.Pipes.Add(new GoPipe { PipeNumber = i, SamplePath = $"p{i}.wav" });
        odf.Ranks.Add(rank);
        var pedal = new GoManual { Name = "Pedale" };
        foreach (string name in new[] { "Subbasso 16", "Basso 8", "Ottava 4", "Trombone 16" }) pedal.Stops.Add(Stop(name));
        var great = new GoManual { Name = "Grand'Organo" };
        foreach (string name in new[] { "Principale 8", "Ottava 4", "Decimaquinta 2", "Ripieno 4 file", "Flauto 8", "Tromba 8" }) great.Stops.Add(Stop(name));
        great.Couplers.Add(new GoCoupler { Name = "Sw/Gt", DestinationManual = 2, NumberOfKeys = 127 });
        great.TremulantRefs.Add(1);
        var swell = new GoManual { Name = "Espressivo" };
        foreach (string name in new[] { "Bordone 8", "Flauto 4", "Oboe 8" }) swell.Stops.Add(Stop(name));
        odf.Manuals.Add(pedal);
        odf.Manuals.Add(great);
        odf.Manuals.Add(swell);
        odf.Tremulants.Add(new GoTremulant { Name = "Tremolo" });
        var organ = new OrganController(odf, new NullSink());
        organ.Start();
        return organ;
    }

    /// <summary>The stops drawn, each with the letter of its keyboard (P, G, E).</summary>
    private static string[] Drawn(OrganController o) =>
        o.Manuals.SelectMany((m, i) => m.Stops.Where(s => s.IsEngaged).Select(s => "PGE"[i] + " " + s.Name)).ToArray();

    private static Drawstop Named(OrganController o, int manual, string name) => o.Manuals[manual].Stops.First(s => s.Name == name);

    [Fact]
    public void TheFiveGeneralsGoFromTheSoftestToTheRipieno()
    {
        var o = Organ();
        var done = o.FillReadyMade();
        Assert.Equal([1, 2, 3, 4, 5], done.Generals);
        Assert.True(done.Crescendo);

        o.SetterGenerals.Push(1);
        Assert.Equal(["P Subbasso 16", "G Flauto 8", "E Bordone 8"], Drawn(o));
        o.SetterGenerals.Push(2);
        Assert.Equal(["P Subbasso 16", "G Flauto 8", "E Bordone 8", "E Flauto 4"], Drawn(o));
        o.SetterGenerals.Push(3);
        Assert.Equal(["P Subbasso 16", "P Basso 8", "G Principale 8", "E Bordone 8"], Drawn(o));
        o.SetterGenerals.Push(4);
        Assert.Equal(["P Subbasso 16", "P Basso 8", "G Principale 8", "G Ottava 4", "E Bordone 8"], Drawn(o));
        o.SetterGenerals.Push(5);
        Assert.Equal(["P Subbasso 16", "P Basso 8", "P Ottava 4", "G Principale 8", "G Ottava 4", "G Decimaquinta 2", "G Ripieno 4 file", "E Bordone 8"], Drawn(o));
    }

    [Fact]
    public void WhatTheOrganistStoredIsNeverTouchedAndASecondPressDoesNothing()
    {
        var o = Organ();
        Named(o, 1, "Tromba 8").Set(true);
        o.SetMode = true;
        o.SetterGenerals.Push(2);
        o.GeneralCancel();

        var done = o.FillReadyMade();
        Assert.Equal([1, 3, 4, 5], done.Generals);
        o.SetterGenerals.Push(2);
        Assert.Equal(["G Tromba 8"], Drawn(o));

        var again = o.FillReadyMade();
        Assert.False(again.Anything);
        Assert.False(again.Locked || again.NothingRecognised);
    }

    [Fact]
    public void OnlyTheBankInUseIsFilled()
    {
        var o = Organ();
        o.FillReadyMade();
        o.SetterGenerals.NextBank();
        Assert.True(o.SetterGenerals.IsEmpty(1));
        Assert.Equal([1, 2, 3, 4, 5], o.FillReadyMade().Generals);
    }

    [Fact]
    public void LockedMemoriesAreRefused()
    {
        var o = Organ();
        o.CombinationsLocked = true;
        var done = o.FillReadyMade();
        Assert.True(done.Locked);
        Assert.False(done.Anything);
        o.CombinationsLocked = false;
        Assert.True(o.SetterGenerals.IsEmpty(1));
    }

    [Fact]
    public void AReadyGeneralTakesInTheOtherStopsAndLeavesCouplersAndTremulantsAlone()
    {
        var o = Organ();
        o.FillReadyMade();
        Named(o, 1, "Tromba 8").Set(true);
        Named(o, 2, "Oboe 8").Set(true);
        o.Manuals[1].Couplers[0].Set(true);
        o.Tremulants[0].Set(true);

        o.SetterGenerals.Push(3);
        Assert.Equal(["P Subbasso 16", "P Basso 8", "G Principale 8", "E Bordone 8"], Drawn(o));
        Assert.True(o.Manuals[1].Couplers[0].IsEngaged);
        Assert.True(o.Tremulants[0].IsEngaged);
    }

    [Fact]
    public void TheCrescendoClimbsStopByStopOverWhatTheOrganistDrewAndGoesAwayWhenClosed()
    {
        var o = Organ();
        o.FillReadyMade();
        Named(o, 2, "Oboe 8").Set(true);

        o.Crescendo.SetStep(1);
        Assert.Equal(["P Subbasso 16", "G Flauto 8", "E Bordone 8", "E Oboe 8"], Drawn(o));

        int before = Drawn(o).Length;
        for (int step = 2; step <= CrescendoControl.Steps; step++)
        {
            o.Crescendo.SetStep(step);
            int now = Drawn(o).Length;
            Assert.True(now >= before, $"step {step} draws fewer stops than the one before");
            before = now;
        }
        Assert.Equal(["P Subbasso 16", "P Basso 8", "P Ottava 4", "G Principale 8", "G Ottava 4", "G Decimaquinta 2", "G Ripieno 4 file", "G Flauto 8", "E Bordone 8", "E Flauto 4", "E Oboe 8"], Drawn(o));

        o.Crescendo.SetStep(0);
        Assert.Equal(["E Oboe 8"], Drawn(o));
    }

    [Fact]
    public void ACrescendoWithAStepStoredIsLeftAsItIs()
    {
        var o = Organ();
        Named(o, 1, "Tromba 8").Set(true);
        Assert.True(o.Crescendo.Store(7));
        o.GeneralCancel();

        var done = o.FillReadyMade();
        Assert.False(done.Crescendo);
        Assert.Equal([1, 2, 3, 4, 5], done.Generals);
        Assert.True(o.Crescendo.IsEmpty(1));
        Assert.True(o.Crescendo.OverrideMode);
    }

    [Fact]
    public void SavedAndLoadedTheReadyRegistrationsAreTheSame()
    {
        var o = Organ();
        o.FillReadyMade();
        var saved = o.ExportCombinations();

        var other = Organ();
        other.ImportCombinations(saved);
        other.Manuals[1].Couplers[0].Set(true);
        other.SetterGenerals.Push(4);
        Assert.Equal(["P Subbasso 16", "P Basso 8", "G Principale 8", "G Ottava 4", "E Bordone 8"], Drawn(other));
        Assert.True(other.Manuals[1].Couplers[0].IsEngaged, "a coupler is still left alone after a save and a load");
        Assert.False(other.Crescendo.OverrideMode);
        Assert.False(other.FillReadyMade().Anything);
    }

    // ------------------------------------------------------------------ knobs that are switches (Azzio, Giubiasco)

    /// <summary>27 Dec 2026, user on Azzio: «Tutti» lit and no stop came on, for there the knobs are switches.</summary>
    [Fact]
    public void Tutti_plays_an_organ_whose_knobs_are_switches_and_gives_the_registration_back()
    {
        var o = SwitchOrgan();
        Switch(o, "Pomello Tromba 8").Set(true);
        var before = Sounding(o);
        o.Tutti = true;
        var all = Sounding(o);
        Assert.Contains("P Subbasso 16", all);
        Assert.Contains("G Principale 8", all);
        Assert.Contains("G Ripieno 4 file", all);
        Assert.True(o.Manuals[1].Couplers[0].IsEngaged);
        Assert.False(Switch(o, "Pomello Bordone 8").IsEngaged && Switch(o, "Pomello Flauto 4").IsEngaged, "two positions of one lever are never both on");
        o.Tutti = false;
        Assert.Equal(before, Sounding(o));
        Assert.False(o.Manuals[1].Couplers[0].IsEngaged);
    }

    /// <summary>
    /// An organ as Giubiasco and Azzio are written (25 Dec 2026: «Registrazioni pronte» did nothing there): every knob is a
    /// switch, its stop follows it together with ONE switch common to all the stops, and with two noises of the knob itself;
    /// a coupler is a switch too; «Bordone 8» and «Flauto 4» of the Espressivo are two positions of one lever.
    /// </summary>
    internal static OrganController SwitchOrgan(bool commonOn = true)
    {
        var odf = new GoOrgan { HasPedals = true, ChurchName = "Interruttori" };
        odf.WindchestGroups.Add(new GoWindchestGroup());
        var rank = new GoRank { Name = "R", NumberOfLogicalPipes = 61 };
        for (int i = 1; i <= 61; i++) rank.Pipes.Add(new GoPipe { PipeNumber = i, SamplePath = $"p{i}.wav" });
        odf.Ranks.Add(rank);
        odf.Switches.Add(new GoSwitch { Name = "Comune", DefaultToEngaged = commonOn });   // switch 1
        GoManual Manual(string name, params string[] stops)
        {
            var manual = new GoManual { Name = name };
            foreach (string stop in stops)
            {
                odf.Switches.Add(new GoSwitch { Name = "Pomello " + stop });
                int knob = odf.Switches.Count;
                var s = Stop(stop);
                s.Function = "And";
                s.SwitchRefs.AddRange([knob, 1]);
                manual.Stops.Add(s);
                foreach (string noise in new[] { "attack", "release" })
                {
                    var n = Stop($"Stop {noise} noise {stop}");
                    n.Function = "And";
                    n.NoiseKind = GoNoiseKind.StopAction;
                    n.SwitchRefs.Add(knob);
                    manual.Stops.Add(n);
                }
            }
            odf.Manuals.Add(manual);
            return manual;
        }
        Manual("Pedale", "Subbasso 16", "Basso 8", "Ottava 4");
        var great = Manual("Grand'Organo", "Principale 8", "Ottava 4", "Decimaquinta 2", "Ripieno 4 file", "Flauto 8", "Tromba 8");
        Manual("Espressivo", "Bordone 8", "Flauto 4", "Oboe 8");
        // the two positions of one lever
        int bordone = odf.Switches.ToList().FindIndex(s => s.Name == "Pomello Bordone 8") + 1, flauto = odf.Switches.ToList().FindIndex(s => s.Name == "Pomello Flauto 4") + 1;
        odf.Switches[bordone - 1].Excludes.Add(flauto);
        odf.Switches[flauto - 1].Excludes.Add(bordone);
        odf.Switches.Add(new GoSwitch { Name = "Pomello unione" });
        var coupler = new GoCoupler { Name = "Sw/Gt", DestinationManual = 2, NumberOfKeys = 127, Function = "And" };
        coupler.SwitchRefs.Add(odf.Switches.Count);
        great.Couplers.Add(coupler);
        var organ = new OrganController(odf, new NullSink());
        organ.Start();
        return organ;
    }

    /// <summary>
    /// NEOCLASSIC on the Xeon (28 Dec 2026): the six couplers are all called «KEY_ACT», the name of the Hauptwerk key
    /// action, and their knobs are switches of the same name. Each is engraved with what it joins, in the divisions'
    /// own marks; a coupler with a name of its own keeps it.
    /// </summary>
    [Fact]
    public void CouplersWithNoNameOfTheirOwnAreEngravedByWhatTheyJoin()
    {
        var odf = new GoOrgan { HasPedals = true, ChurchName = "Unioni" };
        odf.WindchestGroups.Add(new GoWindchestGroup());
        var rank = new GoRank { Name = "R", NumberOfLogicalPipes = 61 };
        for (int i = 1; i <= 61; i++) rank.Pipes.Add(new GoPipe { PipeNumber = i, SamplePath = $"p{i}.wav" });
        odf.Ranks.Add(rank);
        GoManual Manual(string name, params string[] stops)
        {
            var manual = new GoManual { Name = name };
            foreach (string stop in stops) manual.Stops.Add(Stop(stop));
            odf.Manuals.Add(manual);
            return manual;
        }
        var pedal = Manual("Pedal", "P - UNTERSATZ 32", "P - PRAESTANT 16");
        var great = Manual("Hauptwerk", "HW - PRAESTANT 8", "HW - OCTAVE 4");
        Manual("Rueckpositiv", "RP - GEDACKT 8", "RP - CYMBEL");
        void Switched(GoManual on, int destination, string name, int shift = 0)
        {
            odf.Switches.Add(new GoSwitch { Name = name });
            var c = new GoCoupler { Name = name, DestinationManual = destination, DestinationKeyshift = shift, NumberOfKeys = 127, Function = "And" };
            c.SwitchRefs.Add(odf.Switches.Count);
            on.Couplers.Add(c);
        }
        Switched(pedal, 1, "KEY_ACT");
        Switched(pedal, 2, "KEY_ACT");
        Switched(great, 2, "KEY_ACT", 12);
        Switched(great, 2, "Koppel Rueckpositiv");
        var organ = new OrganController(odf, new NullSink());
        organ.Start();

        Assert.Equal(["HW/P", "RP/P", "RP/HW 4'", "Koppel Rueckpositiv"], organ.Switches.Select(organ.EngravedName));
        Assert.Equal("RP/P", Ripieno.Player.Engine.Layout.StopLabel.Parse(organ.EngravedName(organ.Switches[1])).Name);
        Assert.Equal("Untersatz", Ripieno.Player.Engine.Layout.StopLabel.Parse(organ.EngravedName(organ.Manuals[0].Stops[0])).Name);
    }

    /// <summary>The speaking stops that sound, each with the letter of its keyboard.</summary>
    private static string[] Sounding(OrganController o) =>
        o.Manuals.SelectMany((m, i) => m.Stops.Where(s => s.IsEngaged && !s.IsNoise).Select(s => "PGE"[i] + " " + s.Name)).ToArray();

    private static SwitchControl Switch(OrganController o, string name) => o.Switches.First(s => s.Name == name);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void KnobsThatAreSwitchesGetTheirFiveGeneralsToo(bool commonOn)
    {
        var o = SwitchOrgan(commonOn);
        var done = o.FillReadyMade();
        Assert.False(done.NothingRecognised);
        Assert.Equal([1, 2, 3, 4, 5], done.Generals);
        Assert.True(done.Crescendo);

        // something else drawn before, and the coupler on: the first goes in, the second stays
        Switch(o, "Pomello Tromba 8").Set(true);
        Switch(o, "Pomello unione").Set(true);
        o.SetterGenerals.Push(1);
        Assert.Equal(["P Subbasso 16", "G Flauto 8", "E Bordone 8"], Sounding(o));
        o.SetterGenerals.Push(2);
        // (Bordone 8 and Flauto 4 are one lever here: the second position asked is left in)
        Assert.Equal(["P Subbasso 16", "G Flauto 8", "E Bordone 8"], Sounding(o));
        o.SetterGenerals.Push(3);
        Assert.Equal(["P Subbasso 16", "P Basso 8", "G Principale 8", "E Bordone 8"], Sounding(o));
        o.SetterGenerals.Push(5);
        Assert.Equal(["P Subbasso 16", "P Basso 8", "P Ottava 4", "G Principale 8", "G Ottava 4", "G Decimaquinta 2", "G Ripieno 4 file", "E Bordone 8"], Sounding(o));
        o.SetterGenerals.Push(1);
        Assert.Equal(["P Subbasso 16", "G Flauto 8", "E Bordone 8"], Sounding(o));

        Assert.True(Switch(o, "Comune").IsEngaged, "the switch every stop shares is on, never pushed in");
        Assert.True(Switch(o, "Pomello unione").IsEngaged, "a coupler is left as the organist has it");
        Assert.True(o.Manuals[1].Couplers[0].IsEngaged);
        Assert.False(Switch(o, "Pomello Bordone 8").IsEngaged && Switch(o, "Pomello Flauto 4").IsEngaged, "two positions of one lever are never both on");
        // the noises of a knob follow the knob
        Assert.True(o.Manuals[1].Stops.First(s => s.Name == "Stop attack noise Flauto 8").IsEngaged);
        Assert.False(o.Manuals[1].Stops.First(s => s.Name == "Stop attack noise Tromba 8").IsEngaged);
    }

    [Fact]
    public void TheCrescendoClimbsOnKnobsThatAreSwitchesAndGivesThemBack()
    {
        var o = SwitchOrgan();
        o.FillReadyMade();
        Switch(o, "Pomello Oboe 8").Set(true);

        o.Crescendo.SetStep(1);
        Assert.Equal(["P Subbasso 16", "G Flauto 8", "E Bordone 8", "E Oboe 8"], Sounding(o));
        int before = Sounding(o).Length;
        for (int step = 2; step <= CrescendoControl.Steps; step++)
        {
            o.Crescendo.SetStep(step);
            int now = Sounding(o).Length;
            Assert.True(now >= before, $"step {step} draws fewer stops than the one before");
            Assert.False(Switch(o, "Pomello Bordone 8").IsEngaged && Switch(o, "Pomello Flauto 4").IsEngaged, $"step {step}: two positions of one lever");
            before = now;
        }
        Assert.Contains("G Ripieno 4 file", Sounding(o));
        o.Crescendo.SetStep(0);
        Assert.Equal(["E Oboe 8"], Sounding(o));
        Assert.True(Switch(o, "Comune").IsEngaged);
    }

    [Fact]
    public void SavedAndLoadedTheReadyRegistrationsOfSwitchesAreTheSame()
    {
        var o = SwitchOrgan();
        o.FillReadyMade();
        var other = SwitchOrgan();
        other.ImportCombinations(o.ExportCombinations());
        other.SetterGenerals.Push(3);
        Assert.Equal(["P Subbasso 16", "P Basso 8", "G Principale 8", "E Bordone 8"], Sounding(other));
        Assert.False(other.FillReadyMade().Anything);
    }

    [Fact]
    public void AStopWhoseKnobAlsoDrivesItsNoisesIsPushedInByAHand()
    {
        // Supposed by Opus on Giubiasco (25 Dec 2026): the knob pulls the stop and two noises, so it «pulled three» and a
        // canto could not push the stop in
        var o = SwitchOrgan();
        var principal = o.Manuals[1].Stops.First(s => s.Name == "Principale 8");
        principal.Engage(true);
        Assert.True(principal.IsEngaged);
        principal.Engage(false);
        Assert.False(principal.IsEngaged);
        Assert.True(Switch(o, "Comune").IsEngaged, "pushing one stop in leaves the switch of all the others alone");
    }

    [Fact]
    public void AFrenchChorusIsFoundWithItsPleinJeuWrittenWithAHyphen()
    {
        // Pibrac, 25 Dec 2026: «Plein-Jeu 3» was left out of the ripieno, only «plein jeu» was known
        string[] great = ["Montre 8'", "Prestant 4'", "Salicional 8'", "Doublette 2'", "Plein-Jeu 3", "Trompette 8' dessus"];
        Assert.Equal([0, 1, 3, 4], Ripieno.Player.Engine.Liturgy.HymnRegistration.ForManual(great, Ripieno.Player.Engine.Liturgy.HymnSound.Ripieno));
    }

    [Fact]
    public void AStopDividedInBasseAndDessusIsDrawnWhole()
    {
        // Pibrac, 25 Dec 2026 (RipienoCheck pronte): «Bourdon 8' dessus» alone left the bass of the keyboard mute
        string[] great = ["Montre 8'", "Bourdon 8' basse", "Bourdon 8' dessus", "Prestant 4'", "Trompette 8' basse  ", "Trompette 8' dessus"];
        Assert.Equal([1, 2], Ripieno.Player.Engine.Liturgy.HymnRegistration.ForManual(great, Ripieno.Player.Engine.Liturgy.HymnSound.Dolce).Order());
    }

    [Fact]
    public void AnOrganWhoseStopsSayNothingGetsNothing()
    {
        var odf = new GoOrgan { HasPedals = false, ChurchName = "Muto" };
        odf.WindchestGroups.Add(new GoWindchestGroup());
        var rank = new GoRank { Name = "R", NumberOfLogicalPipes = 61 };
        for (int i = 1; i <= 61; i++) rank.Pipes.Add(new GoPipe { PipeNumber = i, SamplePath = $"p{i}.wav" });
        odf.Ranks.Add(rank);
        var manual = new GoManual { Name = "Tastiera" };
        manual.Stops.Add(Stop("Campane"));
        manual.Stops.Add(Stop("Usignolo"));
        odf.Manuals.Add(manual);
        var o = new OrganController(odf, new NullSink());
        o.Start();

        var done = o.FillReadyMade();
        Assert.True(done.NothingRecognised);
        Assert.True(o.SetterGenerals.IsEmpty(1));
    }
}
