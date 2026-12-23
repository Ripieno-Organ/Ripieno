namespace Ripieno.Player.Engine.Layout;

/// <summary>
/// GOGUIManual: one keyboard. Manual number 0 of the layout is drawn as a pedalboard (naturals
/// without a sharp after them take double width); on a manual the sharps take no width and sit
/// centred on the boundary. Built-in key bitmaps unless the ODF names its own per note or per key.
/// </summary>
internal sealed class GoManualControl : GoPanelControl, IGoLayoutManual
{
    private static readonly string[] KeyNames = { "C", "Cis", "D", "Dis", "E", "F", "Fis", "G", "Gis", "A", "Ais", "B" };

    private readonly int _odfManual, _manualNumber;
    private readonly List<(int Midi, bool Sharp, PixelRect Rect, PixelRect Mouse, string On, string? MaskOn, string Off, string? MaskOff)> _keys = new();
    private int _leftX, _topY;
    private PixelRect _bounds;

    /// <param name="group">Section with the display keys.</param>
    /// <param name="odfManual">The [ManualNNN] it plays.</param>
    public GoManualControl(GoPanelContext ctx, string group, int odfManual) : base(ctx)
    {
        Group = group;
        _odfManual = odfManual;
        _manualNumber = L.ManualCount;
        L.RegisterManual(this);

        string manualGroup = $"Manual{odfManual:D3}";
        int accessible = Cfg.Int(manualGroup, "NumberOfAccessibleKeys", 0, 0, 85);
        int firstAccessible = Cfg.Int(manualGroup, "FirstAccessibleKeyMIDINoteNumber", 36, 0, 127);

        bool inverted = Cfg.Bool(group, "DispKeyColourInverted", false);
        bool wooden = Cfg.Bool(group, "DispKeyColourWooden", false);
        string type = _manualNumber != 0 ? "Manual" : "Pedal";
        if (inverted) type += "Inverted";
        if (wooden && _manualNumber != 0) type += "Wood";
        int firstNote = Cfg.Int(group, "DisplayFirstNote", firstAccessible, 0, 127);
        int count = Cfg.Int(group, "DisplayKeys", accessible, 1, Math.Max(1, accessible));
        if (accessible == 0) count = 0;

        var midi = new int[count];
        var notes = new int[count];
        var sharp = new bool[count];
        for (int i = 0; i < count; i++)
        {
            midi[i] = Cfg.Int(group, $"DisplayKey{i + 1:D3}", firstNote + i, 0, 127);
            notes[i] = Cfg.Int(group, $"DisplayKey{i + 1:D3}Note", firstNote + i, 0, 127);
            int n = notes[i];
            sharp[i] = !(((n % 12) < 5 && (n & 1) == 0) || ((n % 12) >= 5 && (n & 1) == 1));
        }

        int imageNum = Cfg.Int(group, "DispImageNum", 1, 1, 2);
        int x = 0, top = 0, left = 0, right = 0, bottom = 1;
        for (int i = 0; i < count; i++)
        {
            string baseName = KeyNames[notes[i] % 12];
            if (i == 0) baseName = "First" + baseName;
            else if (i + 1 == count) baseName = "Last" + baseName;
            bool prevSharp = i > 0 && sharp[i - 1];
            bool nextSharp = i + 1 < count && sharp[i + 1];

            string bmpType = _manualNumber == 0
                ? (sharp[i] ? "Sharp" : "Natural")
                : sharp[i] ? "Sharp"
                : !prevSharp && nextSharp ? "C"
                : prevSharp && nextSharp ? "D"
                : prevSharp ? "E"
                : "Natural";

            string k = $"Key{i + 1:D3}";
            string on = Cfg.File(group, k + "ImageOn") ?? Cfg.File(group, "ImageOn_" + baseName) ?? $"GO:{type}{imageNum:D2}On_{bmpType}";
            string off = Cfg.File(group, k + "ImageOff") ?? Cfg.File(group, "ImageOff_" + baseName) ?? $"GO:{type}{imageNum:D2}Off_{bmpType}";
            string? maskOn = Cfg.File(group, k + "MaskOn") ?? Cfg.File(group, "MaskOn_" + baseName);
            string? maskOff = Cfg.File(group, k + "MaskOff") ?? Cfg.File(group, "MaskOff_" + baseName) ?? maskOn;

            var (w, h) = ctx.ImageSize(on, sharp[i] ? (6, 19) : (12, 32));
            int width = w, offset = 0;
            if (sharp[i] && _manualNumber != 0) { width = 0; offset = -w / 2; }
            else if (_manualNumber == 0 && !nextSharp && !sharp[i]) width *= 2;

            width = Cfg.Int(group, k + "Width", Cfg.Int(group, "Width_" + baseName, width, 0, 500), 0, 500);
            offset = Cfg.Int(group, k + "Offset", Cfg.Int(group, "Offset_" + baseName, offset, -500, 500), -500, 500);
            int yOffset = Cfg.Int(group, k + "YOffset", Cfg.Int(group, "YOffset_" + baseName, 0, -500, 500), -500, 500);

            var rect = new PixelRect(x + offset, yOffset, w, h);
            int mx = Cfg.Int(group, k + "MouseRectLeft", 0, 0, w - 1);
            int my = Cfg.Int(group, k + "MouseRectTop", 0, 0, h - 1);
            int mw = Cfg.Int(group, k + "MouseRectWidth", w - mx, 1, w - mx);
            int mh = Cfg.Int(group, k + "MouseRectHeight", h - my, 1, h - my);
            var mouse = new PixelRect(rect.X + mx, rect.Y + my, mw, mh);

            top = Math.Min(top, rect.Y);
            left = Math.Min(left, rect.X);
            bottom = Math.Max(bottom, rect.Bottom);
            right = Math.Max(right, rect.Right);
            _keys.Add((midi[i], sharp[i], rect, mouse, on, maskOn, off, maskOff));
            x += width;
        }

        _leftX = Cfg.Int(group, "PositionX", -1, 0, M.ScreenWidth);
        _topY = Cfg.Int(group, "PositionY", -1, 0, M.ScreenHeight);
        _bounds = new PixelRect(left, top, right - left + 1, bottom - top + 1);
    }

    public int KeyCount => _keys.Count;
    public bool IsSharp(int key) => _keys[key].Sharp;

    public override void Layout()
    {
        var mri = L.GetManualRenderInfo(_manualNumber);
        if (_leftX == -1) _leftX = mri.X + 1;
        if (_topY == -1) _topY = mri.KeysY;
        _bounds = _bounds.Offset(_leftX, _topY);
        for (int i = 0; i < _keys.Count; i++)
        {
            var key = _keys[i];
            _keys[i] = key with { Rect = key.Rect.Offset(_leftX, _topY), Mouse = key.Mouse.Offset(_leftX, _topY) };
        }
    }

    public override IEnumerable<GoSceneItem> Items()
    {
        var keys = _keys.Select(k => new GoKey(k.Midi, k.Sharp, k.Rect, k.Mouse, k.On, k.MaskOn, k.Off, k.MaskOff)).ToList();
        yield return new GoManualItem(_bounds, _odfManual, keys) { OriginX = _leftX, OriginY = _topY };
    }
}
