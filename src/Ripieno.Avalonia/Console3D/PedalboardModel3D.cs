
namespace Ripieno.Player.Controls.Organ3D;

/// <summary>
/// A pedalboard in 3D (6 Nov 2026), millimetres, x to the right, y up from the floor, z towards the bench (the heel end
/// of the pedals is z = 0). As in the user's photos, catalogue and sketch and the AGO norms (Hauptwerk forum threads on
/// AGO pedalboards): parallel or radiating (the pedals draw together towards the bench, radius 2.6 m), flat or concave
/// (the outer pedals higher, radius 2.6 m); radiating, the sharps are longer at the sides and short in the middle with
/// their backs all at the same distance from the toe rail. Sharps: a top of 165 mm, 25 mm high at the front and
/// 38 mm at the back. Every pedal is hinged at its heel end, by the bench; pressed, its far end (toes, sharps) goes down 21 mm (13 Dec 2026: 15 mm did not show from the bench).
/// </summary>
public sealed class PedalboardModel3D
{
    public const double Length = 690, Pitch = 27.8, Bar = 20, Top = 70, Thickness = 22;
    // radiating, the shortest sharp (middle) is 150 mm and the outer ones about 1.8 times as long (user's photo of the parts)
    private const double SharpTop = 165, SharpTopRadiating = 150, SharpFront = 25, SharpBack = 38, Radius = 2600, SharpArc = 950;
    /// <summary>Depth of the toe rail, behind the sharps.</summary>
    internal const double Rail = 140;
    private const double Cheek = 48, PivotBehind = 60, PressDegrees = 1.75;

    private readonly Dictionary<int, (AxisAngleRotation3D Angle, Model3DGroup Group)> _pedals = new();

    /// <summary>The length of the shortest sharp, in the middle: where the console is measured from.</summary>
    public static double MiddleSharpLength(PedalSpec3D spec) => spec.Radiating ? SharpTopRadiating : SharpTop;
    private readonly Dictionary<GeometryModel3D, int> _parts = new();

    public Model3DGroup Model { get; } = new();

    public PedalboardModel3D(PedalSpec3D spec)
    {
        var naturals = spec.Naturals.Material();
        var sharps = spec.Sharps.Material();
        var wood = spec.Case.Material();
        // grey felt and a dark wooden floor: the black sharps must stand out against them, as in the photos
        var felt = new Finish3D("Feltro", Color.FromRgb(0x3A, 0x37, 0x34), Grain: 0.08).Material();
        var floor = new Finish3D("Fondo", Color.FromRgb(0x3B, 0x26, 0x18), Grain: 0.6).Material();

        // Where each pedal is across, at the back (toe end): a semitone apart, an empty place between E-F and B-C
        var places = new List<(int Midi, double X)>();
        double slot = 0;
        for (int m = spec.Lowest; m <= spec.Highest; m++)
        {
            if (m > spec.Lowest && (m % 12 is 0 or 5)) slot++;   // the gap where a sharp would be
            places.Add((m, slot * Pitch));
            slot++;
        }
        double centre = (places[0].X + places[^1].X) / 2;
        double half = (places[^1].X - places[0].X) / 2 + Bar / 2;

        foreach (var (midi, back) in places)
        {
            double x = back - centre;
            bool sharp = ManualGeometry.IsSharp(midi);
            double lift = spec.Concave ? x * x / (2 * Radius) : 0;
            // radiating, the sharps' backs keep to the toe rail and their fronts follow an arc: long at the sides, short in the middle
            double sharpLength = spec.Radiating ? SharpTopRadiating + x * x / (2 * SharpArc) : SharpTop;
            var pedal = new Model3DGroup();
            double angle = spec.Radiating ? -Math.Asin(x / (Radius + Length)) * 180 / Math.PI : 0;
            // radiating, every pedal is cut so its heel ends on the straight front line (user's sketch, 6 Nov 2026)
            double heel = spec.Radiating ? Radius - Radius / Math.Cos(angle * Math.PI / 180) : 0;
            AddPart(pedal, midi, new Mesh3D().Block(-Bar / 2, Bar / 2, Top - Thickness, Top, -Length - PivotBehind, heel).Model(naturals));
            if (sharp)
            {
                // the black block at the back: sloping top, front bevelled
                double front = -Length + sharpLength;
                var profile = new List<Point>
                {
                    new(-Length, Top), new(-Length, Top + SharpBack), new(front - 14, Top + SharpFront), new(front, Top + 6), new(front, Top),
                };
                AddPart(pedal, midi, new Mesh3D().Extrude(-Bar / 2 - 1, Bar / 2 + 1, profile).Model(sharps));
            }
            var press = new AxisAngleRotation3D(new Vector3D(1, 0, 0), 0);
            var place = new Transform3DGroup();
            // hinged at the heel end, by the bench: pressed, the far end (the toes, the sharps) goes down, the opposite of a
            // manual key (user 6 Nov 2026: «deve scendere da davanti al contrario della tastiera manuale»)
            place.Children.Add(new RotateTransform3D(press, new Point3D(0, Top - Thickness, heel)));
            place.Children.Add(new TranslateTransform3D(0, lift, 0));
            if (spec.Radiating)
            {
                // radiating: the pedal's axis passes through a point 2.6 m in front of the heels, its back is at x
                place.Children.Add(new RotateTransform3D(new AxisAngleRotation3D(new Vector3D(0, 1, 0), angle), new Point3D(0, 0, Radius)));
            }
            else place.Children.Add(new TranslateTransform3D(x, 0, 0));
            pedal.Transform = place;
            _pedals[midi] = (press, pedal);
            Model.Children.Add(pedal);
        }

        double left = -half - 12, right = half + 12, sideLift = spec.Concave ? half * half / (2 * Radius) : 0;
        // the floor of the box, the toe rail in black felt across the back
        Model.Children.Add(new Mesh3D().Block(left - Cheek, right + Cheek, 0, Top - Thickness - 2, -Length - Rail, 40).Model(floor));
        Model.Children.Add(new Mesh3D().Block(left, right, 0, Top + SharpBack + 8 + sideLift * 0.5, -Length - Rail, -Length + 4).Model(felt));
        // the sides: low at the front, rising in a curve towards the toe rail
        foreach (double x0 in new[] { left - Cheek, right })
            Model.Children.Add(new Mesh3D().Extrude(x0, x0 + Cheek, SideProfile(Top + 22 + sideLift, Top + SharpBack + 30 + sideLift)).Model(wood));
        AddFrontRail(spec, left, right, wood);
    }

    /// <summary>A side board seen from the side, clockwise: back, the rise to the rail height, the curve down, the low front.</summary>
    private static List<Point> SideProfile(double low, double high)
    {
        var points = new List<Point> { new(-Length - Rail, 0), new(-Length - Rail, high), new(-Length + 60, high) };
        for (int i = 1; i <= 5; i++)
        {
            double t = i / 6.0;
            points.Add(new(-Length + 60 + t * 220, high - (high - low) * (1 - Math.Cos(t * Math.PI)) / 2));
        }
        points.Add(new(-Length + 280, low));
        points.Add(new(60, low));
        points.Add(new(60, 0));
        return points;
    }

    /// <summary>
    /// The front rail before the heels: straight seen from above (the user's sketch); on a concave pedalboard its top
    /// rises towards the ends with the pedals.
    /// </summary>
    private void AddFrontRail(PedalSpec3D spec, double left, double right, Material wood)
    {
        const double back = 18;
        if (!spec.Concave)
        {
            Model.Children.Add(new Mesh3D().Block(left - Cheek, right + Cheek, 0, Top - 4, back, back + 42).Model(wood));
            return;
        }
        // seen from the front: flat underneath, the top rising towards both ends with the pedals; one smooth board
        double from = left - Cheek, to = right + Cheek;
        var profile = new List<Point> { new(from, 0) };
        for (int i = 0; i <= 24; i++)
        {
            double x = from + (to - from) * i / 24;
            profile.Add(new(x, Top - 4 + x * x / (2 * Radius)));
        }
        profile.Add(new(to, 0));
        Model.Children.Add(new Mesh3D().ExtrudeAcross(back, back + 42, profile).Model(wood));
    }

    private void AddPart(Model3DGroup pedal, int midi, GeometryModel3D part)
    {
        pedal.Children.Add(part);
        _parts[part] = midi;
    }

    public int? KeyOf(GeometryModel3D part) => _parts.TryGetValue(part, out int midi) ? midi : null;

    /// <summary>
    /// A pedal's rotation, its group and the angle it has when pressed (negative: about the heel the far end turns down);
    /// null for an unknown one. The console moves it (<see cref="ConsoleModel3D.Press"/>), as it moves the keys.
    /// </summary>
    internal (AxisAngleRotation3D Angle, Model3DGroup Group, double Pressed)? Find(int midi) =>
        _pedals.TryGetValue(midi, out var pedal) ? (pedal.Angle, pedal.Group, -PressDegrees) : null;
}
