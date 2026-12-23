using SkiaSharp;

namespace Ripieno.Player.Controls.Organ3D;

/// <summary>Writing the pictures drawn from the 3D (only the 3D build draws them).</summary>
internal static partial class PictureDiskCache
{
    public static void Save(string file, Shot3D picture)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            bool jpeg = file.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase);
            var info = new SKImageInfo(picture.Width, picture.Height, SKColorType.Bgra8888, SKAlphaType.Unpremul);
            using var image = SKImage.FromPixelCopy(info, picture.Pixels, picture.Width * 4);
            using var data = image.Encode(jpeg ? SKEncodedImageFormat.Jpeg : SKEncodedImageFormat.Png, jpeg ? 93 : 100);
            // written beside and moved: a program closed half way never leaves half a picture under the real name
            using (var stream = File.Create(file + ".tmp")) data.SaveTo(stream);
            File.Move(file + ".tmp", file, true);
        }
        catch (Exception) { } // no disk cache: the next session draws it again
    }
}
