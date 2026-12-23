using Ripieno.Player.Controls.Organ3D;
using Ripieno.Player.Engine.Model;
using Ripieno.Player.Themes;

namespace Ripieno.Player.Controls;

/// <summary>
/// The kits in perspective where the live 3D is not laid (previews, other screens, a PC without the 3D): the small
/// pictures of <see cref="PerspectiveSnaps"/>, one for all the manuals together and one for the pedalboard (28 Nov 2026;
/// before, pictures cut from the first 3D with every key pressable). Keys do not move or play on them.
/// </summary>
public sealed partial class KeyboardPainter
{
    private static ConsoleLook3D LookOf(KeyboardTheme theme) => ConsoleLook3D.All.FirstOrDefault(l => l.Name == theme.PerspectiveLook) ?? ConsoleLook3D.All[0];

    /// <summary>Naturals of the whole keyboard a kit shows (61 keys, or more when the organ reaches further).</summary>
    public static int PerspectiveNaturals(ManualControl manual)
    {
        int first = Math.Min(manual.FirstAccessibleMidiNote, PerspectiveKeyboard.ManualLowest);
        int last = Math.Max(manual.FirstAccessibleMidiNote + manual.AccessibleKeyCount - 1, PerspectiveKeyboard.ManualHighest);
        return Enumerable.Range(first, last - first + 1).Count(n => !IsSharp(n));
    }

    /// <summary>Depth of the top manual in perspective in naturals' widths.</summary>
    private static double PerspectiveLength(KeyboardTheme theme) => PerspectiveStack(theme)?.Depth(true) ?? 3.4;

    /// <summary>
    /// How manuals in perspective stack, in naturals' widths (13 Nov 2026, user: «come sono nel 3d, attaccate»). Null for
    /// the other models.
    /// </summary>
    public static PerspectiveKeyboard.Proportions? PerspectiveStack(KeyboardTheme theme) =>
        theme.Model == KeyModel.Perspective ? PerspectiveKeyboard.ProportionsOf(LookOf(theme), theme.PerspectiveTilt) : null;

    /// <summary>Never waiting any more: the pictures come with the program.</summary>
    public bool Waiting => false;

    /// <summary>The picture laid as large as fits in <paramref name="area"/>, centred across and standing on its foot.</summary>
    private static Rect Fit(global::Avalonia.Media.Imaging.Bitmap picture, Rect area)
    {
        var (w, h) = Paint.Pixels(picture);
        double scale = Math.Min(area.Width / w, area.Height / h);
        double width = w * scale, height = h * scale;
        return new Rect(area.X + (area.Width - width) / 2, area.Bottom - height, width, height);
    }

    /// <summary>
    /// All the manuals of a kit together (<paramref name="count"/> of them, at most <see cref="PerspectiveSnaps.MaxManuals"/>)
    /// in <paramref name="area"/>. False when the picture is not there (then the manuals are drawn one by one, flat).
    /// </summary>
    public bool DrawManualsSnap(DrawingContext dc, Rect area, int count)
    {
        if (_theme.Model != KeyModel.Perspective || PerspectiveSnaps.Manuals(_theme.PerspectiveLook, count) is not { } picture) return false;
        Piece(dc, new Look(FramePart, area, 0, 7, count, 0, null), dc => Paint.Image(dc, picture, Fit(picture, area)));
        return true;
    }

    /// <summary>One manual of a kit (a keyboard view that draws them one by one).</summary>
    private bool DrawManualPerspective(DrawingContext dc, ManualControl manual, Rect keys, double unit, string label, bool top)
    {
        if (PerspectiveSnaps.Manuals(_theme.PerspectiveLook, 1) is not { } picture) return false;
        Piece(dc, new Look(FramePart, keys, unit, top ? 3 : 4, 0, 0, label), dc =>
        {
            // every manual as wide as the others, standing on its foot: a lower one shows less of the back (the name board
            // and the step above it are cut), it is never shrunk to the shorter room it has
            var (w, h) = Paint.Pixels(picture);
            double height = keys.Width * h / w;
            var inside = Paint.Clip(dc, keys);
            Paint.Image(dc, picture, new Rect(keys.X, keys.Bottom - height, keys.Width, height));
            Paint.Unclip(dc, inside);
        });
        return true;
    }

    /// <summary>The pedalboard of a kit, as wide as <paramref name="area"/> allows.</summary>
    private bool DrawPedalboardPerspective(DrawingContext dc, ManualControl pedal, Rect area)
    {
        if (PerspectiveSnaps.Pedals(_pedals?.PerspectivePedals) is not { } picture) return false;
        Piece(dc, new Look(FramePart, area, 0, 3, 0, 0, null), dc =>
        {
            var (w, h) = Paint.Pixels(picture);
            // as wide as the area, at its top; what is deeper than the area is left out (the bars run off towards the bench)
            var at = new Rect(area.X, area.Y, area.Width, area.Width * h / w);
            if (at.Height < area.Height) at = Fit(picture, area);
            var inside = Paint.Clip(dc, area);
            Paint.Image(dc, picture, at);
            Paint.Unclip(dc, inside);
        });
        return true;
    }
}
