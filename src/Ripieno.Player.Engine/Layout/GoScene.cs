namespace Ripieno.Player.Engine.Layout;

/// <summary>An integer pixel rectangle on a GrandOrgue panel (wxRect semantics: Right = X + Width - 1).</summary>
public readonly record struct PixelRect(int X, int Y, int Width, int Height)
{
    public int Right => X + Width - 1;
    public int Bottom => Y + Height - 1;
    public bool IsValid => Width > 0 && Height > 0;
    public bool Contains(double x, double y) => x >= X && y >= Y && x < X + Width && y < Y + Height;
    public PixelRect Offset(int dx, int dy) => this with { X = X + dx, Y = Y + dy };
}

/// <summary>What a button on the panel drives.</summary>
public enum GoControlKind { Stop, Coupler, Divisional, Tremulant, Switch, General, ReversiblePiston, DivisionalCoupler, Setter }

/// <param name="Index">1-based: within the manual for stops, couplers and divisionals, organ-wide otherwise.</param>
/// <param name="Manual">ODF manual number (0 = pedal) for stops, couplers and divisionals; -1 otherwise.</param>
/// <param name="SetterName">The element Type of GrandOrgue's own buttons (GC, Set, General01...).</param>
public sealed record GoControlRef(GoControlKind Kind, int Index, int Manual = -1, string? SetterName = null);

/// <summary>A caption drawn the GrandOrgue way: wrapped at BreakWidth, centred in Rect.</summary>
/// <param name="FontPoints">GrandOrgue point size (Small 6, Normal 7, Large 10).</param>
public sealed record GoText(string Text, PixelRect Rect, string Colour, int FontPoints, string? FontName, int BreakWidth, bool AlignTop = false);

/// <summary>
/// One drawable piece of a panel. Image names are ODF paths, or GrandOrgue's built-in bitmaps
/// written as "GO:name" (GO:wood17, GO:drawstop06_on, GO:Manual01Off_C...).
/// </summary>
public abstract record GoSceneItem(PixelRect Rect)
{
    /// <summary>The ODF section whose display keys made this item ([Stop001] on an old-format main panel, [Panel000Element004]...); null for the wood.</summary>
    public string? Group { get; init; }
}

/// <summary>A wood texture tiled over Rect.</summary>
public sealed record GoWoodItem(PixelRect Rect, int WoodNumber) : GoSceneItem(Rect)
{
    public string Image => $"GO:wood{WoodNumber:D2}";
}

public sealed record GoImageItem(PixelRect Rect, string Image, string? Mask, int TileOffsetX, int TileOffsetY) : GoSceneItem(Rect);

/// <param name="SetterName">Set on GrandOrgue's setter displays (SequencerLabel, GeneralLabel, CrescendoLabel): the text is a live value, not Text.</param>
public sealed record GoLabelItem(PixelRect Rect, string? Image, string? Mask, int TileOffsetX, int TileOffsetY, GoText? Text, string? SetterName = null) : GoSceneItem(Rect);

public sealed record GoButtonItem(PixelRect Rect, GoControlRef Control, bool IsPiston, bool DisplayInverted,
    string ImageOn, string? MaskOn, string ImageOff, string? MaskOff, int TileOffsetX, int TileOffsetY,
    PixelRect MouseRect, int MouseRadius, GoText? Text) : GoSceneItem(Rect)
{
    /// <summary>GrandOrgue's click test: the mouse rectangle, and inside the circle of MouseRadius when one is set.</summary>
    public bool Hit(double x, double y)
    {
        if (!MouseRect.Contains(x, y)) return false;
        if (MouseRadius == 0) return true;
        double dx = MouseRect.X + MouseRadius - x, dy = MouseRect.Y + MouseRadius - y;
        return dx * dx + dy * dy <= MouseRadius * MouseRadius;
    }
}

public sealed record GoKey(int MidiNote, bool IsSharp, PixelRect Rect, PixelRect MouseRect,
    string ImageOn, string? MaskOn, string ImageOff, string? MaskOff);

/// <param name="OdfManual">ODF manual number (0 = pedal).</param>
public sealed record GoManualItem(PixelRect Rect, int OdfManual, IReadOnlyList<GoKey> Keys) : GoSceneItem(Rect)
{
    /// <summary>Where the keyboard is placed (its PositionX/PositionY); the keys may stand out of it by their offsets.</summary>
    public int OriginX { get; init; }
    public int OriginY { get; init; }

    /// <summary>The key under the mouse; a sharp wins over the natural it overlaps, like in GrandOrgue.</summary>
    public GoKey? KeyAt(double x, double y)
    {
        if (!Rect.Contains(x, y)) return null;
        for (int i = 0; i < Keys.Count; i++)
        {
            if (!Keys[i].MouseRect.Contains(x, y)) continue;
            if (i + 1 < Keys.Count && Keys[i + 1].IsSharp && Keys[i + 1].MouseRect.Contains(x, y)) continue;
            return Keys[i];
        }
        return null;
    }
}

/// <param name="Enclosure">0-based enclosure index.</param>
public sealed record GoEnclosureItem(PixelRect Rect, int Enclosure, IReadOnlyList<string> Bitmaps, IReadOnlyList<string?> Masks,
    int TileOffsetX, int TileOffsetY, PixelRect MouseRect, int MouseAxisStart, int MouseAxisEnd, GoText? Text) : GoSceneItem(Rect)
{
    /// <summary>Bitmap shown for a 0..127 position.</summary>
    public int BitmapIndex(int value) => Math.Clamp((Bitmaps.Count - 1) * value / 127, 0, Bitmaps.Count - 1);

    /// <summary>GrandOrgue's click: the top third closes towards 0, the bottom third opens towards 0 from the other side, the middle is fully open.</summary>
    public int? ValueAt(double x, double y)
    {
        if (!Rect.Contains(x, y) || !MouseRect.Contains(x, y)) return null;
        int dy = (int)(y - MouseRect.Y);
        if (dy <= MouseAxisStart && MouseAxisStart != 0) return 127 * dy / MouseAxisStart;
        if (dy >= MouseAxisEnd && MouseRect.Height - MouseAxisEnd != 0)
            return (MouseRect.Height - dy) * 127 / (MouseRect.Height - MouseAxisEnd);
        return 127;
    }
}

/// <summary>A whole panel as GrandOrgue lays it out, items in drawing order.</summary>
public sealed record GoPanelScene(string Name, int Width, int Height, IReadOnlyList<GoSceneItem> Items)
{
    /// <summary>The section holding the panel's settings: Organ (old-format main panel), Panel000, Panel001...</summary>
    public string Group { get; init; } = "Panel000";

    /// <summary>True when the panel is described by [PanelNNNElementNNN] sections, false for the old format.</summary>
    public bool IsNewFormat { get; init; } = true;

    /// <summary>
    /// A stop (or the switch that stands for it), a coupler or a keyboard is on it. Without any it is a bare board, no console to show: the .organ of a
    /// composition, and of its Fourier package, displays none of its stops (22 Dec 2026).
    /// </summary>
    public bool ShowsConsole => Items.Any(i => i is GoManualItem or GoButtonItem { Control.Kind: GoControlKind.Stop or GoControlKind.Coupler or GoControlKind.Switch });
}
