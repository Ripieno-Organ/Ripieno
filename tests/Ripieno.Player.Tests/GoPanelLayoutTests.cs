using Ripieno.Core.Parsing.Go;
using Ripieno.Player.Engine.Layout;

namespace Ripieno.Player.Tests;

/// <summary>
/// The expected pixels are worked out by hand from GrandOrgue's GOGUILayoutEngine formulas
/// (refs/grandorgue/src/grandorgue/gui/panels) for a Medium (1007x663) console with the
/// default element sizes: 78x69 drawstops, 44x40 pistons, 32 px manuals, 40 px pedal.
/// </summary>
public class GoPanelLayoutTests
{
    private const string Odf = """
        [Organ]
        ChurchName=Test organ
        HasPedals=Y
        NumberOfManuals=1
        NumberOfEnclosures=1
        NumberOfSwitches=2
        NumberOfGenerals=1

        [Manual000]
        Name=Pedal
        NumberOfAccessibleKeys=32
        FirstAccessibleKeyMIDINoteNumber=36
        NumberOfStops=1
        Stop001=001

        [Manual001]
        Name=Great
        NumberOfAccessibleKeys=61
        FirstAccessibleKeyMIDINoteNumber=36
        NumberOfStops=0

        [Stop001]
        Name=Subbass 16'
        Displayed=Y
        DispDrawstopCol=1
        DispDrawstopRow=7

        [Enclosure001]
        Name=Swell
        Displayed=Y

        [Switch001]
        Name=Bourdon 8'
        Displayed=Y
        DispDrawstopCol=2
        DispDrawstopRow=6
        DispImageNum=6
        DispLabelFontSize=Large

        [Switch002]
        Name=Driven
        Function=And
        Displayed=Y
        DispDrawstopCol=4
        DispDrawstopRow=7

        [General001]
        Name=G1

        [Panel000]
        HasPedals=Y
        DispScreenSizeHoriz=Medium
        DispScreenSizeVert=Medium
        DispDrawstopCols=4
        DispDrawstopRows=7
        DispDrawstopColsOffset=Y
        DispDrawstopOuterColOffsetUp=N
        DispExtraDrawstopRows=4
        DispExtraDrawstopCols=3
        DispExtraDrawstopRowsAboveExtraButtonRows=Y
        DispButtonCols=10
        DispExtraButtonRows=1
        DispDrawstopBackgroundImageNum=17
        DispConsoleBackgroundImageNum=19
        DispKeyHorizBackgroundImageNum=18
        DispKeyVertBackgroundImageNum=13
        NumberOfGUIElements=6

        [Panel000Element001]
        Type=General
        General=1
        DispButtonRow=000
        DispButtonCol=1

        [Panel000Element002]
        Type=GC
        DisplayAsPiston=N
        DispImageNum=6
        PositionX=605
        PositionY=510

        [Panel000Element003]
        Type=Manual
        Manual=000

        [Panel000Element004]
        Type=Manual
        Manual=001

        [Panel000Element005]
        Type=Label
        Name=Hello
        PositionX=10
        PositionY=20
        DispImageNum=8

        [Panel000Element006]
        Type=Switch
        Switch=1
        DispDrawstopCol=1
        DispDrawstopRow=100
        """;

    private static GoPanelScene MainPanel(string odf = Odf)
    {
        string path = Path.Combine(Path.GetTempPath(), $"golayout-{Guid.NewGuid():N}.organ");
        File.WriteAllText(path, odf);
        try
        {
            return GoPanelLayout.Build(OdfReader.ParseSections(path), _ => null)[0];
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Panel_takes_the_named_screen_size()
    {
        var scene = MainPanel();
        Assert.Equal((1007, 663), (scene.Width, scene.Height));
        Assert.Equal("Test organ", scene.Name);
    }

    [Fact]
    public void Drawstops_go_on_the_jambs_with_the_outer_columns_offset_down()
    {
        var buttons = MainPanel().Items.OfType<GoButtonItem>().ToList();

        // Column 1 (outer left), row 7: offset by half a drawstop
        var stop = buttons.Single(b => b.Control.Kind == GoControlKind.Stop);
        Assert.Equal(new PixelRect(47, 518, 65, 65), stop.Rect);
        Assert.Equal(new GoControlRef(GoControlKind.Stop, 1, 0), stop.Control);
        Assert.Equal("GO:drawstop01_on", stop.ImageOn);

        // Column 2 (inner left), row 6: no offset
        var bourdon = buttons.Single(b => b.Control is { Kind: GoControlKind.Switch, Index: 1 } && b.Rect.Y > 300);
        Assert.Equal(new PixelRect(125, 415, 65, 65), bourdon.Rect);
        Assert.Equal("GO:drawstop06_off", bourdon.ImageOff);
        Assert.Equal("Bourdon 8'", bourdon.Text!.Text);
        Assert.Equal(10, bourdon.Text.FontPoints);

        // Column 4 (outer right), row 7; a driven switch takes the read-only drawstop 04
        var driven = buttons.Single(b => b.Control is { Kind: GoControlKind.Switch, Index: 2 });
        Assert.Equal(new PixelRect(894, 518, 65, 65), driven.Rect);
        Assert.Equal("GO:drawstop04_on", driven.ImageOn);
    }

    [Fact]
    public void Extra_drawstop_rows_sit_on_top_of_the_centre()
    {
        var extra = MainPanel().Items.OfType<GoButtonItem>().Single(b => b.Control is { Kind: GoControlKind.Switch, Index: 1 } && b.Rect.Y < 300);
        Assert.Equal(new PixelRect(392, 110, 65, 65), extra.Rect);
    }

    [Fact]
    public void Pistons_go_in_the_row_of_their_keyboard_and_positioned_elements_stay_put()
    {
        var buttons = MainPanel().Items.OfType<GoButtonItem>().ToList();

        var general = buttons.Single(b => b.Control.Kind == GoControlKind.General);
        Assert.True(general.IsPiston);
        Assert.Equal(new PixelRect(289, 588, 32, 32), general.Rect);
        Assert.Equal("G1", general.Text!.Text);

        var gc = buttons.Single(b => b.Control.Kind == GoControlKind.Setter);
        Assert.Equal("GC", gc.Control.SetterName);
        Assert.False(gc.IsPiston);
        Assert.Equal(new PixelRect(605, 510, 65, 65), gc.Rect);
    }

    [Fact]
    public void Keyboards_are_centred_and_stacked_from_the_bottom()
    {
        var manuals = MainPanel().Items.OfType<GoManualItem>().ToList();
        var pedal = manuals.Single(m => m.OdfManual == 0);
        var great = manuals.Single(m => m.OdfManual == 1);

        Assert.Equal(32, pedal.Keys.Count);
        Assert.Equal(new PixelRect(374, 623, 7, 40), pedal.Keys[0].Rect);
        Assert.Equal("GO:Pedal01Off_Natural", pedal.Keys[0].ImageOff);
        Assert.Equal(381, pedal.Keys[1].Rect.X);           // C# right after C
        Assert.Equal(374 + 42, pedal.Keys[5].Rect.X);      // E takes double width before F
        Assert.Equal("GO:Pedal01On_Sharp", pedal.Keys[1].ImageOn);

        Assert.Equal(61, great.Keys.Count);
        Assert.Equal(new PixelRect(288, 424, 12, 32), great.Keys[0].Rect);
        Assert.Equal("GO:Manual01Off_C", great.Keys[0].ImageOff);
        Assert.Equal(new PixelRect(297, 424, 6, 19), great.Keys[1].Rect);  // sharp centred on the C/D boundary
        Assert.Equal("GO:Manual01Off_D", great.Keys[2].ImageOff);
        Assert.Equal("GO:Manual01Off_E", great.Keys[4].ImageOff);
        Assert.Equal(36, great.Keys[0].MidiNote);
        Assert.Equal(96, great.Keys[^1].MidiNote);

        // A click on the sharp hits the sharp, below it the natural
        Assert.Equal(37, great.KeyAt(299, 430)!.MidiNote);
        Assert.Equal(36, great.KeyAt(299, 450)!.MidiNote);
    }

    [Fact]
    public void Enclosure_sits_centred_above_the_pedal()
    {
        var enclosure = MainPanel().Items.OfType<GoEnclosureItem>().Single();
        Assert.Equal(new PixelRect(480, 508, 46, 61), enclosure.Rect);
        Assert.Equal(16, enclosure.Bitmaps.Count);
        Assert.Equal("GO:enclosureA00", enclosure.Bitmaps[0]);
        Assert.Equal("Swell", enclosure.Text!.Text);
        Assert.Equal(15, enclosure.BitmapIndex(127));
        Assert.Equal(0, enclosure.BitmapIndex(0));
    }

    [Fact]
    public void Wood_covers_jambs_centre_top_and_every_keyboard()
    {
        var woods = MainPanel().Items.OfType<GoWoodItem>().ToList();
        Assert.Contains(new GoWoodItem(new PixelRect(0, 0, 238, 663), 17), woods);
        Assert.Contains(new GoWoodItem(new PixelRect(769, 0, 238, 663), 17), woods);
        Assert.Contains(new GoWoodItem(new PixelRect(238, 0, 531, 663), 19), woods);
        Assert.Contains(new GoWoodItem(new PixelRect(238, 108, 531, 316), 18), woods);
        Assert.Contains(new GoWoodItem(new PixelRect(238, 623, 531, 40), 13), woods);  // behind the pedal
        Assert.Contains(new GoWoodItem(new PixelRect(238, 583, 531, 40), 18), woods);  // its piston row
        // Wood is drawn first, under everything else
        var items = MainPanel().Items;
        int lastWood = items.ToList().FindLastIndex(i => i is GoWoodItem);
        Assert.True(items.Take(lastWood + 1).All(i => i is GoWoodItem));
    }

    [Fact]
    public void Free_label_takes_the_built_in_plate()
    {
        var label = MainPanel().Items.OfType<GoLabelItem>().Single();
        Assert.Equal(new PixelRect(10, 20, 160, 25), label.Rect);
        Assert.Equal("GO:label08", label.Image);
        Assert.Equal("Hello", label.Text!.Text);
    }

    [Theory]
    [InlineData("GO:wood17", "Wood17.jpg", false)]
    [InlineData("GO:wood18", "Wood17.jpg", true)]
    [InlineData("GO:drawstop06_on", "drawstop06on.png", false)]
    [InlineData("GO:piston03_off", "piston03off.png", false)]
    [InlineData("GO:label08", "label08.png", false)]
    [InlineData("GO:enclosureC15", "EnclosureC15.png", false)]
    [InlineData("GO:Manual01Off_C", "ManualCWhiteUp01.png", false)]
    [InlineData("GO:ManualInverted02On_Sharp", "ManualSharpWhiteDown02.png", false)]
    [InlineData("GO:ManualWood01Off_Natural", "ManualNaturalWoodUp01.png", false)]
    [InlineData("GO:ManualInvertedWood01Off_Sharp", "ManualSharpWoodUp01.png", false)]
    [InlineData("GO:Pedal01Off_Natural", "PedalNaturalWoodUp01.png", false)]
    [InlineData("GO:PedalInverted02On_Natural", "PedalNaturalBlackDown02.png", false)]
    public void Built_in_names_map_to_the_shipped_GrandOrgue_files(string name, string file, bool rotate)
    {
        Assert.Equal((file, rotate), GoBuiltInImages.FileFor(name));
        Assert.True(File.Exists(Path.Combine(GoImagesFolder(), file)), file);
    }

    [Fact]
    public void Every_built_in_name_the_layout_can_produce_exists()
    {
        var names = new List<string>();
        for (int i = 1; i <= 64; i++) names.Add($"GO:wood{i:D2}");
        for (int i = 1; i <= 7; i++) names.AddRange([$"GO:drawstop{i:D2}_on", $"GO:drawstop{i:D2}_off"]);
        for (int i = 1; i <= 5; i++) names.AddRange([$"GO:piston{i:D2}_on", $"GO:piston{i:D2}_off"]);
        for (int i = 1; i <= 15; i++) names.Add($"GO:label{i:D2}");
        foreach (char s in "ABCD") for (int i = 0; i < 16; i++) names.Add($"GO:enclosure{s}{i:D2}");
        foreach (string type in new[] { "Manual", "ManualInverted", "ManualWood", "ManualInvertedWood", "Pedal", "PedalInverted" })
            foreach (string set in new[] { "01", "02" })
                foreach (string state in new[] { "On", "Off" })
                    foreach (string kind in type.StartsWith("Pedal") ? new[] { "Natural", "Sharp" } : new[] { "C", "D", "E", "Natural", "Sharp" })
                        names.Add($"GO:{type}{set}{state}_{kind}");

        foreach (var name in names)
        {
            var file = GoBuiltInImages.FileFor(name);
            Assert.True(file != null, name);
            Assert.True(File.Exists(Path.Combine(GoImagesFolder(), file!.Value.File)), $"{name} -> {file.Value.File}");
            Assert.NotNull(GoBuiltInImages.Size(name));
        }
    }

    private static string GoImagesFolder()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !Directory.Exists(Path.Combine(dir.FullName, "src", "Ripieno.Avalonia", "GoImages")))
            dir = dir.Parent;
        return Path.Combine(dir!.FullName, "src", "Ripieno.Avalonia", "GoImages");
    }

    /// <summary>The .organ of a composition displays no stop and no keyboard (22 Dec 2026): a bare board, not a console.</summary>
    [Theory]
    [InlineData("N", false)]
    [InlineData("Y", true)]
    public void A_panel_with_no_stop_and_no_keyboard_is_no_console(string displayed, bool console)
    {
        string file = Path.Combine(Path.GetTempPath(), $"ripieno-tavola-{Guid.NewGuid():N}.organ");
        File.WriteAllText(file, $"""
            [Organ]
            ChurchName=Composizione
            HasPedals=N
            NumberOfManuals=1
            NumberOfEnclosures=1

            [Manual001]
            Name=Great
            NumberOfLogicalKeys=61
            NumberOfAccessibleKeys=61
            FirstAccessibleKeyMIDINoteNumber=36
            Displayed=N
            NumberOfStops=1
            Stop001=001

            [Stop001]
            Name=Principale 8'
            Displayed={displayed}
            DispDrawstopCol=1
            DispDrawstopRow=1

            [Enclosure001]
            Name=Swell
            Displayed=Y
            """);
        try { Assert.Equal(console, GoPanelLayout.Build(OdfReader.ParseSections(file), _ => null)[0].ShowsConsole); }
        finally { File.Delete(file); }
    }
}
