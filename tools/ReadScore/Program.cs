using Ripieno.Reader;
using SkiaSharp;

// ReadScore <page.png|jpg> [--figura out.png] [--xml out.musicxml] [--dettagli]: what Ripieno's own reader finds on the page, bar by bar,
// and the page with the reading drawn over it.
// ReadScore --banco <folder>: every picture in <folder>\pagine read, results in <folder>\letture and <folder>anco.txt.
if (args.Length == 0)
{
    Console.Error.WriteLine("ReadScore <pagina.png> [--figura controllo.png]");
    return 1;
}
if (args[0] == "--banco" && args.Length > 1) return Bench.Run(args[1]);
// ReadScore --libro <folder> [--figure p032,p051]: light round over a whole book (table + listings only), see Book.cs
if (args[0] == "--libro" && args.Length > 1) return Book.Run(args[1], args);
using var bitmap = SKBitmap.Decode(args[0]) ?? throw new InvalidDataException("Non riesco a leggere l'immagine " + args[0]);
// --perche x y: why the head candidates near that place were taken or not
int why = Array.IndexOf(args, "--perche");
if (why >= 0 && why + 2 < args.Length) PageReading.Probe = (double.Parse(args[why + 1], System.Globalization.CultureInfo.InvariantCulture), double.Parse(args[why + 2], System.Globalization.CultureInfo.InvariantCulture));
var page = PageReading.Read(bitmap);
Console.OutputEncoding = System.Text.Encoding.UTF8;
Console.Write(page.Describe(details: args.Contains("--dettagli")));
// --pezzi x0 x1: the pieces of ink (staff lines removed) between two columns, to see why a sign was not taken
int pieces = Array.IndexOf(args, "--pezzi");
if (pieces >= 0 && pieces + 2 < args.Length)
    foreach (var b in page.Clean.Blobs().Where(b => b.X >= int.Parse(args[pieces + 1]) && b.X <= int.Parse(args[pieces + 2])).OrderBy(b => b.Y))
        Console.WriteLine($"  pezzo x {b.Left}..{b.Right} y {b.Top}..{b.Bottom} largo {b.Width} alto {b.Height} area {b.Area}");
// --archi: the arcs (ties and slurs) the reader saw, system by system
if (args.Contains("--archi"))
    for (int s = 0; s < page.Systems.Count; s++)
        foreach (var a in page.Systems[s].Arcs.OrderBy(a => a.Left))
            Console.WriteLine($"  arco sistema {s + 1}: x {a.Left}..{a.Right} y {a.Top}..{a.Bottom} centro {a.Y:0}");
// The piece put together (bars, voices, lengths made to add up), and its MusicXML
var piece = Piece.From([page]);
Console.Write(piece.Describe(places: true));
int xml = Array.IndexOf(args, "--xml");
if (xml >= 0 && xml + 1 < args.Length) piece.ToMusicXml(Path.GetFileNameWithoutExtension(args[0])).Save(args[xml + 1]);
int figure = Array.IndexOf(args, "--figura");
if (figure >= 0 && figure + 1 < args.Length)
{
    using var picture = page.Picture();
    using var data = picture.Encode(SKEncodedImageFormat.Png, 90);
    using var file = File.Create(args[figure + 1]);
    data.SaveTo(file);
}
return 0;
