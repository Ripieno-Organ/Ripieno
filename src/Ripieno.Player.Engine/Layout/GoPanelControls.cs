namespace Ripieno.Player.Engine.Layout;

/// <summary>
/// The panel controls of GrandOrgue (GOGUIButton, GOGUIManual, GOGUIEnclosure, GOGUILabel,
/// GOGUIImage and the two wood backgrounds): Load reads the ODF exactly like GrandOrgue,
/// Layout places what the ODF left at -1 once the layout engine knows the keyboards.
/// </summary>
internal abstract class GoPanelControl
{
    protected readonly GoPanelContext Ctx;
    protected GoPanelControl(GoPanelContext ctx) => Ctx = ctx;

    /// <summary>The section with the display keys, copied on every item; null for the wood backgrounds.</summary>
    public string? Group { get; protected init; }
    protected GoDisplayMetrics M => Ctx.Metrics;
    protected GoLayoutEngine L => Ctx.Layout;
    protected GoOdfConfig Cfg => Ctx.Config;

    public virtual void Layout() { }
    public abstract IEnumerable<GoSceneItem> Items();
}

internal sealed class GoPanelContext
{
    public required GoOdfConfig Config { get; init; }
    public required GoDisplayMetrics Metrics { get; init; }
    public required GoLayoutEngine Layout { get; init; }
    public required Func<string, (int Width, int Height)?> OdfImageSize { get; init; }

    /// <summary>Size of a built-in or ODF bitmap; a missing file takes the given size instead of refusing the organ.</summary>
    public (int Width, int Height) ImageSize(string image, (int, int) fallback) =>
        GoBuiltInImages.Size(image) ?? (GoBuiltInImages.IsBuiltIn(image) ? null : OdfImageSize(image)) ?? fallback;
}

/// <summary>GOGUIHW1Background: drawstop wood on the jambs, console wood in the centre, insets and trims.</summary>
internal sealed class GoHw1Background : GoPanelControl
{
    private readonly List<GoWoodItem> _items = new();
    public GoHw1Background(GoPanelContext ctx) : base(ctx) { }

    public override void Layout()
    {
        _items.Clear();
        Add(new PixelRect(0, 0, L.CenterX, M.ScreenHeight), M.DrawstopBackgroundImageNum);
        int right = L.CenterX + L.CenterWidth;
        Add(new PixelRect(right, 0, M.ScreenWidth - right, M.ScreenHeight), M.DrawstopBackgroundImageNum);
        Add(new PixelRect(L.CenterX, 0, L.CenterWidth, M.ScreenHeight), M.ConsoleBackgroundImageNum);

        if (M.PairDrawstopCols)
        {
            for (int i = 0; i < M.DrawstopCols >> 2; i++)
            {
                int step = i * (2 * M.DrawstopWidth + 18) - 5;
                Add(new PixelRect(step + L.JambLeftX, L.JambLeftRightY, 2 * M.DrawstopWidth + 10, L.JambLeftRightHeight), M.DrawstopInsetBackgroundImageNum);
                Add(new PixelRect(step + L.JambRightX, L.JambLeftRightY, 2 * M.DrawstopWidth + 10, L.JambLeftRightHeight), M.DrawstopInsetBackgroundImageNum);
            }
        }
        if (M.TrimAboveExtraRows)
            Add(new PixelRect(L.CenterX, L.CenterY, L.CenterWidth, 8), M.KeyVertBackgroundImageNum);
        if (L.JambTopHeight + L.PistonTopHeight > 0)
            Add(new PixelRect(L.CenterX, L.JambTopY, L.CenterWidth, L.JambTopHeight + L.PistonTopHeight), M.KeyHorizBackgroundImageNum);
    }

    private void Add(PixelRect rect, int wood)
    {
        if (rect.IsValid) _items.Add(new GoWoodItem(rect, wood));
    }

    public override IEnumerable<GoSceneItem> Items() => _items;
}

/// <summary>GOGUIManualBackground: the wood behind a keyboard and behind its piston row.</summary>
internal sealed class GoManualBackground : GoPanelControl
{
    private readonly int _manualNumber;
    private PixelRect _v, _h;
    public GoManualBackground(GoPanelContext ctx, int manualNumber) : base(ctx) => _manualNumber = manualNumber;

    public override void Layout()
    {
        var mri = L.GetManualRenderInfo(_manualNumber);
        _v = new PixelRect(L.CenterX, mri.Y, L.CenterWidth, mri.Height);
        _h = new PixelRect(L.CenterX, mri.PistonY, L.CenterWidth,
            _manualNumber == 0 && M.ExtraPedalButtonRow ? 2 * M.ButtonHeight : M.ButtonHeight);
    }

    public override IEnumerable<GoSceneItem> Items()
    {
        if (_v.IsValid) yield return new GoWoodItem(_v, M.KeyVertBackgroundImageNum);
        if (_h.IsValid) yield return new GoWoodItem(_h, M.KeyHorizBackgroundImageNum);
    }
}

/// <summary>GOGUIImage: a free bitmap of the panel.</summary>
internal sealed class GoImageControl : GoPanelControl
{
    private readonly GoImageItem? _item;

    public GoImageControl(GoPanelContext ctx, string group) : base(ctx)
    {
        Group = group;
        string? image = Cfg.File(group, "Image");
        if (image == null) return;
        string? mask = Cfg.File(group, "Mask");
        var (bw, bh) = ctx.ImageSize(image, (1, 1));
        var rect = new PixelRect(Cfg.Int(group, "PositionX", 0, 0, M.ScreenWidth), Cfg.Int(group, "PositionY", 0, 0, M.ScreenHeight),
            Cfg.Int(group, "Width", bw, 1, M.ScreenWidth), Cfg.Int(group, "Height", bh, 1, M.ScreenHeight));
        _item = new GoImageItem(rect, image, mask, Cfg.Int(group, "TileOffsetX", 0, 0, bw - 1), Cfg.Int(group, "TileOffsetY", 0, 0, bh - 1));
    }

    public override IEnumerable<GoSceneItem> Items() => _item == null ? [] : [_item];
}

/// <summary>GOGUIButton: a drawstop or a piston, at its grid place or at PositionX/Y.</summary>
internal sealed class GoButtonControl : GoPanelControl
{
    private readonly GoControlRef _control;
    private readonly bool _isPiston, _labelOnLeft, _inverted;
    private readonly int _row, _col, _tileX, _tileY, _radius;
    private readonly string _on, _off;
    private readonly string? _maskOn, _maskOff;
    private readonly GoText? _text;
    private PixelRect _rect, _mouse, _textRect;

    /// <param name="group">Section with the display keys (the object itself on the main panel, or the panel element).</param>
    /// <param name="objectGroup">Section of the stop/switch/... it drives, for its name and read-only state.</param>
    public GoButtonControl(GoPanelContext ctx, string group, string? objectGroup, GoControlRef control, bool isPiston, (int Row, int Col)? cell = null) : base(ctx)
    {
        Group = group;
        _control = control;
        _isPiston = Cfg.Bool(group, "DisplayAsPiston", isPiston);
        _inverted = objectGroup != null && Cfg.Bool(objectGroup, "DisplayInInvertedState", false);
        bool readOnly = objectGroup != null && Cfg.Str(objectGroup, "Function") is { Length: > 0 } fn
                        && !fn.Equals("Input", StringComparison.OrdinalIgnoreCase);

        string colour = Cfg.Str(group, "DispLabelColour", "Dark Red");
        int fontSize = Cfg.FontSize(group, "DispLabelFontSize", "normal");
        string? fontName = Cfg.File(group, "DispLabelFontName") ?? M.ControlLabelFont;
        string defaultName = objectGroup != null ? Cfg.Str(objectGroup, "Name", "") : Model.SetterButtons.Caption(control.SetterName ?? "");
        string text = Cfg.Str(group, "DispLabelText") ?? defaultName;
        _labelOnLeft = Cfg.Bool(group, "DispKeyLabelOnLeft", true);

        string on, off;
        if (_isPiston)
        {
            int num = Cfg.Int(group, "DispImageNum", readOnly ? 3 : 1, 1, 5);
            off = $"GO:piston{num:D2}_off";
            on = $"GO:piston{num:D2}_on";
            _row = Cfg.Int(group, "DispButtonRow", 1, 0, 99 + M.ExtraButtonRows);
            _col = Cfg.Int(group, "DispButtonCol", 1, 1, M.ButtonCols);
        }
        else
        {
            int num = Cfg.Int(group, "DispImageNum", readOnly ? 4 : 1, 1, 7);
            off = $"GO:drawstop{num:D2}_off";
            on = $"GO:drawstop{num:D2}_on";
            _row = Cfg.Int(group, "DispDrawstopRow", 1, 1, 99 + M.ExtraDrawstopRows);
            _col = Cfg.Int(group, "DispDrawstopCol", 1, 1, _row > 99 ? Math.Max(1, M.ExtraDrawstopCols) : M.DrawstopCols);
        }
        _on = Cfg.File(group, "ImageOn") ?? on;
        _off = Cfg.File(group, "ImageOff") ?? off;
        _maskOn = Cfg.File(group, "MaskOn");
        _maskOff = Cfg.File(group, "MaskOff") ?? _maskOn;

        var (bw, bh) = ctx.ImageSize(_on, _isPiston ? (32, 32) : (65, 65));
        int w = Cfg.Int(group, "Width", bw, 1, M.ScreenWidth);
        int h = Cfg.Int(group, "Height", bh, 1, M.ScreenHeight);
        _rect = new PixelRect(Cfg.Int(group, "PositionX", -1, 0, M.ScreenWidth), Cfg.Int(group, "PositionY", -1, 0, M.ScreenHeight), w, h);
        // A converted set that leaves its drawstops at 0,0 gets cells of the grid (see GoPanelBuilder.AssignUnplacedCells)
        if (cell is { } c && !_isPiston) { _row = c.Row; _col = c.Col; _rect = _rect with { X = -1, Y = -1 }; }
        _tileX = Cfg.Int(group, "TileOffsetX", 0, 0, bw - 1);
        _tileY = Cfg.Int(group, "TileOffsetY", 0, 0, bh - 1);

        int mx = Cfg.Int(group, "MouseRectLeft", 0, 0, w - 1);
        int my = Cfg.Int(group, "MouseRectTop", 0, 0, h - 1);
        int mw = Cfg.Int(group, "MouseRectWidth", w - mx, 1, w - mx);
        int mh = Cfg.Int(group, "MouseRectHeight", h - my, 1, h - my);
        _mouse = new PixelRect(mx, my, mw, mh);
        // A round button has a (nearly) square mouse rectangle and a circle in it; a rectangular tablet (a converted Hauptwerk set,
        // 376x168) must answer on its whole face, not on a circle at its left end
        int roundRadius = Math.Abs(mw - mh) * 10 <= Math.Max(mw, mh) ? Math.Min(mw / 2, mh / 2) : 0;
        _radius = Cfg.Int(group, "MouseRadius", roundRadius, 0, Math.Max(mw, mh));

        int tx = Cfg.Int(group, "TextRectLeft", 1, 0, w - 1);
        int ty = Cfg.Int(group, "TextRectTop", 1, 0, h - 1);
        int tw = Cfg.Int(group, "TextRectWidth", w - tx, 1, w - tx);
        int th = Cfg.Int(group, "TextRectHeight", h - ty, 1, h - ty);
        _textRect = new PixelRect(tx, ty, tw, th);
        int breakWidth = Cfg.Int(group, "TextBreakWidth", tw - (tw < 50 ? 4 : 14), 0, tw);
        _text = breakWidth > 0 ? new GoText(text, _textRect, colour, fontSize, fontName, breakWidth) : null;
    }

    public override void Layout()
    {
        int x, y;
        if (_isPiston)
        {
            (x, y) = L.PushbuttonBlitPosition(_row, _col);
            if (!_labelOnLeft) x -= 13;
        }
        else
        {
            (x, y) = L.DrawstopBlitPosition(_row, _col);
        }
        if (_rect.X == -1) _rect = _rect with { X = x };
        if (_rect.Y == -1) _rect = _rect with { Y = y };
        _textRect = _textRect.Offset(_rect.X, _rect.Y);
        _mouse = _mouse.Offset(_rect.X, _rect.Y);
    }

    public override IEnumerable<GoSceneItem> Items()
    {
        yield return new GoButtonItem(_rect, _control, _isPiston, _inverted, _on, _maskOn, _off, _maskOff, _tileX, _tileY,
            _mouse, _radius, _text == null ? null : _text with { Rect = _textRect });
    }
}

/// <summary>GOGUIEnclosure: a swell shoe, by default in the row above the pedal.</summary>
internal sealed class GoEnclosureControl : GoPanelControl
{
    private readonly int _enclosure, _tileX, _tileY, _axisStart, _axisEnd;
    private readonly List<string> _bitmaps = new();
    private readonly List<string?> _masks = new();
    private readonly GoText? _text;
    private PixelRect _rect, _mouse, _textRect;

    public GoEnclosureControl(GoPanelContext ctx, string group, int enclosure) : base(ctx)
    {
        Group = group;
        _enclosure = enclosure;
        L.RegisterEnclosure(this);

        int count = Cfg.Int(group, "BitmapCount", 16, 1, 128);
        char style = (char)('A' + Cfg.Int(group, "EnclosureStyle", 1, 1, 4) - 1);
        for (int i = 1; i <= count; i++)
        {
            _bitmaps.Add(Cfg.File(group, $"Bitmap{i:D3}") ?? $"GO:enclosure{style}{i - 1:D2}");
            _masks.Add(Cfg.File(group, $"Mask{i:D3}"));
        }
        var (bw, bh) = ctx.ImageSize(_bitmaps[0], (46, 61));
        int w = Cfg.Int(group, "Width", bw, 1, M.ScreenWidth);
        int h = Cfg.Int(group, "Height", bh, 1, M.ScreenHeight);
        _rect = new PixelRect(Cfg.Int(group, "PositionX", -1, 0, M.ScreenWidth), Cfg.Int(group, "PositionY", -1, 0, M.ScreenHeight), w, h);
        _tileX = Cfg.Int(group, "TileOffsetX", 0, 0, bw - 1);
        _tileY = Cfg.Int(group, "TileOffsetY", 0, 0, bh - 1);

        string colour = Cfg.Str(group, "DispLabelColour", "White");
        int fontSize = Cfg.FontSize(group, "DispLabelFontSize", "7");
        string? fontName = Cfg.File(group, "DispLabelFontName");
        string text = Cfg.Str(group, "DispLabelText") ?? Cfg.Str($"Enclosure{enclosure + 1:D3}", "Name", "");

        int tx = Cfg.Int(group, "TextRectLeft", 0, 0, w - 1);
        int ty = Cfg.Int(group, "TextRectTop", 0, 0, h - 1);
        int tw = Cfg.Int(group, "TextRectWidth", w - tx, 1, w - tx);
        int th = Cfg.Int(group, "TextRectHeight", h - ty, 1, h - ty);
        _textRect = new PixelRect(tx, ty, tw, th);
        int breakWidth = Cfg.Int(group, "TextBreakWidth", tw, 0, tw);
        _text = breakWidth > 0 ? new GoText(text, _textRect, colour, fontSize, fontName, breakWidth, AlignTop: true) : null;

        int mx = Cfg.Int(group, "MouseRectLeft", 0, 0, w - 1);
        int my = Cfg.Int(group, "MouseRectTop", 13, 0, h - 1);
        int mw = Cfg.Int(group, "MouseRectWidth", w - mx, 1, w - mx);
        int mh = Cfg.Int(group, "MouseRectHeight", h - my - 3, 1, h - my);
        _mouse = new PixelRect(mx, my, mw, mh);
        _axisStart = Cfg.Int(group, "MouseAxisStart", mh / 3, 0, mh);
        _axisEnd = Cfg.Int(group, "MouseAxisEnd", mh / 3 * 2, _axisStart, mh);
    }

    public override void Layout()
    {
        if (_rect.X == -1) _rect = _rect with { X = L.GetEnclosureX(this) };
        if (_rect.Y == -1) _rect = _rect with { Y = L.EnclosureY };
        _textRect = _textRect.Offset(_rect.X, _rect.Y);
        _mouse = _mouse.Offset(_rect.X, _rect.Y);
    }

    public override IEnumerable<GoSceneItem> Items()
    {
        yield return new GoEnclosureItem(_rect, _enclosure, _bitmaps, _masks, _tileX, _tileY, _mouse, _axisStart, _axisEnd,
            _text == null ? null : _text with { Rect = _textRect });
    }
}

/// <summary>GOGUILabel: a caption plate, free or above/below a drawstop column.</summary>
internal sealed class GoLabelControl : GoPanelControl
{
    private readonly string? _image, _mask;
    private readonly int _tileX, _tileY;
    private readonly GoText? _text;
    private int _dispX, _dispY;
    private PixelRect _rect, _textRect;

    private readonly string? _setterName;

    /// <param name="setterName">The element Type when this label is one of GO's setter displays.</param>
    public GoLabelControl(GoPanelContext ctx, string group, string? setterName = null) : base(ctx)
    {
        Group = group;
        _setterName = setterName;
        int x = -1, y = -1;
        if (!Cfg.Bool(group, "FreeXPlacement", true))
        {
            int col = Cfg.Int(group, "DispDrawstopCol", 1, 1, M.DrawstopCols);
            int half = M.DrawstopCols >> 1;
            _dispX = Cfg.Bool(group, "DispSpanDrawstopColToRight", false) ? 39 : 0;
            _dispX = col <= half ? _dispX + (col - 1) * 78 + 1 : -(_dispX + (col - 1 - half) * 78 + 1);
        }
        else
        {
            x = Cfg.Int(group, "DispXpos", 0, 0, M.ScreenWidth);
        }
        if (!Cfg.Bool(group, "FreeYPlacement", true))
        {
            _dispY = 1;
            if (!Cfg.Bool(group, "DispAtTopOfDrawstopCol", false)) _dispY += -32;
        }
        else
        {
            y = Cfg.Int(group, "DispYpos", 0, 0, M.ScreenHeight);
        }
        x = Cfg.Int(group, "PositionX", x, 0, M.ScreenWidth);
        y = Cfg.Int(group, "PositionY", y, 0, M.ScreenHeight);

        string colour = Cfg.Str(group, "DispLabelColour", "BLACK");
        string text = Cfg.Str(group, "Name", "");

        _image = Cfg.File(group, "Image");
        int num = Cfg.Int(group, "DispImageNum", 1, 0, 15);
        if (_image == null && num > 0) _image = $"GO:label{num:D2}";
        _mask = Cfg.File(group, "Mask");
        var (bw, bh) = _image != null ? ctx.ImageSize(_image, (80, 25)) : (80, 25);
        int w = Cfg.Int(group, "Width", 0, 0, M.ScreenWidth);
        int h = Cfg.Int(group, "Height", 0, 0, M.ScreenHeight);
        if (w == 0) w = bw;
        if (h == 0) h = bh;
        _rect = new PixelRect(x, y, w, h);

        int fontSize = Cfg.FontSize(group, "DispLabelFontSize", "normal");
        string? fontName = Cfg.File(group, "DispLabelFontName") ?? M.GroupLabelFont;
        _tileX = Cfg.Int(group, "TileOffsetX", 0, 0, w - 1);
        _tileY = Cfg.Int(group, "TileOffsetY", 0, 0, h - 1);
        int tx = Cfg.Int(group, "TextRectLeft", 1, 0, w - 1);
        int ty = Cfg.Int(group, "TextRectTop", 1, 0, h - 1);
        int tw = Cfg.Int(group, "TextRectWidth", w - tx, 1, w - tx);
        int th = Cfg.Int(group, "TextRectHeight", h - ty, 1, h - ty);
        _textRect = new PixelRect(tx, ty, tw, th);
        int breakWidth = Cfg.Int(group, "TextBreakWidth", tw, 0, tw);
        _text = breakWidth > 0 ? new GoText(text, _textRect, colour, fontSize, fontName, breakWidth) : null;
    }

    public override void Layout()
    {
        _dispX = _dispX >= 0 ? L.JambLeftX + _dispX : L.JambRightX - _dispX;
        _dispY = _dispY >= 0 ? L.JambLeftRightY + 1 : L.JambLeftRightY + 1 + L.JambLeftRightHeight - 32;
        if (_rect.X == -1) _rect = _rect with { X = _dispX };
        if (_rect.Y == -1) _rect = _rect with { Y = _dispY };
        _textRect = _textRect.Offset(_rect.X, _rect.Y);
    }

    public override IEnumerable<GoSceneItem> Items()
    {
        yield return new GoLabelItem(_rect, _image, _mask, _tileX, _tileY, _text == null ? null : _text with { Rect = _textRect }, _setterName);
    }
}
