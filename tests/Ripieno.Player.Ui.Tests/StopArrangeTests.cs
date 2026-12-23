using Ripieno.Player.Controls;
using Ripieno.Player.Engine.Model;
using Xunit;

namespace Ripieno.Player.Ui.Tests;

/// <summary>«Disposizione registri» (19 Dec 2026): the order kept on this PC put back over the organ's own (ThemedConsole.Reorder).</summary>
public class StopArrangeTests
{
    private static Drawstop Stop(string name) => new TremulantControl(name, DrawstopFunction.Input, 0, (_, _) => { });

    private static List<string> Names(List<Drawstop> stops) => stops.Select(s => s.Name).ToList();

    [Fact]
    public void KeptOrderIsPutBack()
    {
        var stops = new List<Drawstop> { Stop("Principale 8'"), Stop("Ottava 4'"), Stop("Flauto 8'") };
        ThemedConsole.Reorder(stops, ["Flauto 8'", "Principale 8'", "Ottava 4'"]);
        Assert.Equal(["Flauto 8'", "Principale 8'", "Ottava 4'"], Names(stops));
    }

    [Fact]
    public void StopsNotNamedStayAfterInTheirOrderAndGoneOnesAreSkipped()
    {
        var stops = new List<Drawstop> { Stop("A"), Stop("B"), Stop("C"), Stop("D") };
        ThemedConsole.Reorder(stops, ["C", "Gone", "A"]);
        Assert.Equal(["C", "A", "B", "D"], Names(stops));
    }

    [Fact]
    public void TwoStopsWithOneNameKeepTheirOwnOrder()
    {
        var first = Stop("Voce umana");
        var second = Stop("Voce umana");
        var stops = new List<Drawstop> { first, Stop("Bordone"), second };
        ThemedConsole.Reorder(stops, ["Voce umana", "Voce umana", "Bordone"]);
        Assert.Same(first, stops[0]);
        Assert.Same(second, stops[1]);
    }
}
