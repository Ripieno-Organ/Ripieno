
namespace Ripieno.Player.Controls.Organ3D;

/// <summary>Where the eye is: position, where it looks, which way is up.</summary>
public readonly record struct CameraPose(Point3D Position, Vector3D Look, Vector3D Up);

/// <summary>
/// The camera of the 3D console, the same for both renderers (6 Nov 2026): it faces the middle square on, never turned;
/// the tilt only lifts it, from the organist's eyes (0°) to straight above (90°); the distance makes the whole console
/// fill the picture across, or in height when that is the tighter one.
/// </summary>
public static class Camera3D
{
    /// <summary>Horizontal field of view, degrees.</summary>
    public const double FieldOfView = 32;

    /// <summary>The same view as a vertical field of view (the renderer measures it up and down, the model across).</summary>
    public static double VerticalFieldOfView(double aspect) =>
        2 * Math.Atan(Math.Tan(FieldOfView * Math.PI / 360) / Math.Max(0.1, aspect)) * 180 / Math.PI;

    /// <summary>
    /// What the camera frames at a zoom from 0 (the keys and the pedalboard fill the picture) to 1 (the whole organ):
    /// the box grows from the keys to everything (6 Nov 2026, user: «ingrandire sulla tastiera e pedaliera, poi se
    /// l'utente lo vuole vedere per intero fa lo zoom»).
    /// </summary>
    /// <summary>The nearest zoom: past the keys and pedals, a few octaves of the manuals fill the picture.</summary>
    public const double MinZoom = -1;

    /// <summary>
    /// Below 0 (6 Nov 2026, user: «ingrandire fino a vedere le tastiere da vicino») the box goes from the keys and the
    /// pedalboard to the manuals alone, then shrinks round their middle to a few octaves.
    /// </summary>
    public static Rect3D Framed(ConsoleModel3D console, double zoom)
    {
        Rect3D near = console.PlayBounds, far = console.FarBounds ?? console.Bounds;
        if (near.IsEmpty) return far;
        if (zoom < 0)
        {
            double t = Math.Clamp(-zoom, 0, 1);
            var manuals = console.ManualBounds.IsEmpty ? near : console.ManualBounds;
            var box = Lerp(near, manuals, Math.Min(1, t * 2));
            double shrink = 1 - 0.7 * Math.Max(0, t * 2 - 1);
            var c = new Point3D(box.X + box.SizeX / 2, box.Y + box.SizeY / 2, box.Z + box.SizeZ / 2);
            return new Rect3D(c.X - box.SizeX * shrink / 2, c.Y - box.SizeY * shrink / 2, c.Z - box.SizeZ * shrink / 2,
                box.SizeX * shrink, box.SizeY * shrink, box.SizeZ * shrink);
        }
        return Lerp(near, far, Math.Clamp(zoom, 0, 1));
    }

    private static Rect3D Lerp(Rect3D a, Rect3D b, double t)
    {
        double L(double p, double q) => p + (q - p) * t;
        double x0 = L(a.X, b.X), y0 = L(a.Y, b.Y), z0 = L(a.Z, b.Z);
        return new Rect3D(x0, y0, z0, L(a.X + a.SizeX, b.X + b.SizeX) - x0, L(a.Y + a.SizeY, b.Y + b.SizeY) - y0, L(a.Z + a.SizeZ, b.Z + b.SizeZ) - z0);
    }

    /// <param name="pan">How far the middle of the picture is moved off the framed box (zooming towards a point, dragging).</param>
    public static CameraPose For(ConsoleModel3D console, double zoom, double tilt, double aspect, double yaw = 0, Vector3D pan = default)
    {
        var b = Framed(console, zoom);
        b.Offset(pan);
        return For(b, tilt, aspect, yaw);
    }

    /// <summary>The middle of what the camera looks at.</summary>
    public static Point3D Centre(ConsoleModel3D console, double zoom, Vector3D pan)
    {
        var b = Framed(console, zoom);
        return new Point3D(b.X + b.SizeX / 2 + pan.X, b.Y + b.SizeY / 2 + pan.Y, b.Z + b.SizeZ / 2 + pan.Z);
    }

    /// <param name="yaw">Turned round the organ, degrees: 0 = square on, positive = from the right.</param>
    public static CameraPose For(Rect3D b, double tilt, double aspect, double yaw = 0)
    {
        var centre = new Point3D(b.X + b.SizeX / 2, b.Y + b.SizeY / 2, b.Z + b.SizeZ / 2);
        double halfFov = FieldOfView * Math.PI / 360;
        double fitWidth = b.SizeX * 1.06 / 2 / Math.Tan(halfFov);
        double a = tilt * Math.PI / 180, y = yaw * Math.PI / 180;
        double seenHeight = b.SizeY * Math.Cos(a) + b.SizeZ * Math.Sin(a);
        double fitHeight = seenHeight * 1.15 / 2 / Math.Tan(halfFov) * aspect;
        double distance = Math.Max(fitWidth, fitHeight) + b.SizeZ / 2;
        var direction = new Vector3D(Math.Sin(y) * Math.Cos(a), Math.Sin(a), Math.Cos(y) * Math.Cos(a));
        // up on the screen: the way the eye moves when the tilt grows (never parallel to the look, even from above)
        var up = new Vector3D(-Math.Sin(y) * Math.Sin(a), Math.Cos(a), -Math.Cos(y) * Math.Sin(a));
        return new CameraPose(centre + direction * distance, -direction * distance, up);
    }
}
