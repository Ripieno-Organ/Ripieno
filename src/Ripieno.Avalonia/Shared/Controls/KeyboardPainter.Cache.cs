using Ripieno.Player.Themes;

namespace Ripieno.Player.Controls;

/// <summary>
/// Every key, pedal and keyboard frame is drawn once per look and then replayed. While keys move the view
/// draws at every frame: drawing them afresh made close to a megabyte of brushes and geometry each time,
/// so the garbage collector kept stopping every thread, the audio ones too.
/// </summary>
public sealed partial class KeyboardPainter
{
    /// <summary>A key travels through this many drawn positions between up and down: more than the frames its movement lasts.</summary>
    private const int Levels = 16;

    /// <summary>What a cached piece looks like: the keyboard it belongs to, which piece, and how far it is pressed.</summary>
    private readonly record struct Look(byte Part, Rect Area, double Unit, double Extra, int Note, int Level, string? Label);

    private const byte FramePart = 0, ShadowPart = 1, KeyPart = 2, SharpPart = 3, LabelPart = 4;

    private readonly Dictionary<Look, DrawingGroup> _looks = new();
    private double _looksDip;
    private KeyboardTheme? _looksTheme;
    private object? _looksPedals;   // the pedalboard theme the looks were drawn for

    /// <summary>How far down, rounded to one of the drawn positions (0 = up, <see cref="Levels"/> = down).</summary>
    private static int Level(double depth) => (int)Math.Round(depth * Levels);

    /// <summary>Replays the piece, drawing it first if this look has not been drawn yet.</summary>
    private void Piece(DrawingContext dc, in Look look, Action<DrawingContext> draw)
    {
        if (!ReferenceEquals(_looksTheme, _theme) || !ReferenceEquals(_looksPedals, _pedals) || _looksDip != Dip || _looks.Count > 20000)
        {
            // Another theme, another screen, or many window sizes: start again
            _looks.Clear();
            _looksTheme = _theme;
            _looksPedals = _pedals;
            _looksDip = Dip;
        }
        if (!_looks.TryGetValue(look, out var drawing))
        {
            drawing = new DrawingGroup();
            using (var c = drawing.Open()) draw(c);
            Paint.Freeze(drawing);
            _looks[look] = drawing;
        }
        Paint.Replay(dc, drawing);
    }
}
