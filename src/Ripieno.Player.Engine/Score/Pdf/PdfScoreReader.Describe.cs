using System.Globalization;
using System.Text;
using UglyToad.PdfPig;

namespace Ripieno.Player.Engine.Score.Pdf;

public static partial class PdfScoreReader
{
    /// <summary>What was found on each page, for whoever checks the reader (staves, systems, barlines, notes by measure).</summary>
    public static string Describe(string path)
    {
        var sb = new StringBuilder();
        var inv = CultureInfo.InvariantCulture;
        using var document = PdfDocument.Open(path);
        int pageNumber = 0;
        var carry = new Dictionary<(int, int), bool>();
        foreach (var page in document.GetPages())
        {
            pageNumber++;
            var c = PageContent.From(page);
            var staves = FindStaves(c);
            var systems = GroupSystems(c, staves, pageNumber);
            foreach (var s in systems) FindBarlines(c, s);
            PlaceSymbols(c, staves, []);
            foreach (var s in systems) BuildEvents(c, s, staves, []);
            ReadLyrics(c, staves, systems, carry);
            ReadLabels(c, systems);
            sb.AppendLine(inv, $"PAGINA {pageNumber}: {staves.Count} righi, {systems.Count} sistemi");
            foreach (var st in staves)
                sb.AppendLine(inv, $"  rigo {st.Index} top {st.Top:F1} sp {st.Space:F2} x {st.X0:F0}-{st.X1:F0} '{st.Label}' chiavi [{string.Join(" ", st.Clefs.Select(k => $"{k.Name}@{k.X:F0}"))}] armature [{string.Join(" ", st.Keys.Select(k => $"{k.Fifths}@{k.X:F0}"))}] tempi [{string.Join(" ", st.Times.Select(k => $"{k.Beats}/{k.BeatType}@{k.X:F0}"))}]");
            foreach (var sys in systems)
            {
                sb.AppendLine(inv, $"  SISTEMA righi [{string.Join(",", sys.Staves.Select(s => s.Index))}] parti [{string.Join(" | ", sys.Parts.Select(p => string.Join(",", p.Select(s => s.Index))))}] stanghette [{string.Join(" ", sys.Bars.Select(b => b.ToString("F0", inv)))}]");
                for (int m = 0; m < sys.Bars.Count; m++)
                {
                    var evs = sys.Events.Where(e => e.Measure == m).ToList();
                    Timing(evs, 4 * Quarter);
                    sb.AppendLine(inv, $"    battuta {m + 1}:");
                    foreach (var e in evs.OrderBy(e => e.Staff.Index).ThenBy(e => e.Onset))
                        sb.AppendLine(inv, $"      r{e.Staff.Index} x{e.X:F1} t{e.Onset}+{e.Duration} {(e.Rest ? "pausa" : string.Join(",", e.Heads.Select(h => $"{h.Step}{(h.Written is int w ? (w > 0 ? "#" : w < 0 ? "b" : "n") : "")}{(h.TieStart ? "~" : "")}")))}{(e.HasStem ? (e.StemUp ? " su" : " giù") : "")}{(e.Dots > 0 ? $" .{e.Dots}" : "")} {string.Join(" ", e.Lyrics.Select(l => $"{l.Key}:{l.Value.Text}"))}");
                }
            }
        }
        return sb.ToString();
    }
}
