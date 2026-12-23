using Ripieno.Core.Models.Go;
using Xunit;

namespace Ripieno.Core.Tests;

/// <summary>"New panel for keyboard": a copy of the console with one keyboard's controls only.</summary>
public class ManualPanelBuilderTests
{
    [Fact]
    public void KeepsOnlyTheControlsOfThatKeyboard()
    {
        var organ = new GoOrgan { ChurchName = "Test" };
        var pedal = new GoManual { Name = "PEDAL" };
        var great = new GoManual { Name = "GREAT" };
        var stop = new GoStop { Name = "Principal 8" };
        stop.SwitchRefs.Add(3);           // a stop driven by switch 3
        great.Stops.Add(stop);
        great.SwitchRefs.Add(4);          // a switch listed by the manual itself
        great.TremulantRefs.Add(1);
        organ.Manuals.Add(pedal);
        organ.Manuals.Add(great);
        for (int i = 1; i <= 5; i++) organ.Switches.Add(new GoSwitch { Name = $"Sw{i}" });
        organ.Tremulants.Add(new GoTremulant { Name = "Trem" });

        var console = new GoPanel { Name = "Console", ScreenWidth = 800, ScreenHeight = 600 };
        console.Images.Add(new GoPanelImage { ImagePath = "plate.bmp", PositionX = 320, PositionY = 30 });
        console.Images.Add(new GoPanelImage { ImagePath = "plate.bmp", PositionX = 120, PositionY = 30 });
        console.Images.Add(new GoPanelImage { ImagePath = "back.jpg", Width = 800, Height = 600 });
        console.Elements.Add(new GoPanelElement { ElementType = PanelElementType.Manual, ManualIndex = 0 });
        console.Elements.Add(new GoPanelElement { ElementType = PanelElementType.Manual, ManualIndex = 1 });
        console.Elements.Add(new GoPanelElement { ElementType = PanelElementType.Switch, ElementIndex = 1 });
        console.Elements.Add(new GoPanelElement { ElementType = PanelElementType.Switch, ElementIndex = 3 });
        console.Elements.Add(new GoPanelElement { ElementType = PanelElementType.Switch, ElementIndex = 4 });
        console.Elements.Add(new GoPanelElement { ElementType = PanelElementType.Tremulant, ElementIndex = 1 });
        console.Elements.Add(new GoPanelElement { ElementType = PanelElementType.Divisional, ManualIndex = 1, ElementIndex = 1 });
        console.Elements.Add(new GoPanelElement { ElementType = PanelElementType.Divisional, ManualIndex = 0, ElementIndex = 1 });
        console.Elements.Add(new GoPanelElement { CustomType = "GC" });
        console.Elements.Add(new GoPanelElement { ElementType = PanelElementType.Label, LabelText = "GREAT", PositionX = 335, PositionY = 32 });
        console.Elements.Add(new GoPanelElement { ElementType = PanelElementType.Label, LabelText = "PEDAL", PositionX = 135, PositionY = 32 });
        organ.Panels.Add(console);

        var panel = ManualPanelBuilder.Build(organ, console, 1);

        Assert.Equal("GREAT", panel.Name);
        Assert.Equal(800, panel.ScreenWidth);
        Assert.Collection(panel.Elements,
            e => Assert.Equal((PanelElementType.Manual, 1), (e.ElementType, e.ManualIndex)),
            e => Assert.Equal((PanelElementType.Switch, 3), (e.ElementType, e.ElementIndex)),
            e => Assert.Equal((PanelElementType.Switch, 4), (e.ElementType, e.ElementIndex)),
            e => Assert.Equal(PanelElementType.Tremulant, e.ElementType),
            e => Assert.Equal((PanelElementType.Divisional, 1), (e.ElementType, e.ManualIndex)),
            e => Assert.Equal("GREAT", e.LabelText));
        // The GREAT plate and the background, not the PEDAL plate
        Assert.Equal(new[] { (320, "plate.bmp"), (0, "back.jpg") },
            panel.Images.Select(i => (i.PositionX, i.ImagePath)).ToArray());
        // A copy: the console keeps everything
        Assert.Equal(11, console.Elements.Count);
        Assert.NotSame(console.Elements[1], panel.Elements[0]);
    }
}
