using Ripieno.Core.Models.Go;

namespace Ripieno.Player.Engine.Layout;

/// <summary>
/// Tells the organs whose main panel only GrandOrgue's automatic console can draw (its demo
/// organ, most hand-written ODFs) from the pre-drawn ones (Hauptwerk conversions, Sonus Paradisi...).
/// </summary>
public static class GoBuiltInConsole
{
    /// <summary>
    /// True when the main panel leaves its elements to GrandOrgue's grid: no [Panel000] elements
    /// at all (the old format, where the objects marked Displayed=Y make the console), or at least
    /// half of them without a position, i.e. placed by DispDrawstopRow/Col and DispButtonRow/Col.
    /// A pre-drawn panel positions everything, at most an element or two sit at 0,0 on purpose.
    /// </summary>
    public static bool IsNeeded(GoOrgan odf)
    {
        if (odf.Panels.Count == 0) return true;
        var elements = odf.Panels[0].Elements;
        if (elements.Count == 0) return true;
        int unplaced = elements.Count(e => e.PositionX == 0 && e.PositionY == 0);
        return unplaced * 2 >= elements.Count;
    }
}
