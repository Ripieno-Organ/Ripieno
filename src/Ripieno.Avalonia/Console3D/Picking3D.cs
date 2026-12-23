namespace Ripieno.Player.Controls.Organ3D;

/// <summary>
/// What of the model is under a point of the picture (25 Nov 2026, the 3D on Avalonia): a ray from the camera through the
/// point, tested against every triangle of the model as it stands (keys down, knobs drawn). Worked out on the model itself,
/// not asked of the graphics card, so it needs no DirectX and gives the same answer as the pictures' outlines.
/// </summary>
internal static class Picking3D
{
    /// <summary>The nearest part hit and the point hit, or null over the background.</summary>
    /// <param name="at">The point, in pixels of a picture <paramref name="width"/> x <paramref name="height"/>.</param>
    /// <param name="zoom">The parts shown only from afar are not hit close up (they are not drawn there).</param>
    public static (GeometryModel3D Part, Point3D Point)? Hit(ConsoleModel3D console, CameraPose pose, double width, double height, Point at, double zoom)
    {
        if (width <= 0 || height <= 0) return null;
        double aspect = width / height;
        var f = pose.Look; f.Normalize();
        var u = pose.Up; u.Normalize();
        var r = Vector3D.CrossProduct(f, u); r.Normalize();
        u = Vector3D.CrossProduct(r, f);
        double tanH = Math.Tan(Camera3D.FieldOfView * Math.PI / 360), tanV = tanH / aspect;
        double x = at.X / width * 2 - 1, y = 1 - at.Y / height * 2;
        var direction = f + r * (x * tanH) + u * (y * tanV);
        direction.Normalize();

        (GeometryModel3D Part, double Distance)? best = null;
        var hidden = zoom >= 0.5 ? new HashSet<Model3DGroup>() : console.FarOnly.ToHashSet();
        Walk(console.Model, Matrix3D.Identity, hidden, (part, mesh, matrix) =>
        {
            var p = mesh.Positions;
            var index = mesh.TriangleIndices;
            // the triangles' corners where they stand now
            var world = new Point3D[p.Count];
            for (int i = 0; i < world.Length; i++) world[i] = matrix.Transform(p[i]);
            for (int t = 0; t + 2 < index.Count; t += 3)
                if (Distance(pose.Position, direction, world[index[t]], world[index[t + 1]], world[index[t + 2]]) is { } d && (best == null || d < best.Value.Distance))
                    best = (part, d);
        });
        return best is { } b ? (b.Part, pose.Position + direction * b.Distance) : null;
    }

    /// <summary>Möller-Trumbore: how far along the ray the triangle is, null when missed (both faces count).</summary>
    private static double? Distance(Point3D origin, Vector3D direction, Point3D a, Point3D b, Point3D c)
    {
        Vector3D e1 = b - a, e2 = c - a;
        var pv = Vector3D.CrossProduct(direction, e2);
        double det = Vector3D.DotProduct(e1, pv);
        if (Math.Abs(det) < 1e-12) return null;
        double inv = 1 / det;
        var tv = origin - a;
        double u = Vector3D.DotProduct(tv, pv) * inv;
        if (u < 0 || u > 1) return null;
        var qv = Vector3D.CrossProduct(tv, e1);
        double v = Vector3D.DotProduct(direction, qv) * inv;
        if (v < 0 || u + v > 1) return null;
        double t = Vector3D.DotProduct(e2, qv) * inv;
        return t > 1 ? t : null;
    }

    private static void Walk(Model3D model, Matrix3D parent, HashSet<Model3DGroup> hidden, Action<GeometryModel3D, MeshGeometry3D, Matrix3D> visit)
    {
        if (model is Model3DGroup shut && hidden.Contains(shut)) return;
        var matrix = model.Transform is { } t ? t.Value * parent : parent;
        if (model is Model3DGroup group)
            foreach (var child in group.Children) Walk(child, matrix, hidden, visit);
        else if (model is GeometryModel3D { Geometry: { } mesh } geometry)
            visit(geometry, mesh, matrix);
    }
}
