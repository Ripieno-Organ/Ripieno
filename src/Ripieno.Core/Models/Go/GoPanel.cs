using System.Collections.ObjectModel;

namespace Ripieno.Core.Models.Go;

public class GoPanel
{
    public string Name { get; set; } = "Panel";
    public string Group { get; set; } = string.Empty;
    public bool HasPedals { get; set; }

    // Display metrics
    public int ScreenWidth { get; set; } = 800;
    public int ScreenHeight { get; set; } = 500;
    public int DrawstopBackgroundImageNum { get; set; } = 1;
    public int ConsoleBackgroundImageNum { get; set; } = 1;
    public int KeyHorizBackgroundImageNum { get; set; } = 1;
    public int KeyVertBackgroundImageNum { get; set; } = 1;
    public string ControlLabelFont { get; set; } = "Arial";
    public string GroupLabelFont { get; set; } = "Arial";
    public int DrawstopCols { get; set; } = 2;
    public int DrawstopRows { get; set; } = 4;
    public int ButtonCols { get; set; } = 10;
    public int ExtraDrawstopRows { get; set; }
    public int ExtraDrawstopCols { get; set; }
    public int ExtraButtonRows { get; set; }
    public bool DrawstopColsOffset { get; set; }
    public bool PairDrawstopCols { get; set; }

    // Elements
    public ObservableCollection<GoPanelImage> Images { get; } = new();
    public ObservableCollection<GoPanelElement> Elements { get; } = new();

    /// <summary>The [PanelNNN] section this panel was read from; null for a new panel or one built from the old format. Never written.</summary>
    public string? SourceSection { get; set; }

    /// <summary>
    /// What GrandOrgue paints under everything from the Disp*BackgroundImageNum settings (wood of the jambs, of the
    /// keyboards and of the piston rows), as GrandOrgue's built-in "GO:woodNN" names. Shown by the editor, never written.
    /// </summary>
    public List<GoPanelImage> Underlay { get; } = new();

    /// <summary>
    /// Deep copy used to spawn an alternative layout: the new panel is written as its own
    /// [PanelXXX] section and can be edited without touching the original console.
    /// </summary>
    public GoPanel Clone(string? newName = null)
    {
        var copy = CloneSettings();
        copy.Name = newName ?? Name;
        foreach (var img in Images) copy.Images.Add(img.Clone());
        foreach (var el in Elements) copy.Elements.Add(el.Clone());
        foreach (var img in Underlay) copy.Underlay.Add(img.Clone());
        return copy;
    }

    /// <summary>Copies the scalar display settings only; collections stay empty.</summary>
    private GoPanel CloneSettings() => new()
    {
        Name = Name,
        Group = Group,
        HasPedals = HasPedals,
        ScreenWidth = ScreenWidth,
        ScreenHeight = ScreenHeight,
        DrawstopBackgroundImageNum = DrawstopBackgroundImageNum,
        ConsoleBackgroundImageNum = ConsoleBackgroundImageNum,
        KeyHorizBackgroundImageNum = KeyHorizBackgroundImageNum,
        KeyVertBackgroundImageNum = KeyVertBackgroundImageNum,
        ControlLabelFont = ControlLabelFont,
        GroupLabelFont = GroupLabelFont,
        DrawstopCols = DrawstopCols,
        DrawstopRows = DrawstopRows,
        ButtonCols = ButtonCols,
        ExtraDrawstopRows = ExtraDrawstopRows,
        ExtraDrawstopCols = ExtraDrawstopCols,
        ExtraButtonRows = ExtraButtonRows,
        DrawstopColsOffset = DrawstopColsOffset,
        PairDrawstopCols = PairDrawstopCols,
    };
}

public class GoPanelImage
{
    public string ImagePath { get; set; } = string.Empty;
    public string? MaskPath { get; set; }
    public int PositionX { get; set; }
    public int PositionY { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }
    public int TileOffsetX { get; set; }
    public int TileOffsetY { get; set; }

    public GoPanelImage Clone() => (GoPanelImage)MemberwiseClone();
}

public enum PanelElementType
{
    Stop, Coupler, Tremulant, Switch, Enclosure,
    Manual, Label, General, Divisional,
    DivisionalCoupler, ReversiblePiston
}

public class GoPanelElement
{
    public PanelElementType ElementType { get; set; }

    /// <summary>
    /// Written as Type instead of <see cref="ElementType"/>, for GrandOrgue's built-in buttons
    /// that are not organ objects and take no object reference: "Set" (combination capture),
    /// "GC" (general cancel), "General01".. and the other setter buttons.
    /// </summary>
    public string? CustomType { get; set; }
    public int ElementIndex { get; set; }  // which Manual/Stop/etc (1-based)
    public int ManualIndex { get; set; }   // for elements belonging to a manual

    // Position and size
    public int PositionX { get; set; }
    public int PositionY { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }

    // Images
    public string? ImageOn { get; set; }
    public string? ImageOff { get; set; }
    public string? MaskOn { get; set; }
    public string? MaskOff { get; set; }
    public int DispImageNum { get; set; }

    // Enclosure bitmap stages (closed -> open); MaskOn is used as mask for all of them
    public List<string> Bitmaps { get; } = new();

    // Label text. For button elements: null = let GrandOrgue show the object name,
    // "" = no text (the Hauptwerk bitmap already contains it).
    public string? LabelText { get; set; }
    public string LabelColour { get; set; } = "Black";
    public int LabelFontSize { get; set; } = 7;
    public string? LabelFontName { get; set; }

    // Mouse/Text rectangles
    public int MouseRectLeft { get; set; }
    public int MouseRectTop { get; set; }
    public int MouseRectWidth { get; set; }
    public int MouseRectHeight { get; set; }
    public int TextRectLeft { get; set; }
    public int TextRectTop { get; set; }
    public int TextRectWidth { get; set; }
    public int TextRectHeight { get; set; }
    public bool HasTextRect => TextRectWidth > 0 && TextRectHeight > 0;
    public bool HasMouseRect => MouseRectWidth > 0 && MouseRectHeight > 0;

    // Display flags
    public bool DisplayAsPiston { get; set; }

    // Read-only view of what GrandOrgue does with the element, filled by the editor from the player's layout; never written.

    /// <summary>The [PanelNNNElementNNN] section this element was read from, null otherwise.</summary>
    public string? SourceSection { get; set; }

    /// <summary>False when the ODF gave no PositionX (GrandOrgue places it from rows and columns); then the layout fills it.</summary>
    public bool HasPositionX { get; set; } = true;
    public bool HasPositionY { get; set; } = true;

    /// <summary>GrandOrgue's own bitmap ("GO:drawstop01_off"...) drawn when the ODF names none.</summary>
    public string? DefaultImage { get; set; }
    public string? DefaultMask { get; set; }

    /// <summary>The keys of a manual drawn with GrandOrgue's own bitmaps, relative to the element's position.</summary>
    public List<GoPanelImage> DefaultKeys { get; } = new();
    public int TileOffsetX { get; set; }
    public int TileOffsetY { get; set; }

    /// <summary>
    /// Extra ODF settings written verbatim in the element section, in insertion order.
    /// Used for the per-key attributes of a Manual element (ImageOn_C, Width_Cis, Offset_D, ...),
    /// which are too many and too irregular to deserve a property each.
    /// </summary>
    public Dictionary<string, string> ExtraSettings { get; } = new();

    /// <summary>Deep copy; the Bitmaps list is copied, not shared.</summary>
    public GoPanelElement Clone()
    {
        var copy = new GoPanelElement
        {
            ElementType = ElementType,
            CustomType = CustomType,
            ElementIndex = ElementIndex,
            ManualIndex = ManualIndex,
            PositionX = PositionX,
            PositionY = PositionY,
            Width = Width,
            Height = Height,
            ImageOn = ImageOn,
            ImageOff = ImageOff,
            MaskOn = MaskOn,
            MaskOff = MaskOff,
            DispImageNum = DispImageNum,
            LabelText = LabelText,
            LabelColour = LabelColour,
            LabelFontSize = LabelFontSize,
            LabelFontName = LabelFontName,
            MouseRectLeft = MouseRectLeft,
            MouseRectTop = MouseRectTop,
            MouseRectWidth = MouseRectWidth,
            MouseRectHeight = MouseRectHeight,
            TextRectLeft = TextRectLeft,
            TextRectTop = TextRectTop,
            TextRectWidth = TextRectWidth,
            TextRectHeight = TextRectHeight,
            DisplayAsPiston = DisplayAsPiston,
            TileOffsetX = TileOffsetX,
            TileOffsetY = TileOffsetY,
            SourceSection = SourceSection,
            HasPositionX = HasPositionX,
            HasPositionY = HasPositionY,
            DefaultImage = DefaultImage,
            DefaultMask = DefaultMask,
        };
        copy.Bitmaps.AddRange(Bitmaps);
        foreach (var key in DefaultKeys) copy.DefaultKeys.Add(key.Clone());
        foreach (var kv in ExtraSettings) copy.ExtraSettings[kv.Key] = kv.Value;
        return copy;
    }
}
