using SkiaSharp;

namespace Ripieno.Player.Controls.Organ3D;

/// <summary>
/// The 3D console drawn as a still picture, with no window (1 Dec 2026, in place of the HelixToolkit renderer, which was
/// DirectX 11 and Windows only): for the small pictures of the look page and the checks of --temi. One engine of
/// Ripieno's own renderer (<see cref="Rust3D"/>) serves every picture, one at a time, started the first time it is asked.
/// </summary>
public static class Offscreen3D
{
    private static readonly object Gate = new();
    private static Rust3D? _engine;
    private static string? _failed;

    /// <summary>Drawn this many times larger and scaled down: smooth edges and fine grain as in a photograph.</summary>
    private const int Supersample = 2;

    /// <param name="zoom">0 = the keys and the pedalboard fill the picture, 1 = everything in the model.</param>
    /// <param name="supersample">1 for the small pictures of the look page: four times less work, no difference at that size.</param>
    /// <param name="contact">False: no contact shading (the pictures that must be the same with or without it).</param>
    public static Shot3D Render(ConsoleModel3D console, double tilt, int width, int height, double zoom = 1, int supersample = Supersample,
        double yaw = 0, Vector3D pan = default, bool contact = true)
    {
        lock (Gate)
        {
            var engine = Engine();
            int w = width * supersample, h = height * supersample;
            Shot3D shot;
            try
            {
                engine.Load(console);
                engine.ShowNear(zoom);
                engine.SetQuality(contact ? Quality3D.Full : new Quality3D { ContactShadows = false });
                shot = engine.Render(Camera3D.For(console, zoom, tilt, w / (double)h, yaw, pan), w, h);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // An engine that failed (the graphics card went away, its driver started again) is not asked again: the
                // next picture starts a new one (7 Dec 2026: the dead one was kept as long as Ripieno stayed open)
                _engine = null;
                try { engine.Dispose(); }
                catch (Exception) { }
                throw;
            }
            if (supersample == 1) return shot;
            // scaled down: every pixel the mean of the ones it covers
            using var big = new SKBitmap();
            var info = new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Unpremul);
            unsafe
            {
                fixed (byte* p = shot.Pixels)
                {
                    big.InstallPixels(info, (nint)p, w * 4);
                    using var small = big.Resize(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Unpremul),
                        new SKSamplingOptions(SKCubicResampler.Mitchell));
                    return Shot3D.Of(small);
                }
            }
        }
    }

    /// <summary>The graphics card the pictures are drawn with ("" before the first).</summary>
    public static string Card { get { lock (Gate) return _engine?.Card ?? ""; } }

    private static Rust3D Engine()
    {
        if (_engine != null) return _engine;
        if (_failed != null) throw new InvalidOperationException("3D: " + _failed);
        _engine = Rust3D.Start(out string error);
        if (_engine == null) throw new InvalidOperationException("3D: " + (_failed = error));
        return _engine;
    }
}

/// <summary>A picture drawn by the 3D: blue-green-red-alpha pixels, not premultiplied, row after row.</summary>
public sealed record Shot3D(int Width, int Height, byte[] Pixels)
{
    internal static Shot3D Of(SKBitmap bitmap)
    {
        using var bgra = bitmap.ColorType == SKColorType.Bgra8888 && bitmap.AlphaType != SKAlphaType.Premul ? null
            : bitmap.Copy(SKColorType.Bgra8888);
        var source = bgra ?? bitmap;
        var pixels = new byte[source.Width * source.Height * 4];
        for (int y = 0; y < source.Height; y++)
            System.Runtime.InteropServices.Marshal.Copy(source.GetPixels() + y * source.RowBytes, pixels, y * source.Width * 4, source.Width * 4);
        return new Shot3D(source.Width, source.Height, pixels);
    }

    /// <summary>The part of the picture inside <paramref name="crop"/>.</summary>
    public Shot3D Crop(global::Avalonia.PixelRect crop)
    {
        var pixels = new byte[crop.Width * crop.Height * 4];
        for (int y = 0; y < crop.Height; y++)
            Array.Copy(Pixels, ((crop.Y + y) * Width + crop.X) * 4, pixels, y * crop.Width * 4, crop.Width * 4);
        return new Shot3D(crop.Width, crop.Height, pixels);
    }

    /// <summary>The picture as Avalonia shows it.</summary>
    public global::Avalonia.Media.Imaging.Bitmap ToBitmap() => Paint.Bitmap(Width, Height, Pixels);
}
