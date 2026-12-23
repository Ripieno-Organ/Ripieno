using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Graphics;

namespace Ripieno.Player.Engine.Score.Pdf;

/// <summary>
/// Reads a score PDF exported by MuseScore (5 Nov 2026, user: Audiveris was not reliable enough on the parish hymns).
/// Such a PDF is not a picture: every notehead, rest, clef, accidental, dot and flag is a character of a SMuFL music
/// font (Leland, Bravura) at an exact position, and staff lines, stems, barlines, beams, ties and lyric hyphens are
/// vector lines. Nothing is recognised from pixels, so nothing is invented: a note is there because MuseScore drew it.
/// Time comes from MuseScore's layout: simultaneous notes of all staves of a system stand at the same x, so every new
/// x in a measure starts when the earliest sounding note before it ends.
/// </summary>
public static partial class PdfScoreReader
{
    /// <summary>The score, or the reason it cannot be read (no music font: a scan or another program's PDF).</summary>
    public static PdfScore Read(string path)
    {
        using var document = PdfDocument.Open(path);
        var score = new PdfScore();
        var systems = new List<PdfSystem>();
        var carry = new Dictionary<(int, int), bool>();
        int pageNumber = 0;
        foreach (var page in document.GetPages())
        {
            pageNumber++;
            var content = PageContent.From(page);
            if (pageNumber == 1) ReadHeading(content, score);
            systems.AddRange(ReadPage(content, pageNumber, score.Warnings, carry));
        }
        if (systems.Count == 0 || systems.All(s => s.Staves.Count == 0))
        {
            score.Warnings.Add(L.T("Nessun pentagramma con note in carattere musicale: non è un PDF esportato da MuseScore (forse una scansione)."));
            return score;
        }
        Assemble(systems, score);
        return score;
    }

    // ------------------------------------------------------------------ what a page holds

    internal sealed record Glyph(int Code, double X, double Y, double W, double Size)
    {
        public double Cx => X + W / 2;
        public double Right => X + W;
    }

    internal sealed record Seg(double X1, double Y1, double X2, double Y2)
    {
        public bool Horizontal => Math.Abs(Y2 - Y1) < 0.3 && Math.Abs(X2 - X1) > 0.5;
        public bool Vertical => Math.Abs(X2 - X1) < 0.3 && Math.Abs(Y2 - Y1) > 0.5;
        public double Length => Math.Max(Math.Abs(X2 - X1), Math.Abs(Y2 - Y1));
        public double Top => Math.Min(Y1, Y2);
        public double Bottom => Math.Max(Y1, Y2);
        public double Left => Math.Min(X1, X2);
        public double Right => Math.Max(X1, X2);
    }

    /// <summary>A filled shape: a beam (straight sides) or a tie/slur (curved sides), by its outline points.</summary>
    internal sealed record Shape(bool Curved, IReadOnlyList<(double X, double Y)> Points)
    {
        public double Left => Points.Min(p => p.X);
        public double Right => Points.Max(p => p.X);
        public double Top => Points.Min(p => p.Y);
        public double Bottom => Points.Max(p => p.Y);

        /// <summary>The vertical extent of the shape at <paramref name="x"/> (straight-sided shapes only), or null outside it.</summary>
        public (double Top, double Bottom)? SpanAt(double x)
        {
            if (x < Left - 0.3 || x > Right + 0.3) return null;
            var ys = new List<double>();
            for (int i = 0; i < Points.Count; i++)
            {
                var a = Points[i];
                var b = Points[(i + 1) % Points.Count];
                if (Math.Abs(b.X - a.X) < 1e-6) { if (Math.Abs(a.X - x) < 0.3) { ys.Add(a.Y); ys.Add(b.Y); } continue; }
                double t = (x - a.X) / (b.X - a.X);
                if (t < -0.02 || t > 1.02) continue;
                ys.Add(a.Y + Math.Clamp(t, 0, 1) * (b.Y - a.Y));
            }
            return ys.Count == 0 ? null : (ys.Min(), ys.Max());
        }
    }

    internal sealed record Text(string Value, string Font, double X, double Y, double W, double Size, int Sequence = 0)
    {
        public double Right => X + W;
    }

    internal sealed class PageContent
    {
        public double Width, Height;
        public List<Glyph> Glyphs = new();
        public List<Glyph> TextGlyphs = new();   // music symbols inside text (metronome note, tuplet numbers)
        public List<Seg> Lines = new();
        public List<Shape> Shapes = new();
        public List<Text> Texts = new();

        public static PageContent From(Page page)
        {
            var c = new PageContent { Width = page.Width, Height = page.Height };
            double H = page.Height;
            var seen = new HashSet<(int, long, long)>();
            foreach (var l in page.Letters)
            {
                if (string.IsNullOrEmpty(l.Value)) continue;
                string font = l.FontName.Contains('+') ? l.FontName[(l.FontName.IndexOf('+') + 1)..] : l.FontName;
                double x = l.StartBaseLine.X, y = H - l.StartBaseLine.Y;
                int code = char.ConvertToUtf32(l.Value, 0);
                // MuseScore writes some text twice (shadow): one of each
                if (!seen.Add((code, (long)Math.Round(x * 10), (long)Math.Round(y * 10)))) continue;
                double w = Math.Max(l.Width, l.BoundingBox.Width);
                bool music = font.Contains("Leland", StringComparison.OrdinalIgnoreCase) || font.Contains("Bravura", StringComparison.OrdinalIgnoreCase)
                             || font.Contains("MScore", StringComparison.OrdinalIgnoreCase) || font.Contains("Petaluma", StringComparison.OrdinalIgnoreCase);
                bool textFont = font.Contains("Text", StringComparison.OrdinalIgnoreCase);
                if (music && !textFont && code >= 0xE000 && code <= 0xF8FF) c.Glyphs.Add(new Glyph(code, x, y, w, l.PointSize));
                else if (code >= 0xE000 && code <= 0xF8FF) c.TextGlyphs.Add(new Glyph(code, x, y, w, l.PointSize));
                else if (!font.Contains("Jazz", StringComparison.OrdinalIgnoreCase)) c.Texts.Add(new Text(l.Value, font, x, y, w, l.PointSize, l.TextSequence));
            }
            foreach (var path in page.Paths)
                foreach (var sub in path)
                {
                    var pts = new List<(double X, double Y)>();
                    bool curved = false;
                    foreach (var cmd in sub.Commands)
                        switch (cmd)
                        {
                            case PdfSubpath.Move m: pts.Add((m.Location.X, H - m.Location.Y)); break;
                            case PdfSubpath.Line ln:
                                if (pts.Count == 0) pts.Add((ln.From.X, H - ln.From.Y));
                                pts.Add((ln.To.X, H - ln.To.Y));
                                break;
                            case PdfSubpath.CubicBezierCurve b:
                                curved = true;
                                if (pts.Count == 0) pts.Add((b.StartPoint.X, H - b.StartPoint.Y));
                                pts.Add((b.FirstControlPoint.X, H - b.FirstControlPoint.Y));
                                pts.Add((b.SecondControlPoint.X, H - b.SecondControlPoint.Y));
                                pts.Add((b.EndPoint.X, H - b.EndPoint.Y));
                                break;
                        }
                    if (pts.Count < 2) continue;
                    if (path.IsFilled && pts.Count >= 3)
                    {
                        double w = pts.Max(p => p.X) - pts.Min(p => p.X), h = pts.Max(p => p.Y) - pts.Min(p => p.Y);
                        if (w > page.Width * 0.9 && h > page.Height * 0.9) continue;   // the page's background
                        c.Shapes.Add(new Shape(curved, pts));
                    }
                    else if (!curved && path.IsStroked)
                        for (int i = 1; i < pts.Count; i++) c.Lines.Add(new Seg(pts[i - 1].X, pts[i - 1].Y, pts[i].X, pts[i].Y));
                }
            return c;
        }
    }
}
