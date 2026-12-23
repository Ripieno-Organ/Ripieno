using Ripieno.Player.Engine.Model;
using Xunit;

namespace Ripieno.Player.Tests;

/// <summary>The «Setter000Divisional000» buttons of a panel (Bureå Church): captioned with their number, stored with Set and recalled.</summary>
public class SetterDivisionalButtonTests
{
    [Theory]
    [InlineData("Setter000Divisional000", 0, 1)]
    [InlineData("SETTER002DIVISIONAL007", 2, 8)]
    public void The_name_gives_the_manual_and_the_button_number(string type, int manual, int number)
    {
        Assert.Equal((manual, number), SetterButtons.SetterDivisionalOf(type));
        Assert.Equal(number.ToString(), SetterButtons.Caption(type));
    }

    [Theory]
    [InlineData("Setter000Divisional")]
    [InlineData("Setter000Divisional010")]   // only ten per manual (0..9)
    [InlineData("General01")]
    [InlineData("GC")]
    public void Other_names_are_not_setter_divisionals(string type) => Assert.Null(SetterButtons.SetterDivisionalOf(type));

    [Fact]
    public void A_button_stores_with_Set_recalls_and_survives_a_snapshot()
    {
        var o = CombinationSetterTests.Build();
        int manual = o.Manuals.Count - 1;
        string type = $"Setter{(o.Odf.HasPedals ? manual : manual + 1):000}Divisional002";
        var stop = o.Manuals[manual].Stops[0];
        stop.Set(true);
        SetterButtons.Press(o, "Set");
        SetterButtons.Press(o, type);
        Assert.False(o.SetMode);                 // Set served this one button
        stop.Set(false);
        SetterButtons.Press(o, type);            // recalls
        Assert.True(stop.IsEngaged);
        Assert.True(SetterButtons.State(o, type));

        var snapshot = o.ExportCombinations();
        Assert.Single(snapshot.SetterDivisionals);
        var other = CombinationSetterTests.Build();
        other.ImportCombinations(snapshot);
        other.Manuals[manual].Stops[0].Set(false);
        SetterButtons.Press(other, type);
        Assert.True(other.Manuals[manual].Stops[0].IsEngaged);
    }
}
