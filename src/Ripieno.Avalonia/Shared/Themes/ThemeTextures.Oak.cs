
namespace Ripieno.Player.Themes;

/// <summary>
/// Oak drawn to look like a photograph of a stained oak board (25 Nov 2026, the user: «più realistici», the
/// ibfor.com finishes RO-01..RO-10 as models). No photo is shipped: the photos were only measured, and the grain is
/// built from what was measured on them:
/// - fibres 1-2 px across and tens of pixels along, light and dark ones side by side (columns every 1.3 px);
/// - pores filled with stain: crisp dark dashes, median 22 px long, a few hundred at most, every 2 px across;
/// - long soft bands along the board and a slow sway of the fibres together;
/// - the spread of the brightness has the photos' shape (a longer dark tail), its width is the finish's contrast;
/// - in the dark parts the weakest channel falls most, so stained oak warms where it is dark (gamma per channel).
/// The picture repeats seamlessly both ways, so it is laid as tiles at one pixel per pixel, never stretched.
/// </summary>
public static partial class ThemeTextures
{
    private static readonly Dictionary<(Color, double, bool), Bitmap> _oaks = new();

    /// <summary>Side of the oak tile across the grain; along the grain it is twice as long.</summary>
    public const int OakAcross = 512, OakAlong = 1024;

    /// <summary>Normalised spread of log-brightness measured on the photos (33 quantiles from darkest to lightest).</summary>
    private static readonly double[] OakShape =
    [
        -3.0, -2.081, -1.642, -1.369, -1.166, -0.994, -0.847, -0.726, -0.604, -0.500, -0.403, -0.316, -0.225, -0.145, -0.059, 0.018,
        0.093, 0.169, 0.247, 0.319, 0.397, 0.473, 0.548, 0.627, 0.708, 0.793, 0.884, 0.981, 1.094, 1.220, 1.380, 1.612, 2.0,
    ];

    /// <summary>
    /// Oak of the given mean colour. <paramref name="contrast"/> = spread of the log-brightness (0.03 bleached .. 0.3
    /// wengé); 0 = from the colour, darker stains show more grain.
    /// </summary>
    /// <param name="vertical">Grain running top to bottom (jambs); otherwise left to right.</param>
    public static Bitmap OakOf(Color colour, double contrast = 0, bool vertical = false)
    {
        var key = (colour, contrast, vertical);
        lock (_oaks) if (_oaks.TryGetValue(key, out var cached)) return cached;
        int w = vertical ? OakAcross : OakAlong, h = vertical ? OakAlong : OakAcross;
        var tile = Freeze(w, h, OakPixels(colour, contrast, vertical, w, h, keep: true)!);
        lock (_oaks) return _oaks[key] = tile;
    }

    /// <summary>
    /// Makes the tile now if this PC has not got it on disk yet, without keeping it in memory (27 Nov 2026, user: the
    /// themes with wood «ci vuole un po a caricarli»): Ripieno calls it for every oak theme in the background at its
    /// start, so the first time a theme is shown its tiles are only read.
    /// </summary>
    public static void PrepareOak(Color colour, double contrast = 0, bool vertical = false) =>
        OakPixels(colour, contrast, vertical, vertical ? OakAcross : OakAlong, vertical ? OakAlong : OakAcross, keep: false);

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, object> OakGates = new();

    /// <summary>
    /// The tile's pixels: read from disk, or made (the grain costs some tenths of a second) and kept there (25 Nov 2026,
    /// user: the backgrounds took long to show). One thread at a time for a tile: who asks while it is being made waits
    /// for it and then reads it. <paramref name="keep"/> false = only make sure it is on disk (null when it already was).
    /// </summary>
    private static byte[]? OakPixels(Color colour, double contrast, bool vertical, int w, int h, bool keep)
    {
        string file = OakFile(colour, contrast, vertical);
        lock (OakGates.GetOrAdd(file, _ => new object()))
        {
            try
            {
                if (File.Exists(file) && new FileInfo(file).Length == (long)w * h * 4)
                    return keep ? File.ReadAllBytes(file) : null;
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            var made = MakeOak(colour, contrast, vertical, w, h);
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                string temp = file + ".tmp";
                File.WriteAllBytes(temp, made);
                File.Move(temp, file, overwrite: true);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            return made;
        }
    }

    /// <summary>Bump when the grain changes: older files are then ignored.</summary>
    private const int OakFormat = 1;

    private static string OakFile(Color colour, double contrast, bool vertical) => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Ripieno", "Cache", $"rovere-{OakFormat}",
        string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{colour.R:X2}{colour.G:X2}{colour.B:X2}-{contrast:0.###}-{(vertical ? "v" : "o")}.bgra"));

    private static byte[] MakeOak(Color colour, double contrast, bool vertical, int w, int h)
    {
        double lum = 0.3 * colour.R + 0.59 * colour.G + 0.11 * colour.B;
        double spread = contrast > 0 ? contrast : Math.Clamp(0.17 * Math.Pow(110 / Math.Max(lum, 1), 1.1), 0.03, 0.32);
        var grain = OakGrain(OakAcross, OakAlong, seed: colour.R * 7 + colour.G * 13 + colour.B * 29 + 5);
        double[] gamma = [Gamma(colour.R), Gamma(colour.G), Gamma(colour.B)];
        double Gamma(byte c) => Math.Pow(lum / Math.Max((int)c, 1), 0.75);

        // brightness factor around 1 (mean 1), then each channel bent by its own gamma
        var factor = new double[grain.Length];
        double sum = 0;
        for (int i = 0; i < grain.Length; i++) sum += factor[i] = Math.Exp(grain[i] * spread);
        double mean = sum / grain.Length;

        var pixels = new byte[w * h * 4];
        for (int a = 0; a < OakAlong; a++)
            for (int c = 0; c < OakAcross; c++)
            {
                double f = factor[a * OakAcross + c] / mean;
                int i = vertical ? (a * w + c) * 4 : (c * w + a) * 4;
                Put(pixels, i, colour.R * Math.Pow(f, gamma[0]), colour.G * Math.Pow(f, gamma[1]), colour.B * Math.Pow(f, gamma[2]));
            }
        return pixels;
    }

    /// <summary>The grain alone: <paramref name="w"/> across, <paramref name="h"/> along, row by row along; values with the photos' spread, sd 1.</summary>
    private static float[] OakGrain(int w, int h, int seed)
    {
        var rng = new Random(seed);
        var bands = Field(rng, w, h, 160, 4);
        var wide = Field(rng, w, h, 220, 25);
        for (int i = 0; i < bands.Length; i++) bands[i] += 0.6f * wide[i];
        Normalise(bands);
        var sway = Field(rng, w, h, 90, 10);
        for (int i = 0; i < sway.Length; i++) sway[i] *= 2.2f;
        var common = Curve(rng, h, 200, 2.0);

        // fibres: light and dark streaks along each column, averaged where columns overlap
        var fibres = new float[w * h];
        var weight = new float[w * h];
        var s = new float[h];
        var x = new double[h];
        for (double start = 0; start < w; start += 1.3)
        {
            double x0 = start + (rng.NextDouble() - 0.5) * 0.8;
            Array.Clear(s);
            for (double y = -rng.NextDouble() * 60; y < h;)
            {
                double len = LogNormal(rng, 34, 0.8), d = 0.45 + 0.55 * rng.NextDouble();
                if (rng.NextDouble() < 0.12) d = -0.25 * (0.5 + 0.5 * rng.NextDouble());   // a lighter fibre
                for (int i = (int)Math.Ceiling(y); i < y + len; i++)
                    s[Mod(i, h)] += (float)(-d * Math.Clamp(Math.Sin(Math.PI * (i - y) / len) * 3, 0, 1));
                y += len - Math.Log(1 - rng.NextDouble()) * 10;
            }
            var flicker = Curve(rng, h, 3, 0.05);
            var slow = Curve(rng, h, 30, 0.35);
            var wiggle = Curve(rng, h, 80, 0.5);
            int col = Mod((int)x0, w);
            for (int y = 0; y < h; y++)
            {
                x[y] = x0 + common[y] + sway[y * w + col] + wiggle[y];
                s[y] += (float)(flicker[y] + slow[y]) + 0.5f * bands[y * w + Mod((int)Math.Floor(x[y]), w)];
            }
            Splat(fibres, weight, w, h, s, x, 0.6);
        }
        for (int i = 0; i < fibres.Length; i++) fibres[i] /= Math.Max(weight[i], 1e-6f);
        Normalise(fibres);

        // pores: crisp dark lines laid on top, thicker where the bands are
        var pores = new float[w * h];
        for (double start = 0; start < w; start += 2.0)
        {
            double x0 = start + rng.NextDouble() * 2.0;
            Array.Clear(s);
            for (double y = -rng.NextDouble() * 80; y < h;)
            {
                double len = LogNormal(rng, 22, 0.8), d = 0.4 + 0.6 * rng.NextDouble();
                for (int i = (int)Math.Ceiling(y); i < y + len; i++)
                {
                    int k = Mod(i, h);
                    s[k] = Math.Max(s[k], (float)(d * Math.Clamp(Math.Sin(Math.PI * (i - y) / len) * 4, 0, 1)));
                }
                y += len + LogNormal(rng, 14, 0.9);
            }
            var wiggle = Curve(rng, h, 60, 0.4);
            int col = Mod((int)x0, w);
            for (int y = 0; y < h; y++)
            {
                x[y] = x0 + common[y] + sway[y * w + col] + wiggle[y];
                s[y] *= (float)(0.6 + 0.4 * Math.Tanh(bands[y * w + Mod((int)Math.Floor(x[y]), w)]));
            }
            Splat(pores, null, w, h, s, x, 0.6);
        }

        var grain = new float[w * h];
        for (int i = 0; i < grain.Length; i++) grain[i] = 0.5f * fibres[i] - 2.2f * pores[i];

        // give it the photos' spread: the n-th darkest pixel takes the n-th quantile
        var order = new int[grain.Length];
        for (int i = 0; i < order.Length; i++) order[i] = i;
        Array.Sort((float[])grain.Clone(), order);
        for (int n = 0; n < order.Length; n++)
        {
            double q = (double)n / (order.Length - 1) * (OakShape.Length - 1);
            int lo = Math.Min((int)q, OakShape.Length - 2);
            grain[order[n]] = (float)(OakShape[lo] + (OakShape[lo + 1] - OakShape[lo]) * (q - lo));
        }
        return grain;
    }

    /// <summary>Adds a line of values along the grain at the given (fractional, wrapping) places across, as a thin Gaussian.</summary>
    private static void Splat(float[] into, float[]? weight, int w, int h, float[] values, double[] x, double width)
    {
        double k = 1 / (2 * width * width);
        for (int y = 0; y < h; y++)
        {
            int left = (int)Math.Floor(x[y]);
            for (int dx = -1; dx <= 2; dx++)
            {
                int xr = left + dx;
                float g = (float)Math.Exp(-(xr - x[y]) * (xr - x[y]) * k);
                int i = y * w + Mod(xr, w);
                into[i] += g * values[y];
                if (weight != null) weight[i] += g;
            }
        }
    }

    /// <summary>White noise blurred by about a Gaussian of the given sizes along and across, wrapping both ways; sd 1.</summary>
    private static float[] Field(Random rng, int w, int h, double along, double across)
    {
        var f = new float[w * h];
        for (int i = 0; i < f.Length; i++) f[i] = (float)Normal(rng);
        var row = new float[w];
        for (int y = 0; y < h; y++)
        {
            Array.Copy(f, y * w, row, 0, w);
            Blur(row, across);
            Array.Copy(row, 0, f, y * w, w);
        }
        var column = new float[h];
        for (int c = 0; c < w; c++)
        {
            for (int y = 0; y < h; y++) column[y] = f[y * w + c];
            Blur(column, along);
            for (int y = 0; y < h; y++) f[y * w + c] = column[y];
        }
        Normalise(f);
        return f;
    }

    /// <summary>A slow random curve along the grain, wrapping, with the given sd.</summary>
    private static double[] Curve(Random rng, int n, double size, double sd)
    {
        var f = new float[n];
        for (int i = 0; i < n; i++) f[i] = (float)Normal(rng);
        Blur(f, size);
        Normalise(f);
        var d = new double[n];
        for (int i = 0; i < n; i++) d[i] = f[i] * sd;
        return d;
    }

    /// <summary>Three running means in a ring: close to a Gaussian of sd <paramref name="sigma"/>.</summary>
    private static void Blur(float[] a, double sigma)
    {
        int n = a.Length;
        int r = (int)Math.Round((Math.Sqrt(4 * sigma * sigma + 1) - 1) / 2);   // box 2r+1 wide, three times = variance sigma²
        if (r < 1) return;
        r = Math.Min(r, n / 2 - 1);
        var tmp = new float[n];
        for (int pass = 0; pass < 3; pass++)
        {
            double sum = 0;
            for (int i = -r; i <= r; i++) sum += a[Mod(i, n)];
            for (int i = 0; i < n; i++)
            {
                tmp[i] = (float)(sum / (2 * r + 1));
                sum += a[Mod(i + r + 1, n)] - a[Mod(i - r, n)];
            }
            Array.Copy(tmp, a, n);
        }
    }

    private static void Normalise(float[] a)
    {
        double mean = 0, sq = 0;
        foreach (float v in a) mean += v;
        mean /= a.Length;
        foreach (float v in a) sq += (v - mean) * (v - mean);
        double sd = Math.Sqrt(sq / a.Length);
        if (sd < 1e-12) sd = 1;
        for (int i = 0; i < a.Length; i++) a[i] = (float)((a[i] - mean) / sd);
    }

    private static double Normal(Random rng) => Math.Sqrt(-2 * Math.Log(1 - rng.NextDouble())) * Math.Cos(2 * Math.PI * rng.NextDouble());

    private static double LogNormal(Random rng, double median, double sigma) => median * Math.Exp(sigma * Normal(rng));

    private static int Mod(int i, int n) => ((i % n) + n) % n;
}
