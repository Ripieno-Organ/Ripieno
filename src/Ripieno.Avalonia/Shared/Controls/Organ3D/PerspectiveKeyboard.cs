namespace Ripieno.Player.Controls.Organ3D;

/// <summary>
/// What is left of the keyboards in perspective once drawn as pictures cut from the first 3D (12 Nov - 28 Nov 2026): the
/// proportions the console's layout stacks manuals with, and the keyboard every kit shows. The pictures themselves went
/// (28 Nov 2026, user: ~30 MB to free): the console draws the kits live with the 3D (LiveKeys3D) and elsewhere shows
/// the small pictures of <see cref="PerspectiveSnaps"/>.
/// </summary>
public static class PerspectiveKeyboard
{
    /// <summary>The whole keyboard of a kit: 61 manual keys, 32 pedals.</summary>
    public const int ManualLowest = 36, ManualHighest = 96, PedalLowest = 36, PedalHighest = 67;

    /// <summary>The strip of board behind the keys hidden under the manual above (share of the picture's height).</summary>
    private const double BoardStrip = 0.11;

    /// <summary>
    /// A whole manual of a kit in naturals' widths: its full height, where its keys begin and where their fronts end
    /// (shares of the height).
    /// </summary>
    public readonly record struct Proportions(double Height, double KeysTop, double Front)
    {
        /// <summary>Depth on the screen of a manual stacked with others, in naturals' widths.</summary>
        public double Depth(bool top) => Height * (1 - Math.Max(0, KeysTop - (top ? BoardStrip : 0.004)));

        /// <summary>Depth of the case front under the keys, in naturals' widths.</summary>
        public double Band => Height * (1 - Front);
    }

    /// <summary>What the kits measure to (a manual of 61 keys seen 15 degrees from above).</summary>
    public static Proportions ProportionsOf(ConsoleLook3D look, double tilt) => new(3.6, 0.17, 0.93);
}
