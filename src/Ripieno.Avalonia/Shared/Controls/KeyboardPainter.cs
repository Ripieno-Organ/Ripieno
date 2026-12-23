using System.Windows;
using Ripieno.Player.Engine.Model;
using Ripieno.Player.Themes;

namespace Ripieno.Player.Controls;

/// <summary>
/// Draws keyboards and the pedalboard seen from above, copied from the user's pictures: the keyboard models in
/// <c>KeyboardPainter.Photo.cs</c>, the pedalboards in <c>KeyboardPainter.Pedals.cs</c>. Remembers the shape of every key for the mouse.
/// </summary>
public sealed partial class KeyboardPainter
{
    public readonly record struct KeyHit(Rect Area, ManualControl Manual, int Note, bool Sharp)
    {
        public Geometry Shape => new RectangleGeometry(Area);

        public bool Contains(Point p) => Area.Contains(p);
    }

    private readonly List<KeyHit> _keys = new();
    private KeyboardTheme _theme;

    public KeyboardPainter(KeyboardTheme theme) => _theme = theme;

    public KeyboardTheme Theme { get => _theme; set => _theme = value; }

    /// <summary>Pixels per DIP of the control drawing, for crisp text.</summary>
    public double Dip { get; set; } = 1;

    private readonly Dictionary<(ManualControl, int), double> _depth = new();
    private bool _moving;

    /// <summary>Starts a drawing pass: forgets the key shapes.</summary>
    public void Clear()
    {
        _keys.Clear();
        _moving = false;
    }

    /// <summary>Some key is half way up after this drawing pass: the owner draws again at once, so it ends its way.</summary>
    public bool Moving => _moving;

    /// <summary>The keys drawn last, with their shapes (for exporting them as pictures).</summary>
    internal IReadOnlyList<KeyHit> Keys => _keys;

    /// <summary>The key under the mouse: sharps sit on top of the naturals.</summary>
    public (ManualControl Manual, int Note)? KeyAt(Point p)
    {
        foreach (var k in _keys) if (k.Sharp && k.Contains(p)) return (k.Manual, k.Note);
        foreach (var k in _keys) if (!k.Sharp && k.Contains(p)) return (k.Manual, k.Note);
        return null;
    }

    private Color C(string hex) => Paint.ParseColor(hex, Colors.Gray);

    private static bool IsSharp(int note) => (note % 12) is 1 or 3 or 6 or 8 or 10;

    private static bool IsDown(ManualControl manual, int note) =>
        manual.IsKeyDown(note - manual.FirstAccessibleMidiNote + manual.FirstAccessibleLogicalKey - 1);

    /// <summary>
    /// How far the key is pressed, 0 (up) to 1 (down). A real key follows the finger at once: it
    /// is down on the very pass that sees it pressed, and on release shows one pass half way up
    /// before it is up (the user found any longer movement late against the sound).
    /// </summary>
    private double Depth(ManualControl manual, int note)
    {
        var id = (manual, note);
        _depth.TryGetValue(id, out double now);
        if (IsDown(manual, note)) now = 1;
        else if (now == 1) { now = 0.5; _moving = true; }
        else now = 0;
        if (now == 0) _depth.Remove(id); else _depth[id] = now;
        return now;
    }

    // ------------------------------------------------------------------ manuals

    /// <summary>A keyboard seen from above, in the model of the theme.</summary>
    /// <param name="keys">The keyboard: name board on top, keys below.</param>
    /// <param name="unit">Width of a natural key.</param>
    /// <param name="cheekBottom">Where the cheeks end (the bottom of the key slip).</param>
    /// <param name="top">In perspective: the top manual of the stack (the others start at their keys, see <see cref="PerspectiveStack"/>).</param>
    public void DrawManual(DrawingContext dc, ManualControl manual, Rect keys, double unit, double cheekBottom, string label, bool top = true)
    {
        if (_theme.Model == KeyModel.Perspective && DrawManualPerspective(dc, manual, keys, unit, label, top)) return;
        if (SpecialSet.Owning(_theme.Sprites) is { } set) DrawManualSprites(dc, set, manual, keys, unit, label);
        else DrawManualPhoto(dc, manual, keys, unit, cheekBottom, label);
    }

    // ------------------------------------------------------------------ helpers

    internal static Brush Gradient(Color from, Color to, bool horizontal = false)
        => Paint.Linear(from, to, horizontal ? 0 : 90);

    /// <summary>Darker (k &lt; 1) or lighter (k &gt; 1) in the same hue.</summary>
    internal static Color Shade(Color c, double k) =>
        Color.FromRgb((byte)Math.Clamp(c.R * k, 0, 255), (byte)Math.Clamp(c.G * k, 0, 255), (byte)Math.Clamp(c.B * k, 0, 255));

    /// <summary>Towards white by <paramref name="amount"/>: the lit top of a dark key.</summary>
    internal static Color Lift(Color c, double amount) => Mix(c, Colors.White, amount);

    internal static double Luminance(Color c) => (0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B) / 255;

    internal static Color Mix(Color a, Color b, double t) =>
        Color.FromRgb((byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));

    /// <summary>
    /// A name centred in <paramref name="area"/>; left out below 5 pixels of the screen, too small to read. Pixels, not
    /// units (<see cref="Dip"/>): the Avalonia pages are scaled as a whole, and a name 4 units tall on a page shown 1.5
    /// times bigger is as readable as in the WPF window of the same size (19 Nov 2026: the names of the keyboards never
    /// showed in the Avalonia console).
    /// </summary>
    internal void DrawCentred(DrawingContext dc, string text, Rect area, double size, Color colour)
    {
        if (string.IsNullOrEmpty(text) || size * Dip < 5) return;
        var ft = Paint.Line(text, _theme.Font, size, colour, Dip, area.Width);
        dc.DrawText(ft, new Point(area.X, area.Y + (area.Height - ft.Height) / 2));
    }
}
