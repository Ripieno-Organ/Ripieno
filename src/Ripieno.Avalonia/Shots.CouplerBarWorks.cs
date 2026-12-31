using Avalonia.Controls;
using Avalonia.LogicalTree;
using Ripieno.Core.Models.Go;
using Ripieno.Player.Services;
using Ripieno.Player.Views;

namespace Ripieno.Avalonia;

/// <summary>The couplers' bar pressed as a finger does (part of <c>--prova-barra</c>, 29 Dec 2026), and drawn on narrow and wide screens.</summary>
internal static partial class Shots
{
    private static async Task CouplerBarWorks(OrganSession session, Action<Button> press)
    {
        string shots = Environment.GetEnvironmentVariable("RIPIENO_SCATTI_BARRA") is { Length: > 0 } s ? s : Path.Combine(Path.GetTempPath(), "ripieno-barra");
        Directory.CreateDirectory(shots);
        var bar = new Controls.CouplerBar(session);
        Button Find(string text) => bar.GetLogicalDescendants().OfType<Button>().First(b => (b.Content as string) == text);
        string Plates() => string.Join(" ", bar.GetLogicalDescendants().OfType<Button>().Select(b => b.Content as string).Where(t => t!.Contains('/')));
        bool Lit(string text) => ReferenceEquals(Find(text).BorderBrush, Look.Brass);
        int Dots() => bar.GetLogicalDescendants().OfType<global::Avalonia.Controls.Shapes.Ellipse>().Count(d => d.IsVisible);
        string On() => string.Join(", ", session.Organ!.CouplerChoices.Where(c => c.IsEngaged).Select(c => c.Label));

        Check("unioni: spenta finché non si sceglie", !bar.IsVisible && !session.CouplerBar);
        session.SetCouplerBar(true);
        bar.Refresh();
        Check("unioni: accesa si vede, a 8'", bar.IsVisible && Plates() == "I/P II/P II/I I/II", Plates());
        press(Find("II/I"));
        press(Find("I/P"));
        Check("unioni: II/I e I/P tirate e accese", On() == "I/P, II/I" && Lit("II/I") && Lit("I/P") && !Lit("I/II"), On());
        press(Find("4'"));
        Check("unioni: a 4' anche ogni tastiera su sé stessa, e il punto dice che a 8' c'è qualcosa", Plates() == "I/P 4' II/P 4' I/I 4' II/I 4' I/II 4' II/II 4'" && Dots() == 1, $"{Plates()}; punti {Dots()}");
        press(Find("I/I 4'"));
        press(Find("8'"));
        Check("unioni: tornando a 8' sono ancora accese, il punto è sul 4'", Lit("II/I") && Lit("I/P") && Dots() == 1);
        session.Do(o => o.GeneralCancel());
        bar.Refresh();
        Check("unioni: Annulla gen. le spegne tutte", On() == "" && !Lit("II/I") && Dots() == 0, On());

        // The organ's own coupler, worked by a switch as on Azzio and Norrfjarden, moved from the console and from the bar
        using var big = OrganSession.Drawing(BigOrgan(), session.Settings);
        big.SetCouplerBar(true);
        bar = new Controls.CouplerBar(big);
        big.Do(o => o.Switches[0].Set(true));
        bar.Refresh();
        Check("unioni: il pomello dell'organo accende la sua placca", Lit("II/I"));
        press(Find("II/I"));
        Check("unioni: la placca spenta riporta dentro il pomello dell'organo", !big.Organ!.Switches[0].IsEngaged && !Lit("II/I"));
        press(Find("II/I"));
        press(Find("III/P"));
        press(Find("4'"));
        press(Find("III/III 4'"));
        press(Find("8'"));
        foreach (int width in new[] { 800, 1280, 1920 })
        {
            var row = MainWindow.BottomRow(new Controls.SongBar(big), new Controls.MemoryBar(big), new Controls.OneKeyboardButton(big));
            await Shot(new Border { Background = Look.Ground, Padding = new global::Avalonia.Thickness(10, 6), VerticalAlignment = global::Avalonia.Layout.VerticalAlignment.Top,
                Child = new StackPanel { Spacing = 6, Children = { new Controls.CouplerBar(big), row } } }, width, 100, Path.Combine(shots, $"unioni {width}.png"));
        }
        // The volumes are not on the bar (the user, 29 Dec 2026): a slider for each division in Impostazioni organo › Tastiere
        Check("unioni: sulla barra non c'è nessun cursore", !bar.GetLogicalDescendants().OfType<Slider>().Any());
        Controls.KeyboardsView Keyboards() => new(big, GeneralSettings.PickKeysLook, GeneralSettings.PickPedalsLook) { Compact = true, PickToConnect = true, RightRoom = Controls.KeyboardVolumes.RoomFor(big) };
        string untouched = big.VoicingNow();
        var volumes = new Controls.KeyboardVolumes(big, Keyboards());
        var sliders = volumes.GetLogicalDescendants().OfType<Slider>().ToList();
        var divisions = big.Divisions();
        Check("volumi: un cursore per ogni divisione", sliders.Count == 4 && divisions.Count == 4, $"{sliders.Count} cursori");
        sliders[2].Value = -6;
        sliders[0].Value = 3.2;
        Check("volumi: il cursore mosso è il volume della sua divisione, a passi di mezzo dB", big.DivisionVolume(divisions[2].Division) == -6f && big.DivisionVolume(divisions[0].Division) == 3f
            && big.DivisionVolume(divisions[1].Division) == 0f, $"{big.DivisionVolume(divisions[2].Division)} {big.DivisionVolume(divisions[0].Division)}");
        var (gain, _) = big.Voicing.ToArrays(big.VoicingRanks!);
        Check("volumi: le canne della divisione prendono il suo volume, le altre no", Math.Abs(gain[61 * divisions[2].Division] - 0.5012f) < 0.001f && gain[61 * divisions[1].Division] == 1f);
        var again = new Controls.KeyboardVolumes(big, Keyboards()).GetLogicalDescendants().OfType<Slider>().Select(s => s.Value).ToList();
        Check("volumi: riaprendo la pagina i cursori sono dove erano", again.SequenceEqual([3, 0, -6, 0]), string.Join(" ", again));
        var zeros = volumes.GetLogicalDescendants().OfType<Button>().Where(b => b.Content as string == CouplerBarText.VolumeReset).ToList();
        Check("volumi: «Azzera» è acceso solo dove il volume è spostato", zeros.Select(b => b.IsEnabled).SequenceEqual([true, false, true, false]));
        press(zeros[2]);
        Check("volumi: «Azzera» rimette a zero la sua tastiera e non le altre", sliders[2].Value == 0 && !zeros[2].IsEnabled && big.DivisionVolume(divisions[2].Division) == 0f && big.DivisionVolume(divisions[0].Division) == 3f);
        // A shoe of the console: the slider follows it while the page is shown
        var page = new Window { Width = 843, Height = 420, ShowActivated = false, Content = volumes };
        page.Show();
        big.TakeVolumeMidi(divisions[1].Division, new Ripieno.Player.Engine.Midi.EnclosureMidiBinding(null, 0, 11));
        big.MoveVolumes(new MidiMessage(MidiKind.Controller, 1, 11, 0, "prova"));
        big.CarryOutVolumes();
        Check("volumi: la staffa MIDI chiusa fa tacere la sua tastiera, lo dice solo dov'è collegata, e non muove i cursori", big.VolumeShoe(divisions[1].Division) == 0f && big.VolumeShoe(divisions[0].Division) == 1f && sliders.Select(s => s.Value).SequenceEqual([3.2, 0, 0, 0])
            && volumes.GetLogicalDescendants().OfType<Controls.ShoeMark>().Select(m => m.Says).SequenceEqual([CouplerBarText.ConnectShoe, CouplerBarText.Shoe(0), CouplerBarText.ConnectShoe, CouplerBarText.ConnectShoe]), string.Join(" ", sliders.Select(s => s.Value)));
        await Shot(new Border { Background = Look.Ground, Child = new Controls.KeyboardVolumes(big, Keyboards()) }, 843, 420, Path.Combine(shots, "volumi staffa.png"));
        big.TakeVolumeMidi(divisions[1].Division, Ripieno.Player.Engine.Midi.EnclosureMidiBinding.None);
        Check("volumi: tolto il collegamento, la tastiera torna al suo volume", big.VolumeShoe(divisions[1].Division) == 1f);
        page.Close();
        await Shot(Pages.MidiLearnBox.Content(MidiLearning.ForVolume(big, divisions[1].Division)!, _ => { }, listen: false), 640, 460, Path.Combine(shots, "volume midi.png"));
        big.RestoreVoicing(untouched);
        Check("volumi: Annulla delle impostazioni li rimette com'erano", big.Voicing.IsEmpty && divisions.All(d => big.DivisionVolume(d.Division) == 0f));
        big.SetDivisionVolume(divisions[1].Division, -4);
        foreach (int width in new[] { 516, 843 })
            await Shot(new Border { Background = Look.Ground, Child = new Controls.KeyboardVolumes(big, Keyboards()) }, width, 420, Path.Combine(shots, $"volumi {width}.png"));
        big.RestoreVoicing(untouched);

        session.SetCouplerBar(false);
        bar = new Controls.CouplerBar(session);
        Check("unioni: spenta di nuovo sparisce", !bar.IsVisible);
    }

    /// <summary>Four divisions with German names, the Oberwerk already on the Hauptwerk's keys by a switch.</summary>
    private static GoOrgan BigOrgan()
    {
        var organ = new GoOrgan { HasPedals = true, ChurchName = "Prova grande" };
        organ.WindchestGroups.Add(new GoWindchestGroup());
        foreach (var (name, stopName) in new[] { ("Pedal", "Subbass 16"), ("Rückpositiv", "Gedackt 8"), ("Hauptwerk", "Prinzipal 8"), ("Oberwerk", "Rohrflöte 8") })
        {
            // a rank of its own for each division, so each has a volume
            var rank = new GoRank { Name = stopName, NumberOfLogicalPipes = 61 };
            for (int i = 1; i <= 61; i++) rank.Pipes.Add(new GoPipe { PipeNumber = i, SamplePath = $"p{i}.wav" });
            organ.Ranks.Add(rank);
            var manual = new GoManual { Name = name };
            var stop = new GoStop { Name = stopName, NumberOfAccessiblePipes = 61 };
            stop.RankRefs.Add(new GoStopRankRef { RankNumber = organ.Ranks.Count, FirstPipeNumber = 1, FirstAccessibleKeyNumber = 1 });
            manual.Stops.Add(stop);
            organ.Manuals.Add(manual);
        }
        organ.Switches.Add(new GoSwitch { Name = "HW/RP" });
        var coupler = new GoCoupler { Name = "HW/RP", DestinationManual = 2, NumberOfKeys = 127, Function = "And" };
        coupler.SwitchRefs.Add(1);
        organ.Manuals[1].Couplers.Add(coupler);
        return organ;
    }
}
