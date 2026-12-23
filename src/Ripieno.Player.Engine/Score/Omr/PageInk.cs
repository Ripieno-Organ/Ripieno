using SkiaSharp;

namespace Ripieno.Player.Engine.Score.Omr;

/// <summary>One connected piece of ink: a letter, a dot, a hyphen, a tie, a note with its stem.</summary>
/// <param name="Cut">It touches the edge of the strip it was looked for in: it goes on outside (a stem hanging from the staff).</param>
internal sealed record InkBlob(int Label, int Left, int Top, int Right, int Bottom, int Area, bool Cut)
{
    /// <summary>The strip the blob was found in: it knows which pixels are the blob's.</summary>
    public InkStrip? Strip { get; set; }

    /// <summary>Whether the pixel (page coordinates) is ink of this blob.</summary>
    public bool Has(int x, int y) => Strip != null && x >= Left && x <= Right && y >= Top && y <= Bottom && Strip.Has(this, x, y);

    public int Width => Right - Left + 1;
    public int Height => Bottom - Top + 1;
    public float MidX => (Left + Right) / 2f;
}

/// <summary>The blobs of a strip of the page, with the map that says which pixel belongs to which blob.</summary>
internal sealed class InkStrip(int left, int top, int width, int height, int[] labels, IReadOnlyList<InkBlob> blobs)
{
    public IReadOnlyList<InkBlob> Blobs { get; } = blobs;

    /// <summary>Whether the pixel (page coordinates) is ink of <paramref name="blob"/>.</summary>
    public bool Has(InkBlob blob, int x, int y) =>
        x >= left && y >= top && x < left + width && y < top + height && labels[(y - top) * width + (x - left)] == blob.Label;
}

/// <summary>The black-and-white page: where the ink is, and its connected pieces inside a strip.</summary>
internal sealed class PageInk
{
    private readonly bool[] _ink;

    public int Width { get; }
    public int Height { get; }

    private PageInk(int width, int height, bool[] ink)
    {
        Width = width;
        Height = height;
        _ink = ink;
    }

    /// <summary>A page already black and white (Ripieno's own reader has it straightened): <paramref name="ink"/> row by row.</summary>
    public static PageInk From(int width, int height, bool[] ink) => new(width, height, ink);

    public static PageInk From(SKBitmap bitmap)
    {
        int w = bitmap.Width, h = bitmap.Height;
        var ink = new bool[w * h];
        using var gray = bitmap.ColorType == SKColorType.Gray8 ? bitmap.Copy() : bitmap.Copy(SKColorType.Gray8);
        ReadOnlySpan<byte> pixels = gray.GetPixelSpan();
        int rowBytes = gray.RowBytes;
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                ink[y * w + x] = pixels[y * rowBytes + x] < 128;
        return new PageInk(w, h, ink);
    }

    public bool this[int x, int y] => x >= 0 && y >= 0 && x < Width && y < Height && _ink[y * Width + x];

    /// <summary>
    /// The connected pieces of ink between two curves: in every column x of <paramref name="left"/>..<paramref name="right"/>
    /// the rows <paramref name="top"/>(x)..<paramref name="bottom"/>(x), both included. A piece that reaches a curve or a
    /// side is marked <see cref="InkBlob.Cut"/>.
    /// </summary>
    /// <param name="only">When given, only the ink it accepts is looked at (the pixels of one blob, to cut it again).</param>
    public InkStrip Strip(int left, int right, Func<int, int> top, Func<int, int> bottom, Func<int, int, bool>? only = null)
    {
        left = Math.Max(0, left);
        right = Math.Min(Width - 1, right);
        int width = Math.Max(0, right - left + 1);
        var tops = new int[width];
        var bottoms = new int[width];
        int y0 = int.MaxValue, y1 = -1;
        for (int i = 0; i < width; i++)
        {
            tops[i] = Math.Clamp(top(left + i), 0, Height - 1);
            bottoms[i] = Math.Clamp(bottom(left + i), 0, Height - 1);
            y0 = Math.Min(y0, tops[i]);
            y1 = Math.Max(y1, bottoms[i]);
        }
        if (width == 0 || y1 < y0) return new InkStrip(left, 0, 0, 0, [], []);
        int height = y1 - y0 + 1;
        var labels = new int[width * height];
        var blobs = new List<InkBlob>();
        var stack = new Stack<(int X, int Y)>();
        bool Inside(int x, int y) => x >= 0 && x < width && y + y0 >= tops[x] && y + y0 <= bottoms[x];
        bool Ink(int x, int y) => _ink[(y + y0) * Width + x + left] && (only == null || only(x + left, y + y0));

        for (int sy = 0; sy < height; sy++)
            for (int sx = 0; sx < width; sx++)
            {
                if (labels[sy * width + sx] != 0 || !Inside(sx, sy) || !Ink(sx, sy)) continue;
                int label = blobs.Count + 1, minX = sx, maxX = sx, minY = sy, maxY = sy, area = 0;
                bool cut = false;
                labels[sy * width + sx] = label;
                stack.Push((sx, sy));
                while (stack.Count > 0)
                {
                    var (x, y) = stack.Pop();
                    area++;
                    minX = Math.Min(minX, x); maxX = Math.Max(maxX, x);
                    minY = Math.Min(minY, y); maxY = Math.Max(maxY, y);
                    if (x == 0 || x == width - 1 || y + y0 == tops[x] || y + y0 == bottoms[x]) cut = true;
                    for (int dy = -1; dy <= 1; dy++)
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            int nx = x + dx, ny = y + dy;
                            if ((dx == 0 && dy == 0) || ny < 0 || ny >= height || !Inside(nx, ny)) continue;
                            int at = ny * width + nx;
                            if (labels[at] != 0 || !Ink(nx, ny)) continue;
                            labels[at] = label;
                            stack.Push((nx, ny));
                        }
                }
                blobs.Add(new InkBlob(label, minX + left, minY + y0, maxX + left, maxY + y0, area, cut));
            }
        var strip = new InkStrip(left, y0, width, height, labels, blobs);
        foreach (var b in blobs) b.Strip = strip;
        return strip;
    }
}
