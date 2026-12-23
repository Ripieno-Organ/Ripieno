using Ripieno.Player.Engine.Loading;

namespace Ripieno.Player.Views;

/// <summary>
/// What the RAM bar shows, without drawing it: one source for the WPF bar (Views/RamBar.cs) and the Avalonia one
/// (Controls/RamBar.cs). The whole bar is the RAM left over by the system and the other programs; the organ fills it
/// (red when it does not fit), the rest is still free.
/// </summary>
internal readonly record struct RamFigures(long Usable, long Organ, bool Over, string Text)
{
    private const double Gb = 1073741824.0;

    /// <summary>
    /// <paramref name="others"/> = bytes other programs use (the bar is what is left of <paramref name="total"/>);
    /// <paramref name="organ"/> = bytes of the organ; <paramref name="fitsBytes"/> = most the organ may take before it is red.
    /// Null when the total is not known.
    /// </summary>
    public static RamFigures? Of(long total, long others, long organ, long fitsBytes)
    {
        if (total <= 0) return null;
        long usable = Math.Max(1, total - Math.Clamp(others, 0, total));
        bool over = organ > fitsBytes;
        string text = L.F("Memoria utilizzabile per i campioni {0:0.0} GB · organo {1:0.0}", usable / Gb, organ / Gb)
            + (over ? L.T(" · non ci sta") : L.F(" · ancora libera {0:0.0}", Math.Max(0, usable - organ) / Gb));
        return new RamFigures(usable, Math.Clamp(organ, 0, usable), over, text);
    }

    /// <summary>
    /// The bar while an organ loads: what is used by others (used now minus what the organ has taken so far), the organ
    /// filling in. The reserve the loader keeps free counts with the others: the bar is full exactly where the loading would
    /// stop (13 Nov 2026, Litomysl stopped with «ancora libera 1,6» on the bar, the 1.6 GB reserve).
    /// </summary>
    public static RamFigures? WhileLoading(LoadProgress p)
    {
        long total = SystemMemory.TotalBytes();
        long others = Math.Max(0, total - SystemMemory.AvailableBytes() - p.BytesLoaded) + p.ReserveBytes;
        return Of(total, others, p.BytesLoaded, total - others);
    }
}
