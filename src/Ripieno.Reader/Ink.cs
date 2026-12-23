using SkiaSharp;

namespace Ripieno.Reader;

/// <summary>A connected piece of a mask: its box, its size and its centre.</summary>
internal readonly record struct Blob(int Left, int Top, int Right, int Bottom, int Area, double X, double Y, int Label)
{
    public int Width => Right - Left + 1;
    public int Height => Bottom - Top + 1;
}

/// <summary>
/// The page as black and white: true where there is ink. Every other step of the reader works on this, or on masks of
/// the same size made from it (the ink without the staff lines, the holes, what is as thick as a note head).
/// </summary>
internal sealed class Ink
{
    public int Width { get; }
    public int Height { get; }
    public bool[] Bits { get; }

    public Ink(int width, int height, bool[]? bits = null)
    {
        Width = width;
        Height = height;
        Bits = bits ?? new bool[width * height];
    }

    public bool this[int x, int y]
    {
        get => (uint)x < (uint)Width && (uint)y < (uint)Height && Bits[y * Width + x];
        set { if ((uint)x < (uint)Width && (uint)y < (uint)Height) Bits[y * Width + x] = value; }
    }

    public Ink Copy() => new(Width, Height, (bool[])Bits.Clone());

    /// <summary>The mask grown by <paramref name="radius"/> points every way (a square): gaps up to twice that close.</summary>
    public Ink Grown(int radius)
    {
        var rows = new bool[Bits.Length];
        for (int y = 0; y < Height; y++)
            for (int x = 0; x < Width; x++)
            {
                if (!Bits[y * Width + x]) continue;
                for (int xx = Math.Max(0, x - radius); xx <= Math.Min(Width - 1, x + radius); xx++) rows[y * Width + xx] = true;
            }
        var grown = new Ink(Width, Height);
        for (int y = 0; y < Height; y++)
            for (int x = 0; x < Width; x++)
            {
                if (!rows[y * Width + x]) continue;
                for (int yy = Math.Max(0, y - radius); yy <= Math.Min(Height - 1, y + radius); yy++) grown.Bits[yy * Width + x] = true;
            }
        return grown;
    }

    /// <summary>The picture as ink: darker than <paramref name="grey"/> (0 black .. 255 white; the middle by default).</summary>
    public static Ink From(SKBitmap bitmap, int grey = 128)
    {
        var ink = new Ink(bitmap.Width, bitmap.Height);
        var pixels = bitmap.Pixels;
        for (int i = 0; i < pixels.Length; i++)
        {
            var c = pixels[i];
            ink.Bits[i] = c.Alpha > 127 && c.Red + c.Green + c.Blue < 3 * grey;
        }
        return ink;
    }

    /// <summary>
    /// The picture turned so that its staff lines are level (a scan is never straight): the angle at which the rows of
    /// ink are the sharpest, looked for between -3 and +3 degrees on a thinned copy, then the whole picture is turned.
    /// </summary>
    public static (Ink Ink, double Degrees) Straightened(SKBitmap bitmap)
    {
        var raw = From(bitmap);
        var xs = new List<int>();
        var ys = new List<int>();
        for (int y = 0; y < raw.Height; y++)   // every row: a thin line must not fall between the rows looked at
            for (int x = 0; x < raw.Width; x += 3)
                if (raw.Bits[y * raw.Width + x]) { xs.Add(x); ys.Add(y); }
        if (xs.Count == 0) return (raw, 0);
        double Sharpness(double degrees)
        {
            double sin = Math.Sin(degrees * Math.PI / 180), cos = Math.Cos(degrees * Math.PI / 180);
            var rows = new int[raw.Height + raw.Width];
            for (int i = 0; i < xs.Count; i++)
            {
                int row = (int)Math.Round(ys[i] * cos - xs[i] * sin) + raw.Width / 2;
                if ((uint)row < (uint)rows.Length) rows[row]++;
            }
            double sum = 0;
            foreach (int n in rows) sum += (double)n * n;
            return sum;
        }
        double best = 0, score = Sharpness(0);
        foreach (double step in new[] { 0.25, 0.05, 0.01 })
        {
            double centre = best;
            for (double a = centre - step * 12; a <= centre + step * 12 + 1e-9; a += step)
            {
                double s = Sharpness(a);
                if (s > score) { score = s; best = a; }
            }
        }
        if (Math.Abs(best) < 0.02) return (raw, 0);
        using var turned = new SKBitmap(bitmap.Width, bitmap.Height, SKColorType.Bgra8888, SKAlphaType.Opaque);
        using (var canvas = new SKCanvas(turned))
        {
            canvas.Clear(SKColors.White);
            canvas.RotateDegrees((float)-best, bitmap.Width / 2f, bitmap.Height / 2f);
            using var paint = new SKPaint { IsAntialias = true };
            using var image = SKImage.FromBitmap(bitmap);
            canvas.DrawImage(image, 0, 0, new SKSamplingOptions(SKFilterMode.Linear), paint);
        }
        // Turning blurs the thinnest strokes (the ring of a half note): what is still rather dark is ink
        return (From(turned, 175), best);
    }

    /// <summary>The runs of ink in one column between two rows: (first row, length) of each.</summary>
    public void ColumnRuns(int x, int from, int to, List<(int Start, int Length)> runs)
    {
        runs.Clear();
        from = Math.Max(0, from);
        to = Math.Min(Height - 1, to);
        int start = -1;
        for (int y = from; y <= to; y++)
        {
            bool on = Bits[y * Width + x];
            if (on && start < 0) start = y;
            if (!on && start >= 0) { runs.Add((start, y - start)); start = -1; }
        }
        if (start >= 0) runs.Add((start, to - start + 1));
    }

    /// <summary>The run of ink through (x, y) in its column: first and last row; (-1, -1) when the point is white.</summary>
    public (int Top, int Bottom) RunThrough(int x, int y)
    {
        if (!this[x, y]) return (-1, -1);
        int top = y, bottom = y;
        while (top > 0 && Bits[(top - 1) * Width + x]) top--;
        while (bottom + 1 < Height && Bits[(bottom + 1) * Width + x]) bottom++;
        return (top, bottom);
    }

    /// <summary>How much ink lies in a box (clipped to the picture).</summary>
    public int Count(double left, double top, double right, double bottom)
    {
        int x0 = Math.Max(0, (int)Math.Round(left)), x1 = Math.Min(Width - 1, (int)Math.Round(right));
        int y0 = Math.Max(0, (int)Math.Round(top)), y1 = Math.Min(Height - 1, (int)Math.Round(bottom));
        int n = 0;
        for (int y = y0; y <= y1; y++)
        {
            int row = y * Width;
            for (int x = x0; x <= x1; x++) if (Bits[row + x]) n++;
        }
        return n;
    }

    /// <summary>The connected pieces of the mask (or of its background), touching by their sides.</summary>
    public List<Blob> Blobs(bool background = false, int[]? labels = null)
    {
        labels ??= new int[Bits.Length];
        Array.Clear(labels);
        var blobs = new List<Blob>();
        var stack = new Stack<int>();
        for (int seed = 0; seed < Bits.Length; seed++)
        {
            if (Bits[seed] == background || labels[seed] != 0) continue;
            int label = blobs.Count + 1;
            int left = int.MaxValue, top = int.MaxValue, right = -1, bottom = -1, area = 0;
            long sx = 0, sy = 0;
            labels[seed] = label;
            stack.Push(seed);
            while (stack.Count > 0)
            {
                int p = stack.Pop();
                int x = p % Width, y = p / Width;
                area++; sx += x; sy += y;
                if (x < left) left = x;
                if (x > right) right = x;
                if (y < top) top = y;
                if (y > bottom) bottom = y;
                if (x > 0) Visit(p - 1);
                if (x + 1 < Width) Visit(p + 1);
                if (y > 0) Visit(p - Width);
                if (y + 1 < Height) Visit(p + Width);
            }
            blobs.Add(new Blob(left, top, right, bottom, area, (double)sx / area, (double)sy / area, label));

            void Visit(int q)
            {
                if (Bits[q] == background || labels[q] != 0) return;
                labels[q] = label;
                stack.Push(q);
            }
        }
        return blobs;
    }

    /// <summary>For every point of ink, how far the nearest white point is (exact, in pixels); 0 on white.</summary>
    public float[] Thickness()
    {
        int w = Width, h = Height;
        const float Far = 1e12f;
        var d = new float[w * h];
        // Columns first: squared distance to the nearest white point above or below
        for (int x = 0; x < w; x++)
        {
            float run = Far;
            for (int y = 0; y < h; y++)
            {
                run = Bits[y * w + x] ? (run >= Far ? Far : run + 1) : 0;
                d[y * w + x] = run >= Far ? Far : run * run;
            }
            run = Far;
            for (int y = h - 1; y >= 0; y--)
            {
                run = Bits[y * w + x] ? (run >= Far ? Far : run + 1) : 0;
                if (run < Far && run * run < d[y * w + x]) d[y * w + x] = run * run;
            }
        }
        // Then rows: the lower envelope of the parabolas (Felzenszwalb and Huttenlocher)
        var f = new float[w];
        var v = new int[w];
        var z = new float[w + 1];
        for (int y = 0; y < h; y++)
        {
            int row = y * w;
            for (int x = 0; x < w; x++) f[x] = d[row + x];
            int k = 0;
            v[0] = 0; z[0] = float.NegativeInfinity; z[1] = float.PositiveInfinity;
            for (int q = 1; q < w; q++)
            {
                float s = Cross(q, v[k]);
                while (s <= z[k]) s = Cross(q, v[--k]);   // z[0] is minus infinity: k never goes below 0
                k++;
                v[k] = q; z[k] = s; z[k + 1] = float.PositiveInfinity;
            }
            float Cross(int q, int p) => ((f[q] + (float)q * q) - (f[p] + (float)p * p)) / (2f * (q - p));
            k = 0;
            for (int q = 0; q < w; q++)
            {
                while (z[k + 1] < q) k++;
                int p = v[k];
                float value = (float)(q - p) * (q - p) + f[p];
                d[row + q] = Bits[row + q] ? MathF.Sqrt(Math.Min(value, Far)) : 0;
            }
        }
        return d;
    }
}
