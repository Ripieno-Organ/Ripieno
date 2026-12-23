namespace Ripieno.Player.Engine.Layout;

/// <summary>
/// The Disp* settings of a panel, ported from GOGUIHW1DisplayMetrics
/// (refs/grandorgue/src/grandorgue/gui/panels): grid sizes, wood numbers and the element sizes.
/// </summary>
internal sealed class GoDisplayMetrics
{
    public int ScreenWidth, ScreenHeight;
    public int DrawstopBackgroundImageNum, ConsoleBackgroundImageNum, KeyHorizBackgroundImageNum,
        KeyVertBackgroundImageNum, DrawstopInsetBackgroundImageNum;
    public string? ControlLabelFont, GroupLabelFont;
    public int DrawstopCols, DrawstopRows, ExtraDrawstopRows, ExtraDrawstopCols, ButtonCols, ExtraButtonRows;
    public bool DrawstopColsOffset, DrawstopOuterColOffsetUp, PairDrawstopCols, ExtraPedalButtonRow,
        ExtraPedalButtonRowOffset, ButtonsAboveManuals, TrimAboveManuals, TrimBelowManuals, TrimAboveExtraRows,
        ExtraDrawstopRowsAboveExtraButtonRows;
    public int DrawstopWidth = 78, DrawstopHeight = 69, ButtonWidth = 44, ButtonHeight = 40,
        EnclosureWidth = 52, EnclosureHeight = 63, PedalHeight = 40, PedalKeyWidth = 7,
        ManualHeight = 32, ManualKeyWidth = 12;

    public static GoDisplayMetrics Read(GoOdfConfig cfg, string group)
    {
        bool colsOffset = cfg.Bool(group, "DispDrawstopColsOffset", false);
        bool pedalRow = cfg.Bool(group, "DispExtraPedalButtonRow", false);
        return new GoDisplayMetrics
        {
            ScreenWidth = cfg.Size(group, "DispScreenSizeHoriz", vertical: false),
            ScreenHeight = cfg.Size(group, "DispScreenSizeVert", vertical: true),
            DrawstopBackgroundImageNum = cfg.Int(group, "DispDrawstopBackgroundImageNum", 1, 1, 64),
            ConsoleBackgroundImageNum = cfg.Int(group, "DispConsoleBackgroundImageNum", 1, 1, 64),
            KeyHorizBackgroundImageNum = cfg.Int(group, "DispKeyHorizBackgroundImageNum", 1, 1, 64),
            KeyVertBackgroundImageNum = cfg.Int(group, "DispKeyVertBackgroundImageNum", 1, 1, 64),
            DrawstopInsetBackgroundImageNum = cfg.Int(group, "DispDrawstopInsetBackgroundImageNum", 1, 1, 64),
            ControlLabelFont = cfg.File(group, "DispControlLabelFont"),
            GroupLabelFont = cfg.File(group, "DispGroupLabelFont"),
            DrawstopCols = cfg.Int(group, "DispDrawstopCols", 2, 2, 12),
            DrawstopRows = cfg.Int(group, "DispDrawstopRows", 1, 1, 20),
            DrawstopColsOffset = colsOffset,
            DrawstopOuterColOffsetUp = cfg.Bool(group, "DispDrawstopOuterColOffsetUp", colsOffset),
            PairDrawstopCols = cfg.Bool(group, "DispPairDrawstopCols", false),
            ExtraDrawstopRows = cfg.Int(group, "DispExtraDrawstopRows", 0, 0, 99),
            ExtraDrawstopCols = cfg.Int(group, "DispExtraDrawstopCols", 0, 0, 40),
            ButtonCols = cfg.Int(group, "DispButtonCols", 1, 1, 32),
            ExtraButtonRows = cfg.Int(group, "DispExtraButtonRows", 0, 0, 99),
            ExtraPedalButtonRow = pedalRow,
            ExtraPedalButtonRowOffset = cfg.Bool(group, "DispExtraPedalButtonRowOffset", pedalRow),
            ButtonsAboveManuals = cfg.Bool(group, "DispButtonsAboveManuals", false),
            TrimAboveManuals = cfg.Bool(group, "DispTrimAboveManuals", false),
            TrimBelowManuals = cfg.Bool(group, "DispTrimBelowManuals", false),
            TrimAboveExtraRows = cfg.Bool(group, "DispTrimAboveExtraRows", false),
            ExtraDrawstopRowsAboveExtraButtonRows = cfg.Bool(group, "DispExtraDrawstopRowsAboveExtraButtonRows", false),
            DrawstopWidth = cfg.Int(group, "DispDrawstopWidth", 78, 1, 150),
            DrawstopHeight = cfg.Int(group, "DispDrawstopHeight", 69, 1, 150),
            ButtonWidth = cfg.Int(group, "DispPistonWidth", 44, 1, 150),
            ButtonHeight = cfg.Int(group, "DispPistonHeight", 40, 1, 150),
            EnclosureWidth = cfg.Int(group, "DispEnclosureWidth", 52, 1, 150),
            EnclosureHeight = cfg.Int(group, "DispEnclosureHeight", 63, 1, 150),
            PedalHeight = cfg.Int(group, "DispPedalHeight", 40, 1, 500),
            PedalKeyWidth = cfg.Int(group, "DispPedalKeyWidth", 7, 1, 500),
            ManualHeight = cfg.Int(group, "DispManualHeight", 32, 1, 500),
            ManualKeyWidth = cfg.Int(group, "DispManualKeyWidth", 12, 1, 500),
        };
    }
}

/// <summary>What the layout needs to know about a keyboard drawn on the panel.</summary>
internal interface IGoLayoutManual
{
    int KeyCount { get; }
    bool IsSharp(int key);
}

/// <summary>
/// GrandOrgue's automatic console layout, a line-by-line port of GOGUILayoutEngine: drawstop
/// jambs left and right, keyboards stacked from the bottom with their piston rows, enclosures
/// above the pedal, extra drawstop/piston rows on top of the centre.
/// </summary>
internal sealed class GoLayoutEngine
{
    public sealed class ManualRenderInfo
    {
        public int X, Y, Width, Height, KeysY, PistonY;
    }

    private readonly GoDisplayMetrics _m;
    private readonly List<IGoLayoutManual?> _manuals = new();
    private readonly List<object> _enclosures = new();
    private ManualRenderInfo[] _info = Array.Empty<ManualRenderInfo>();
    private int _hackY, _enclosureY, _centerY, _centerWidth;

    public GoLayoutEngine(GoDisplayMetrics metrics) => _m = metrics;

    public int ManualCount => _manuals.Count;
    public void RegisterManual(IGoLayoutManual? manual) => _manuals.Add(manual);
    public void RegisterEnclosure(object enclosure) => _enclosures.Add(enclosure);
    public ManualRenderInfo GetManualRenderInfo(int manual) => _info[manual];

    // ------------------------------------------------------------------ values from the ODF

    public int JambLeftRightHeight => (_m.DrawstopRows + 1) * _m.DrawstopHeight;

    public int JambLeftRightY =>
        (_m.ScreenHeight - JambLeftRightHeight - (_m.DrawstopColsOffset ? _m.DrawstopHeight / 2 : 0)) / 2;

    public int JambLeftRightWidth
    {
        get
        {
            int w = _m.DrawstopCols * _m.DrawstopWidth / 2;
            if (_m.PairDrawstopCols) w += (_m.DrawstopCols >> 2) * (_m.DrawstopWidth / 4) - 8;
            return w;
        }
    }

    public int JambTopHeight => _m.ExtraDrawstopRows * _m.DrawstopHeight;
    public int JambTopWidth => _m.ExtraDrawstopCols * _m.DrawstopWidth;
    public int JambTopX => (_m.ScreenWidth - JambTopWidth) >> 1;
    public int PistonTopHeight => _m.ExtraButtonRows * _m.ButtonHeight;
    public int PistonWidth => _m.ButtonCols * _m.ButtonWidth;
    public int PistonX => (_m.ScreenWidth - PistonWidth) >> 1;

    // ------------------------------------------------------------------ values from the ODF and the screen

    public int CenterWidth => _centerWidth;
    public int CenterX => (_m.ScreenWidth - _centerWidth) >> 1;
    public int CenterY => _centerY;
    public int EnclosureY => _enclosureY;
    public int EnclosuresWidth => _m.EnclosureWidth * _enclosures.Count;

    public int GetEnclosureX(object enclosure)
    {
        int x = (_m.ScreenWidth - EnclosuresWidth + 6) >> 1;
        foreach (var e in _enclosures)
        {
            if (ReferenceEquals(e, enclosure)) return x;
            x += _m.EnclosureWidth;
        }
        return x;
    }

    public int JambLeftX
    {
        get
        {
            int x = (CenterX - JambLeftRightWidth) >> 1;
            if (_m.PairDrawstopCols) x += 5;
            return x;
        }
    }

    public int JambRightX
    {
        get
        {
            int x = JambLeftX + CenterX + CenterWidth;
            if (_m.PairDrawstopCols) x += 5;
            return x;
        }
    }

    public int JambTopY => _m.TrimAboveExtraRows ? CenterY + 8 : CenterY;

    // ------------------------------------------------------------------ blit positions

    public (int X, int Y) DrawstopBlitPosition(int row, int col)
    {
        int x, y;
        if (row > 99)
        {
            x = JambTopX + (col - 1) * _m.DrawstopWidth + 6;
            y = JambTopY + (row - 100) * _m.DrawstopHeight + 2;
            if (!_m.ExtraDrawstopRowsAboveExtraButtonRows) y += _m.ExtraButtonRows * _m.ButtonHeight;
            return (x, y);
        }

        int half = _m.DrawstopCols >> 1;
        if (col <= half)
            x = JambLeftX + (col - 1) * _m.DrawstopWidth + 6;
        else
            x = JambRightX + (col - 1 - half) * _m.DrawstopWidth + 6;
        y = JambLeftRightY + (row - 1) * _m.DrawstopHeight + 32;
        if (_m.PairDrawstopCols && half > 0)
            x += (((col - 1) % half) >> 1) * (_m.DrawstopWidth / 4);

        int fromOutside = col <= half ? col : _m.DrawstopCols - col + 1;
        if (_m.DrawstopColsOffset && (((fromOutside & 1) == 1) ^ _m.DrawstopOuterColOffsetUp))
            y += _m.DrawstopHeight / 2;
        return (x, y);
    }

    public (int X, int Y) PushbuttonBlitPosition(int row, int col)
    {
        int x = PistonX + (col - 1) * _m.ButtonWidth + 6, y;
        if (row > 99)
        {
            y = JambTopY + (row - 100) * _m.ButtonHeight + 5;
            if (_m.ExtraDrawstopRowsAboveExtraButtonRows) y += _m.ExtraDrawstopRows * _m.DrawstopHeight;
            return (x, y);
        }

        int i = row == 99 ? 0 : row;
        if (i >= _manuals.Count)
            y = _hackY - (i + 1 - _manuals.Count) * (_m.ManualHeight + _m.ButtonHeight) + _m.ManualHeight + 5;
        else
            y = _info[i].PistonY + 5;

        if (_m.ExtraPedalButtonRow && row == 0) y += _m.ButtonHeight;
        if (_m.ExtraPedalButtonRowOffset && row == 99) x -= _m.ButtonWidth / 2 + 2;
        return (x, y);
    }

    // ------------------------------------------------------------------ update

    public void Update()
    {
        if (_manuals.Count == 0) _manuals.Add(null);
        _info = _manuals.Select(_ => new ManualRenderInfo()).ToArray();
        _centerY = _m.ScreenHeight - _m.PedalHeight;
        _centerWidth = Math.Max(JambTopWidth, PistonWidth);

        for (int i = 0; i < _manuals.Count; i++)
        {
            var manual = _manuals[i];
            var info = _info[i];
            if (i == 0 && manual != null)
            {
                info.Height = _m.PedalHeight;
                info.KeysY = info.Y = _centerY;
                _centerY -= _m.PedalHeight;
                if (_m.ExtraPedalButtonRow) _centerY -= _m.ButtonHeight;
                info.PistonY = _centerY;
                _centerWidth = Math.Max(_centerWidth, EnclosuresWidth);
                _centerY -= 12 + _m.EnclosureHeight;
                _enclosureY = _centerY;
                _centerY -= 12;
            }
            if (i == 0 && manual == null && _enclosures.Count > 0)
            {
                _centerY -= 12 + _m.EnclosureHeight;
                _enclosureY = _centerY;
                _centerY -= 12;
            }
            if (manual == null) continue;

            if (i > 0)
            {
                if (!_m.ButtonsAboveManuals)
                {
                    _centerY -= _m.ButtonHeight;
                    info.PistonY = _centerY;
                }
                info.Height = _m.ManualHeight;
                if (_m.TrimBelowManuals && i == 1)
                {
                    info.Height += 8;
                    _centerY -= 8;
                }
                _centerY -= _m.ManualHeight;
                info.KeysY = _centerY;
                if (_m.TrimAboveManuals && i + 1 == _manuals.Count)
                {
                    _centerY -= 8;
                    info.Height += 8;
                }
                if (_m.ButtonsAboveManuals)
                {
                    _centerY -= _m.ButtonHeight;
                    info.PistonY = _centerY;
                }
                info.Y = _centerY;
            }

            info.Width = 1;
            for (int k = 0; k < manual.KeyCount; k++)
            {
                if (i > 0)
                {
                    if (!manual.IsSharp(k)) info.Width += _m.ManualKeyWidth;
                }
                else
                {
                    info.Width += _m.PedalKeyWidth;
                    if (k > 0 && !manual.IsSharp(k - 1) && !manual.IsSharp(k)) info.Width += _m.PedalKeyWidth;
                }
            }
            info.X = (_m.ScreenWidth - info.Width) >> 1;
            info.Width += 16;
            if (info.Width > _centerWidth) _centerWidth = info.Width;
        }

        _hackY = _centerY;

        if (_centerWidth + JambLeftRightWidth * 2 < _m.ScreenWidth)
            _centerWidth += (_m.ScreenWidth - _centerWidth - JambLeftRightWidth * 2) / 3;

        _centerY -= PistonTopHeight;
        _centerY -= JambTopHeight;
        if (_m.TrimAboveExtraRows) _centerY -= 8;
    }
}
