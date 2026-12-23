using Ripieno.Player.Engine.Model;

namespace Ripieno.Player.Engine.Layout;

/// <summary>The stops of one division in the order of the original panel, with the line (column or row) each sat in there.</summary>
/// <param name="Order">Indices into the division's stops, line by line, each line from its start.</param>
/// <param name="Lines">Line of each entry of <paramref name="Order"/>, 0.. without gaps; null when the panel does not place them all.</param>
public sealed record OriginalLines(IReadOnlyList<int> Order, IReadOnlyList<int>? Lines);

/// <summary>
/// The stops of a themed console in the arrangement of the organ's own panel (29 Oct 2026: the user saw the themed
/// NEOCLASSIC with Pedal and Rückpositiv on the left and the stops of each division shuffled; the original has
/// Rückpositiv and Hauptwerk on the left, Oberwerk and Pedal on the right, principals in one column, flutes and reeds
/// in the other). The ODF lists a division's stops zig-zag across its columns, so its order alone is not enough: the
/// places on the main panel are.
/// </summary>
public static class OriginalStopOrder
{
    /// <summary>The drawstop behind a button of a GrandOrgue panel, null for pistons and setters.</summary>
    public static Drawstop? Resolve(OrganController organ, GoControlRef c) => c.Kind switch
    {
        GoControlKind.Stop => organ.ManualByOdfNumber(c.Manual)?.Stops.ElementAtOrDefault(c.Index - 1),
        GoControlKind.Coupler => organ.ManualByOdfNumber(c.Manual)?.Couplers.ElementAtOrDefault(c.Index - 1),
        GoControlKind.Tremulant => organ.Tremulants.ElementAtOrDefault(c.Index - 1),
        GoControlKind.Switch => organ.Switches.ElementAtOrDefault(c.Index - 1),
        _ => null,
    };

    /// <summary>Where each drawstop sits on the panel (its first button when it has several).</summary>
    public static Dictionary<Drawstop, PixelRect> Places(OrganController organ, GoPanelScene scene)
    {
        var places = new Dictionary<Drawstop, PixelRect>(ReferenceEqualityComparer.Instance);
        foreach (var item in scene.Items)
            if (item is GoButtonItem button && Resolve(organ, button.Control) is { } stop)
                places.TryAdd(stop, button.Rect);
        return places;
    }

    /// <summary>The first scene with the most drawstops on it; the main panel wins a tie.</summary>
    public static GoPanelScene? BestScene(OrganController organ, IReadOnlyList<GoPanelScene> scenes) =>
        scenes.Count == 0 ? null : scenes.MaxBy(s => (Places(organ, s).Count, -IndexOf(scenes, s)));

    private static int IndexOf(IReadOnlyList<GoPanelScene> scenes, GoPanelScene scene)
    {
        for (int i = 0; i < scenes.Count; i++)
            if (ReferenceEquals(scenes[i], scene)) return i;
        return -1;
    }

    /// <summary>
    /// The stops of a division read line by line as on the panel: by columns (left to right, each top down) for a
    /// vertical layout, by rows (top to bottom, each left to right) for a horizontal one. Stops whose places are
    /// unknown keep their order after the others, with no lines.
    /// </summary>
    public static OriginalLines Lines(IReadOnlyList<PixelRect?> places, bool byColumns, IReadOnlyList<bool>? secondary = null)
    {
        var known = Enumerable.Range(0, places.Count).Where(i => places[i] is { IsValid: true }).ToList();
        var unknown = Enumerable.Range(0, places.Count).Where(i => places[i] is not { IsValid: true });
        if (known.Count == 0) return new OriginalLines(Enumerable.Range(0, places.Count).ToList(), null);

        double Across(int i) => byColumns ? Centre(places[i]!.Value).X : Centre(places[i]!.Value).Y;
        double Along(int i) => byColumns ? Centre(places[i]!.Value).Y : Centre(places[i]!.Value).X;
        double Size(int i) => byColumns ? places[i]!.Value.Width : places[i]!.Value.Height;

        // A new line where the centres jump by more than half a stop: knobs of one column are never quite aligned
        var sorted = known.OrderBy(Across).ToList();
        double step = sorted.Select(Size).Order().ElementAt(sorted.Count / 2) / 2;
        var lineOf = new Dictionary<int, int>();
        int line = 0;
        for (int k = 0; k < sorted.Count; k++)
        {
            if (k > 0 && Across(sorted[k]) - Across(sorted[k - 1]) > step) line++;
            lineOf[sorted[k]] = line;
        }
        // Secondary controls (couplers) come after all the sounding stops, line by line, so that the stops of a
        // panel column stay together (8' with 8', then 4'...) instead of being split by the couplers hanging below them
        int lineCount = line + 1;
        bool Second(int i) => secondary != null && i < secondary.Count && secondary[i];
        int LineKey(int i) => lineOf[i] + (Second(i) ? lineCount : 0);
        var distinct = known.Select(LineKey).Distinct().Order().ToList();
        var order = known.OrderBy(LineKey).ThenBy(Along).ToList();
        var lines = order.Select(i => distinct.IndexOf(LineKey(i))).ToList();
        order.AddRange(unknown);
        return new OriginalLines(order, order.Count == lines.Count ? lines : null);
    }

    /// <summary>
    /// The divisions from left to right as on the panel and how many go on the left jamb (those whose stops lie left
    /// of the panel's middle); divisions the panel does not show go last. Null when the panel does not tell (no
    /// places, or everything on one side). Sides far apart in size (one under a third of the stops) are evened out.
    /// </summary>
    public static (IReadOnlyList<int> Order, int LeftCount)? Sides(IReadOnlyList<IReadOnlyList<PixelRect?>> divisions, int panelWidth)
    {
        var centres = divisions.Select(d =>
        {
            var xs = d.Where(r => r is { IsValid: true }).Select(r => Centre(r!.Value).X).ToList();
            return xs.Count == 0 ? (double?)null : xs.Average();
        }).ToList();
        if (panelWidth <= 0) return null;
        var order = Enumerable.Range(0, divisions.Count).OrderBy(i => centres[i] ?? double.MaxValue).ToList();
        int left = order.Count(i => centres[i] < panelWidth / 2.0);
        if (left == 0 || left == order.Count) return null;
        // GrandOrgue's own console spreads a division over both jambs (Pibrac: the pedal alone on the left, 2 stops
        // against 18): keep the order but even out the jambs when the panel's sides are far apart
        var counts = order.Select(i => divisions[i].Count).ToList();
        int total = counts.Sum(), onLeft = counts.Take(left).Sum();
        if (Math.Min(onLeft, total - onLeft) * 3 < total) left = ConsoleLayout.Split(counts);
        return (order, left);
    }

    private static (double X, double Y) Centre(PixelRect r) => (r.X + r.Width / 2.0, r.Y + r.Height / 2.0);
}
