using Ripieno.Core.Models.Go;
using Xunit;

namespace Ripieno.Core.Tests;

/// <summary>
/// The console's keyboards and the registers of an ODF, shaped like Lars Palo's Norrfjärden: pedal + 3 manuals on the
/// main panel, split-key manuals drawn there with a few keys, «Full compass» manuals on another panel, and a pedal
/// carrying noises and effects as one-key stops.
/// </summary>
public class ConsoleKeyboardsTests
{
    private static GoOrgan Norrfjarden()
    {
        var odf = new GoOrgan { HasPedals = true };
        foreach (var name in new[] { "Pedahl", "Rückpositief", "Hauptwerck", "Oberwerck", "Full compass Ped", "Full compass Rp", "Rp Subsemitones" })
            odf.Manuals.Add(new GoManual { Name = name, NumberOfAccessibleKeys = name.Contains("Ped") ? 32 : 61 });
        var main = new GoPanel();
        foreach (int m in new[] { 0, 1, 2, 3 }) main.Elements.Add(new GoPanelElement { ElementType = PanelElementType.Manual, ManualIndex = m });
        var split = new GoPanelElement { ElementType = PanelElementType.Manual, ManualIndex = 6 };
        split.ExtraSettings["DisplayKeys"] = "5";
        main.Elements.Add(split);
        var modern = new GoPanel();
        foreach (int m in new[] { 4, 5 }) modern.Elements.Add(new GoPanelElement { ElementType = PanelElementType.Manual, ManualIndex = m });
        odf.Panels.Add(main);
        odf.Panels.Add(modern);
        var pedal = odf.Manuals[0];
        pedal.Stops.Add(new GoStop { Name = "Under Bass 16'", NumberOfAccessiblePipes = 32 });
        pedal.Stops.Add(new GoStop { Name = "Calcant", NumberOfAccessiblePipes = 1 });
        pedal.Stops.Add(new GoStop { Name = "Vogel", NumberOfAccessiblePipes = 1 });
        pedal.Stops.Add(new GoStop { Name = "OV Q8 stopnoise ON", NumberOfAccessiblePipes = 1 });
        pedal.Stops.Add(new GoStop { Name = "Blower", NumberOfAccessiblePipes = 61 });
        pedal.Stops.Add(new GoStop { Name = "Pedal action", NumberOfAccessiblePipes = 32 });   // the trackers of Bureå Extended
        odf.Manuals[2].Stops.Add(new GoStop { Name = "Principal 8'", NumberOfAccessiblePipes = 49 });
        odf.Manuals[6].Stops.Add(new GoStop { Name = "Principal 8'", NumberOfAccessiblePipes = 61 });
        return odf;
    }

    [Fact]
    public void OnlyTheKeyboardsOfTheMainPanelCount() =>
        Assert.Equal(new[] { 0, 1, 2, 3 }, ConsoleKeyboards.Of(Norrfjarden()));

    [Fact]
    public void AnOdfWithoutKeyboardsOnItsMainPanelKeepsThemAll()
    {
        var odf = Norrfjarden();
        odf.Panels.Clear();
        Assert.Equal(7, ConsoleKeyboards.Of(odf).Count);
    }

    [Fact]
    public void NoisesEffectsAndHelperManualsAreNotRegisters()
    {
        var odf = Norrfjarden();
        var names = OrganRegisters.Of(odf).Select(r => (r.Manual, odf.Manuals[r.Manual].Stops[r.Stop].Name)).ToList();
        Assert.Equal(new[] { (0, "Under Bass 16'"), (2, "Principal 8'") }, names);
    }
}
