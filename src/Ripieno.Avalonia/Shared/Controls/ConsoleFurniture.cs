using Ripieno.Player.Engine.Model;
using Ripieno.Player.Themes;
using static Ripieno.Player.Controls.KeyboardPainter;

namespace Ripieno.Player.Controls;

/// <summary>A thumb piston in a key slip (or a toe stud): what it shows and what it does.</summary>
/// <param name="Manual">Index in the organ's manuals of a divisional; -1 for a general or GC.</param>
/// <param name="Number">1-based divisional or general number; 0 = General Cancel; -2 = Set.</param>
/// <param name="IsOn">For a piston that stays lit: Set while its mode is on, a general or divisional while it is the last combination recalled.</param>
public sealed record Piston(string Label, string ToolTip, Action Press, int Manual = -1, int Number = 0, Func<bool>? IsOn = null)
{
    /// <summary>Lit while its combination is the last one recalled: a general (manual -1) or a divisional of a manual; null for the other pistons.</summary>
    public static Func<bool>? LastRecalled(Func<OrganController?> organ, int manual, int number) => number <= 0 ? null : manual < 0
        ? () => organ()?.IsGeneralLit(number) == true
        : () => organ()?.IsDivisionalLit(manual, number) == true;
}

/// <summary>
/// The rest of a console around stops and keys: the woods, the name plate, the key slips with
/// their thumb pistons and the expression shoes above the pedalboard.
/// </summary>
internal sealed class ConsoleFurniture
{
    public sealed record PistonHit(Point Centre, double Radius, Piston Piston);
    public sealed record ShoeHit(Rect Area, int Enclosure);

    private readonly List<PistonHit> _pistons = new();
    private readonly List<ShoeHit> _shoes = new();

    public ConsoleTheme Theme { get; set; }
    public double Dip { get; set; } = 1;
    public Piston? Pressed { get; set; }

    public ConsoleFurniture(ConsoleTheme theme) => Theme = theme;

    public IReadOnlyList<PistonHit> Pistons => _pistons;
    public IReadOnlyList<ShoeHit> Shoes => _shoes;

    public void Clear()
    {
        _pistons.Clear();
        _shoes.Clear();
    }

    private Color C(string hex) => Paint.ParseColor(hex, Colors.Gray);

    /// <summary>How much darker than the centre wood the music desk and the kneeboard are painted.</summary>
    private const double DeskShade = 0.82, KneeboardShade = 0.8;

    /// <summary>Every shade of the centre wood the casework is painted in (1 = the wood itself): the oak tiles made ahead follow this list.</summary>
    internal static readonly double[] CaseShades = [1, DeskShade, KneeboardShade];

    public void DrawJamb(DrawingContext dc, Rect area)
    {
        // Some consoles stand against marble or a painted wall instead of wooden jambs
        WoodSurface.Ground(dc, Theme, area);
    }

    /// <summary>The centre of the console: lighter wood, with a recess where the keyboards sit.</summary>
    public void DrawCentre(DrawingContext dc, Rect centre, Rect keyboards)
    {
        Color wood = C(Theme.CentreWood);
        dc.DrawRectangle(Solid(Color.FromArgb(150, 0, 0, 0)), null, new Rect(centre.X - 6, centre.Y, centre.Width + 12, centre.Height));
        WoodSurface.Case(dc, Theme, wood, centre);
        dc.DrawRectangle(null, new Pen(Solid(Shade(wood, 0.5)), 3), centre);
        if (keyboards.Width > 0 && keyboards.Height > 0)   // (Rect.Empty has no width)
            dc.DrawRectangle(Solid(Color.FromArgb(110, 0, 0, 0)), null, keyboards);
    }

    /// <summary>The music desk: a recessed board with the rail the music rests on.</summary>
    public void DrawDesk(DrawingContext dc, Rect desk)
    {
        if (desk.Width < 20 || desk.Height < 20) return;
        Color wood = C(Theme.CentreWood);
        dc.DrawRectangle(Solid(Color.FromArgb(120, 0, 0, 0)), null, new Rect(desk.X + 4, desk.Y + 5, desk.Width, desk.Height));
        WoodSurface.Case(dc, Theme, Shade(wood, DeskShade), desk);
        dc.DrawRectangle(null, new Pen(Solid(Shade(wood, 0.45)), 2), desk);
        double rail = Math.Min(desk.Height * 0.12, 18);
        var ledge = new Rect(desk.X - 6, desk.Bottom - rail, desk.Width + 12, rail);
        dc.DrawRectangle(Gradient(Lift(wood, 0.15), Shade(wood, 0.6)), null, ledge);
    }

    public void DrawNamePlate(DrawingContext dc, Rect plate, string name)
    {
        if (plate.Width < 20 || plate.Height < 10 || string.IsNullOrWhiteSpace(name)) return;
        Color brass = C(Theme.Pistons);
        double radius = plate.Height * 0.12;
        Paint.Rounded(dc, Solid(Color.FromArgb(120, 0, 0, 0)), null, new Rect(plate.X + 3, plate.Y + 4, plate.Width, plate.Height), radius, radius);
        Paint.Rounded(dc, Gradient(Lift(brass, 0.25), Shade(brass, 0.75)), new Pen(Solid(Shade(brass, 0.5)), 1.5), plate, radius, radius);
        // A long name gets smaller letters rather than being cut
        double size = Math.Min(plate.Height * 0.42, plate.Width * 0.92 / Math.Max(1, name.Length * 0.52));
        Text(dc, name, plate, size, C(Theme.PistonText), Theme.Font);
    }

    /// <summary>The key slip under a manual: divisional pistons on the left, generals and GC on the right.</summary>
    /// <param name="bare">Only the pistons: the slip is the case front already drawn under the keys (keyboards in perspective).</param>
    /// <param name="keys">The keyboards' look: the walnut model's slips are its dark walnut, not the console's.</param>
    public void DrawSlip(DrawingContext dc, Rect slip, IReadOnlyList<Piston> left, IReadOnlyList<Piston> right, bool bare = false, KeyboardTheme? keys = null)
    {
        if (!bare)
        {
            Color wood = C(Theme.Cheeks);
            if (SpecialSet.Owning(keys?.Sprites)?.Picture("cartella.png") is { } cut)
                Paint.Image(dc, cut, slip);   // a special set: the wood under the keys cut from its picture
            else if (keys?.Model == KeyModel.Walnut)
            {
                // the Gemini picture: the same very dark walnut as the board behind the keys, its grain lengthwise
                Color centre = Paint.ParseColor(keys.CentreWood, Colors.SaddleBrown);
                dc.DrawRectangle(Paint.Stretched(ThemeTextures.WoodOf(centre)), null, slip);
                dc.DrawRectangle(Solid(Color.FromArgb(190, centre.R, centre.G, centre.B)), null, slip);
            }
            else
                dc.DrawRectangle(Gradient(Lift(wood, 0.12), Shade(wood, 0.8)), null, slip);
            dc.DrawRectangle(Solid(Color.FromArgb(90, 0, 0, 0)), null, new Rect(slip.X, slip.Y, slip.Width, Math.Max(1, slip.Height * 0.08)));
        }
        double radius = slip.Height * 0.3, step = radius * 3;
        double y = slip.Y + slip.Height * 0.55;
        for (int i = 0; i < left.Count; i++) DrawPiston(dc, new Point(slip.X + step * (i + 0.7), y), radius, left[i]);
        for (int i = 0; i < right.Count; i++) DrawPiston(dc, new Point(slip.Right - step * (right.Count - i - 0.3), y), radius, right[i]);
    }

    private void DrawPiston(DrawingContext dc, Point centre, double radius, Piston piston)
    {
        Color cap = C(Theme.Pistons);
        bool lit = piston.IsOn?.Invoke() == true;
        bool down = ReferenceEquals(Pressed, piston) || (lit && piston.Number == -2);
        bool isSet = piston.Number == -2;
        if (lit && isSet) cap = Color.FromRgb(0xD9, 0x4A, 0x3A);   // Set lights up red, as on GrandOrgue's panels
        else if (lit) cap = Lift(cap, 0.3);                        // the combination in force: a brighter cap with a brass ring
        dc.DrawEllipse(Solid(Color.FromRgb(0x10, 0x0B, 0x08)), lit && !isSet ? new Pen(Solid(Color.FromRgb(0xE0, 0xB8, 0x5C)), Math.Max(1, radius * 0.16)) : null, centre, radius * 1.18, radius * 1.18);
        var face = down
            ? Paint.Radial(Shade(cap, 0.7), Shade(cap, 0.5))
            : Paint.Radial(Lift(cap, 0.45), Shade(cap, 0.72), originX: 0.35, originY: 0.3);
        dc.DrawEllipse(face, null, centre, radius, radius);
        Text(dc, piston.Label, new Rect(centre.X - radius, centre.Y - radius, radius * 2, radius * 2), radius * (piston.Label.Length > 2 ? 0.75 : 1.05),
            C(Theme.PistonText), RipienoFonts.Ui);
        _pistons.Add(new PistonHit(centre, radius * 1.2, piston));
    }

    /// <summary>Balanced expression shoes in a row; the more open, the more the toe goes down and the less of the plate shows.</summary>
    /// <param name="studRadius">Size of the toe studs (about the thumb pistons').</param>
    public void DrawShoes(DrawingContext dc, Rect area, IReadOnlyList<(int Enclosure, string Name, int Value)> shoes, IReadOnlyList<Piston> toeStuds, double studRadius)
    {
        Color metal = C(Theme.PedalSharps), wood = C(Theme.Cheeks);
        if (Theme.Special == null) DrawKneeboard(dc, area);   // a special set has the knee board in its background
        double h = Math.Min(area.Height * 0.84, area.Width * 0.16), w = Math.Min(h * 0.62, area.Width * 0.08), gap = w * 0.6;
        double total = shoes.Count * w + Math.Max(0, shoes.Count - 1) * gap;
        double x = area.X + (area.Width - total) / 2, y = area.Bottom - h - area.Height * 0.05;
        for (int i = 0; i < shoes.Count; i++)
        {
            var slot = new Rect(x, y, w, h);
            Paint.Rounded(dc, Solid(Color.FromRgb(0x0A, 0x07, 0x05)), null, slot, w * 0.1, w * 0.1);
            double open = shoes[i].Value / 127.0;
            double plate = h * (0.95 - 0.5 * open);
            var shoe = new Rect(x + w * 0.06, y + h - plate, w * 0.88, plate);
            Paint.Rounded(dc, Gradient(Lift(metal, 0.3 - 0.15 * open), Shade(metal, 0.8)), new Pen(Solid(Shade(metal, 0.5)), 1), shoe, w * 0.08, w * 0.08);
            // Grip grooves across the plate
            var groove = new Pen(Solid(Color.FromArgb(90, 0, 0, 0)), Math.Max(0.8, w * 0.03));
            for (double gy = shoe.Y + plate * 0.15; gy < shoe.Bottom - plate * 0.1; gy += Math.Max(3, plate * 0.12))
                dc.DrawLine(groove, new Point(shoe.X + w * 0.12, gy), new Point(shoe.Right - w * 0.12, gy));
            Text(dc, shoes[i].Name, new Rect(x - gap * 0.4, y + h * 0.02, w + gap * 0.8, h * 0.2), Math.Max(6, w * 0.2), Color.FromArgb(230, 0xF0, 0xE4, 0xC8), Theme.Font);
            _shoes.Add(new ShoeHit(slot, shoes[i].Enclosure));
            x += w + gap;
        }
        // Toe studs: half left of the shoes, half right, as small as needed to stay on the board
        double shoesLeft = area.X + (area.Width - total) / 2, shoesRight = shoesLeft + total;
        double pad = Math.Min(area.Height, area.Width) * 0.1;
        int nLeft = (toeStuds.Count + 1) / 2, nRight = toeStuds.Count - nLeft;
        double radius = Math.Min(area.Height * 0.3, studRadius);
        if (nLeft > 0) radius = Math.Min(radius, (shoesLeft - area.X - 2 * pad) / (nLeft * 3));
        if (nRight > 0) radius = Math.Min(radius, (area.Right - shoesRight - 2 * pad) / (nRight * 3));
        if (radius < 2) return;
        double sy = area.Y + area.Height / 2 + (shoes.Count > 0 ? area.Height * 0.1 : 0);
        for (int i = 0; i < nLeft; i++)
            DrawPiston(dc, new Point(area.X + pad + radius * 1.5 + i * radius * 3, sy), radius, toeStuds[i]);
        for (int i = 0; i < nRight; i++)
            DrawPiston(dc, new Point(area.Right - pad - radius * 1.5 - (nRight - 1 - i) * radius * 3, sy), radius, toeStuds[nLeft + i]);
    }

    /// <summary>The board in front of the knees: a raised panel in a moulded frame, like the console's casework.</summary>
    private void DrawKneeboard(DrawingContext dc, Rect area)
    {
        Color wood = C(Theme.CentreWood);
        WoodSurface.Case(dc, Theme, Shade(wood, KneeboardShade), area);
        double inset = Math.Min(area.Height, area.Width) * 0.12;
        if (inset < 3) return;
        var panel = new Rect(area.X + inset, area.Y + inset, area.Width - 2 * inset, area.Height - 2 * inset);
        if (panel.Width < 10 || panel.Height < 10) return;
        double m = Math.Max(1.5, inset * 0.3);
        // Moulding: shadow on top and left, light on bottom and right (light comes from above)
        dc.DrawRectangle(Solid(Color.FromArgb(120, 0, 0, 0)), null, new Rect(panel.X - m, panel.Y - m, panel.Width + 2 * m, m));
        dc.DrawRectangle(Solid(Color.FromArgb(90, 0, 0, 0)), null, new Rect(panel.X - m, panel.Y, m, panel.Height));
        dc.DrawRectangle(Solid(Color.FromArgb(60, 255, 235, 200)), null, new Rect(panel.X - m, panel.Bottom, panel.Width + 2 * m, m));
        dc.DrawRectangle(Solid(Color.FromArgb(40, 255, 235, 200)), null, new Rect(panel.Right, panel.Y, m, panel.Height));
        WoodSurface.Case(dc, Theme, wood, panel);
        dc.DrawRectangle(Gradient(Color.FromArgb(40, 255, 240, 210), Color.FromArgb(50, 0, 0, 0)), null, panel);
    }

    public PistonHit? PistonAt(Point p) =>
        _pistons.FirstOrDefault(h => Math.Sqrt((h.Centre.X - p.X) * (h.Centre.X - p.X) + (h.Centre.Y - p.Y) * (h.Centre.Y - p.Y)) <= h.Radius);

    public ShoeHit? ShoeAt(Point p) => _shoes.FirstOrDefault(s => s.Area.Contains(p));

    /// <summary>Shoe value from where it is clicked: the top of the slot is closed, the bottom fully open.</summary>
    public static int ShoeValue(ShoeHit shoe, Point p) =>
        (int)Math.Round(Math.Clamp((p.Y - shoe.Area.Y) / shoe.Area.Height, 0, 1) * 127);

    private static SolidColorBrush Solid(Color c) => new(c);

    private void Text(DrawingContext dc, string text, Rect area, double size, Color colour, string font)
    {
        if (string.IsNullOrEmpty(text) || size * Dip < 4) return;   // pixels of the screen, as KeyboardPainter.DrawCentred
        var ft = Paint.Line(text, font, size, colour, Dip, area.Width);
        dc.DrawText(ft, new Point(area.X, area.Y + (area.Height - ft.Height) / 2));
    }
}
