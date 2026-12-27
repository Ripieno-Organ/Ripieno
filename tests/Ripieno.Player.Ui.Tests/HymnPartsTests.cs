using Ripieno.Player.Engine.Liturgy;
using Ripieno.Player.Engine.Midi;
using Ripieno.Player.Engine.Model;
using Ripieno.Player.Services;

namespace Ripieno.Player.Ui.Tests;

/// <summary>
/// Ripieno plays a canto by itself and draws the stops a part has of its own (26 Dec 2026): the refrain's at the refrain,
/// the last round's from the last stanza to the end, and what was drawn before comes back.
/// </summary>
public class HymnPartsTests
{
    private sealed class Mute : IMidiSongTarget
    {
        public void Note(int track, int channel, int note, int velocity) { }
        public void Controller(int track, int channel, int controller, int value) { }
        public void Stop(string name, bool on) { }
        public void ReleaseAll() { }
    }

    /// <summary>The six-bar chorale: bars 1-3 the stanza, 4-6 the refrain, played stanza then refrain.</summary>
    private static Canto Sample() => new()
    {
        File = "corale.musicxml",
        Sections =
        [
            new() { Name = "Strofa", Kind = CantoSectionKind.Strofa, FromBar = 1, ToBar = 3 },
            new() { Name = "Ritornello", Kind = CantoSectionKind.Ritornello, FromBar = 4, ToBar = 6 },
        ],
        Round = ["Strofa", "Ritornello"],
    };

    /// <summary>
    /// An organ whose knobs are switches (Azzio, Giubiasco): every stop follows its own knob AND one switch common to all,
    /// and each knob drives two noises too. The small brother of <c>ReadyMadeTests.SwitchOrgan</c> in the engine's tests.
    /// </summary>
    private static OrganController SwitchOrgan()
    {
        var odf = new Ripieno.Core.Models.Go.GoOrgan { HasPedals = true, ChurchName = "Interruttori" };
        odf.WindchestGroups.Add(new Ripieno.Core.Models.Go.GoWindchestGroup());
        var rank = new Ripieno.Core.Models.Go.GoRank { Name = "R", NumberOfLogicalPipes = 61 };
        for (int i = 1; i <= 61; i++) rank.Pipes.Add(new Ripieno.Core.Models.Go.GoPipe { PipeNumber = i, SamplePath = $"p{i}.wav" });
        odf.Ranks.Add(rank);
        odf.Switches.Add(new Ripieno.Core.Models.Go.GoSwitch { Name = "Comune", DefaultToEngaged = true });
        foreach (var (name, stops) in new[] { ("Pedale", new[] { "Subbasso 16", "Basso 8" }), ("Grand'Organo", new[] { "Principale 8", "Ottava 4", "Decimaquinta 2", "Ripieno 4 file", "Tromba 8" }) })
        {
            var manual = new Ripieno.Core.Models.Go.GoManual { Name = name };
            foreach (string stop in stops)
            {
                odf.Switches.Add(new Ripieno.Core.Models.Go.GoSwitch { Name = "Pomello " + stop });
                int knob = odf.Switches.Count;
                Ripieno.Core.Models.Go.GoStop Stop(string n, params int[] switches)
                {
                    var s = new Ripieno.Core.Models.Go.GoStop { Name = n, NumberOfAccessiblePipes = 61, Function = "And" };
                    s.RankRefs.Add(new Ripieno.Core.Models.Go.GoStopRankRef { RankNumber = 1, FirstPipeNumber = 1, FirstAccessibleKeyNumber = 1 });
                    s.SwitchRefs.AddRange(switches);
                    return s;
                }
                manual.Stops.Add(Stop(stop, knob, 1));
                foreach (string noise in new[] { "attack", "release" })
                {
                    var n = Stop($"Stop {noise} noise {stop}", knob);
                    n.NoiseKind = Ripieno.Core.Models.Go.GoNoiseKind.StopAction;
                    manual.Stops.Add(n);
                }
            }
            odf.Manuals.Add(manual);
        }
        var organ = new OrganController(odf, new TestSupport.Silent());
        organ.Start();
        return organ;
    }

    /// <summary>The speaking stops that sound (the noises of the knobs left out).</summary>
    private static string Drawn(OrganController organ) =>
        string.Join(", ", organ.Manuals.SelectMany(m => m.Stops).Where(s => s.IsEngaged && !s.IsNoise).Select(s => s.Name));

    /// <summary>The canto played to its end on a silent organ: what is drawn at the start of every part, and after the end.</summary>
    private static (List<(CantoSectionKind Kind, bool Last, string Stops)> Parts, string After) Play(Canto canto, int verses, Action<OrganController> before, OrganController? on = null)
    {
        string folder = Path.Combine(Path.GetTempPath(), "ripieno-parti-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            string path = Path.Combine(folder, "corale.musicxml");
            File.WriteAllBytes(path, TestSupport.Satb());
            var organ = on ?? new OrganController(TestSupport.TestOrgan(), new TestSupport.Silent());
            var session = TestSupport.Session(organ);
            session.LoadHymn(path, verses, canto: canto);
            before(organ);
            var hymn = session.Hymn!;
            var parts = new List<(CantoSectionKind, bool, string)>();
            int turn = -1;
            // Looked at after the session has drawn (it listens first)
            session.HymnChanged += () =>
            {
                if (hymn.PartTurn == turn || hymn.PartKind is not { } kind) return;
                turn = hymn.PartTurn;
                parts.Add((kind, hymn.LastRound, Drawn(organ)));
            };
            var target = new Mute();
            session.Do(_ => hymn.Play());
            bool more = true;
            for (double t = 0; more && t < 300; t += 0.004) session.Do(_ => more = hymn.Pump(t, target));
            Assert.True(hymn.Finished);
            return (parts, Drawn(organ));
        }
        finally { Directory.Delete(folder, true); }
    }

    private static void Draw(OrganController organ, params string[] names)
    {
        foreach (var s in organ.Manuals.SelectMany(m => m.Stops)) s.Engage(names.Contains(s.Name));
    }

    [Fact]
    public void TheRefrainAndTheLastRoundGetTheirStopsAndTheOnesOfBeforeComeBack()
    {
        var canto = Sample();
        canto.SetSoundOf(CantoPart.Ritornello, HymnSound.Principale, "");
        canto.SetSoundOf(CantoPart.UltimaStrofa, HymnSound.Ripieno, "");
        const string mine = "Principal 8, Octave 4, Trompete 8";
        var (parts, after) = Play(canto, verses: 2, organ => Draw(organ, "Principal 8", "Octave 4", "Trompete 8"));

        Assert.Equal([CantoSectionKind.Strofa, CantoSectionKind.Ritornello, CantoSectionKind.Strofa, CantoSectionKind.Ritornello], parts.Select(p => p.Kind));
        Assert.Equal([false, false, true, true], parts.Select(p => p.Last));
        Assert.Equal(mine, parts[0].Stops);                 // the first stanza: what the organist had drawn
        Assert.Equal("Principal 8", parts[1].Stops);        // the refrain: its own sound
        Assert.Contains("Mixtur IV", parts[2].Stops);       // the last stanza: the ripieno...
        Assert.DoesNotContain("Trompete 8", parts[2].Stops);
        Assert.Equal(parts[2].Stops, parts[3].Stops);       // ...kept in the refrain that follows it
        Assert.Equal(mine, after);                          // and at the end the stops of before are back
    }

    [Fact]
    public void BetweenTwoRefrainsTheStanzaGetsBackWhatWasDrawn()
    {
        var canto = Sample();
        canto.SetSoundOf(CantoPart.Ritornello, HymnSound.Ripieno, "");
        var (parts, after) = Play(canto, verses: 3, organ => Draw(organ, "Principal 8"));
        Assert.Equal(6, parts.Count);
        for (int k = 0; k < 6; k += 2)
        {
            Assert.Equal("Principal 8", parts[k].Stops);
            Assert.Contains("Mixtur IV", parts[k + 1].Stops);
        }
        Assert.Equal("Principal 8", after);
    }

    /// <summary>The same where every knob is a switch (25 Dec 2026, the rule: whatever moves stops is tried on both kinds of console).</summary>
    [Fact]
    public void OnAnOrganOfSwitchesTheKnobsOfThePartAreMovedAndPutBack()
    {
        var canto = Sample();
        canto.SetSoundOf(CantoPart.Ritornello, HymnSound.Ripieno, "");
        var organ = SwitchOrgan();
        var (parts, after) = Play(canto, verses: 2, o =>
        {
            foreach (string knob in new[] { "Pomello Principale 8", "Pomello Tromba 8" }) o.Switches.First(s => s.Name == knob).Set(true);
        }, organ);
        const string mine = "Principale 8, Tromba 8";
        Assert.Equal(4, parts.Count);
        Assert.Equal(mine, parts[0].Stops);
        Assert.Equal("Principale 8, Ottava 4, Decimaquinta 2, Ripieno 4 file", parts[1].Stops);   // the trumpet's knob went in
        Assert.Equal(mine, parts[2].Stops);
        Assert.Equal(parts[1].Stops, parts[3].Stops);
        Assert.Equal(mine, after);
        Assert.True(organ.Switches.First(s => s.Name == "Comune").IsEngaged, "the switch every stop shares is never pushed in");
        Assert.True(organ.Switches.First(s => s.Name == "Pomello Tromba 8").IsEngaged, "the organist's knob is out again");
        Assert.False(organ.Switches.First(s => s.Name == "Pomello Ripieno 4 file").IsEngaged);
    }

    [Fact]
    public void ACantoWithoutPartsNeverTouchesAStop()
    {
        var (parts, after) = Play(Sample(), verses: 2, organ => Draw(organ, "Gedackt 8", "Oboe 8"));
        Assert.All(parts, p => Assert.Equal("Gedackt 8, Oboe 8", p.Stops));
        Assert.Equal("Gedackt 8, Oboe 8", after);
    }
}
