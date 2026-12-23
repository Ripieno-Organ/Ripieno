using SkiaSharp;

namespace Ripieno.Player.Controls.Organ3D;

/// <summary>
/// The 3D side of a finish: the material handed to the model and the wood pictures drawn for it . Since 25 Nov 2026: the pictures are plain blue-green-red-alpha pixels, the lettering of
/// the porcelain faces drawn by SkiaSharp, so nothing here needs a window or a graphics platform.
/// </summary>
public sealed partial record Finish3D
{
    private static readonly Dictionary<Finish3D, Material> Materials = new();
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<global::Avalonia.Media.Imaging.Bitmap, byte[]> PicturePixels = new();

    /// <summary>
    /// The porcelain face of a drawknob with the stop's name written on it (6 Nov 2026, user: «i nomi dei registri nelle
    /// facce di porcellana»): black lettering with serifs, the footage on a line of its own, reeds in red as on French consoles.
    /// </summary>
    public static Finish3D LetteredPorcelain(string stopName, bool reed)
    {
        const int size = 256;
        var label = Ripieno.Player.Engine.Layout.StopLabel.Parse(stopName);
        string text = label.Text(true, broken: true);
        var ink = reed ? new SKColor(0xA3, 0x1E, 0x18) : new SKColor(0x1A, 0x16, 0x12);
        var porcelain = new SKColor(Porcelain.Colour.R, Porcelain.Colour.G, Porcelain.Colour.B);
        var info = new SKImageInfo(size, size, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var surface = SKSurface.Create(info);
        var canvas = surface.Canvas;
        canvas.Clear(porcelain);
        // a thin ring near the edge, as painted on the faces
        using (var ring = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 3, Color = ink.WithAlpha(150) })
            canvas.DrawCircle(size / 2f, size / 2f, size * 0.44f, ring);
        // shared by every plate (RipienoFonts keeps it): not disposed here
        var typeface = Ripieno.Player.Controls.RipienoFonts.Skia("Cardo", bold: true);
        using var paint = new SKPaint { IsAntialias = true, Color = ink };
        float em = 58, maxWidth = size * 0.72f;
        var font = new SKFont(typeface, em);
        var lines = Wrap(text, font, maxWidth);
        // as big as fits inside the ring
        while (em > 14 && (lines.Count * font.Spacing > size * 0.62 || lines.Count > 4 || lines.Any(l => font.MeasureText(l) > maxWidth)))
        {
            font.Dispose();
            font = new SKFont(typeface, em *= 0.92f);
            lines = Wrap(text, font, maxWidth);
        }
        float top = (size - lines.Count * font.Spacing) / 2 - font.Metrics.Ascent;
        for (int i = 0; i < lines.Count; i++)
            canvas.DrawText(lines[i], size / 2f, top + i * font.Spacing, SKTextAlign.Center, font, paint);
        font.Dispose();
        var pixels = new byte[size * size * 4];
        using (var image = surface.Snapshot())
        {
            var handle = System.Runtime.InteropServices.GCHandle.Alloc(pixels, System.Runtime.InteropServices.GCHandleType.Pinned);
            try { image.ReadPixels(info, handle.AddrOfPinnedObject(), size * 4, 0, 0); }
            finally { handle.Free(); }
        }
        var bitmap = Paint.Bitmap(size, size, pixels);
        PicturePixels.AddOrUpdate(bitmap, pixels);
        return Porcelain with { Name = "Porcellana · " + stopName, Picture = bitmap };
    }

    /// <summary>The text in lines no wider than <paramref name="width"/>: the label's own breaks kept, words moved down where a line is too long.</summary>
    private static List<string> Wrap(string text, SKFont font, float width)
    {
        var lines = new List<string>();
        foreach (var paragraph in text.Split('\n'))
        {
            string line = "";
            foreach (var word in paragraph.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                string longer = line.Length == 0 ? word : line + " " + word;
                if (line.Length > 0 && font.MeasureText(longer) > width)
                {
                    lines.Add(line);
                    line = word;
                }
                else line = longer;
            }
            lines.Add(line);
        }
        return lines;
    }

    /// <summary>The material of this finish (one per finish: the renderer builds its own from it).</summary>
    public Material Material()
    {
        lock (Materials)
        {
            if (!Materials.TryGetValue(this, out var material)) Materials[this] = material = new Material(this);
            return material;
        }
    }

    /// <summary>The wood of this finish, or its picture, as blue-green-red-alpha pixels (for the renderer); null for plain finishes.</summary>
    public (int Width, int Height, byte[] Pixels)? Texture()
    {
        if (Picture != null)
        {
            if (!PicturePixels.TryGetValue(Picture, out var known))
            {
                var (w, h) = Paint.Pixels(Picture);
                known = new byte[w * h * 4];
                var handle = System.Runtime.InteropServices.GCHandle.Alloc(known, System.Runtime.InteropServices.GCHandleType.Pinned);
                try { Picture.CopyPixels(new global::Avalonia.PixelRect(0, 0, w, h), handle.AddrOfPinnedObject(), known.Length, w * 4); }
                finally { handle.Free(); }
                PicturePixels.AddOrUpdate(Picture, known);
            }
            return (Picture.PixelSize.Width, Picture.PixelSize.Height, known);
        }
        return Grain > 0 ? (WoodWidth, WoodHeight, Wood(Colour, Grain, Figure)) : null;
    }

    private const int WoodWidth = 512, WoodHeight = 2048;

    /// <summary>
    /// The feel of the wood's surface, one byte per texel of <see cref="Texture"/> (13 Nov 2026, user: «texture realistiche
    /// con un che di lucido»): 128 = the smooth varnished face, higher = open pores and fibres where the varnish sinks
    /// and the shine breaks, lower = the dense latewood that polishes best. Null for plain finishes and pictures.
    /// </summary>
    public (int Width, int Height, byte[] Values)? Relief()
    {
        if (Picture != null || Grain <= 0) return null;
        Wood(Colour, Grain, Figure);
        lock (Pixels) return (WoodWidth, WoodHeight, Reliefs[(Colour, Grain, Figure)]);
    }

    private static readonly Dictionary<(Color, double, WoodFigure), byte[]> Reliefs = new();

    /// <summary>
    /// The shape of the surface in the small, as a normal map over one grain tile (BGRA, x in red, y in green): no
    /// polished thing is a perfect plane. Slow waves a degree or so deep, different under every key because each piece
    /// starts at its own place of the tile, so the windows mirrored in a row of keys break key by key as in a photo;
    /// on wood also the pores and fibres, the shallower the more varnish fills them. Null for matt finishes and pictures.
    /// </summary>
    public (int Width, int Height, byte[] Pixels)? Bumps()
    {
        if (Picture != null || Gloss <= 0 || Metal > 0) return null;
        var relief = Relief();
        double pores = relief != null ? 1 - 0.75 * Math.Min(1, Gloss) : 0;
        lock (BumpMaps)
        {
            var key = relief != null ? (Colour, Grain, Figure, pores) : (default, 0, default, 0);
            if (BumpMaps.TryGetValue(key, out var cached)) return (BumpWidth, BumpHeight, cached);
            const int w = BumpWidth, h = BumpHeight;
            int step = WoodWidth / w;
            var height = new double[w * h];
            // millimetres: slow waves, longer than a key is wide (a key top leans a little as a whole, it is not dented)
            System.Threading.Tasks.Parallel.For(0, h, y =>
            {
                for (int x = 0; x < w; x++)
                {
                    double u = x / (double)w, v = y / (double)h;
                    double wave = 0.5 * (Noise.Value(u * 2, v * 4, 2, 4, 4711) - 0.5) + 0.02 * (Noise.Fbm(u * 6, v * 24, 6, 24, 4712) - 0.5);
                    double pit = relief != null ? (relief.Value.Values[y * step * WoodWidth + x * step] - 128) / 127.0 : 0;
                    height[y * w + x] = wave - 0.004 * pores * pit;
                }
            });
            double texel = GrainTile.Width / w;
            var pixels = new byte[w * h * 4];
            System.Threading.Tasks.Parallel.For(0, h, y =>
            {
                for (int x = 0; x < w; x++)
                {
                    double dx = (height[y * w + (x + 1) % w] - height[y * w + (x + w - 1) % w]) / (2 * texel);
                    double dy = (height[(y + 1) % h * w + x] - height[(y + h - 1) % h * w + x]) / (2 * texel);
                    double length = Math.Sqrt(dx * dx + dy * dy + 1);
                    int i = (y * w + x) * 4;
                    pixels[i] = Clamp(127.5 + 127.5 / length);
                    pixels[i + 1] = Clamp(127.5 - 127.5 * dy / length);
                    pixels[i + 2] = Clamp(127.5 - 127.5 * dx / length);
                    pixels[i + 3] = 255;
                }
            });
            BumpMaps[key] = pixels;
            return (w, h, pixels);
        }
    }

    private const int BumpWidth = 256, BumpHeight = 1024;
    private static readonly Dictionary<(Color, double, WoodFigure, double), byte[]> BumpMaps = new();

    private static readonly Dictionary<(Color, double, WoodFigure), byte[]> Pixels = new();

    /// <summary>
    /// A tiling wood texture drawn like a real board (6 Nov 2026, from the user's photos of a new organ: quarter-sawn oak
    /// console, flame-figured walnut case). The growth rings are the figure: each ring a wide light earlywood band and a
    /// narrow darker latewood line, their spacing and darkness wandering with smooth noise. Quarter-sawn: the rings cut
    /// across, fine straight lines along the board, with the silvery flecks of the medullary rays (oak). Flat-sawn: the
    /// rings cut through a cone, arches («cathedrals») up the board, mirrored at the middle as veneer is book-matched.
    /// On top: fine fibre streaks and pores. Everything periodic, so the tile repeats without a seam.
    /// </summary>
    /// <returns>Blue-green-red-alpha pixels, <see cref="WoodWidth"/> x <see cref="WoodHeight"/>.</returns>
    private static byte[] Wood(Color c, double grain, WoodFigure figure)
    {
        lock (Pixels)
        {
            if (Pixels.TryGetValue((c, grain, figure), out var cached)) return cached;
            const int w = WoodWidth, h = WoodHeight;
            var pixels = new byte[w * h * 4];
            var relief = new byte[w * h];
            // 27 Nov 2026 (user: the 3D «deve caricarsi in tempo reale»): a board takes some tenths of a second to draw and
            // is the same at every run, so it is drawn once and kept on disk, as the oak grounds are
            string file = WoodFile(c, grain, figure);
            try
            {
                if (File.Exists(file) && new FileInfo(file).Length == pixels.Length + relief.Length)
                {
                    using var stream = File.OpenRead(file);
                    stream.ReadExactly(pixels);
                    stream.ReadExactly(relief);
                    Pixels[(c, grain, figure)] = pixels;
                    Reliefs[(c, grain, figure)] = relief;
                    return pixels;
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            // the colour's own numbers, not its hash: the same board on every system and every run
            int seed = (c.R << 16 | c.G << 8 | c.B) ^ (int)figure * 7919;
            System.Threading.Tasks.Parallel.For(0, h, y =>
            {
                double v = y / (double)h;
                for (int x = 0; x < w; x++)
                {
                    double u = x / (double)w;
                    var (late, light, streak) = figure == WoodFigure.Flat ? FlatSawn(u, v, seed) : QuarterSawn(u, v, seed);
                    double pore = Pore(x, y) * (0.35 + late);
                    // 12 Nov 2026, user: «il legno della tastiera e della pedaliera … sono scarsi, lavora sul texture»: the rings
                    // were hard even stripes. Now softer rings, fibres that show, and the slow changes of colour of a real
                    // board (one part a little lighter or warmer than the next)
                    double board = Noise.Fbm(u * 2, v * 3, 2, 3, seed + 11) - 0.5;
                    double figureShade = Noise.Fbm(u * 10, v * 1, 10, 1, seed + 12) - 0.5;
                    // latewood is darker and a little redder (the blue drops first), earlywood slightly lifted
                    double dark = grain * (0.22 * late + 0.10 * streak + 0.09 * pore + 0.22 * board + 0.08 * figureShade) - grain * 0.06 * light;
                    int i = (y * w + x) * 4;
                    pixels[i] = Clamp(c.B * (1 - dark * 1.25));
                    pixels[i + 1] = Clamp(c.G * (1 - dark * 1.08));
                    pixels[i + 2] = Clamp(c.R * (1 - dark * 0.92));
                    pixels[i + 3] = 255;
                    relief[y * w + x] = Clamp(128 + grain * (110 * pore + 22 * streak - 30 * late));
                }
            });
            Pixels[(c, grain, figure)] = pixels;
            Reliefs[(c, grain, figure)] = relief;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                string temp = file + ".tmp";
                using (var stream = File.Create(temp))
                {
                    stream.Write(pixels);
                    stream.Write(relief);
                }
                File.Move(temp, file, overwrite: true);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            return pixels;
        }
    }

    /// <summary>To raise by hand whenever <see cref="Wood"/> draws a board differently: the boards kept on disk are then made again.</summary>
    private const int WoodFormat = 1;

    /// <summary>Where a board is kept: its colour and its two measures, then the pixels followed by the relief.</summary>
    private static string WoodFile(Color c, double grain, WoodFigure figure) => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Ripieno", "Cache", $"legno3d-{WoodFormat}",
        string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{c.R:X2}{c.G:X2}{c.B:X2}-{grain:0.###}-{(figure == WoodFigure.Flat ? "f" : "q")}.bin"));

    /// <summary>Quarter-sawn: about 30 rings across the tile (one every 4 mm), almost straight, gently waving, with ray flecks.</summary>
    private static (double Late, double Light, double Streak) QuarterSawn(double u, double v, int seed)
    {
        double warp = Noise.Fbm(u * 3, v * 2, 3, 2, seed) - 0.5;
        // the spacing wanders ring by ring (a dry year, a wet one), not only along the board
        double jitter = Noise.Fbm(u * 12, v * 1, 12, 1, seed + 6) - 0.5;
        double phase = u * 36 + 2.6 * warp + 1.4 * jitter + 0.6 * Math.Sin(2 * Math.PI * v + seed % 7);
        // some rings hardly show, a few stand out: strength squared so most stay faint
        double strength = Noise.Fbm(u * 36, v * 3, 36, 3, seed + 1);
        double late = Ring(phase, strength * strength * 1.6);
        // medullary rays: short flat flecks across the grain, lighter and silky
        double ray = Noise.Value(u * 40, v * 90, 40, 90, seed + 2);
        double light = Smooth(0.78, 0.92, ray) * (0.6 + 0.4 * Noise.Value(u * 6, v * 4, 6, 4, seed + 3));
        return (late, light, Streak(u, v, seed));
    }

    /// <summary>
    /// Flat-sawn: wider rings that sway across the board in long slow waves, where the cut runs through them they open
    /// into arches and flames (figured walnut, cherry, mahogany).
    /// </summary>
    private static (double Late, double Light, double Streak) FlatSawn(double u, double v, int seed)
    {
        // a strong, slow warp: the rings drift across by several ring widths along the board
        double warp = Noise.Fbm(u * 1, v * 2, 1, 2, seed) - 0.5;
        double sway = Noise.Fbm(u * 3, v * 5, 3, 5, seed + 5) - 0.5;
        double phase = u * 12 + 9 * warp + 2.2 * sway;
        double late = Ring(phase, Noise.Fbm(u * 8, v * 6, 8, 6, seed + 1));
        double light = Noise.Fbm(u * 4, v * 8, 4, 8, seed + 4) - 0.5;      // the soft «flame» shimmer of figured walnut
        return (late, light * 0.8, Streak(u, v, seed));
    }

    /// <summary>A growth ring: dark narrow latewood at the end of each ring, its strength wandering from ring to ring.</summary>
    private static double Ring(double phase, double strength)
    {
        double f = phase - Math.Floor(phase);
        // the latewood grows dark gradually and stops sharply at the next ring, as in a real board
        double band = Smooth(0.45, 0.88, f) * (1 - Smooth(0.92, 1.0, f));
        return band * (0.3 + 0.9 * strength);
    }

    /// <summary>Fine fibres along the board: long thin streaks, a hair darker or lighter.</summary>
    private static double Streak(double u, double v, int seed) =>
        (Noise.Fbm(u * 220, v * 6, 220, 6, seed + 9) * 0.7 + Noise.Fbm(u * 60, v * 3, 60, 3, seed + 10) * 0.3) * 2 - 1;

    private static double Smooth(double a, double b, double x)
    {
        double t = Math.Clamp((x - a) / (b - a), 0, 1);
        return t * t * (3 - 2 * t);
    }

    private static byte Clamp(double v) => (byte)Math.Clamp(Math.Round(v), 0, 255);

    /// <summary>Pores: about one fleck in sixty pixels, a few pixels long along the grain, the same every time (hashed, not random).</summary>
    private static double Pore(int x, int y)
    {
        int cell = y / 8;
        uint hash = (uint)(x * 73856093) ^ (uint)(cell * 19349663);
        hash ^= hash >> 13;
        hash *= 0x5bd1e995;
        hash ^= hash >> 15;
        return hash % 60 == 0 ? 1 - Math.Abs(y % 8 - 3.5) / 4.5 : 0;
    }

    /// <summary>Smooth value noise that repeats every period cells, so a texture made of it tiles without a seam.</summary>
    private static class Noise
    {
        public static double Value(double x, double y, int periodX, int periodY, int seed)
        {
            int x0 = (int)Math.Floor(x), y0 = (int)Math.Floor(y);
            double fx = x - x0, fy = y - y0;
            fx = fx * fx * (3 - 2 * fx);
            fy = fy * fy * (3 - 2 * fy);
            double a = Hash(x0, y0, periodX, periodY, seed), b = Hash(x0 + 1, y0, periodX, periodY, seed);
            double c = Hash(x0, y0 + 1, periodX, periodY, seed), d = Hash(x0 + 1, y0 + 1, periodX, periodY, seed);
            return a + (b - a) * fx + (c - a) * fy + (a - b - c + d) * fx * fy;
        }

        /// <summary>Four octaves, each twice as fine and half as strong; 0..1.</summary>
        public static double Fbm(double x, double y, int periodX, int periodY, int seed)
        {
            double sum = 0, amplitude = 0.5, total = 0;
            for (int o = 0; o < 4; o++)
            {
                int k = 1 << o;
                sum += amplitude * Value(x * k, y * k, periodX * k, periodY * k, seed + o * 131);
                total += amplitude;
                amplitude *= 0.5;
            }
            return sum / total;
        }

        private static double Hash(int x, int y, int periodX, int periodY, int seed)
        {
            x = ((x % periodX) + periodX) % periodX;
            y = ((y % periodY) + periodY) % periodY;
            uint h = (uint)(x * 374761393 + y * 668265263 + seed * 2147483647);
            h = (h ^ (h >> 13)) * 1274126177;
            h ^= h >> 16;
            return (h & 0xFFFFFF) / (double)0xFFFFFF;
        }
    }
}
