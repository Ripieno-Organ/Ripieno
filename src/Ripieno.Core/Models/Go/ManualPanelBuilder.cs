namespace Ripieno.Core.Models.Go;

/// <summary>
/// Builds an extra panel that shows one keyboard only: a copy of an existing panel keeping just
/// that manual's drawstops, couplers, tremulants, divisionals, keyboard and name plates, at their
/// original positions, over the same console background.
/// </summary>
public static class ManualPanelBuilder
{
    public static GoPanel Build(GoOrgan organ, GoPanel source, int manualIndex)
    {
        var manual = organ.Manuals[manualIndex];
        var panel = source.Clone(manual.Name);
        panel.Images.Clear();
        panel.Elements.Clear();

        // Converted organs draw most drawstops as Switch elements: the manual lists its own
        // switches, and its stops/couplers/tremulants name the switches that drive them
        var switches = new HashSet<int>(manual.SwitchRefs);
        foreach (var s in manual.Stops) switches.UnionWith(s.SwitchRefs);
        foreach (var c in manual.Couplers) switches.UnionWith(c.SwitchRefs);
        var tremulants = new HashSet<int>(manual.TremulantRefs);
        foreach (int t in manual.TremulantRefs)
            if (t >= 1 && t <= organ.Tremulants.Count) switches.UnionWith(organ.Tremulants[t - 1].SwitchRefs);

        foreach (var el in source.Elements)
            if (Belongs(el, manualIndex, manual.Name, switches, tremulants))
                panel.Elements.Add(el.Clone());

        // Console background plus the plates the kept name labels sit on
        var labels = panel.Elements.Where(e => e.CustomType == null && e.ElementType == PanelElementType.Label).ToList();
        foreach (var img in source.Images)
        {
            bool background = img.PositionX <= 0 && img.PositionY <= 0
                && (img.Width == 0 || img.Width >= source.ScreenWidth)
                && (img.Height == 0 || img.Height >= source.ScreenHeight);
            if (background || labels.Any(l => Contains(img, l.PositionX, l.PositionY)))
                panel.Images.Add(img.Clone());
        }

        return panel;
    }

    private static bool Belongs(GoPanelElement el, int manualIndex, string manualName,
        HashSet<int> switches, HashSet<int> tremulants)
    {
        if (el.CustomType != null) return false; // Set, GC: they act on the whole organ
        return el.ElementType switch
        {
            PanelElementType.Manual or PanelElementType.Stop or PanelElementType.Coupler
                or PanelElementType.Divisional => el.ManualIndex == manualIndex,
            PanelElementType.Switch => switches.Contains(el.ElementIndex),
            PanelElementType.Tremulant => tremulants.Contains(el.ElementIndex),
            PanelElementType.Label => IsNamePlate(el.LabelText, manualName),
            _ => false,
        };
    }

    /// <summary>The keyboard's name plate: "POSITIVE" also counts for a keyboard called "Posit".</summary>
    private static bool IsNamePlate(string? label, string manualName)
    {
        string a = label?.Trim() ?? string.Empty, b = manualName.Trim();
        if (a.Length < 3 || b.Length < 3) return string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        return a.StartsWith(b, StringComparison.OrdinalIgnoreCase) || b.StartsWith(a, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Whether a label sits on this image. Converted plates usually carry no Width/Height (GO takes
    /// the bitmap size), so then the label must start just inside the plate's top-left corner.
    /// </summary>
    private static bool Contains(GoPanelImage img, int x, int y)
    {
        if (img.Width > 0 && img.Height > 0)
            return x >= img.PositionX && x < img.PositionX + img.Width
                && y >= img.PositionY && y < img.PositionY + img.Height;
        return x - img.PositionX is >= 0 and <= 40 && y - img.PositionY is >= 0 and <= 40;
    }
}
