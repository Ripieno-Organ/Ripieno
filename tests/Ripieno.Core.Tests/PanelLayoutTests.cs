using Ripieno.Core.Models.Go;
using Ripieno.Core.Parsing.Go;
using Xunit;

namespace Ripieno.Core.Tests;

/// <summary>
/// The layout editor edits panels in place and can duplicate one into a new [PanelXXX];
/// these tests pin the writer/reader behaviour that makes that survive a save.
/// </summary>
public class PanelLayoutTests
{
    [Fact]
    public void Clone_CopiesImagesAndElements_WithoutSharingState()
    {
        var panel = new GoPanel { Name = "Console", ScreenWidth = 1024, ScreenHeight = 768 };
        panel.Images.Add(new GoPanelImage { ImagePath = @"images\back.jpg", Width = 1024, Height = 768 });
        var enclosure = new GoPanelElement { ElementType = PanelElementType.Enclosure, ElementIndex = 1 };
        enclosure.Bitmaps.Add(@"images\swell1.bmp");
        panel.Elements.Add(enclosure);
        panel.Elements.Add(new GoPanelElement
        {
            ElementType = PanelElementType.Switch,
            ElementIndex = 3,
            PositionX = 10,
            PositionY = 20,
            ImageOff = @"images\stop_off.bmp",
        });

        var copy = panel.Clone("Console (layout 2)");

        Assert.Equal("Console (layout 2)", copy.Name);
        Assert.Equal(1024, copy.ScreenWidth);
        Assert.Equal(panel.Images.Count, copy.Images.Count);
        Assert.Equal(panel.Elements.Count, copy.Elements.Count);

        // Editing the copy must not touch the original panel.
        copy.Elements[1].PositionX = 500;
        copy.Elements[0].Bitmaps[0] = @"images\other.bmp";
        copy.Images[0].ImagePath = @"images\other_back.jpg";

        Assert.Equal(10, panel.Elements[1].PositionX);
        Assert.Equal(@"images\swell1.bmp", panel.Elements[0].Bitmaps[0]);
        Assert.Equal(@"images\back.jpg", panel.Images[0].ImagePath);
    }

    [Fact]
    public void ExtraPanel_SurvivesWriteAndRead()
    {
        var organ = new GoOrgan { ChurchName = "Test" };
        var main = new GoPanel { Name = "Console", ScreenWidth = 800, ScreenHeight = 600 };
        main.Images.Add(new GoPanelImage { ImagePath = @"images\back.jpg", Width = 800, Height = 600 });
        main.Elements.Add(new GoPanelElement
        {
            ElementType = PanelElementType.Switch,
            ElementIndex = 1,
            PositionX = 5,
            PositionY = 7,
            Width = 32,
            Height = 32,
            ImageOff = @"images\off.bmp",
            ImageOn = @"images\on.bmp",
            LabelText = string.Empty,
        });
        organ.Panels.Add(main);
        organ.Switches.Add(new GoSwitch { Name = "Sw1" });

        var alternative = main.Clone("Console (layout 2)");
        alternative.Elements[0].PositionX = 123;
        alternative.Images[0].ImagePath = @"images\other.jpg";
        organ.Panels.Add(alternative);

        string path = Path.Combine(Path.GetTempPath(), $"gos_panel_{Guid.NewGuid():N}.organ");
        try
        {
            new OdfWriter().Write(organ, path);
            var reloaded = new OdfReader().Read(path);

            Assert.Equal(2, reloaded.Panels.Count);
            Assert.Equal("Console (layout 2)", reloaded.Panels[1].Name);
            Assert.Equal(123, reloaded.Panels[1].Elements[0].PositionX);
            Assert.Equal(5, reloaded.Panels[0].Elements[0].PositionX);
            Assert.Equal(@"images\other.jpg", reloaded.Panels[1].Images[0].ImagePath);

            // NumberOfPanels counts the extra panels only (Panel000 is always there).
            Assert.Contains("NumberOfPanels=1", File.ReadAllText(path, System.Text.Encoding.Latin1));
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    [Fact]
    public void MouseAndTextRect_AreClippedToTheElement()
    {
        // SP Modern: 45x45 bitmap with a 47x47 Hauptwerk click area -> GrandOrgue refused the organ
        // with "Out of range value at section 'Panel000Element001' entry 'MouseRectWidth': 47".
        var organ = new GoOrgan { ChurchName = "Test" };
        var main = new GoPanel { Name = "Console", ScreenWidth = 800, ScreenHeight = 600 };
        main.Elements.Add(new GoPanelElement
        {
            ElementType = PanelElementType.Switch,
            ElementIndex = 1,
            Width = 45,
            Height = 45,
            ImageOff = @"images\off.bmp",
            ImageOn = @"images\on.bmp",
            MouseRectWidth = 47,
            MouseRectHeight = 47,
            LabelText = "Subbas 16",
            TextRectLeft = 1,
            TextRectTop = 50,
            TextRectWidth = 60,
            TextRectHeight = 41,
        });
        organ.Panels.Add(main);
        organ.Switches.Add(new GoSwitch { Name = "Sw1" });

        string path = Path.Combine(Path.GetTempPath(), $"gos_panel_{Guid.NewGuid():N}.organ");
        try
        {
            new OdfWriter().Write(organ, path);
            string text = File.ReadAllText(path, System.Text.Encoding.Latin1);

            Assert.Contains("MouseRectWidth=45", text);
            Assert.Contains("MouseRectHeight=45", text);
            Assert.Contains("TextRectTop=44", text);
            Assert.Contains("TextRectWidth=44", text);
            Assert.Contains("TextRectHeight=1", text);
            Assert.Contains("TextBreakWidth=44", text);
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }
}
