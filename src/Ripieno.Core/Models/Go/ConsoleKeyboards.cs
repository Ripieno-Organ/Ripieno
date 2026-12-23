namespace Ripieno.Core.Models.Go;

/// <summary>
/// THE owner of which manuals of an ODF are keyboards of the console (6 Dec 2026, user: «qualsiasi organo venga caricato
/// con il numero di tastiere originali»). An ODF may carry helper manuals besides the real ones: Lars Palo's Norrfjärden
/// has pedal + 3 manuals, then 4 «Full compass» manuals for an alternative panel and 4 «Subsemitones» manuals drawn as a
/// few split keys over the real ones; the themed console drew 12 keyboards.
/// The rule: the manuals the main panel (Panel000, which the reader also makes for old-format ODFs) draws as a keyboard,
/// that is with at least an octave of keys; when it draws none, every manual (nothing is ever lost).
/// </summary>
public static class ConsoleKeyboards
{
    /// <summary>Fewer keys drawn than this = split keys laid over a real keyboard, not a keyboard.</summary>
    public const int MinimumKeys = 12;

    /// <summary>Indexes into <see cref="GoOrgan.Manuals"/> of the console's keyboards, lowest first as in the ODF.</summary>
    public static IReadOnlyList<int> Of(GoOrgan odf)
    {
        var all = Enumerable.Range(0, odf.Manuals.Count).ToList();
        if (odf.Panels.Count == 0) return all;
        var drawn = new SortedSet<int>();
        foreach (var el in odf.Panels[0].Elements)
        {
            if (el.ElementType != PanelElementType.Manual) continue;
            // Panel elements number manuals as the ODF does: 0 = pedal when the organ has one
            int index = odf.HasPedals ? el.ManualIndex : el.ManualIndex - 1;
            if ((uint)index >= (uint)odf.Manuals.Count) continue;
            if (KeysDrawn(el, odf.Manuals[index]) >= MinimumKeys) drawn.Add(index);
        }
        return drawn.Count == 0 ? all : drawn.ToList();
    }

    private static int KeysDrawn(GoPanelElement el, GoManual manual) =>
        el.ExtraSettings.TryGetValue("DisplayKeys", out var text) && int.TryParse(text, out int keys) ? keys
            : manual.NumberOfAccessibleKeys > 0 ? manual.NumberOfAccessibleKeys : manual.NumberOfLogicalKeys;
}
