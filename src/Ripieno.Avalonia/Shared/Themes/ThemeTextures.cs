
namespace Ripieno.Player.Themes;

/// <summary>
/// Textures the built-in themes paint with: aged paper and wood grain, generated from value
/// noise so the program ships no pictures. Each is made once and frozen.
/// </summary>
public static partial class ThemeTextures
{
    private static Bitmap? _card, _parchment, _wood;

    /// <summary>A light paper card with soft stains and darker edges.</summary>
    public static Bitmap Card => _card ??= Paper(480, 220, seed: 7, base_: (242, 234, 214), stains: 5, stainStrength: 0.10, edge: 0.22);

    /// <summary>Darker, more worn paper for the background behind the cards.</summary>
    public static Bitmap Parchment => _parchment ??= Paper(1280, 720, seed: 21, base_: (196, 160, 112), stains: 14, stainStrength: 0.22, edge: 0);

    public static Bitmap Wood => _wood ??= WoodGrain(1280, 720, seed: 3);

    private static readonly Dictionary<(Color, bool), Bitmap> _tinted = new();

    /// <summary>Wood of any colour: the console woods of the themes (walnut, oak, mahogany, ebonised...).</summary>
    /// <param name="vertical">Grain running top to bottom, as on the jambs.</param>
    public static Bitmap WoodOf(Color colour, bool vertical = false)
    {
        // made outside the lock: the backgrounds are also made ahead on another thread (WoodSurface.Make)
        lock (_tinted) if (_tinted.TryGetValue((colour, vertical), out var cached)) return cached;
        var bmp = WoodGrain(vertical ? 512 : 1024, vertical ? 1024 : 512, seed: colour.R + colour.G * 3 + colour.B * 7,
            colour.R / 0.94, colour.G / 0.94, colour.B / 0.94, vertical);
        lock (_tinted) return _tinted.TryAdd((colour, vertical), bmp) ? bmp : _tinted[(colour, vertical)];
    }

    private static readonly Dictionary<(Color, bool), Bitmap> _grounds = new();

    /// <summary>Veined marble in the given colour: darker clouds, pale veins.</summary>
    public static Bitmap MarbleOf(Color c) => Ground(c, marble: true);

    /// <summary>A painted plaster wall in the given colour: a soft mottling and a fine grain.</summary>
    public static Bitmap PlasterOf(Color c) => Ground(c, marble: false);

    private static Bitmap Ground(Color c, bool marble)
    {
        lock (_grounds) if (_grounds.TryGetValue((c, marble), out var cached)) return cached;
        const int w = 1024, h = 576;
        int seed = c.R * 5 + c.G * 11 + c.B * 17 + (marble ? 1 : 2);
        var pixels = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                if (marble)
                {
                    // Cloudy base in the colour, crossed by two sets of pale veins bent by noise
                    double warp = Fbm(x / 170.0, y / 170.0, seed) * 5.5;
                    double v1 = Math.Pow(1 - Math.Abs(Math.Sin((x * 0.011 + y * 0.006 + warp) * Math.PI)), 7);
                    double warp2 = Fbm(x / 90.0 + 11, y / 90.0, seed + 3) * 4;
                    double v2 = Math.Pow(1 - Math.Abs(Math.Sin((x * 0.004 - y * 0.013 + warp2) * Math.PI)), 10);
                    double cloud = Fbm(x / 110.0, y / 110.0, seed + 7) * 0.5 + Fbm(x / 9.0, y / 9.0, seed + 9) * 0.07;
                    double k = 0.9 + cloud;
                    double vein = Math.Min(1, v1 * 0.5 + v2 * 0.35) * (0.5 + 0.5 * Fbm(x / 60.0, y / 60.0, seed + 12));
                    Put(pixels, (y * w + x) * 4, c.R * k + (232 - c.R * k) * vein * 0.7, c.G * k + (214 - c.G * k) * vein * 0.7, c.B * k + (192 - c.B * k) * vein * 0.7);
                }
                else
                {
                    double k = 1 + Fbm(x / 150.0, y / 150.0, seed) * 0.10 + Fbm(x / 2.5, y / 2.5, seed + 4) * 0.045;
                    Put(pixels, (y * w + x) * 4, c.R * k, c.G * k, c.B * k);
                }
            }
        var bmp = Freeze(w, h, pixels);
        lock (_grounds) return _grounds.TryAdd((c, marble), bmp) ? bmp : _grounds[(c, marble)];
    }

    private static Bitmap Paper(int w, int h, int seed, (int R, int G, int B) base_, int stains, double stainStrength, double edge)
    {
        var rnd = new Random(seed);
        var spots = Enumerable.Range(0, stains)
            .Select(_ => (X: rnd.NextDouble() * w, Y: rnd.NextDouble() * h, R: (0.05 + rnd.NextDouble() * 0.2) * Math.Min(w, h)))
            .ToArray();
        var pixels = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                double n = Fbm(x / 64.0, y / 64.0, seed) * 0.10 + Fbm(x / 6.0, y / 6.0, seed + 1) * 0.04;
                double stain = 0;
                foreach (var s in spots)
                {
                    double d = Math.Sqrt((x - s.X) * (x - s.X) + (y - s.Y) * (y - s.Y)) / s.R;
                    if (d < 1) stain += (1 - d * d) * stainStrength * (0.6 + 0.4 * Fbm(x / 20.0, y / 20.0, seed + 2));
                }
                double ex = Math.Min(x, w - 1 - x) / (w * 0.08), ey = Math.Min(y, h - 1 - y) / (h * 0.12);
                double edgeDark = edge * (1 - Math.Min(1, Math.Min(ex, ey)));
                double k = 1 + n - stain - edgeDark;
                // stains turn brownish: less blue than red
                Put(pixels, (y * w + x) * 4, base_.R * k, base_.G * (k - stain * 0.15), base_.B * (k - stain * 0.45));
            }
        return Freeze(w, h, pixels);
    }

    private static Bitmap WoodGrain(int w, int h, int seed, double r = 122, double g = 74, double b = 40, bool vertical = false)
    {
        var pixels = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                // Rings stretched along the board, wobbled by noise: the long grain of a planed board
                double along = vertical ? y : x, across = vertical ? x : y;
                double t = across / 9.0 + Fbm(along / 140.0, across / 40.0, seed) * 6;
                double ring = 0.5 + 0.5 * Math.Sin(t * Math.PI);
                double fine = Fbm(along / 3.0, across / 1.2, seed + 5) * 0.08;
                double k = 0.72 + ring * 0.22 + fine;
                Put(pixels, (y * w + x) * 4, r * k, g * k, b * k);
            }
        return Freeze(w, h, pixels);
    }

    private static void Put(byte[] p, int i, double r, double g, double b)
    {
        p[i] = (byte)Math.Clamp(b, 0, 255);
        p[i + 1] = (byte)Math.Clamp(g, 0, 255);
        p[i + 2] = (byte)Math.Clamp(r, 0, 255);
        p[i + 3] = 255;
    }

    private static Bitmap Freeze(int w, int h, byte[] pixels)
    {
        return Controls.Paint.Bitmap(w, h, pixels);
    }

    /// <summary>Four octaves of value noise, roughly -1..1.</summary>
    private static double Fbm(double x, double y, int seed)
    {
        double sum = 0, amp = 0.5;
        for (int o = 0; o < 4; o++)
        {
            sum += amp * Noise(x, y, seed + o * 101);
            x *= 2;
            y *= 2;
            amp *= 0.5;
        }
        return sum;
    }

    private static double Noise(double x, double y, int seed)
    {
        int xi = (int)Math.Floor(x), yi = (int)Math.Floor(y);
        double fx = x - xi, fy = y - yi;
        double u = fx * fx * (3 - 2 * fx), v = fy * fy * (3 - 2 * fy);
        double a = Hash(xi, yi, seed), b = Hash(xi + 1, yi, seed), c = Hash(xi, yi + 1, seed), d = Hash(xi + 1, yi + 1, seed);
        return (a + (b - a) * u) * (1 - v) + (c + (d - c) * u) * v;
    }

    private static double Hash(int x, int y, int seed)
    {
        unchecked
        {
            uint h = (uint)(x * 374761393 + y * 668265263 + seed * 2147483647);
            h = (h ^ (h >> 13)) * 1274126177;
            h ^= h >> 16;
            return h / (double)uint.MaxValue * 2 - 1;
        }
    }
}
