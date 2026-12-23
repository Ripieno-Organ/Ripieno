using System.Text;
using Ripieno.Core.Models.Go;
using Ripieno.Core.Parsing.Go;
using Ripieno.Player.Engine.Layout;

namespace Ripieno.Player.Tests;

/// <summary>
/// The panel editor must show what the player shows, and saving from it must not move anything: an organ read by the editor,
/// aligned with the layout and written back has to give the same scene, item by item, as the original file.
/// </summary>
public sealed class GoPanelAlignmentTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "gos-align-" + Guid.NewGuid().ToString("N"));

    public GoPanelAlignmentTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    /// <summary>The old format of Iba: main panel in [Organ], a picture, stops and keyboards carrying their own display keys.</summary>
    private const string OldFormat = """
        [Organ]
        ChurchName=Old style
        HasPedals=Y
        NumberOfManuals=1
        NumberOfPanels=0
        NumberOfImages=1
        NumberOfLabels=1
        NumberOfGenerals=1
        NumberOfEnclosures=1
        NumberOfSwitches=1
        DispScreenSizeHoriz=1200
        DispScreenSizeVert=800
        DispDrawstopCols=2
        DispDrawstopRows=2
        DispConsoleBackgroundImageNum=24
        DispDrawstopBackgroundImageNum=23
        DispKeyHorizBackgroundImageNum=14
        DispKeyVertBackgroundImageNum=23
        DispExtraDrawstopRows=1
        DispExtraDrawstopCols=4
        DispButtonCols=10
        DispExtraButtonRows=1

        [Image001]
        Image=pictures\console.png
        PositionX=10
        PositionY=20
        Width=300
        Height=200

        [Label001]
        Name=Hauptwerk
        FreeXPlacement=N
        DispDrawstopCol=1
        FreeYPlacement=N
        DispAtTopOfDrawstopCol=Y
        DispLabelColour=White

        [Manual000]
        Name=Pedal
        NumberOfLogicalKeys=25
        NumberOfAccessibleKeys=25
        FirstAccessibleKeyMIDINoteNumber=36
        Displayed=Y
        DispKeyColourWooden=Y
        NumberOfStops=1
        Stop001=001

        [Manual001]
        Name=Manual
        NumberOfLogicalKeys=45
        NumberOfAccessibleKeys=45
        FirstAccessibleKeyMIDINoteNumber=36
        Displayed=Y
        Key001ImageOn=keys\down.png
        Key001ImageOff=keys\up.png
        Key001Width=30
        NumberOfStops=2
        Stop001=002
        Stop002=003
        NumberOfCouplers=1
        Coupler001=001

        [Stop001]
        Name=Subbass 16'
        Displayed=Y
        DispDrawstopCol=1
        DispDrawstopRow=2

        [Stop002]
        Name=Principal 8'
        Displayed=Y
        DispDrawstopCol=2
        DispDrawstopRow=1
        DispImageNum=3
        DispLabelColour=Dark Blue
        DispLabelFontSize=Large

        [Stop003]
        Name=Octave 4'
        Displayed=Y
        DispDrawstopCol=2
        DispDrawstopRow=2
        ImageOn=stops\on.png
        ImageOff=stops\off.png
        DispLabelText=

        [Coupler001]
        Name=Man/Ped
        Displayed=Y
        DispDrawstopCol=1
        DispDrawstopRow=1
        DestinationManual=000

        [Switch001]
        Name=Zimbelstern
        Displayed=Y
        DispDrawstopCol=3
        DispDrawstopRow=100

        [General001]
        Name=Tutti
        Displayed=Y
        DispButtonRow=99
        DispButtonCol=2

        [Enclosure001]
        Name=Swell
        Displayed=Y
        """;

    /// <summary>The new format, with elements GrandOrgue places by rows and columns (no PositionX/PositionY).</summary>
    private const string NewFormat = """
        [Organ]
        ChurchName=New style
        HasPedals=N
        NumberOfManuals=1
        NumberOfPanels=0
        NumberOfSwitches=1

        [Manual001]
        Name=Great
        NumberOfLogicalKeys=56
        NumberOfAccessibleKeys=56
        FirstAccessibleKeyMIDINoteNumber=36
        NumberOfStops=1
        Stop001=001

        [Stop001]
        Name=Gedackt 8'

        [Switch001]
        Name=Tremulant
        Displayed=N

        [Panel000]
        Name=Console
        HasPedals=N
        DispScreenSizeHoriz=900
        DispScreenSizeVert=600
        DispDrawstopCols=4
        DispDrawstopRows=3
        DispButtonCols=10
        NumberOfImages=0
        NumberOfGUIElements=4

        [Panel000Element001]
        Type=Manual
        Manual=1

        [Panel000Element002]
        Type=Stop
        Manual=1
        Stop=1
        DispDrawstopRow=2
        DispDrawstopCol=3
        DispImageNum=5
        DispLabelColour=Navy

        [Panel000Element003]
        Type=Switch
        Switch=1
        PositionX=40
        PositionY=50
        DisplayAsPiston=Y

        [Panel000Element004]
        Type=Label
        Name=Organo
        PositionX=300
        PositionY=10
        DispImageNum=0
        """;

    [Fact]
    public void Old_format_console_becomes_a_main_panel_and_saving_it_draws_the_same()
    {
        string path = Write("old.organ", OldFormat);
        var organ = ReadAligned(path);

        var main = Assert.Single(organ.Panels);
        Assert.Equal(1200, main.ScreenWidth);
        Assert.Equal(800, main.ScreenHeight);
        var image = Assert.Single(main.Images);
        Assert.Equal(@"pictures\console.png", image.ImagePath);
        Assert.Equal((10, 20, 300, 200), (image.PositionX, image.PositionY, image.Width, image.Height));
        Assert.Equal(2, main.Elements.Count(e => e.ElementType == PanelElementType.Manual));
        Assert.Contains(main.Elements, e => e.ElementType == PanelElementType.Stop && e.ManualIndex == 1 && e.ElementIndex == 1 && e.DispImageNum == 3);
        Assert.Contains(main.Elements, e => e.ElementType == PanelElementType.Label && e.LabelText == "Hauptwerk");
        Assert.Contains(main.Elements, e => e.ElementType == PanelElementType.General && e.DefaultImage == "GO:piston01_off");
        Assert.NotEmpty(main.Underlay);
        // The keyboard keeps its own key pictures, the pedal is drawn with GrandOrgue's wooden keys
        var keyboard = main.Elements.Single(e => e.ElementType == PanelElementType.Manual && e.ManualIndex == 1);
        Assert.Equal(@"keys\up.png", keyboard.ExtraSettings["Key001ImageOff"]);
        Assert.DoesNotContain("Name", keyboard.ExtraSettings.Keys);
        Assert.DoesNotContain("Stop001", keyboard.ExtraSettings.Keys);

        AssertSavingKeepsTheDrawing(path, organ);
    }

    [Fact]
    public void Elements_placed_by_rows_and_columns_get_the_position_the_player_gives_them()
    {
        string path = Write("new.organ", NewFormat);
        var before = Build(path)[0];
        var organ = ReadAligned(path);

        var panel = Assert.Single(organ.Panels);
        var stop = panel.Elements.Single(e => e.ElementType == PanelElementType.Stop);
        var stopItem = before.Items.OfType<GoButtonItem>().Single(b => b.Control.Kind == GoControlKind.Stop);
        Assert.Equal((stopItem.Rect.X, stopItem.Rect.Y), (stop.PositionX, stop.PositionY));
        Assert.NotEqual((0, 0), (stop.PositionX, stop.PositionY));
        Assert.Equal("GO:drawstop05_off", stop.DefaultImage);

        var manual = panel.Elements.Single(e => e.ElementType == PanelElementType.Manual);
        var manualItem = before.Items.OfType<GoManualItem>().Single();
        Assert.Equal((manualItem.OriginX, manualItem.OriginY), (manual.PositionX, manual.PositionY));
        Assert.Equal(56, manual.DefaultKeys.Count);

        var switchElement = panel.Elements.Single(e => e.ElementType == PanelElementType.Switch);
        Assert.Equal((40, 50), (switchElement.PositionX, switchElement.PositionY));

        AssertSavingKeepsTheDrawing(path, organ);
    }

    [Fact]
    public void Old_format_extra_panel_is_rebuilt_too()
    {
        string odf = OldFormat.Replace("NumberOfPanels=0", "NumberOfPanels=1") + """

            [Panel001]
            Name=Second
            HasPedals=N
            DispScreenSizeHoriz=600
            DispScreenSizeVert=400
            NumberOfManuals=0
            NumberOfStops=1
            Stop001=1
            Stop001Manual=1
            NumberOfImages=0

            [Panel001Stop001]
            DispDrawstopCol=1
            DispDrawstopRow=1
            """;
        string path = Write("extra.organ", odf);
        var organ = ReadAligned(path);

        Assert.Equal(2, organ.Panels.Count);
        var second = organ.Panels[1];
        Assert.Equal("Second", second.Name);
        var stop = Assert.Single(second.Elements);
        Assert.Equal((PanelElementType.Stop, 1, 1), (stop.ElementType, stop.ManualIndex, stop.ElementIndex));

        AssertSavingKeepsTheDrawing(path, organ);
    }

    // ------------------------------------------------------------------ helpers

    private string Write(string name, string text)
    {
        string path = Path.Combine(_dir, name);
        File.WriteAllText(path, text, Encoding.Latin1);
        return path;
    }

    private static IReadOnlyList<GoPanelScene> Build(string path) => GoPanelLayout.Build(OdfReader.ParseSections(path), _ => null);

    private static GoOrgan ReadAligned(string path)
    {
        var organ = new OdfReader().Read(path);
        GoPanelAlignment.Apply(organ, OdfReader.ParseSections(path), _ => null);
        return organ;
    }

    /// <summary>Every panel of the saved organ draws the same items as the original one (the order may differ).</summary>
    private void AssertSavingKeepsTheDrawing(string originalPath, GoOrgan aligned)
    {
        string saved = Path.Combine(_dir, "saved-" + Path.GetFileName(originalPath));
        new OdfWriter().Write(aligned, saved);
        var before = Build(originalPath);
        var after = Build(saved);
        Assert.Equal(before.Count, after.Count);
        for (int p = 0; p < before.Count; p++)
        {
            Assert.Equal((before[p].Width, before[p].Height), (after[p].Width, after[p].Height));
            var expected = before[p].Items.Where(i => i is not GoWoodItem).Select(Signature).OrderBy(s => s, StringComparer.Ordinal).ToList();
            var actual = after[p].Items.Where(i => i is not GoWoodItem).Select(Signature).OrderBy(s => s, StringComparer.Ordinal).ToList();
            var missing = expected.ToList();
            foreach (var a in actual) missing.Remove(a);
            var extra = actual.ToList();
            foreach (var e in expected) extra.Remove(e);
            Assert.True(missing.Count == 0 && extra.Count == 0,
                $"panel {p}: lost after saving:\n  {string.Join("\n  ", missing)}\nnew after saving:\n  {string.Join("\n  ", extra)}");
        }
    }

    private static string Signature(GoSceneItem item) => item switch
    {
        GoButtonItem b => $"button {b.Control} {b.Rect} piston={b.IsPiston} {b.ImageOn}|{b.ImageOff}|{b.MaskOff} mouse={b.MouseRect} r={b.MouseRadius} {Text(b.Text)}",
        GoManualItem m => $"manual {m.OdfManual} {m.Rect} " + string.Join(";", m.Keys.Select(k => $"{k.MidiNote}:{k.Rect}:{k.ImageOff}")),
        GoEnclosureItem e => $"enclosure {e.Enclosure} {e.Rect} {string.Join(",", e.Bitmaps)} mouse={e.MouseRect} {Text(e.Text)}",
        GoLabelItem l => $"label {l.Rect} {l.Image} {Text(l.Text)}",
        GoImageItem i => $"image {i.Rect} {i.Image}",
        _ => item.GetType().Name + " " + item.Rect,
    };

    /// <remarks>
    /// The font name is left out: the writer always names DispControlLabelFont/DispGroupLabelFont (Arial), a file without them
    /// uses GrandOrgue's default font. Colour names are compared as GrandOrgue does, without case.
    /// </remarks>
    private static string Text(GoText? t) => t == null ? "no text" : $"'{t.Text}' {t.Rect} {t.Colour.ToUpperInvariant()} {t.FontPoints} {t.BreakWidth}";
}
