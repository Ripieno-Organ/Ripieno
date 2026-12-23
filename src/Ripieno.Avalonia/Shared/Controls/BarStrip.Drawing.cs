using System.Globalization;
using Ripieno.Player.Engine.Liturgy;
using Ripieno.Player.Engine.Midi;

namespace Ripieno.Player.Controls;

/// <summary>
/// Every bar of a hymn as a tile, all on one screen (no scrolling): the bar number, its notes in miniature, the first
/// words sung in it, and the colour of the canto section it belongs to, beat by beat (a refrain that starts on the
/// upbeat colours only the last beat of the bar before). Touching a tile raises <see cref="BarTapped"/>; the bars
/// chosen are outlined, the bar playing is lit. Drawn only when something changes, never per frame.
/// This file is the strip's state and drawing, ONE source for both programs: BarStrip.cs is the WPF element around it,
/// src/Ripieno.Avalonia/Controls/BarStrip.Avalonia.cs the Avalonia one.
/// </summary>
public sealed partial class BarStrip
{
    public static readonly Color[] KindColours =
    [
        Color.FromRgb(0xC0, 0x5A, 0xA8),   // Introduzione: magenta (6 Nov 2026: blue is now the selection)
        Color.FromRgb(0xC8, 0x9A, 0x3C),   // Strofa: brass
        Color.FromRgb(0x5E, 0xA8, 0x5C),   // Ritornello: green
        Color.FromRgb(0x9C, 0x78, 0xC8),   // Interludio: violet
        Color.FromRgb(0xC8, 0x5E, 0x5E),   // Coda: red
    ];

    private readonly Brush[] _fills, _notes;
    private readonly Brush _empty = Paint.Solid(Color.FromRgb(0x2A, 0x26, 0x22));
    private readonly Brush _emptyNotes = Paint.Solid(Color.FromRgb(0x6A, 0x62, 0x58));
    private readonly Brush _ink = Paint.Solid(Color.FromRgb(0xF4, 0xEC, 0xDB));
    private readonly Brush _dimInk = Paint.Solid(Color.FromArgb(190, 0xF4, 0xEC, 0xDB));
    private readonly Pen _selected = Paint.Stroke(Color.FromRgb(0x5A, 0xB0, 0xFF), 3);   // azure, like the score
    private readonly Pen _playing = Paint.Stroke(Color.FromRgb(0xFF, 0xFF, 0xFF), 2);
    private readonly Pen _gap = Paint.Stroke(Color.FromRgb(0x16, 0x14, 0x12), 1);
    private readonly Pen _doubt = Paint.Stroke(Color.FromRgb(0xE8, 0x5D, 0x4A), 2.5);
    private readonly Brush _doubtInk = Paint.Solid(Color.FromRgb(0xFF, 0x8A, 0x76));

    /// <summary>Bars (1-based) a scan reading left in doubt: drawn with a red frame and a «?» to be checked against the page.</summary>
    public IReadOnlySet<int> Doubtful { get; set; } = new HashSet<int>();

    private MidiSong? _song;
    private BarMap? _bars;
    private Canto? _canto;
    private List<(int Pitch, double From, double To)>[] _barNotes = [];
    private string[] _barWords = [];
    private int _low, _high;
    private int _columns = 1;
    private double _tileW, _tileH;

    public BarStrip()
    {
        _fills = KindColours.Select(c => (Brush)Paint.Solid(Color.FromArgb(150, c.R, c.G, c.B))).ToArray();
        _notes = KindColours.Select(c => (Brush)Paint.Solid(Color.FromRgb((byte)Math.Min(255, c.R + 70), (byte)Math.Min(255, c.G + 70), (byte)Math.Min(255, c.B + 70)))).ToArray();
        Attach();
    }

    /// <summary>A bar (1-based) was touched.</summary>
    public event Action<int>? BarTapped;

    /// <summary>The bars chosen, inclusive, 0 = none.</summary>
    public (int From, int To) Selection { get; private set; }

    /// <summary>The bar playing (1-based), 0 = none.</summary>
    public int PlayingBar { get; private set; }

    public void Show(MidiSong song, BarMap bars, Canto canto)
    {
        _song = song;
        _bars = bars;
        _canto = canto;
        _barNotes = new List<(int, double, double)>[bars.Count];
        _barWords = new string[bars.Count];
        for (int i = 0; i < bars.Count; i++) _barNotes[i] = new();
        var open = new Dictionary<(int, int, int), long>();
        var words = new System.Text.StringBuilder[bars.Count];
        _low = 127;
        _high = 0;
        long lastLyricTick = -1;
        foreach (var e in song.Events)
        {
            // The first stanza's words only: one syllable per point (a second verse stacked on the same note is skipped)
            if (e.Kind == MidiSongEventKind.Lyric && e.Text != null && e.Data1 <= 1)
            {
                if (e.Tick == lastLyricTick) continue;
                lastLyricTick = e.Tick;
                int b = bars.At(e.Tick).Bar - 1;
                var sb = words[b] ??= new System.Text.StringBuilder();
                if (sb.Length >= 40) continue;
                // Both conventions: "Lo-" + "da" (dash goes on) and " Lo" + "da" (a space starts a word)
                string syllable = e.Text.Replace("_", "");
                if (syllable.StartsWith(' ') && sb.Length > 0 && sb[^1] != ' ') sb.Append(' ');
                syllable = syllable.Trim();
                if (syllable.EndsWith('-')) sb.Append(syllable.TrimEnd('-'));
                else sb.Append(syllable).Append(' ');
                continue;
            }
            if (e.Kind is not (MidiSongEventKind.NoteOn or MidiSongEventKind.NoteOff)) continue;
            var key = (e.Track, e.Channel, e.Data1);
            if (open.Remove(key, out long on)) AddNote(e.Data1, on, e.Tick);
            if (e.Kind == MidiSongEventKind.NoteOn) open[key] = e.Tick;
        }
        for (int i = 0; i < bars.Count; i++) _barWords[i] = words[i]?.ToString().Trim() ?? "";
        if (_low > _high) { _low = 60; _high = 72; }
        Redraw();

        void AddNote(int pitch, long from, long to)
        {
            _low = Math.Min(_low, pitch);
            _high = Math.Max(_high, pitch);
            int first = bars.At(from).Bar, last = bars.At(Math.Max(from, to - 1)).Bar;
            for (int b = first; b <= last; b++)
            {
                long start = bars.TickAt(b), end = bars.TickAt(b + 1);
                double length = Math.Max(1, end - start);
                _barNotes[b - 1].Add((pitch, Math.Max(0, (from - start) / length), Math.Min(1, (to - start) / length)));
            }
        }
    }

    /// <summary>The canto changed (sections marked): only the colours are drawn again.</summary>
    public void Refresh() => Redraw();

    public void Select(int from, int to)
    {
        Selection = (Math.Min(from, to), Math.Max(from, to));
        Redraw();
    }

    public void SetPlaying(int bar)
    {
        if (bar == PlayingBar) return;
        PlayingBar = bar;
        Redraw();
    }

    /// <summary>Every tile, in a <paramref name="w"/> x <paramref name="h"/> area.</summary>
    private void Render(DrawingContext dc, double w, double h, double dip)
    {
        var bars = _bars;
        if (bars == null || _canto == null || w < 40 || h < 30 || bars.Count == 0) return;
        Layout(bars.Count, w, h);
        double numberSize = Math.Clamp(_tileH * 0.2, 10, 16), wordSize = Math.Clamp(_tileH * 0.15, 9, 13);
        for (int b = 1; b <= bars.Count; b++)
        {
            var tile = Tile(b);
            var inner = new Rect(tile.X + 2, tile.Y + 2, tile.Width - 4, tile.Height - 4);
            // The section colour beat by beat
            long start = bars.TickAt(b), end = bars.TickAt(b + 1);
            long beat = bars.BeatLength(start);
            int beats = (int)Math.Max(1, Math.Round((end - start) / (double)beat));
            CantoSectionKind? main = null;
            for (int k = 0; k < beats; k++)
            {
                var s = CantoEdit.SectionAt(_canto, bars, start + k * beat);
                main ??= s?.Kind;
                var fill = s == null ? _empty : _fills[(int)s.Kind];
                dc.DrawRectangle(fill, null, new Rect(inner.X + inner.Width * k / beats, inner.Y, inner.Width / beats + 0.5, inner.Height));
            }
            // Notes in miniature, in the middle band
            var noteBrush = main is { } kind ? _notes[(int)kind] : _emptyNotes;
            double top = inner.Y + numberSize + 4, bottom = inner.Bottom - wordSize - 6;
            double band = Math.Max(6, bottom - top), row = band / Math.Max(1, _high - _low + 1);
            foreach (var (pitch, from, to) in _barNotes[b - 1])
            {
                double y = bottom - (pitch - _low + 1) * row;
                dc.DrawRectangle(noteBrush, null, new Rect(inner.X + 4 + from * (inner.Width - 8), y, Math.Max(2, (to - from) * (inner.Width - 8) - 1), Math.Max(1.5, row * 0.8)));
            }
            dc.DrawText(Text(b.ToString(CultureInfo.InvariantCulture), numberSize, _ink, dip, 600, inner.Width), new Point(inner.X + 5, inner.Y + 2));
            if (_barWords[b - 1].Length > 0)
                dc.DrawText(Text(_barWords[b - 1], wordSize, _dimInk, dip, 400, inner.Width - 8), new Point(inner.X + 4, inner.Bottom - wordSize - 5));
            if (b >= Selection.From && b <= Selection.To && Selection.From > 0) dc.DrawRectangle(null, _selected, new Rect(inner.X + 1.5, inner.Y + 1.5, inner.Width - 3, inner.Height - 3));
            if (b == PlayingBar) dc.DrawRectangle(null, _playing, new Rect(inner.X + 5, inner.Y + 5, inner.Width - 10, inner.Height - 10));
            if (Doubtful.Contains(b))
            {
                dc.DrawRectangle(null, _doubt, new Rect(inner.X + 1.5, inner.Y + 1.5, inner.Width - 3, inner.Height - 3));
                var mark = Text("?", numberSize * 1.3, _doubtInk, dip, 700, inner.Width);
                dc.DrawText(mark, new Point(inner.Right - mark.Width - 6, inner.Y + 1));
            }
            dc.DrawRectangle(null, _gap, inner);
        }
    }

    /// <summary>As many columns as make the tiles largest while they all fit, a little wider than tall.</summary>
    private void Layout(int count, double w, double h)
    {
        double best = 0;
        for (int c = 1; c <= count; c++)
        {
            int rows = (count + c - 1) / c;
            double tw = w / c, th = Math.Min(h / rows, tw / 1.25);
            double size = Math.Min(tw / 1.25, th);
            if (size > best) { best = size; _columns = c; _tileW = tw; _tileH = th; }
        }
    }

    private Rect Tile(int bar)
    {
        int i = bar - 1;
        return new Rect(i % _columns * _tileW, i / _columns * _tileH, _tileW, _tileH);
    }

    /// <summary>The bar (1-based) of the tile at <paramref name="p"/>, 0 when there is none.</summary>
    private int BarAt(Point p)
    {
        if (_bars == null || _tileW <= 0 || _tileH <= 0) return 0;
        int column = (int)(p.X / _tileW), row = (int)(p.Y / _tileH);
        if (column < 0 || column >= _columns) return 0;
        int bar = row * _columns + column + 1;
        return bar < 1 || bar > _bars.Count ? 0 : bar;
    }

    private static FormattedText Text(string text, double size, Brush brush, double dip, int weight, double maxWidth)
    {
        var t = Paint.Text(text, RipienoFonts.Ui, size, brush, dip, weight: weight);
        t.MaxTextWidth = Math.Max(10, maxWidth);
        t.MaxLineCount = 1;
        t.Trimming = TextTrimming.CharacterEllipsis;
        return t;
    }
}
