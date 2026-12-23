using Ripieno.Core.Models.Go;
using Ripieno.Core.Parsing.Go;
using Xunit;

namespace Ripieno.Core.Tests;

/// <summary>
/// Exporting a themed console adds a [PanelNNN] to an organ written by anyone: the rest of the
/// file must come out untouched, and exporting again must replace, not pile up.
/// </summary>
public class OdfPanelAppenderTests
{
    private const string Odf =
        "; written by hand\r\n" +
        "[Organ]\r\n" +
        "ChurchName=Test\r\n" +
        "NumberOfPanels=1\r\n" +
        "\r\n" +
        "[Panel000]\r\n" +
        "Name=Main\r\n" +
        "\r\n" +
        "[Panel001]\r\n" +
        "Name=Stops\r\n" +
        "NumberOfGUIElements=1\r\n" +
        "\r\n" +
        "[Panel001Element001]\r\n" +
        "Type=Stop\r\n" +
        "\r\n" +
        "[Manual001]\r\n" +
        "Name=Great ; keep me\r\n";

    private static GoPanel Themed(int elements)
    {
        var panel = new GoPanel { Name = "Ripieno - Cavaillé", ScreenWidth = 1920, ScreenHeight = 1080 };
        panel.Images.Add(new GoPanelImage { ImagePath = @"images\ripieno\sfondo.png" });
        for (int i = 0; i < elements; i++)
            panel.Elements.Add(new GoPanelElement { ElementType = PanelElementType.Stop, ManualIndex = 1, ElementIndex = i + 1, LabelText = "" });
        return panel;
    }

    [Fact]
    public void A_new_panel_goes_after_the_others_and_is_counted()
    {
        string result = OdfPanelAppender.Put(Odf, Themed(2), out int number);

        Assert.Equal(2, number);
        Assert.Contains("NumberOfPanels=2\r\n", result);
        Assert.Contains("[Panel002]\r\nName=Ripieno - Cavaillé\r\n", result);
        Assert.Contains("[Panel002Element002]", result);
        // Everything that was there is still there, in the same order
        Assert.StartsWith(Odf.Replace("NumberOfPanels=1", "NumberOfPanels=2"), result);
    }

    [Fact]
    public void Exporting_again_replaces_the_panel_with_the_same_name()
    {
        string once = OdfPanelAppender.Put(Odf, Themed(3), out _);
        string twice = OdfPanelAppender.Put(once, Themed(1), out int number);

        Assert.Equal(2, number);
        Assert.Contains("NumberOfPanels=2\r\n", twice);
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(twice, @"\[Panel002\]"));
        Assert.DoesNotContain("[Panel002Element002]", twice);
        Assert.Contains("[Panel002Element001]", twice);
        Assert.Contains("[Panel001Element001]", twice);
    }

    [Fact]
    public void An_organ_without_extra_panels_gets_the_count()
    {
        string odf = "[Organ]\nChurchName=Test\n\n[Panel000]\nName=Main\n";

        string result = OdfPanelAppender.Put(odf, Themed(1), out int number);

        Assert.Equal(1, number);
        Assert.Contains("[Organ]\nNumberOfPanels=1\nChurchName=Test\n", result);
        Assert.DoesNotContain("\r\n", result);
    }

    [Fact]
    public void The_written_panel_reads_back()
    {
        string dir = Path.Combine(Path.GetTempPath(), "ripieno-appender-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var organ = new GoOrgan { ChurchName = "Test" };
            organ.Panels.Add(new GoPanel { Name = "Main" });
            string path = Path.Combine(dir, "test.organ");
            new OdfWriter().Write(organ, path);

            Assert.Equal(1, OdfPanelAppender.Put(path, Themed(2)));

            var back = new OdfReader().Read(path);
            Assert.Equal(2, back.Panels.Count);
            Assert.Equal("Ripieno - Cavaillé", back.Panels[1].Name);
            Assert.Equal(2, back.Panels[1].Elements.Count);
            Assert.Equal(@"images\ripieno\sfondo.png", back.Panels[1].Images[0].ImagePath);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }
}
