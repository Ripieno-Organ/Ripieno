using System.IO;
using Docnet.Core;
using Docnet.Core.Models;

namespace Ripieno.Player.Services;

/// <summary>
/// The pages of a scanned PDF as pictures (11 Nov 2026, user: «quando sono più pagine in pdf come me le mostri? posso navigare
/// nelle pagine?»): each page drawn by PDFium at 300 dpi, the resolution Audiveris reads a PDF at, and saved as a PNG so the
/// organist can leaf through them, choose the hymn's pages and cut each one like a photo. Shared with the Avalonia program
/// (19 Nov 2026); only the writing of the gray PNG is each program's own (<see cref="WriteGrayPng"/>).
/// </summary>
internal static partial class PdfPages
{
    private const double Dpi = 300;

    /// <summary>How many pages <paramref name="pdf"/> has.</summary>
    public static int Count(string pdf)
    {
        using var reader = DocLib.Instance.GetDocReader(pdf, new PageDimensions(1));
        return reader.GetPageCount();
    }

    /// <summary>
    /// Every page of <paramref name="pdf"/> as «pagina001.png»… in <paramref name="folder"/>, in order; <paramref name="progress"/>
    /// gets the share done. Pages already drawn there are kept (the same PDF opened again).
    /// </summary>
    public static IReadOnlyList<string> Render(string pdf, string folder, IProgress<double>? progress = null, CancellationToken cancel = default)
    {
        Directory.CreateDirectory(folder);
        var pages = new List<string>();
        // PDFium draws at a scale of the page's points: 300 dpi = 300/72
        using var reader = DocLib.Instance.GetDocReader(pdf, new PageDimensions(Dpi / 72));
        int count = reader.GetPageCount();
        for (int i = 0; i < count; i++)
        {
            cancel.ThrowIfCancellationRequested();
            string png = Path.Combine(folder, $"pagina{i + 1:000}.png");
            if (!File.Exists(png))
            {
                using var page = reader.GetPageReader(i);
                int width = page.GetPageWidth(), height = page.GetPageHeight();
                byte[] bgra = page.GetImage();
                // Transparent where nothing is drawn: laid on white, as on paper
                for (int p = 0; p < bgra.Length; p += 4)
                {
                    int a = bgra[p + 3];
                    if (a == 255) continue;
                    bgra[p] = (byte)(bgra[p] * a / 255 + 255 - a);
                    bgra[p + 1] = (byte)(bgra[p + 1] * a / 255 + 255 - a);
                    bgra[p + 2] = (byte)(bgra[p + 2] * a / 255 + 255 - a);
                    bgra[p + 3] = 255;
                }
                // A page of music: one channel, a quarter the size
                string part = png + ".tmp";
                WriteGrayPng(bgra, width, height, Dpi, part);
                File.Move(part, png, overwrite: true);
            }
            pages.Add(png);
            progress?.Report((i + 1.0) / count);
        }
        return pages;
    }

    /// <summary>The page <paramref name="bgra"/> (opaque) written as a gray PNG at <paramref name="path"/>.</summary>
    private static partial void WriteGrayPng(byte[] bgra, int width, int height, double dpi, string path);
}
