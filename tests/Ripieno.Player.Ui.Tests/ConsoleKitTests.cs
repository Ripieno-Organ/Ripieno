using Ripieno.Player.Controls.Organ3D;
using Ripieno.Player.Services;
using Ripieno.Player.Themes;

namespace Ripieno.Player.Ui.Tests;

/// <summary>
/// The console in perspective is a kit (13 Nov 2026): keyboards and pedalboard always in the same wood, chosen together.
/// </summary>
public class ConsoleKitTests
{
    [Fact]
    public void Every_kit_has_its_pedalboard_in_every_shape_with_the_case_in_the_wood_of_the_keyboards()
    {
        Assert.Equal(ConsoleLook3D.All.Count, KeyboardTheme.Kits.Count);
        foreach (var keys in KeyboardTheme.Kits)
        {
            var look = ConsoleLook3D.All.Single(l => l.Name == keys.PerspectiveLook);
            foreach (var shape in Pedalboard3DTheme.Shapes)
            {
                var pedals = PedalboardTheme.ForKit(look.Name, shape.Name);
                Assert.Equal(look.Name, pedals.Kit);
                Assert.Equal(shape.Name, pedals.Shape);
                var spec = Pedalboard3DTheme.Named(pedals.PerspectivePedals).Make(36, 67);
                Assert.Equal(look.Case, spec.Case);
            }
        }
    }

    [Fact]
    public void The_drawn_lists_hold_no_piece_in_perspective()
    {
        Assert.DoesNotContain(KeyboardTheme.Flat, t => t.Model == KeyModel.Perspective);
        Assert.DoesNotContain(PedalboardTheme.Flat, p => p.PerspectivePedals != null);
        Assert.All(PedalboardTheme.Kits, p => Assert.NotNull(p.PerspectivePedals));
        // every name is found again, and no two pieces share one
        Assert.Equal(PedalboardTheme.BuiltIn.Count, PedalboardTheme.BuiltIn.Select(p => p.Name).Distinct().Count());
        Assert.All(PedalboardTheme.BuiltIn, p => Assert.Same(p, PedalboardTheme.Named(p.Name)));
    }

    [Fact]
    public void An_organ_shows_the_kit_only_when_the_kit_is_on()
    {
        var view = new OrganView { KeyboardThemeName = KeyboardTheme.Flat[1].Name, PedalboardThemeName = PedalboardTheme.Flat[2].Name };
        Assert.False(ConsoleKit.IsOn(view));
        Assert.Same(KeyboardTheme.Flat[1], ConsoleKit.Keys(view));
        Assert.Same(PedalboardTheme.Flat[2], ConsoleKit.Pedals(view));

        view.ConsolePerspective = true;
        view.KitName = "Avorio ed ebano, mogano";
        view.KitPedalShape = "Radiale e concava AGO";
        Assert.Equal("Avorio ed ebano, mogano", ConsoleKit.Keys(view).PerspectiveLook);
        Assert.Equal("Avorio ed ebano, mogano", ConsoleKit.Pedals(view).Kit);
        Assert.Equal("Radiale e concava AGO", ConsoleKit.Pedals(view).Shape);

        // the 3D console wins over the kit (in a build that has it; without, the organ keeps the kit it had before);
        // and the drawn choices were never touched
        view.Console3D = true;
        Assert.Equal(!Console3DBuild.Included, ConsoleKit.IsOn(view));
        view.ConsolePerspective = false;
        Assert.Same(KeyboardTheme.Flat[1], ConsoleKit.Keys(view));
    }

    [Fact]
    public void An_older_choice_of_the_keyboard_in_perspective_becomes_its_kit()
    {
        // before the kits the keyboard in perspective was one of the drawn ones, with any pedalboard under it
        var view = new OrganView { KeyboardThemeName = "Prospettiva · Ebano e osso, rovere chiaro", PedalboardThemeName = "Prospettiva · Dritta, rovere chiaro" };
        Assert.True(ConsoleKit.IsOn(view));
        Assert.Equal("Ebano e osso, rovere chiaro", ConsoleKit.NameOf(view));
        Assert.Equal("Ebano e osso, rovere chiaro", ConsoleKit.Pedals(view).Kit);
        // unknown names never fail: the first kit, the first shape
        view.KitName = "non esiste";
        view.KitPedalShape = "nemmeno";
        Assert.Equal(KeyboardTheme.Kits[0].PerspectiveLook, ConsoleKit.NameOf(view));
        Assert.Equal(Pedalboard3DTheme.Shapes[0].Name, ConsoleKit.Pedals(view).Shape);
    }
}
