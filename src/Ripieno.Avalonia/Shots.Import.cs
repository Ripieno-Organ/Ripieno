using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using Ripieno.Avalonia.Pages;
using Ripieno.Player;
using Ripieno.Player.Views;
using SkiaSharp;

namespace Ripieno.Avalonia;

/// <summary>The import of scores in the shots: the scan page in its states, the first question, and a real window driven by hand.</summary>
internal static partial class Shots
{
    private static string ImportSamples => Path.Combine(Path.GetTempPath(), "RipienoScatti", "Scansioni");

    /// <summary>
    /// A page of «music» written once in the temporary folder: <paramref name="systems"/> groups of five lines under a title;
    /// <paramref name="twoPages"/> = two book pages side by side, as hymn books are scanned.
    /// </summary>
    internal static string SamplePage(string name, int systems, bool twoPages = false)
    {
        Directory.CreateDirectory(ImportSamples);
        string path = Path.Combine(ImportSamples, name + ".png");
        if (File.Exists(path)) return path;
        int pageWidth = 1240, width = twoPages ? pageWidth * 2 : pageWidth, height = 1754;   // A4 at 150 dpi
        using var bitmap = new SKBitmap(width, height);
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(SKColors.White);
            using var line = new SKPaint { Color = SKColors.Black, StrokeWidth = 2, IsAntialias = true };
            using var font = new SKFont(Ripieno.Player.Controls.RipienoFonts.Skia(Ripieno.Player.Controls.RipienoFonts.Titles), 56);
            for (int side = 0; side < (twoPages ? 2 : 1); side++)
            {
                float left = side * pageWidth;
                canvas.DrawText(twoPages ? $"Canto {side + 1}" : name, left + 100, 110, font, line);
                for (int g = 0; g < systems; g++)
                    for (int l = 0; l < 5; l++)
                    {
                        float y = 220 + g * 260 + l * 18;
                        canvas.DrawLine(left + 100, y, left + pageWidth - 100, y, line);
                    }
            }
        }
        using var data = SKImage.FromBitmap(bitmap).Encode(SKEncodedImageFormat.Png, 100);
        File.WriteAllBytes(path, data.ToArray());
        return path;
    }

    /// <summary>A TIFF as a scanner writes it: RGB with LZW, or one bit per pixel with CCITT group 4.</summary>
    private static void WriteTiff(SKBitmap source, string path, bool bilevel)
    {
        using var tiff = BitMiracle.LibTiff.Classic.Tiff.Open(path, "w");
        int w = source.Width, h = source.Height;
        tiff.SetField(BitMiracle.LibTiff.Classic.TiffTag.IMAGEWIDTH, w);
        tiff.SetField(BitMiracle.LibTiff.Classic.TiffTag.IMAGELENGTH, h);
        tiff.SetField(BitMiracle.LibTiff.Classic.TiffTag.PLANARCONFIG, BitMiracle.LibTiff.Classic.PlanarConfig.CONTIG);
        tiff.SetField(BitMiracle.LibTiff.Classic.TiffTag.ROWSPERSTRIP, h);
        if (bilevel)
        {
            tiff.SetField(BitMiracle.LibTiff.Classic.TiffTag.BITSPERSAMPLE, 1);
            tiff.SetField(BitMiracle.LibTiff.Classic.TiffTag.SAMPLESPERPIXEL, 1);
            tiff.SetField(BitMiracle.LibTiff.Classic.TiffTag.PHOTOMETRIC, BitMiracle.LibTiff.Classic.Photometric.MINISWHITE);
            tiff.SetField(BitMiracle.LibTiff.Classic.TiffTag.COMPRESSION, BitMiracle.LibTiff.Classic.Compression.CCITTFAX4);
        }
        else
        {
            tiff.SetField(BitMiracle.LibTiff.Classic.TiffTag.BITSPERSAMPLE, 8);
            tiff.SetField(BitMiracle.LibTiff.Classic.TiffTag.SAMPLESPERPIXEL, 3);
            tiff.SetField(BitMiracle.LibTiff.Classic.TiffTag.PHOTOMETRIC, BitMiracle.LibTiff.Classic.Photometric.RGB);
            tiff.SetField(BitMiracle.LibTiff.Classic.TiffTag.COMPRESSION, BitMiracle.LibTiff.Classic.Compression.LZW);
        }
        var row = new byte[bilevel ? (w + 7) / 8 : w * 3];
        for (int y = 0; y < h; y++)
        {
            Array.Clear(row);
            for (int x = 0; x < w; x++)
            {
                var c = source.GetPixel(x, y);
                if (!bilevel) { row[x * 3] = c.Red; row[x * 3 + 1] = c.Green; row[x * 3 + 2] = c.Blue; }
                else if (c.Red + c.Green + c.Blue < 384) row[x / 8] |= (byte)(0x80 >> (x % 8));   // 1 = black (min-is-white)
            }
            tiff.WriteScanline(row, y);
        }
    }

    private static string ScanOutput =>Path.Combine(Path.GetTempPath(), "RipienoScatti", "Tagli");

    private static ScanCropperPage Cropper(IReadOnlyList<string> pages) =>
        new(null, pages, ScanOutput, Path.GetFileName(pages[0]), ScanCropperPage.FirstPage(pages[0])!, _ => { });

    /// <summary>The import's pages: the scan page choosing, a rectangle shown alone, a book leafed, two pages side by side, the first question.</summary>
    private static (string Name, Func<Control> Make)[] ImportPages() =>
    [
        ("scansione - scegli", () => new PageHost(Cropper([SamplePage("Magnificat", 5)]).View)),
        ("scansione - riquadro da confermare", () =>
        {
            var page = Cropper([SamplePage("Magnificat", 5)]);
            page.Draw(new Point(0.05, 0.03), new Point(0.95, 0.5));
            return new PageHost(page.View);
        }),
        ("scansione - libro di pagine", () =>
        {
            var page = Cropper([SamplePage("Pagina 1", 4), SamplePage("Pagina 2", 5), SamplePage("Pagina 3", 3), SamplePage("Pagina 4", 4), SamplePage("Pagina 5", 2), SamplePage("Pagina 6", 5)]);
            page.Draw(new Point(0.1, 0.1), new Point(0.9, 0.6));
            page.ButtonNamed(ScanChoice.NextPageButton.Text)!.RaiseEvent(new global::Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            return new PageHost(page.View);
        }),
        ("scansione - due pagine", () => new PageHost(Cropper([SamplePage("Due canti", 5, twoPages: true)]).View)),
        ("importa - canto o solo musica", () =>
        {
            var (title, message, answers) = ScoreImport.KindQuestion;
            return Over(TouchChoice.AskContent(title, message, answers, _ => { }));
        }),
    ];

    /// <summary>
    /// The import really driven over a window: a rectangle drawn and «Leggi questo» gives one cut of the size drawn; a
    /// .cantoRipieno brought twice into a folder takes «nome (2)»; a «Solo musica» MIDI is saved as a confirmed piece.
    /// What the pictures cannot tell.
    /// </summary>
    private static async Task ImportWorks()
    {
        var window = new Window
        {
            Width = 1280, Height = 720, ShowInTaskbar = false, ShowActivated = false,
            WindowStartupLocation = WindowStartupLocation.Manual, Position = Away, Opacity = 0,   // never seen: the office PC is the user's desktop
            Content = new PageHost(new Border { Background = Look.Ground }),
        };
        window.Show();
        await Task.Delay(200);
        static void Press(Window window, string text) =>
            window.GetVisualDescendants().OfType<Button>().Last(b => Equals(b.Content, text) && b.IsEffectivelyVisible)
                .RaiseEvent(new global::Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));

        // «Non serve scompattare»: «Va bene» alone goes on and keeps nothing, with the tick on it is kept
        var kept = new List<bool>();
        foreach (bool tick in new[] { false, true })
        {
            bool off = false;
            var notice = TouchChoice.TellUntilTicked(window, Ripieno.Player.Services.OrganImportFlow.NoUnpackingTitle, Ripieno.Player.Services.OrganImportFlow.NoUnpackingText, () => off = true);
            await Task.Delay(100);
            window.GetVisualDescendants().OfType<CheckBox>().Last(c => c.IsEffectivelyVisible).IsChecked = tick;
            Press(window, L.T("Va bene"));
            kept.Add(await notice && off == tick);
        }
        Console.WriteLine($"avviso con la spunta: senza {kept[0]}, con {kept[1]}: {(kept.All(k => k) ? "ok" : "SBAGLIATO")}");

        // The scan page: a rectangle, shown alone, read
        string output = Path.Combine(ScanOutput, "prova-" + Guid.NewGuid().ToString("N"));
        var asked = ScanCropperPage.AskPages(window, [SamplePage("Magnificat", 5)], output, "Magnificat.png");
        await Task.Delay(300);
        var page = window.GetVisualDescendants().OfType<Control>().Select(c => c.Tag).OfType<ScanCropperPage>().FirstOrDefault();
        page?.Draw(new Point(0.05, 0.03), new Point(0.95, 0.5));
        await Task.Delay(100);
        bool alone = page?.Choice.Confirming == true;
        Press(window, page?.Choice.ReadThisButton.Text ?? "Leggi questo");
        var cuts = await asked;
        int cutWidth = 0;
        if (cuts is [var cut]) using (var b = new Bitmap(cut)) cutWidth = b.PixelSize.Width;
        // 0.9 of 1240 px drawn = 1116, kept as drawn (no enlargement since 3 Dec 2026: it lost the organ's right hand)
        bool cutOk = alone && cuts?.Count == 1 && cutWidth == 1116;
        Console.WriteLine($"scansione sopra una finestra: riquadro da solo {(alone ? "sì" : "NO")}, ritagli {cuts?.Count ?? 0} largo {cutWidth} px: {(cutOk ? "ok" : "SBAGLIATO")}");

        // A canto brought twice: the second takes the next free name; a «Solo musica» MIDI saved as a confirmed piece
        string root = Path.Combine(Path.GetTempPath(), "RipienoScatti", "Importa-" + Guid.NewGuid().ToString("N"));
        string target = Path.Combine(root, "Comunione");
        Directory.CreateDirectory(target);
        string canto = Path.Combine(root, "Santo.cantoRipieno");
        File.WriteAllText(canto, "");
        string? first = await ScoreImportFlow.Run(window, target, canto);
        string? second = await ScoreImportFlow.Run(window, target, canto);
        string midi = Path.Combine(root, "Toccata.mid");
        var events = new NAudio.Midi.MidiEventCollection(0, 480);
        events.AddEvent(new NAudio.Midi.NoteOnEvent(0, 1, 60, 90, 1920), 0);
        events.AddEvent(new NAudio.Midi.NoteEvent(1920, 1, NAudio.Midi.MidiCommandCode.NoteOff, 60, 0), 0);
        events.AddEvent(new NAudio.Midi.MetaEvent(NAudio.Midi.MetaEventType.EndTrack, 0, 1920), 0);
        NAudio.Midi.MidiFile.Export(midi, events);
        var piece = ScoreImportFlow.Run(window, target, midi);
        await Task.Delay(300);
        Press(window, L.T("Solo musica"));
        string? saved = await piece;
        bool namesOk = first == Path.Combine(target, "Santo.cantoRipieno") && second == Path.Combine(target, "Santo (2).cantoRipieno");
        bool pieceOk = saved == Path.Combine(target, "Toccata.cantoRipieno") && File.Exists(saved)
            && Ripieno.Player.Engine.Liturgy.CantoPackage.LoadCanto(saved)?.MusicOnly == true;
        int layers = window.Content is Panel p ? p.Children.Count : 1;
        Console.WriteLine($"importa sopra una finestra: nomi {Path.GetFileName(first)}, {Path.GetFileName(second)}, solo musica {Path.GetFileName(saved)}, strati rimasti {layers}: {(namesOk && pieceOk && layers == 1 ? "ok" : "SBAGLIATO")}");
        window.Close();

        // A scanned PDF of two pages drawn page by page (PDFium, the shared PdfPages.cs, written gray by the Avalonia twin)
        string pdf = Path.Combine(root, "libro.pdf");
        using (var stream = File.Create(pdf))
        using (var document = SKDocument.CreatePdf(stream))
            foreach (string sample in new[] { SamplePage("Pagina 1", 4), SamplePage("Pagina 2", 5) })
            {
                using var picture = SKBitmap.Decode(sample);
                var canvas = document.BeginPage(595, 842);   // A4 in points
                canvas.DrawBitmap(picture, new SKRect(0, 0, 595, 842));
                document.EndPage();
            }
        var drawn = await ScoreImport.DrawPdfPages(pdf, root, new Progress<double>(), default);
        var sizes = drawn.Select(d => { using var b = SKBitmap.Decode(d); return (b.Width, b.Height, b.ColorType); }).ToList();
        bool pdfOk = sizes.Count == 2 && sizes.All(s => Math.Abs(s.Width - 2479) <= 2 && Math.Abs(s.Height - 3508) <= 2 && s.ColorType == SKColorType.Gray8);
        Console.WriteLine($"PDF scansionato disegnato: {string.Join(", ", sizes.Select(s => $"{s.Width}x{s.Height} {s.ColorType}"))}: {(pdfOk ? "ok" : "SBAGLIATO")}");

        // TIFF scans (20 Nov 2026): colour with LZW and black-and-white CCITT G4 as scanners write them, opened, shown and cut
        foreach (bool bilevel in new[] { false, true })
        {
            string tif = Path.Combine(root, bilevel ? "scansione-g4.tif" : "scansione-lzw.tif");
            using (var sample = SKBitmap.Decode(SamplePage("Magnificat", 5))) WriteTiff(sample, tif, bilevel);
            using var shown = Ripieno.Player.Services.SkiaPictures.Open(tif);
            using var scan = SkiaScanPicture.Load(tif);
            var size = Ripieno.Player.Engine.Layout.ImageFileSize.Of(tif);
            byte[] gray = scan.Gray();
            int dark = gray.Count(g => g < 128);
            bool tiffOk = shown.PixelSize.Width == 1240 && scan.Width == 1240 && scan.Height == 1754 && size == (1240, 1754)
                && dark > 1000 && dark < gray.Length / 4 && ScanCropperPage.FirstPage(tif) != null;
            Console.WriteLine($"TIFF {(bilevel ? "bianco e nero G4" : "a colori LZW")}: {scan.Width}x{scan.Height}, misura letta {size}, punti scuri {dark}: {(tiffOk ? "ok" : "SBAGLIATO")}");
        }
        try { Directory.Delete(root, true); Directory.Delete(output, true); } catch (IOException) { }
    }
}
