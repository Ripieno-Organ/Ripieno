
namespace Ripieno.Player.Controls.Organ3D;

/// <summary>
/// Builds the solids of the console: boxes, and boxes whose top is smaller than their base (a sharp tapers, a natural
/// has a slightly rounded edge). Texture coordinates follow the length of the piece (z) so the wood grain runs along the
/// keys and the cheeks, as in a real console; one texture tile is <see cref="GrainTile"/> millimetres.
/// </summary>
internal sealed class Mesh3D
{
    /// <summary>Millimetres covered by one tile of a grain texture: across, along.</summary>
    public static Size GrainTile => Finish3D.GrainTile;


    private readonly MeshGeometry3D _mesh = new();

    // Every piece takes its own part of the grain, as every key and bar is cut from a different place of the board:
    // without this all the keys show the same figure at the same place and read as printed.
    private static readonly Random Cut = new(1959);
    private readonly double _du, _dv;

    public Mesh3D()
    {
        lock (Cut)
        {
            _du = Cut.NextDouble();
            _dv = Cut.NextDouble();
        }
    }

    /// <summary>
    /// A solid from x0..x1, y0..y1, z0..z1 (z1 at the front). The top face is drawn in by <paramref name="insetX"/> on each
    /// side and <paramref name="insetFront"/> at the front: 0 gives a plain box.
    /// </summary>
    public Mesh3D Block(double x0, double x1, double y0, double y1, double z0, double z1, double insetX = 0, double insetFront = 0)
    {
        // base corners b, top corners t; front = z1
        var b = new[] { new Point3D(x0, y0, z1), new Point3D(x1, y0, z1), new Point3D(x1, y0, z0), new Point3D(x0, y0, z0) };
        var t = new[]
        {
            new Point3D(x0 + insetX, y1, z1 - insetFront), new Point3D(x1 - insetX, y1, z1 - insetFront),
            new Point3D(x1 - insetX, y1, z0), new Point3D(x0 + insetX, y1, z0),
        };
        // the grain runs along the longest side of the piece: across for slips and boards, front to back for keys and cheeks
        _alongX = x1 - x0 > z1 - z0;
        Quad(t[0], t[1], t[2], t[3], Axis.Top);       // top
        Quad(b[0], b[1], t[1], t[0], Axis.Front);     // front
        Quad(b[1], b[2], t[2], t[1], Axis.Side);      // right
        Quad(b[2], b[3], t[3], t[2], Axis.Front);     // back
        Quad(b[3], b[0], t[0], t[3], Axis.Side);      // left
        Quad(b[3], b[2], b[1], b[0], Axis.Top);       // bottom
        return this;
    }

    /// <summary>
    /// A profile drawn in the x-y plane (seen from the front), clockwise, extruded from z0 (back) to z1 (front): a board
    /// curving across, like the front rail of a concave pedalboard, smooth instead of in steps.
    /// </summary>
    public Mesh3D ExtrudeAcross(double z0, double z1, IReadOnlyList<Point> profile) =>
        Extrude(z0, z1, profile, (along, p) => new Point3D(p.X, p.Y, along), (dh, dy) => new Vector3D(-dy, dh, 0), new Vector3D(0, 0, 1));

    /// <summary>
    /// A profile drawn in the z-y plane (z towards the front, y up), clockwise seen from the right, extruded from x0 to x1:
    /// the shape of a key seen from its side, with its rounded nose and the undercut below. Where two sides of the profile
    /// meet at less than 40° they share a normal, so a rounded edge takes the light smoothly instead of in facets.
    /// Not to be mixed with <see cref="Block"/> in the same mesh (this one carries normals, a block does not).
    /// </summary>
    public Mesh3D Extrude(double x0, double x1, IReadOnlyList<Point> profile) =>
        Extrude(x0, x1, profile, (along, p) => new Point3D(along, p.Y, p.X), (dh, dy) => new Vector3D(0, dh, -dy), new Vector3D(1, 0, 0));

    /// <summary>
    /// A profile drawn in the x-y plane (seen from the front), clockwise, run from z0 (back) to a front that leans back as
    /// it rises: <paramref name="frontAt"/> gives the front's z at a height. A sharp: its section is a tapered bar with
    /// rounded top edges, its front slopes back like the original block's.
    /// </summary>
    public Mesh3D ExtrudeAcross(double z0, Func<double, double> frontAt, Vector3D frontNormal, IReadOnlyList<Point> profile)
    {
        frontNormal.Normalize();
        return Extrude(0, 1, profile, (along, p) => new Point3D(p.X, p.Y, along == 0 ? z0 : frontAt(p.Y)), (dh, dy) => new Vector3D(-dy, dh, 0), frontNormal);
    }

    /// <summary>
    /// Like <see cref="Extrude(double, double, IReadOnlyList{Point})"/>, a side profile (z-y, clockwise seen from the right)
    /// run from x0 to x1, but with every edge rounded by <paramref name="radius"/>: the long top edges of a key and the
    /// corners of its nose take a soft highlight instead of a hard line (6 Nov 2026, «bordi smussati dei tasti»). The solid
    /// is the profile drawn in by the radius, swept by a ball of that radius, so it stays inside x0..x1 and the profile.
    /// </summary>
    public Mesh3D ExtrudeRounded(double x0, double x1, IReadOnlyList<Point> profile, double radius, int steps = 3)
    {
        int n = profile.Count;
        double b = radius;
        // outward normal of each side in the profile plane (z, y): (-dy, dz)
        var side = new Vector[n];
        for (int i = 0; i < n; i++)
        {
            Vector d = profile[(i + 1) % n] - profile[i];
            var normal = new Vector(-d.Y, d.X);
            normal.Normalize();
            side[i] = normal;
        }
        // the profile drawn in by the radius (mitred), and the directions the ball takes round each corner
        var core = new Point[n];
        var ring = new List<(int Vertex, Vector Out, double S)>();
        double s = 0;
        for (int v = 0; v < n; v++)
        {
            Vector nIn = side[(v - 1 + n) % n], nOut = side[v];
            var miter = (nIn + nOut) / Math.Max(0.25, 1 + nIn * nOut);
            if (miter.Length > 2) miter *= 2 / miter.Length;
            core[v] = profile[v] - b * miter;
            Vector incoming = profile[v] - profile[(v - 1 + n) % n];
            s += incoming.Length;
            bool convex = nIn * (profile[(v + 1) % n] - profile[v]) < 0;
            double turn = Vector.AngleBetween(nIn, nOut);
            if (Math.Abs(turn) < 40 || !convex)
            {
                var mean = nIn + nOut;
                mean.Normalize();
                ring.Add((v, mean, s));
                continue;
            }
            int parts = Math.Max(1, (int)Math.Ceiling(Math.Abs(turn) / 30));
            double start = Math.Atan2(nIn.Y, nIn.X);
            for (int k = 0; k <= parts; k++)
            {
                double a = start + turn * Math.PI / 180 * k / parts;
                ring.Add((v, new Vector(Math.Cos(a), Math.Sin(a)), s));
            }
        }

        // columns across x: from the left cap round the left edge, then round the right edge to the right cap
        var columns = new List<(double X, double Lateral, double Out)>();
        for (int k = 0; k <= steps; k++)
        {
            double t = k * Math.PI / 2 / steps;
            columns.Add((x0 + b - b * Math.Cos(t), -Math.Cos(t), Math.Sin(t)));
        }
        for (int k = steps; k >= 0; k--)
        {
            double t = k * Math.PI / 2 / steps;
            columns.Add((x1 - b + b * Math.Cos(t), Math.Cos(t), Math.Sin(t)));
        }

        int first = _mesh.Positions.Count, width = columns.Count;
        foreach (var (vertex, outward, length) in ring)
            foreach (var (x, lateral, outShare) in columns)
            {
                var p = core[vertex] + b * outShare * outward;
                _mesh.Positions.Add(new Point3D(x, p.Y, p.X));
                _mesh.Normals.Add(Normal(new Vector3D(lateral, outShare * outward.Y, outShare * outward.X)));
                _mesh.TextureCoordinates.Add(new Point(_du + x / GrainTile.Width, _dv + length / GrainTile.Height));
            }
        for (int r = 0; r < ring.Count; r++)
        {
            int next = (r + 1) % ring.Count;
            for (int c = 0; c + 1 < width; c++)
            {
                int a = first + r * width + c, bb = a + 1, d = first + next * width + c, e = d + 1;
                var outward = _mesh.Normals[a] + _mesh.Normals[e];
                if (outward.Length < 1e-9) continue;
                Triangle(a, bb, e, outward);
                Triangle(a, e, d, outward);
            }
        }

        var triangles = EarClip(core);
        foreach (var (x, outward) in new[] { (x0, new Vector3D(-1, 0, 0)), (x1, new Vector3D(1, 0, 0)) })
        {
            int start = _mesh.Positions.Count;
            foreach (var p in core)
            {
                _mesh.Positions.Add(new Point3D(x, p.Y, p.X));
                _mesh.Normals.Add(outward);
                _mesh.TextureCoordinates.Add(new Point(_du + p.Y / GrainTile.Width, _dv - p.X / GrainTile.Height));
            }
            for (int k = 0; k + 2 < triangles.Count; k += 3)
                Triangle(start + triangles[k], start + triangles[k + 1], start + triangles[k + 2], outward);
        }
        return this;
    }

    /// <summary>
    /// The polygon with its corners at <paramref name="corners"/> replaced by round arcs of <paramref name="radius"/>
    /// (a fillet, as a plane leaves on an edge).
    /// </summary>
    public static IReadOnlyList<Point> Fillet(IReadOnlyList<Point> polygon, double radius, params int[] corners)
    {
        var result = new List<Point>();
        for (int i = 0; i < polygon.Count; i++)
        {
            var c = polygon[i];
            if (!corners.Contains(i)) { result.Add(c); continue; }
            Vector u1 = polygon[(i - 1 + polygon.Count) % polygon.Count] - c;
            Vector u2 = polygon[(i + 1) % polygon.Count] - c;
            u1.Normalize();
            u2.Normalize();
            double half = Vector.AngleBetween(u1, u2) * Math.PI / 360;
            half = Math.Abs(half);
            var bisector = u1 + u2;
            bisector.Normalize();
            var centre = c + bisector * (radius / Math.Sin(half));
            Point from = c + u1 * (radius / Math.Tan(half)), to = c + u2 * (radius / Math.Tan(half));
            double a0 = Math.Atan2(from.Y - centre.Y, from.X - centre.X), a1 = Math.Atan2(to.Y - centre.Y, to.X - centre.X);
            double sweep = a1 - a0;
            if (sweep > Math.PI) sweep -= 2 * Math.PI;
            if (sweep < -Math.PI) sweep += 2 * Math.PI;
            const int steps = 4;
            for (int k = 0; k <= steps; k++)
            {
                double a = a0 + sweep * k / steps;
                result.Add(new Point(centre.X + radius * Math.Cos(a), centre.Y + radius * Math.Sin(a)));
            }
        }
        return result;
    }

    /// <param name="at">A point of the profile at a place along the extrusion, in 3D.</param>
    /// <param name="outward">The outward normal of a profile side going (dh, dy) clockwise: (-dy, dh) in the profile plane.</param>
    /// <param name="axis">The direction of the extrusion (the cap at its end faces this way).</param>
    private Mesh3D Extrude(double x0, double x1, IReadOnlyList<Point> profile, Func<double, Point, Point3D> at, Func<double, double, Vector3D> outward, Vector3D axis)
    {
        int n = profile.Count;
        var edge = new Vector3D[n];
        for (int i = 0; i < n; i++)
        {
            var a = profile[i];
            var b = profile[(i + 1) % n];
            var normal = outward(b.X - a.X, b.Y - a.Y);
            normal.Normalize();
            edge[i] = normal;
        }
        Vector3D Smooth(int vertexEdge, int otherEdge) =>
            Vector3D.AngleBetween(edge[vertexEdge], edge[otherEdge]) < 40 ? Normal(edge[vertexEdge] + edge[otherEdge]) : edge[vertexEdge];

        _alongX = false;
        for (int i = 0; i < n; i++)
        {
            var a = profile[i];
            var b = profile[(i + 1) % n];
            var na = Smooth(i, (i - 1 + n) % n);
            var nb = Smooth(i, (i + 1) % n);
            Quad(at(x0, a), at(x1, a), at(x1, b), at(x0, b), Axis.Top, edge[i]);
            foreach (var v in new[] { na, na, nb, nb }) _mesh.Normals.Add(v);
        }
        foreach (var (x, side) in new[] { (x0, -axis), (x1, axis) })
        {
            int start = _mesh.Positions.Count;
            foreach (var p in profile)
            {
                _mesh.Positions.Add(at(x, p));
                _mesh.Normals.Add(side);
                _mesh.TextureCoordinates.Add(new Point(_du + p.Y / GrainTile.Width, _dv - p.X / GrainTile.Height));
            }
            var triangles = EarClip(profile);
            for (int k = 0; k + 2 < triangles.Count; k += 3)
                Triangle(start + triangles[k], start + triangles[k + 1], start + triangles[k + 2], side);
        }
        return this;
    }

    /// <summary>
    /// A solid of revolution about the y axis through <paramref name="centre"/>: the profile is (radius, height) from the
    /// bottom up, turned in <paramref name="segments"/> steps. A pipe (foot cone, body), a drawknob (shank, head). Normals
    /// follow the profile's slope, so a turned shape takes the light smoothly. A radius of 0 closes the shape at that end.
    /// Not to be mixed with <see cref="Block"/> in the same mesh (it carries normals).
    /// </summary>
    public Mesh3D Lathe(Point3D centre, IReadOnlyList<Point> profile, int segments = 24)
    {
        int rings = profile.Count;
        // the slope of each profile step, to tilt the normals of a cone
        var slope = new Vector[rings];
        for (int i = 0; i < rings; i++)
        {
            var a = profile[Math.Max(0, i - 1)];
            var b = profile[Math.Min(rings - 1, i + 1)];
            slope[i] = new Vector(b.X - a.X, b.Y - a.Y);
        }
        int start = _mesh.Positions.Count;
        for (int i = 0; i < rings; i++)
            for (int s = 0; s <= segments; s++)
            {
                double angle = 2 * Math.PI * s / segments, c = Math.Cos(angle), sn = Math.Sin(angle);
                var p = profile[i];
                _mesh.Positions.Add(new Point3D(centre.X + p.X * c, centre.Y + p.Y, centre.Z + p.X * sn));
                // outward: perpendicular to the profile (dh, -dr) turned round the axis
                var n = new Vector3D(slope[i].Y * c, -slope[i].X, slope[i].Y * sn);
                if (n.Length < 1e-9) n = new Vector3D(0, p.Y > profile[0].Y ? 1 : -1, 0);
                n.Normalize();
                _mesh.Normals.Add(n);
                _mesh.TextureCoordinates.Add(new Point(_du + (double)s / segments, _dv + p.Y / GrainTile.Height));
            }
        for (int i = 0; i + 1 < rings; i++)
            for (int s = 0; s < segments; s++)
            {
                int a = start + i * (segments + 1) + s, b = a + 1, c = a + segments + 1, d = c + 1;
                var outward = _mesh.Normals[a];
                Triangle(a, c, b, outward);
                Triangle(b, c, d, outward);
            }
        return this;
    }

    private static Vector3D Normal(Vector3D v)
    {
        v.Normalize();
        return v;
    }

    /// <summary>Triangles of a simple polygon (the key's side): cut off one convex corner with nothing inside it at a time.</summary>
    private static List<int> EarClip(IReadOnlyList<Point> polygon)
    {
        var left = Enumerable.Range(0, polygon.Count).ToList();
        var triangles = new List<int>();
        // signed area tells the winding; ears are corners turning the same way as the whole outline
        double area = 0;
        for (int i = 0; i < polygon.Count; i++)
        {
            var a = polygon[i];
            var b = polygon[(i + 1) % polygon.Count];
            area += a.X * b.Y - b.X * a.Y;
        }
        double turn = Math.Sign(area);
        int guard = 0;
        while (left.Count > 3 && guard++ < 10000)
        {
            bool cut = false;
            for (int i = 0; i < left.Count; i++)
            {
                int ia = left[(i - 1 + left.Count) % left.Count], ib = left[i], ic = left[(i + 1) % left.Count];
                Point a = polygon[ia], b = polygon[ib], c = polygon[ic];
                double cross = (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);
                if (Math.Sign(cross) != turn) continue;
                if (left.Any(j => j != ia && j != ib && j != ic && Inside(polygon[j], a, b, c))) continue;
                triangles.AddRange([ia, ib, ic]);
                left.RemoveAt(i);
                cut = true;
                break;
            }
            if (!cut) break;
        }
        if (left.Count == 3) triangles.AddRange(left);
        return triangles;
    }

    private static bool Inside(Point p, Point a, Point b, Point c)
    {
        double d1 = (p.X - b.X) * (a.Y - b.Y) - (a.X - b.X) * (p.Y - b.Y);
        double d2 = (p.X - c.X) * (b.Y - c.Y) - (b.X - c.X) * (p.Y - c.Y);
        double d3 = (p.X - a.X) * (c.Y - a.Y) - (c.X - a.X) * (p.Y - a.Y);
        bool negative = d1 < 0 || d2 < 0 || d3 < 0, positive = d1 > 0 || d2 > 0 || d3 > 0;
        return !(negative && positive);
    }

    private enum Axis { Top, Front, Side }

    private bool _alongX;

    /// <summary>
    /// Adds a triangle wound counter-clockwise seen from <paramref name="outward"/>: WPF lights a face by its winding, so a
    /// face given an outward normal but wound the other way would be lit as if seen from behind (dark).
    /// </summary>
    /// <summary>
    /// A flat round face across the y axis at height <paramref name="y"/>, facing +y, its picture laid flat on it (u along
    /// x, v along z): the lettered porcelain face of a drawknob.
    /// </summary>
    public Mesh3D Disc(double radius, double y, int segments = 32)
    {
        int centre = _mesh.Positions.Count;
        var up = new Vector3D(0, 1, 0);
        _mesh.Positions.Add(new Point3D(0, y, 0));
        _mesh.Normals.Add(up);
        _mesh.TextureCoordinates.Add(new Point(0.5, 0.5));
        for (int s = 0; s <= segments; s++)
        {
            double angle = 2 * Math.PI * s / segments, x = radius * Math.Cos(angle), z = radius * Math.Sin(angle);
            _mesh.Positions.Add(new Point3D(x, y, z));
            _mesh.Normals.Add(up);
            _mesh.TextureCoordinates.Add(new Point(0.5 + x / (2 * radius), 0.5 + z / (2 * radius)));
        }
        for (int s = 0; s < segments; s++) Triangle(centre, centre + 1 + s, centre + 2 + s, up);
        return this;
    }

    private void Triangle(int a, int b, int c, Vector3D outward)
    {
        Point3D pa = _mesh.Positions[a], pb = _mesh.Positions[b], pc = _mesh.Positions[c];
        bool along = Vector3D.DotProduct(Vector3D.CrossProduct(pb - pa, pc - pa), outward) >= 0;
        _mesh.TriangleIndices.Add(a);
        _mesh.TriangleIndices.Add(along ? b : c);
        _mesh.TriangleIndices.Add(along ? c : b);
    }

    private void Quad(Point3D a, Point3D b, Point3D c, Point3D d, Axis axis, Vector3D? outward = null)
    {
        int i = _mesh.Positions.Count;
        foreach (var p in new[] { a, b, c, d })
        {
            _mesh.Positions.Add(p);
            var uv = axis switch
            {
                Axis.Top when _alongX => new Point(-p.Z / GrainTile.Width, p.X / GrainTile.Height),
                Axis.Top => new Point(p.X / GrainTile.Width, -p.Z / GrainTile.Height),
                Axis.Front when _alongX => new Point(p.Y / GrainTile.Width, p.X / GrainTile.Height),
                Axis.Front => new Point(p.X / GrainTile.Width, -p.Y / GrainTile.Height),
                _ => new Point(p.Y / GrainTile.Width, -p.Z / GrainTile.Height),
            };
            _mesh.TextureCoordinates.Add(new Point(uv.X + _du, uv.Y + _dv));
        }
        // two triangles, counter-clockwise seen from outside
        if (outward is { } n)
        {
            Triangle(i, i + 1, i + 2, n);
            Triangle(i, i + 2, i + 3, n);
            return;
        }
        _mesh.TriangleIndices.Add(i); _mesh.TriangleIndices.Add(i + 1); _mesh.TriangleIndices.Add(i + 2);
        _mesh.TriangleIndices.Add(i); _mesh.TriangleIndices.Add(i + 2); _mesh.TriangleIndices.Add(i + 3);
    }

    public GeometryModel3D Model(Material material)
    {
        _mesh.Freeze();
        var model = new GeometryModel3D(_mesh, material) { BackMaterial = material };
        return model;
    }
}
