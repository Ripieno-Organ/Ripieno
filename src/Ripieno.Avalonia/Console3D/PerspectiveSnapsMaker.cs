using Ripieno.Player.Themes;
using SkiaSharp;

namespace Ripieno.Player.Controls.Organ3D;

/// <summary>
/// The small pictures of the kits in perspective (28 Nov 2026, user: «le anteprime delle prospettive sono quelle vecchie che
/// voglio eliminare … prevedi 1,2,3,4,5 … falle in jpg per occupare poco, un massimo di 1 mega»): every kit's manuals,
/// from one to five, and every pedalboard of the kits, drawn once by Ripieno's own 3D as the live console shows them
/// (same model, same tilt, cut to the model), then shrunk and saved as JPEG in <c>PerspectiveSnaps</c> of the sources.
/// Made with <c>Ripieno.exe --temi &lt;folder&gt; --anteprime-prospettiva</c>; read by <see cref="PerspectiveSnaps"/>.
/// </summary>
internal static class PerspectiveSnapsMaker
{
    /// <summary>Drawn large and shrunk (smooth edges); as wide as the live keyboards stand on a full-HD console; WebP with transparency.</summary>
    private const int RenderWidth = 2600, Width = 1100, Quality = 85;

    /// <summary>The proportions (width / height) the model covers seen from its camera: what the live place gets in the console.</summary>
    internal static double ShapeOf(ConsoleModel3D model, double tilt)
    {
        const double probe = 2.0;
        var corners = new List<System.Numerics.Vector3>();
        LiveKeys3D.Gather(model.Model, Matrix3D.Identity, corners);
        var camera = Rust3D.ViewProjection(Camera3D.For(model, 0, tilt, probe), probe);
        double x0 = 1, y0 = 1, x1 = -1, y1 = -1;
        foreach (var c in corners)
        {
            var v = System.Numerics.Vector4.Transform(new System.Numerics.Vector4(c, 1), camera);
            if (v.W <= 0) continue;
            x0 = Math.Min(x0, v.X / v.W); x1 = Math.Max(x1, v.X / v.W);
            y0 = Math.Min(y0, v.Y / v.W); y1 = Math.Max(y1, v.Y / v.W);
        }
        return y1 > y0 && x1 > x0 ? Math.Clamp((x1 - x0) * probe / (y1 - y0), 1.0, 6.0) : probe;
    }

    /// <summary>The pedalboard's place in the console is cut to about a fifth of its height: about 3 times as wide as high.</summary>
    internal const double PedalPlaceAspect = 3.0;

    public static int Make(string outDir, Action<string> say)
    {
        using var rust = Rust3D.Start(out string error);
        if (rust == null) { say("anteprime: il 3D non parte: " + error); return 1; }
        Directory.CreateDirectory(outDir);
        long total = 0;
        int made = 0;
        void Save(ConsoleModel3D model, double tilt, string file, double? fixedAspect = null)
        {
            rust.Load(model);
            rust.ShowNear(0);
            // The live 3D is aimed for a place with the model's own proportions (manuals) or the cut place of the pedalboard
            // (about 3:1), and the perspective depends on them: the picture is made for the same, or it differs from the 3D
            // that replaces it (28 Nov 2026, user: «si vede la differenza»)
            double aspect = fixedAspect ?? ShapeOf(model, tilt);
            var pose = Camera3D.For(model, 0, tilt, aspect);
            int h = (int)(RenderWidth / aspect);
            // twice, on black and on white: what changes between the two is the see-through part (alpha), what is drawn
            // on black is the colour already multiplied by it
            rust.SetGround(0, 0, 0);
            var shot = rust.Render(pose, RenderWidth, h);
            rust.SetGround(255, 255, 255);
            var white = rust.Render(pose, RenderWidth, h);
            for (int i = 0; i < shot.Pixels.Length; i += 4)
            {
                int seen = 0;
                for (int c = 0; c < 3; c++) seen = Math.Max(seen, white.Pixels[i + c] - shot.Pixels[i + c]);
                byte alpha = (byte)Math.Clamp(255 - seen, 0, 255);
                for (int c = 0; c < 3; c++) shot.Pixels[i + c] = Math.Min(shot.Pixels[i + c], alpha);
                shot.Pixels[i + 3] = alpha;
            }
            // only the rectangle the model covers, as LiveKeys3D.LayIn shows it
            var corners = new List<System.Numerics.Vector3>();
            LiveKeys3D.Gather(model.Model, Matrix3D.Identity, corners);
            var camera = Rust3D.ViewProjection(pose, aspect);
            double x0 = 1, y0 = 1, x1 = -1, y1 = -1;
            foreach (var c in corners)
            {
                var v = System.Numerics.Vector4.Transform(new System.Numerics.Vector4(c, 1), camera);
                if (v.W <= 0) continue;
                x0 = Math.Min(x0, v.X / v.W); x1 = Math.Max(x1, v.X / v.W);
                y0 = Math.Min(y0, v.Y / v.W); y1 = Math.Max(y1, v.Y / v.W);
            }
            int px0 = Math.Clamp((int)Math.Floor((x0 + 1) / 2 * RenderWidth), 0, RenderWidth - 1);
            int px1 = Math.Clamp((int)Math.Ceiling((x1 + 1) / 2 * RenderWidth), px0 + 1, RenderWidth);
            int py0 = Math.Clamp((int)Math.Floor((1 - y1) / 2 * h), 0, h - 1);
            int py1 = Math.Clamp((int)Math.Ceiling((1 - y0) / 2 * h), py0 + 1, h);
            var cut = shot.Crop(new global::Avalonia.PixelRect(px0, py0, px1 - px0, py1 - py0));
            using var source = new SKBitmap(new SKImageInfo(cut.Width, cut.Height, SKColorType.Bgra8888, SKAlphaType.Premul));
            System.Runtime.InteropServices.Marshal.Copy(cut.Pixels, 0, source.GetPixels(), cut.Pixels.Length);
            int w = Math.Min(Width, cut.Width), sh = Math.Max(1, (int)Math.Round(cut.Height * (double)w / cut.Width));
            using var small = source.Resize(new SKImageInfo(w, sh, SKColorType.Bgra8888, SKAlphaType.Premul), new SKSamplingOptions(SKCubicResampler.Mitchell));
            using var data = small.Encode(SKEncodedImageFormat.Webp, Quality);
            string path = Path.Combine(outDir, file);
            File.WriteAllBytes(path, data.ToArray());
            total += data.Size;
            made++;
            say($"  {file}  {w}x{sh}  {data.Size / 1024} KB");
        }
        foreach (var kit in KeyboardTheme.Kits)
        {
            var look = ConsoleLook3D.All.FirstOrDefault(l => l.Name == kit.PerspectiveLook) ?? ConsoleLook3D.All[0];
            for (int n = 1; n <= PerspectiveSnaps.MaxManuals; n++)
                Save(new ConsoleModel3D(n, look, null, 36, 96), kit.PerspectiveTilt, PerspectiveSnaps.ManualsFile(kit.PerspectiveLook!, n));
        }
        foreach (var p in PedalboardTheme.Kits)
        {
            var look = ConsoleLook3D.All.FirstOrDefault(l => l.Name == p.Kit) ?? ConsoleLook3D.All[0];
            Save(new ConsoleModel3D(0, look, pedals: Pedalboard3DTheme.Named(p.PerspectivePedals).Make(36, 67)), p.PerspectiveTilt, PerspectiveSnaps.PedalsFile(p.PerspectivePedals!), PedalPlaceAspect);
        }
        say($"anteprime: {made} immagini, {total / 1024} KB in tutto, in {outDir}");
        return 0;
    }
}
