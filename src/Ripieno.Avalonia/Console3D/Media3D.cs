namespace Ripieno.Player.Controls.Organ3D;

// The few WPF Media3D types the 3D console model was written with (25 Nov 2026, user: «trasforma il 3d in avalonia»):
// the same names, the same maths (row vectors, a point times the matrix, the offset in the last row) and the same
// bounds as WPF, so the model, the camera and the pictures made from it come out as they did in the WPF program.
// Only what the model uses is here.

/// <summary>A point in space (millimetres).</summary>
public struct Point3D(double x, double y, double z) : IEquatable<Point3D>
{
    public double X = x, Y = y, Z = z;

    public static Point3D operator +(Point3D p, Vector3D v) => new(p.X + v.X, p.Y + v.Y, p.Z + v.Z);
    public static Point3D operator -(Point3D p, Vector3D v) => new(p.X - v.X, p.Y - v.Y, p.Z - v.Z);
    public static Vector3D operator -(Point3D a, Point3D b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
    public static bool operator ==(Point3D a, Point3D b) => a.Equals(b);
    public static bool operator !=(Point3D a, Point3D b) => !a.Equals(b);
    public static explicit operator Vector3D(Point3D p) => new(p.X, p.Y, p.Z);

    public void Offset(double dx, double dy, double dz) { X += dx; Y += dy; Z += dz; }

    public readonly bool Equals(Point3D o) => X == o.X && Y == o.Y && Z == o.Z;
    public override readonly bool Equals(object? obj) => obj is Point3D p && Equals(p);
    public override readonly int GetHashCode() => HashCode.Combine(X, Y, Z);
    public override readonly string ToString() => FormattableString.Invariant($"{X},{Y},{Z}");
}

/// <summary>A direction or a distance in space; <see cref="Normalize"/> changes it in place, as in WPF.</summary>
public struct Vector3D(double x, double y, double z) : IEquatable<Vector3D>
{
    public double X = x, Y = y, Z = z;

    public readonly double Length => Math.Sqrt(X * X + Y * Y + Z * Z);
    public readonly double LengthSquared => X * X + Y * Y + Z * Z;

    public void Normalize()
    {
        double length = Length;
        X /= length; Y /= length; Z /= length;
    }

    public void Negate() { X = -X; Y = -Y; Z = -Z; }

    public static double DotProduct(Vector3D a, Vector3D b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;

    public static Vector3D CrossProduct(Vector3D a, Vector3D b) =>
        new(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);

    /// <summary>Degrees between two directions (0..180).</summary>
    public static double AngleBetween(Vector3D a, Vector3D b)
    {
        a.Normalize();
        b.Normalize();
        double dot = DotProduct(a, b);
        // as WPF: the half-difference form keeps small angles accurate
        double angle = dot < 0 ? Math.PI - 2 * Math.Asin((-a - b).Length / 2) : 2 * Math.Asin((a - b).Length / 2);
        return angle * 180 / Math.PI;
    }

    public static Vector3D operator +(Vector3D a, Vector3D b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
    public static Vector3D operator -(Vector3D a, Vector3D b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
    public static Point3D operator +(Vector3D v, Point3D p) => p + v;
    public static Vector3D operator -(Vector3D v) => new(-v.X, -v.Y, -v.Z);
    public static Vector3D operator *(Vector3D v, double s) => new(v.X * s, v.Y * s, v.Z * s);
    public static Vector3D operator *(double s, Vector3D v) => v * s;
    public static Vector3D operator /(Vector3D v, double s) => new(v.X / s, v.Y / s, v.Z / s);
    public static bool operator ==(Vector3D a, Vector3D b) => a.Equals(b);
    public static bool operator !=(Vector3D a, Vector3D b) => !a.Equals(b);
    public static explicit operator Point3D(Vector3D v) => new(v.X, v.Y, v.Z);

    public readonly bool Equals(Vector3D o) => X == o.X && Y == o.Y && Z == o.Z;
    public override readonly bool Equals(object? obj) => obj is Vector3D v && Equals(v);
    public override readonly int GetHashCode() => HashCode.Combine(X, Y, Z);
    public override readonly string ToString() => FormattableString.Invariant($"{X},{Y},{Z}");
}

/// <summary>A 4x4 matrix for row vectors (a point times the matrix), the offset in the last row: WPF's layout.</summary>
public struct Matrix3D
{
    public double M11, M12, M13, M14, M21, M22, M23, M24, M31, M32, M33, M34, OffsetX, OffsetY, OffsetZ, M44;

    public Matrix3D(double m11, double m12, double m13, double m14, double m21, double m22, double m23, double m24,
        double m31, double m32, double m33, double m34, double offsetX, double offsetY, double offsetZ, double m44)
    {
        M11 = m11; M12 = m12; M13 = m13; M14 = m14;
        M21 = m21; M22 = m22; M23 = m23; M24 = m24;
        M31 = m31; M32 = m32; M33 = m33; M34 = m34;
        OffsetX = offsetX; OffsetY = offsetY; OffsetZ = offsetZ; M44 = m44;
    }

    public static Matrix3D Identity => new(1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1);

    public readonly bool IsIdentity => Equals(Identity);

    public readonly Point3D Transform(Point3D p)
    {
        double x = p.X * M11 + p.Y * M21 + p.Z * M31 + OffsetX;
        double y = p.X * M12 + p.Y * M22 + p.Z * M32 + OffsetY;
        double z = p.X * M13 + p.Y * M23 + p.Z * M33 + OffsetZ;
        double w = p.X * M14 + p.Y * M24 + p.Z * M34 + M44;
        return w == 1 ? new Point3D(x, y, z) : new Point3D(x / w, y / w, z / w);
    }

    public readonly Vector3D Transform(Vector3D v) =>
        new(v.X * M11 + v.Y * M21 + v.Z * M31, v.X * M12 + v.Y * M22 + v.Z * M32, v.X * M13 + v.Y * M23 + v.Z * M33);

    /// <summary>First <paramref name="a"/>, then <paramref name="b"/>.</summary>
    public static Matrix3D operator *(Matrix3D a, Matrix3D b) => new(
        a.M11 * b.M11 + a.M12 * b.M21 + a.M13 * b.M31 + a.M14 * b.OffsetX,
        a.M11 * b.M12 + a.M12 * b.M22 + a.M13 * b.M32 + a.M14 * b.OffsetY,
        a.M11 * b.M13 + a.M12 * b.M23 + a.M13 * b.M33 + a.M14 * b.OffsetZ,
        a.M11 * b.M14 + a.M12 * b.M24 + a.M13 * b.M34 + a.M14 * b.M44,
        a.M21 * b.M11 + a.M22 * b.M21 + a.M23 * b.M31 + a.M24 * b.OffsetX,
        a.M21 * b.M12 + a.M22 * b.M22 + a.M23 * b.M32 + a.M24 * b.OffsetY,
        a.M21 * b.M13 + a.M22 * b.M23 + a.M23 * b.M33 + a.M24 * b.OffsetZ,
        a.M21 * b.M14 + a.M22 * b.M24 + a.M23 * b.M34 + a.M24 * b.M44,
        a.M31 * b.M11 + a.M32 * b.M21 + a.M33 * b.M31 + a.M34 * b.OffsetX,
        a.M31 * b.M12 + a.M32 * b.M22 + a.M33 * b.M32 + a.M34 * b.OffsetY,
        a.M31 * b.M13 + a.M32 * b.M23 + a.M33 * b.M33 + a.M34 * b.OffsetZ,
        a.M31 * b.M14 + a.M32 * b.M24 + a.M33 * b.M34 + a.M34 * b.M44,
        a.OffsetX * b.M11 + a.OffsetY * b.M21 + a.OffsetZ * b.M31 + a.M44 * b.OffsetX,
        a.OffsetX * b.M12 + a.OffsetY * b.M22 + a.OffsetZ * b.M32 + a.M44 * b.OffsetY,
        a.OffsetX * b.M13 + a.OffsetY * b.M23 + a.OffsetZ * b.M33 + a.M44 * b.OffsetZ,
        a.OffsetX * b.M14 + a.OffsetY * b.M24 + a.OffsetZ * b.M34 + a.M44 * b.M44);

    public static Matrix3D Multiply(Matrix3D a, Matrix3D b) => a * b;

    public void Append(Matrix3D m) => this = this * m;

    public void Prepend(Matrix3D m) => this = m * this;

    public void Translate(Vector3D v) => Append(Translation(v.X, v.Y, v.Z));

    internal static Matrix3D Translation(double x, double y, double z) => new(1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, x, y, z, 1);

    /// <summary>Turns by <paramref name="degrees"/> about <paramref name="axis"/>, right-handed (WPF's sense).</summary>
    internal static Matrix3D Rotation(Vector3D axis, double degrees)
    {
        if (axis.LengthSquared == 0 || degrees == 0) return Identity;
        axis.Normalize();
        double a = degrees * Math.PI / 180, c = Math.Cos(a), s = Math.Sin(a), t = 1 - c;
        double x = axis.X, y = axis.Y, z = axis.Z;
        // the column-vector rotation matrix, transposed for row vectors
        return new Matrix3D(
            t * x * x + c, t * x * y + s * z, t * x * z - s * y, 0,
            t * x * y - s * z, t * y * y + c, t * y * z + s * x, 0,
            t * x * z + s * y, t * y * z - s * x, t * z * z + c, 0,
            0, 0, 0, 1);
    }

    /// <summary>The inverse (affine matrices only, as the model makes them).</summary>
    public void Invert()
    {
        double a = M11, b = M12, c = M13, d = M21, e = M22, f = M23, g = M31, h = M32, i = M33;
        double det = a * (e * i - f * h) - b * (d * i - f * g) + c * (d * h - e * g);
        if (Math.Abs(det) < 1e-300) throw new InvalidOperationException("Matrix3D cannot be inverted");
        double inv = 1 / det;
        var r = new Matrix3D(
            (e * i - f * h) * inv, (c * h - b * i) * inv, (b * f - c * e) * inv, 0,
            (f * g - d * i) * inv, (a * i - c * g) * inv, (c * d - a * f) * inv, 0,
            (d * h - e * g) * inv, (b * g - a * h) * inv, (a * e - b * d) * inv, 0,
            0, 0, 0, 1);
        var o = r.Transform(new Vector3D(OffsetX, OffsetY, OffsetZ));
        r.OffsetX = -o.X; r.OffsetY = -o.Y; r.OffsetZ = -o.Z;
        this = r;
    }
}

/// <summary>An axis-aligned box: corner and sizes. <see cref="Empty"/> as WPF (infinite corner, negative sizes).</summary>
public struct Rect3D(double x, double y, double z, double sizeX, double sizeY, double sizeZ)
{
    public double X = x, Y = y, Z = z, SizeX = sizeX, SizeY = sizeY, SizeZ = sizeZ;

    public Rect3D(Point3D location, Vector3D size) : this(location.X, location.Y, location.Z, size.X, size.Y, size.Z) { }

    public static Rect3D Empty => new(double.PositiveInfinity, double.PositiveInfinity, double.PositiveInfinity,
        double.NegativeInfinity, double.NegativeInfinity, double.NegativeInfinity);

    public readonly bool IsEmpty => SizeX < 0;

    public readonly Point3D Location => new(X, Y, Z);

    public void Offset(Vector3D v)
    {
        if (IsEmpty) return;
        X += v.X; Y += v.Y; Z += v.Z;
    }

    public void Offset(double dx, double dy, double dz) => Offset(new Vector3D(dx, dy, dz));

    public void Union(Rect3D r)
    {
        if (r.IsEmpty) return;
        if (IsEmpty) { this = r; return; }
        double x0 = Math.Min(X, r.X), y0 = Math.Min(Y, r.Y), z0 = Math.Min(Z, r.Z);
        double x1 = Math.Max(X + SizeX, r.X + r.SizeX), y1 = Math.Max(Y + SizeY, r.Y + r.SizeY), z1 = Math.Max(Z + SizeZ, r.Z + r.SizeZ);
        this = new Rect3D(x0, y0, z0, x1 - x0, y1 - y0, z1 - z0);
    }

    public void Union(Point3D p) => Union(new Rect3D(p.X, p.Y, p.Z, 0, 0, 0));

    public static Rect3D Union(Rect3D a, Rect3D b)
    {
        a.Union(b);
        return a;
    }

    public readonly bool Contains(Point3D p) =>
        !IsEmpty && p.X >= X && p.X <= X + SizeX && p.Y >= Y && p.Y <= Y + SizeY && p.Z >= Z && p.Z <= Z + SizeZ;

    /// <summary>The box round the eight corners moved by the matrix (WPF's way of carrying bounds through a transform).</summary>
    internal readonly Rect3D Through(Matrix3D m)
    {
        if (IsEmpty || m.IsIdentity) return this;
        var result = Empty;
        for (int k = 0; k < 8; k++)
            result.Union(m.Transform(new Point3D(X + ((k & 1) != 0 ? SizeX : 0), Y + ((k & 2) != 0 ? SizeY : 0), Z + ((k & 4) != 0 ? SizeZ : 0))));
        return result;
    }
}

/// <summary>A movement of a model part. <see cref="Value"/> is read every time, so a changed angle shows at once.</summary>
public abstract class Transform3D
{
    public abstract Matrix3D Value { get; }

    public static Transform3D Identity { get; } = new MatrixTransform3D(Matrix3D.Identity);

    public Point3D Transform(Point3D p) => Value.Transform(p);

    public Transform3D Clone() => this;

    public void Freeze() { }
}

public sealed class MatrixTransform3D(Matrix3D matrix) : Transform3D
{
    public Matrix3D Matrix { get; set; } = matrix;
    public override Matrix3D Value => Matrix;
}

public sealed class TranslateTransform3D : Transform3D
{
    public TranslateTransform3D() { }
    public TranslateTransform3D(double x, double y, double z) { OffsetX = x; OffsetY = y; OffsetZ = z; }
    public TranslateTransform3D(Vector3D v) : this(v.X, v.Y, v.Z) { }

    public double OffsetX { get; set; }
    public double OffsetY { get; set; }
    public double OffsetZ { get; set; }
    public override Matrix3D Value => Matrix3D.Translation(OffsetX, OffsetY, OffsetZ);
}

public sealed class ScaleTransform3D : Transform3D
{
    public ScaleTransform3D() { }
    public ScaleTransform3D(double x, double y, double z) { ScaleX = x; ScaleY = y; ScaleZ = z; }
    public ScaleTransform3D(double x, double y, double z, double centerX, double centerY, double centerZ) : this(x, y, z)
    {
        CenterX = centerX; CenterY = centerY; CenterZ = centerZ;
    }

    public double ScaleX { get; set; } = 1;
    public double ScaleY { get; set; } = 1;
    public double ScaleZ { get; set; } = 1;
    public double CenterX { get; set; }
    public double CenterY { get; set; }
    public double CenterZ { get; set; }

    public override Matrix3D Value =>
        Matrix3D.Translation(-CenterX, -CenterY, -CenterZ) * new Matrix3D(ScaleX, 0, 0, 0, 0, ScaleY, 0, 0, 0, 0, ScaleZ, 0, 0, 0, 0, 1)
        * Matrix3D.Translation(CenterX, CenterY, CenterZ);
}

/// <summary>A turn about an axis by an angle in degrees; the angle can be changed afterwards (a key going down).</summary>
public sealed class AxisAngleRotation3D
{
    public AxisAngleRotation3D() { }
    public AxisAngleRotation3D(Vector3D axis, double angle) { Axis = axis; Angle = angle; }

    public Vector3D Axis { get; set; } = new(0, 1, 0);
    public double Angle { get; set; }
}

public sealed class RotateTransform3D : Transform3D
{
    public RotateTransform3D() { }
    public RotateTransform3D(AxisAngleRotation3D rotation) { Rotation = rotation; }
    public RotateTransform3D(AxisAngleRotation3D rotation, Point3D center) : this(rotation, center.X, center.Y, center.Z) { }
    public RotateTransform3D(AxisAngleRotation3D rotation, double centerX, double centerY, double centerZ)
    {
        Rotation = rotation; CenterX = centerX; CenterY = centerY; CenterZ = centerZ;
    }

    public AxisAngleRotation3D Rotation { get; set; } = new();
    public double CenterX { get; set; }
    public double CenterY { get; set; }
    public double CenterZ { get; set; }

    public override Matrix3D Value =>
        Matrix3D.Translation(-CenterX, -CenterY, -CenterZ) * Matrix3D.Rotation(Rotation.Axis, Rotation.Angle)
        * Matrix3D.Translation(CenterX, CenterY, CenterZ);
}

/// <summary>Movements applied one after the other, the first child first.</summary>
public sealed class Transform3DGroup : Transform3D
{
    public List<Transform3D> Children { get; } = [];

    public override Matrix3D Value
    {
        get
        {
            var m = Matrix3D.Identity;
            foreach (var child in Children) m *= child.Value;
            return m;
        }
    }
}

/// <summary>What a surface is made of: only the finish, from which the renderer builds its physically based material.</summary>
public sealed class Material(Finish3D finish)
{
    public Finish3D Finish { get; } = finish;
}

/// <summary>A triangle mesh: positions, optional normals, texture coordinates, three indices per triangle.</summary>
public sealed class MeshGeometry3D
{
    public List<Point3D> Positions { get; } = [];
    public List<Vector3D> Normals { get; } = [];
    public List<global::Avalonia.Point> TextureCoordinates { get; } = [];
    public List<int> TriangleIndices { get; } = [];

    public Rect3D Bounds
    {
        get
        {
            var r = Rect3D.Empty;
            foreach (var p in Positions) r.Union(p);
            return r;
        }
    }

    public void Freeze() { }
}

/// <summary>A part of the model, with its own movement.</summary>
public abstract class Model3D
{
    public Transform3D? Transform { get; set; }

    /// <summary>The box round the part as it stands in its parent, its own movement included.</summary>
    public abstract Rect3D Bounds { get; }

    public void Freeze() { }
}

public sealed class GeometryModel3D : Model3D
{
    public GeometryModel3D() { }
    public GeometryModel3D(MeshGeometry3D geometry, Material material) { Geometry = geometry; Material = material; }

    public MeshGeometry3D? Geometry { get; set; }
    public Material? Material { get; set; }
    public Material? BackMaterial { get; set; }

    public override Rect3D Bounds => (Geometry?.Bounds ?? Rect3D.Empty).Through(Transform?.Value ?? Matrix3D.Identity);
}

public sealed class Model3DGroup : Model3D
{
    public List<Model3D> Children { get; } = [];

    public override Rect3D Bounds
    {
        get
        {
            var r = Rect3D.Empty;
            foreach (var child in Children) r.Union(child.Bounds);
            return r.Through(Transform?.Value ?? Matrix3D.Identity);
        }
    }
}

/// <summary>
/// A direction in the plane as WPF had it (the profiles of the keys): <see cref="Normalize"/> changes it in place, a
/// point minus a point is one (Avalonia's own gives a point), times another is the dot product.
/// </summary>
public struct Vector(double x, double y)
{
    public double X = x, Y = y;

    public readonly double Length => Math.Sqrt(X * X + Y * Y);

    public void Normalize()
    {
        double length = Length;
        X /= length; Y /= length;
    }

    /// <summary>Signed degrees from <paramref name="a"/> to <paramref name="b"/>, -180..180.</summary>
    public static double AngleBetween(Vector a, Vector b) =>
        Math.Atan2(a.X * b.Y - a.Y * b.X, a.X * b.X + a.Y * b.Y) * 180 / Math.PI;

    public static implicit operator Vector(global::Avalonia.Point p) => new(p.X, p.Y);

    public static Vector operator +(Vector a, Vector b) => new(a.X + b.X, a.Y + b.Y);
    public static Vector operator -(Vector a, Vector b) => new(a.X - b.X, a.Y - b.Y);
    public static Vector operator -(Vector v) => new(-v.X, -v.Y);
    public static Vector operator *(Vector v, double s) => new(v.X * s, v.Y * s);
    public static Vector operator *(double s, Vector v) => new(v.X * s, v.Y * s);
    public static Vector operator /(Vector v, double s) => new(v.X / s, v.Y / s);
    public static double operator *(Vector a, Vector b) => a.X * b.X + a.Y * b.Y;
    public static global::Avalonia.Point operator +(global::Avalonia.Point p, Vector v) => new(p.X + v.X, p.Y + v.Y);
    public static global::Avalonia.Point operator -(global::Avalonia.Point p, Vector v) => new(p.X - v.X, p.Y - v.Y);
}