using Ripieno.Player.Controls.Organ3D;

namespace Ripieno.Player.Ui.Tests;

/// <summary>
/// The keys and pedals of the 3D are seen going down and coming up (13 Dec 2026): on their way at the first step, in
/// their place after the travel; a model that is not animated (the pictures made in one go) has them there at once.
/// </summary>
public class KeyMotion3DTests
{
    private static double AngleOf(Model3DGroup group) => group.Transform switch
    {
        RotateTransform3D { Rotation: AxisAngleRotation3D a } => a.Angle,
        Transform3DGroup g => g.Children.OfType<RotateTransform3D>().Select(r => r.Rotation).OfType<AxisAngleRotation3D>().First().Angle,
        _ => throw new InvalidOperationException("a key with no rotation"),
    };

    private static ConsoleModel3D Console(bool animated) =>
        new(1, ConsoleLook3D.All[0], pedals: PedalSpec3D.Ago()) { Animated = animated };

    [Theory]
    [InlineData(0, 60)]                           // a natural
    [InlineData(0, 61)]                           // a sharp
    [InlineData(ConsoleModel3D.PedalIndex, 36)]   // a pedal
    public void A_key_goes_down_and_comes_up_in_time(int manual, int midi)
    {
        // where the key is when down: the model that moves at once says it
        var still = Console(animated: false);
        Model3DGroup? moved = null;
        still.Moved += g => moved = g;
        still.Press(manual, midi, true);
        double down = AngleOf(moved!);
        Assert.NotEqual(0, down);
        Assert.False(still.Moving);

        var console = Console(animated: true);
        moved = null;
        console.Moved += g => moved = g;
        console.Press(manual, midi, true);
        Assert.True(console.Moving);
        console.Step();
        // on its way already at the first step, never beyond its place
        Assert.InRange(Math.Abs(AngleOf(moved!)), 1e-6, Math.Abs(down));
        Thread.Sleep((int)ConsoleModel3D.TravelMs + 50);
        Assert.False(console.Step());
        Assert.Equal(down, AngleOf(moved!), 9);

        console.Press(manual, midi, false);
        Thread.Sleep((int)ConsoleModel3D.TravelMs + 50);
        Assert.False(console.Step());
        Assert.Equal(0, AngleOf(moved!), 9);
        Assert.False(console.Moving);
    }

    /// <summary>26 Dec 2026, user: the pedalboard is always of the organ's colour; alone (the kits) it keeps its own wood.</summary>
    [Fact]
    public void Under_keyboards_the_pedalboard_has_the_organs_wood()
    {
        var look = ConsoleLook3D.IvoryAndMahogany;
        var pedals = PedalSpec3D.Straight();
        static bool Has(ConsoleModel3D c, Finish3D wood) =>
            c.Pedalboard!.Model.Children.OfType<GeometryModel3D>().Any(g => ReferenceEquals(g.Material, wood.Material()));
        var organ = new ConsoleModel3D(2, look, pedals: pedals);
        Assert.True(Has(organ, look.Case));
        Assert.False(Has(organ, pedals.Case));
        Assert.True(Has(new ConsoleModel3D(0, look, pedals: pedals), pedals.Case));
    }

    [Fact]
    public void A_key_let_go_half_way_comes_back_from_where_it_is()
    {
        var console = Console(animated: true);
        Model3DGroup? moved = null;
        console.Moved += g => moved = g;
        console.Press(0, 60, true);
        console.Step();
        double halfWay = AngleOf(moved!);
        console.Press(0, 60, false);
        console.Step();
        // no jump to the bottom first: it is between where it was and its rest
        Assert.InRange(AngleOf(moved!), 0, halfWay);
        Thread.Sleep((int)ConsoleModel3D.TravelMs + 50);
        Assert.False(console.Step());
        Assert.Equal(0, AngleOf(moved!), 9);
    }
}
