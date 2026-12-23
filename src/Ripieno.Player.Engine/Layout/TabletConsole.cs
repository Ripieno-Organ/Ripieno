using System.Text.RegularExpressions;

namespace Ripieno.Player.Engine.Layout;

/// <summary>
/// Consoles whose stops are a separate panel of rocker tablets in rows, not jambs (Cracow, st. John Cantius: 48 tablets in
/// four rows above the keyboards). The rows and the place in each row come from that panel; the gaps between rows are
/// dropped and the width stretched, because size comes first (rule of 31 Oct).
/// </summary>
public static partial class TabletConsole
{
    /// <summary>Each panel rectangle moved into the area: same x proportions, rows evenly stacked, top row first.</summary>
    public static LayoutRect[] Place(IReadOnlyList<PixelRect> panel, LayoutRect area)
    {
        if (panel.Count == 0) return [];
        double step = panel.Select(r => (double)r.Height).Order().ElementAt(panel.Count / 2) / 2;
        var rows = new int[panel.Count];
        int row = 0;
        var byY = Enumerable.Range(0, panel.Count).OrderBy(i => panel[i].Y).ToList();
        for (int k = 0; k < byY.Count; k++)
        {
            if (k > 0 && panel[byY[k]].Y - panel[byY[k - 1]].Y > step) row++;
            rows[byY[k]] = row;
        }
        int left = panel.Min(r => r.X), right = panel.Max(r => r.X + r.Width);
        double sx = area.Width / Math.Max(1, right - left);
        double pitch = area.Height / (row + 1), height = pitch * 0.9;
        return Enumerable.Range(0, panel.Count).Select(i => new LayoutRect(
            area.X + (panel[i].X - left) * sx, area.Y + rows[i] * pitch + (pitch - height) / 2, Math.Max(1, panel[i].Width * sx - 2), height)).ToArray();
    }

    /// <summary>The same console moved down, under the rows of tablets.</summary>
    public static ConsoleGeometry Below(ConsoleGeometry g, double dy)
    {
        LayoutRect S(LayoutRect r) => r with { Y = r.Y + dy };
        LayoutRect? N(LayoutRect? r) => r is { } v ? S(v) : null;
        return g with
        {
            LeftJamb = N(g.LeftJamb), RightJamb = N(g.RightJamb), Centre = N(g.Centre), NamePlate = N(g.NamePlate), Desk = N(g.Desk), Shoes = N(g.Shoes),
            Manuals = g.Manuals.Select(m => m with { Keys = S(m.Keys), Slip = S(m.Slip) }).ToList(),
            Pedal = g.Pedal is { } p ? p with { Area = S(p.Area) } : null,
        };
    }

    /// <summary>
    /// What is written on the tablet: without the "I  " division mark, which the row says. The set calls its couplers
    /// "Coupler n": their real names exist only in the photo of the tablets, so Cracow's are listed here.
    /// </summary>
    public static string TabletName(string organ, string name)
    {
        if (organ.Contains("Cracow", StringComparison.OrdinalIgnoreCase))
        {
            string? coupler = name switch
            {
                "Coupler 1" => "M I - P", "Coupler 2" => "M II - P", "Coupler 3" => "M III - P",
                "Coupler 4" => "M III - M I", "Coupler 5" => "M II - M I", "Coupler 6" => "M III - M II",
                _ => null,
            };
            if (coupler != null) return coupler;
        }
        return Mark().Replace(TremulantMark().Replace(name, ""), "");
    }

    [GeneratedRegex(@"^(P|I{1,3}|IV|V)\s+")]
    private static partial Regex Mark();

    [GeneratedRegex(@"(?<=Tremulant)\s+\d+\s+Man$")]
    private static partial Regex TremulantMark();
}
