using System.Globalization;
using System.IO;
using Ripieno.Player.Services;
using Ripieno.Core.Models.Go;
using Ripieno.Core.Parsing.Go;
using Ripieno.Player.Engine.Layout;
using Ripieno.Player.Engine.Model;

namespace Ripieno.Player.Controls;

/// <summary>
/// The main panel of an organ that leaves its console to GrandOrgue (the demo organ, most
/// hand-written ODFs): laid out by <see cref="GoPanelLayout"/> exactly as GrandOrgue does, drawn
/// on GrandOrgue's own wood, drawstop, piston, enclosure and key bitmaps, scaled uniformly to
/// the space it gets, and played with the mouse like <see cref="PanelCanvas"/>.
/// The parent redraws it (InvalidateVisual) when the organ changes from MIDI, as for the other views.
/// <para>
/// ONE source for both programs (18 Nov 2026): this part and GoPanelView.Layers/Input/Prepared are linked into the
/// Avalonia program too; the view (base class, sizing, drawing pass, mouse) is GoPanelView.Wpf.cs here and
/// Controls/GoPanelView.Avalonia.cs there. The pictures come from <see cref="GoImageSource"/>, which each program has.
/// </para>
/// </summary>
public sealed partial class GoPanelView
{
    private static readonly Brush Surround = Paint.Solid(Color.FromRgb(0x1A, 0x14, 0x10));

    private readonly OrganSession _session;
    private readonly GoImageSource _images;
    private readonly GoPanelScene? _scene;
    private readonly List<Layer> _layers = new();
    private readonly Dictionary<string, Brush> _textBrushes = new(StringComparer.OrdinalIgnoreCase);
    private double _layersDpi;
    private int _layersFit;   // the scale the pictures were fitted to, in 32nds: a new one builds the layers again
    private double _scale = 1, _offsetX, _offsetY;
    // the size the scale was worked out for: a draw at another size (the console opened huge, half of it on screen, until the
    // next resize, 19 Nov 2026) scales again first
    private Size _scaledFor;

    private readonly bool _detached;

    /// <summary>The organ the view plays: none when it draws an organ that is not loaded (the picture of a library card).</summary>
    private OrganController? Organ => _detached ? null : _session.Organ;

    /// <param name="panelIndex">0 = the main panel, 1.. the extra [PanelNNN] panels of the ODF (see <see cref="PanelTitles"/>).</param>
    /// <param name="organPath">
    /// A .organ that is not the loaded one: drawn at rest (stops off, keys up), never tied to the organ that is playing.
    /// </param>
    public GoPanelView(OrganSession session, int panelIndex = 0, string? organPath = null)
    {
        _session = session;
        _detached = organPath != null;
        string? path = organPath ?? session.Loaded?.OrganPath;
        if (!_detached && PreparedFor(path) is { } prepared)
        {
            // read, laid out and decoded on a worker while the loading page was shown (GoPanelView.Prepared)
            _images = prepared.Images;
            _scene = panelIndex >= 0 && panelIndex < prepared.Scenes.Count ? prepared.Scenes[panelIndex] : null;
        }
        else
        {
            _images = GoImageSource.For(path);
            _scene = BuildScene(path, _images, panelIndex);
        }
        // A panel that shows nothing (every element Displayed=N, as a composition's) is no console of its own: the
        // themed console takes over at once, on the standard look (30 Nov 2026, user: «ripiega subito su quelli»)
        if (_scene is { Items.Count: 0 }) _scene = null;
        SetUpView();
    }

    /// <summary>What the view of each program sets on itself when made (focus, smoothing of the pictures).</summary>
    partial void SetUpView();

    /// <summary>Pictures in a still drawing scaled smoothly (WPF needs it said on the drawing).</summary>
    partial void Smooth(DrawingGroup run);

    /// <summary>
    /// True when the organ needs GrandOrgue's built-in console: its main panel has no positions
    /// for its elements (or no elements), so the pre-drawn <see cref="PanelCanvas"/> cannot show it.
    /// </summary>
    public static bool CanDraw(OrganController organ) => GoBuiltInConsole.IsNeeded(organ.Odf);

    /// <summary>The laid out panel, null when the .organ could not be read or has no such panel.</summary>
    public GoPanelScene? Scene => _scene;

    /// <summary>
    /// The organ has a console of its own to show here: the one owner of that rule for the console page and the library's
    /// cards. A bare main board is none, unless the stops stand on other panels of the organ.
    /// </summary>
    /// <param name="organPath">The .organ this view was made for.</param>
    public bool HasConsole(string? organPath) => _scene is { } scene && (scene.ShowsConsole || PanelTitles(organPath).Count > 1);

    /// <summary>The panel's title (the church name for the main panel, the Name of an extra panel); empty when there is no scene.</summary>
    public string Title => _scene?.Name ?? "";

    /// <summary>Main panel first, then the ODF's extra panels ("Noises"...): one tab each when the organ uses the GO console.</summary>
    public static IReadOnlyList<string> PanelTitles(string? organPath)
    {
        if (organPath == null || !File.Exists(organPath)) return [];
        try
        {
            return GoPanelLayout.PanelNames(OdfReader.ParseSections(organPath));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException
                                       or ArgumentException or IndexOutOfRangeException or InvalidOperationException)
        {
            Services.AudioLoadLog.AppendError("pannelli dell'ODF non letti", ex);
            return [];
        }
    }

    public static IReadOnlyList<string> PanelTitles(OrganSession session) =>
        PreparedFor(session.Loaded?.OrganPath)?.Titles ?? PanelTitles(session.Loaded?.OrganPath);

    /// <summary>How many panels the ODF has, the main one included (0 when the .organ cannot be read).</summary>
    public static int PanelCount(OrganSession session) => PanelTitles(session).Count;

    /// <summary>The organ's main panel as GrandOrgue lays it out (null when it cannot be read): where its stops are.</summary>
    public static GoPanelScene? MainScene(string? path)
    {
        if (PreparedFor(path) is { } prepared) return prepared.Scenes.Count > 0 ? prepared.Scenes[0] : null;
        return BuildScene(path, GoImageSource.For(path), 0);
    }

    /// <summary>
    /// The panel that really holds the stops: the main one, unless another places more of them (Cracow: the main
    /// panel is a photo of the keyboards, the 48 tablets are on a second panel).
    /// </summary>
    public static GoPanelScene? StopScene(string? path, OrganController organ)
    {
        if (PreparedFor(path) is { } prepared) return OriginalStopOrder.BestScene(organ, prepared.Scenes.ToList());
        var images = GoImageSource.For(path);
        var scenes = new List<GoPanelScene>();
        for (int i = 0; BuildScene(path, images, i) is { } scene; i++) scenes.Add(scene);
        return OriginalStopOrder.BestScene(organ, scenes);
    }

    private static GoPanelScene? BuildScene(string? path, GoImageSource images, int panelIndex)
    {
        if (path == null || !File.Exists(path) || panelIndex < 0) return null;
        try
        {
            var scenes = GoPanelLayout.Build(OdfReader.ParseSections(path), images.OdfSize);
            return panelIndex < scenes.Count ? scenes[panelIndex] : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException
                                       or ArgumentException or IndexOutOfRangeException or InvalidOperationException)
        {
            Services.AudioLoadLog.AppendError("pannello dell'ODF non costruito", ex);
            return null; // an odd ODF leaves this view empty, the other views still play the organ
        }
    }

    // ------------------------------------------------------------------ size

    /// <summary>The panel scaled whole into <paramref name="size"/> and centred (whole pixels, so the wood shows no seam).</summary>
    private void Rescale(Size size)
    {
        if (_scene == null || _scene.Width <= 0 || _scene.Height <= 0) return;
        _scaledFor = size;
        _scale = Math.Max(0.01, Math.Min(size.Width / _scene.Width, size.Height / _scene.Height));
        _offsetX = Math.Round((size.Width - _scene.Width * _scale) / 2);
        _offsetY = Math.Round((size.Height - _scene.Height * _scale) / 2);
    }

    /// <summary>A point of the view in panel pixels.</summary>
    private Point ToPanel(Point p) => new((p.X - _offsetX) / _scale, (p.Y - _offsetY) / _scale);

    // ------------------------------------------------------------------ drawing

    /// <summary>What a drawing pass draws: the whole panel, all of it but its keyboards, or one keyboard.</summary>
    private enum PanelPart { Whole, AllButKeys, Keys }

    /// <summary>How many keyboards the panel shows (the layers a view can give to them).</summary>
    private int KeyboardCount => _scene?.Items.Count(i => i is GoManualItem) ?? 0;

    /// <summary>
    /// The panel into a view of <paramref name="size"/>: the surround, then the layers in GrandOrgue's order. The WPF view
    /// draws it whole; the Avalonia one in layers (every keyboard apart, so a key redraws only the keyboards).
    /// </summary>
    /// <param name="keyboard">With <see cref="PanelPart.Keys"/>: which keyboard, in the panel's order.</param>
    private void DrawPanel(DrawingContext dc, Size size, double dpi, PanelPart part = PanelPart.Whole, int keyboard = -1)
    {
        if (part != PanelPart.Keys) dc.DrawRectangle(Surround, null, new Rect(size));
        if (_scene == null) return;
        if (part == PanelPart.Whole && size != _scaledFor && size.Width > 0 && size.Height > 0) Rescale(size);
        if (dpi != _layersDpi || FitStep(dpi) != _layersFit) BuildLayers(dpi);
        var toScreen = Paint.Transform(dc, _scale, _scale, _offsetX, _offsetY);
        var inside = Paint.Clip(dc, new Rect(0, 0, _scene.Width, _scene.Height));
        int k = -1;
        foreach (var layer in _layers)
        {
            bool keys = layer is ManualLayer;
            if (keys) k++;
            if (part == PanelPart.Whole || (part == PanelPart.AllButKeys && !keys) || (part == PanelPart.Keys && keys && k == keyboard))
                layer.Draw(dc, this);
        }
        Paint.Unclip(dc, inside);
        Paint.Unclip(dc, toScreen);
    }

    /// <summary>
    /// Resolves every item once: bitmaps, captions and the organ objects they drive. Runs of
    /// static items become one frozen drawing, so a redraw only paints bitmaps.
    /// </summary>
    private void BuildLayers(double pixelsPerDip)
    {
        _layers.Clear();
        _layersDpi = pixelsPerDip;
        _layersFit = FitStep(pixelsPerDip);
        var organ = Organ;
        DrawingGroup? run = null;
        DrawingContext? runDc = null;

        void CloseRun()
        {
            if (run == null) return;
            ((IDisposable)runDc!).Dispose();
            Smooth(run);
            Paint.Freeze(run);
            _layers.Add(new StaticLayer(run));
            run = null;
            runDc = null;
        }

        foreach (var item in _scene!.Items)
        {
            if (item is GoWoodItem or GoImageItem || (item is GoLabelItem sl && !IsDisplay(sl)))
            {
                if (run == null)
                {
                    run = new DrawingGroup();
                    runDc = run.Open();
                }
                DrawStatic(runDc!, item, pixelsPerDip);
                continue;
            }
            CloseRun();
            switch (item)
            {
                case GoButtonItem b:
                    _layers.Add(new ButtonLayer(b, MakeTile(b.ImageOn, b.MaskOn, b.Rect, b.TileOffsetX, b.TileOffsetY),
                        MakeTile(b.ImageOff, b.MaskOff, b.Rect, b.TileOffsetX, b.TileOffsetY),
                        MakeCaption(b.Text, pixelsPerDip, Under(b.ImageOff, b.MaskOff, b.Rect, b.TileOffsetX, b.TileOffsetY)), organ == null ? null : FindDrawstop(organ, b.Control),
                        b.Control.SetterName != null && b.Text != null && organ != null
                        && SetterButtons.LiveCaption(organ, b.Control.SetterName) != null
                            ? s => MakeCaption(b.Text with { Text = s }, pixelsPerDip, Under(b.ImageOff, b.MaskOff, b.Rect, b.TileOffsetX, b.TileOffsetY)) : null));
                    break;
                case GoLabelItem { Text: { } t, SetterName: { } setter } l when IsDisplay(l):
                    _layers.Add(new DisplayLayer(MakeTile(l.Image, l.Mask, l.Rect, l.TileOffsetX, l.TileOffsetY), setter,
                        s => MakeCaption(t with { Text = s }, pixelsPerDip, Under(l.Image, l.Mask, l.Rect, l.TileOffsetX, l.TileOffsetY))));
                    break;
                case GoLabelItem l: // a display without a caption: only its plate
                    _layers.Add(new DisplayLayer(MakeTile(l.Image, l.Mask, l.Rect, l.TileOffsetX, l.TileOffsetY), l.SetterName!, _ => null));
                    break;
                case GoManualItem m:
                    _layers.Add(new ManualLayer(m, organ?.ManualByOdfNumber(m.OdfManual),
                        m.Keys.Select(k => _images.Load(k.ImageOn, k.MaskOn)).ToArray(),
                        m.Keys.Select(k => _images.Load(k.ImageOff, k.MaskOff)).ToArray(),
                        m.Keys.Select(k => ToRect(k.Rect)).ToArray()));
                    break;
                case GoEnclosureItem e:
                    _layers.Add(new EnclosureLayer(e,
                        e.Bitmaps.Select((bmp, i) => MakeTile(bmp, e.Masks[i], e.Rect, e.TileOffsetX, e.TileOffsetY)).ToArray(),
                        MakeCaption(e.Text, pixelsPerDip, Under(e.Bitmaps.Count > 0 ? e.Bitmaps[^1] : null, e.Masks.Count > 0 ? e.Masks[^1] : null, e.Rect, e.TileOffsetX, e.TileOffsetY))));
                    break;
            }
        }
        CloseRun();
    }

    /// <summary>A label that is one of GO's setter displays: its text is a live value.</summary>
    private static bool IsDisplay(GoLabelItem l) => l.SetterName != null && SetterButtons.IsDisplay(l.SetterName);

    private void DrawStatic(DrawingContext dc, GoSceneItem item, double pixelsPerDip)
    {
        switch (item)
        {
            case GoWoodItem w:
                MakeTile(w.Image, null, w.Rect, 0, 0).Draw(dc);
                break;
            case GoImageItem i:
                MakeTile(i.Image, i.Mask, i.Rect, i.TileOffsetX, i.TileOffsetY).Draw(dc);
                break;
            case GoLabelItem l:
                if (l.Image != null) MakeTile(l.Image, l.Mask, l.Rect, l.TileOffsetX, l.TileOffsetY).Draw(dc);
                MakeCaption(l.Text, pixelsPerDip, Under(l.Image, l.Mask, l.Rect, l.TileOffsetX, l.TileOffsetY))?.Draw(dc);
                break;
        }
    }

    /// <summary>GOBitmap::BuildTileBitmap: the bitmap repeated over the rectangle from the tile offset, never stretched.</summary>
    private int FitStep(double dpi) => (int)Math.Round(_scale * dpi * 32);

    private Tile MakeTile(string? image, string? mask, PixelRect rect, int tileX, int tileY)
    {
        var bmp = _images.Load(image, mask);
        var r = ToRect(rect);
        if (bmp == null || !rect.IsValid) return new Tile(null, null, r);
        var (w, h) = Paint.Pixels(bmp);
        if (w == rect.Width && h == rect.Height && tileX == 0 && tileY == 0)
            return new Tile(_images.Fitted(bmp, _scale * _layersDpi), null, r);
        // Filled over a viewport of the pixel size: a 72 dpi PNG must not tile at its "inch" size
        return new Tile(null, Paint.TiledFrom(bmp, new Rect(rect.X - tileX, rect.Y - tileY, w, h), r), r);
    }

    /// <summary>GODC::DrawText: wrapped at the break width, every line centred, the block centred (or at the top).</summary>
    /// <param name="under">The picture the caption is drawn on: its ink is made to read on it (<see cref="InkOf"/>).</param>
    private Caption? MakeCaption(GoText? text, double pixelsPerDip, Backdrop? under = null)
    {
        if (text == null || string.IsNullOrWhiteSpace(text.Text)) return null;
        string font = text.FontName ?? Paint.UiFont;
        double fullEm = GoTextWrap.LineHeight(text.FontPoints) / Math.Max(0.5, Paint.LineSpacing(font));
        var brush = under is { } b && InkOf(text, _images.Load(b.Image, b.Mask), b.Rect, b.TileX, b.TileY) is { Changed: true } ink
            ? TextBrush("#" + ink.Colour.R.ToString("X2") + ink.Colour.G.ToString("X2") + ink.Colour.B.ToString("X2"))
            : TextBrush(text.Colour);

        // GrandOrgue measures with GDI, hinted at a whole pixel size: narrower than ideal text,
        // so "Clairon 4'" stays on one line there. Measuring the same way breaks on the same words.
        // A caption that still does not fit its button (a long word on a round knob, too many lines)
        // is set smaller, only that one: the ones that fit keep GrandOrgue's size.
        FormattedText ft;
        double em = fullEm;
        while (true)
        {
            double size = em;
            double gdiEm = Math.Max(1, Math.Floor(size));
            ft = Paint.Text(GoTextWrap.Wrap(text.Text, text.BreakWidth, s => Paint.DisplayWidth(s, font, gdiEm)), font, size, brush, pixelsPerDip);
            bool fits = Math.Ceiling(ft.Width) <= text.Rect.Width + 2 && ft.Height <= text.Rect.Height + 2;
            if (fits || em <= Math.Max(6, fullEm * 0.5) || text.Rect.Width < 8 || text.Rect.Height < 8) break;
            em *= 0.93;
        }
        // As wide as the longest line at least, or the text would be broken into lines again
        double width = Math.Max(text.Rect.Width, Math.Ceiling(ft.Width) + 2);
        ft.MaxTextWidth = width;
        ft.TextAlignment = TextAlignment.Center;
        double y = text.AlignTop ? text.Rect.Y : text.Rect.Y + (text.Rect.Height - ft.Height) / 2;
        return new Caption(ft, new Point(text.Rect.X + (text.Rect.Width - width) / 2, y));
    }

    /// <summary>The picture under a caption, as the item lays it.</summary>
    private readonly record struct Backdrop(string? Image, string? Mask, PixelRect Rect, int TileX, int TileY);

    private static Backdrop Under(string? image, string? mask, PixelRect rect, int tileX, int tileY) => new(image, mask, rect, tileX, tileY);

    private Brush TextBrush(string colour)
    {
        if (_textBrushes.TryGetValue(colour, out var brush)) return brush;
        var rgb = GoColours.ResolveAsGrandOrgue(colour) ?? new GoRgb(0, 0, 0);
        return _textBrushes[colour] = Paint.Solid(Color.FromRgb(rgb.R, rgb.G, rgb.B));
    }

    private static Rect ToRect(PixelRect r) => new(r.X, r.Y, Math.Max(0, r.Width), Math.Max(0, r.Height));

    // ------------------------------------------------------------------ the organ behind the buttons

    private static Drawstop? FindDrawstop(OrganController organ, GoControlRef c) => OriginalStopOrder.Resolve(organ, c);

    /// <summary>Whether a button that is not a drawstop stays lit: Set/Full/bank buttons, the last general or divisional recalled. Null: it only lights while held.</summary>
    private bool? Lit(GoControlRef c) => Organ is { } organ ? SetterButtons.Lit(organ, c) : null;

    /// <summary>The live caption of a setter button ("Current" shows the sequencer position); null for the fixed ones.</summary>
    private string? LiveText(GoControlRef c) =>
        c.SetterName != null && Organ is { } organ ? SetterButtons.LiveCaption(organ, c.SetterName) : null;
}
