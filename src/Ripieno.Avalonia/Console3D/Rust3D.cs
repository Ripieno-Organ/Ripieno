using System.Numerics;
using System.Runtime.InteropServices;

namespace Ripieno.Player.Controls.Organ3D;

/// <summary>
/// The 3D console drawn by Ripieno's own renderer (native\ripieno-3d, Rust on wgpu: DirectX 12, Vulkan, Metal), 27 Nov
/// 2026: the user judged the first 3D too slow on a GeForce GT 710. The model stays the one built here
/// (<see cref="ConsoleModel3D"/>); this class hands it over once (materials, triangles, one matrix for every part that
/// moves) and then asks for pictures. A key going down is one matrix sent again, nothing is rebuilt.
/// </summary>
internal sealed unsafe class Rust3D : IDisposable
{
    private const string Library = "ripieno_3d";
    private const uint Abi = 3;

    [StructLayout(LayoutKind.Sequential)]
    private struct Vertex
    {
        public float X, Y, Z, NormalX, NormalY, NormalZ, U, V;
        public uint Node;
    }

    [DllImport(Library)] private static extern uint r3d_abi();
    [DllImport(Library)] private static extern nint r3d_create();
    [DllImport(Library)] private static extern void r3d_destroy(nint engine);
    [DllImport(Library)] private static extern nuint r3d_error(byte* to, nuint size);
    [DllImport(Library)] private static extern nuint r3d_adapter(nint engine, byte* to, nuint size);
    [DllImport(Library)] private static extern void r3d_clear(nint engine);
    [DllImport(Library)] private static extern int r3d_set_nodes(nint engine, float* matrices, uint count);
    [DllImport(Library)] private static extern void r3d_set_node(nint engine, uint index, float* matrix);
    [DllImport(Library)] private static extern int r3d_add_material(nint engine, float* colour, float gloss, float metal, byte* pixels, uint width, uint height, byte* bumps, uint bumpsWidth, uint bumpsHeight);
    [DllImport(Library)] private static extern void r3d_set_quality(nint engine, int shadows, int contact, int reflections, int relief);
    [DllImport(Library)] private static extern int r3d_add_mesh(nint engine, uint material, Vertex* vertices, uint vertexCount, uint* indices, uint indexCount);
    [DllImport(Library)] private static extern int r3d_attach(nint engine, uint kind, nuint window, nuint display, uint width, uint height, int vsync);
    [DllImport(Library)] private static extern void r3d_resize(nint engine, uint width, uint height);
    [DllImport(Library)] private static extern void r3d_detach(nint engine);
    [DllImport(Library)] private static extern int r3d_present(nint engine, float* viewProjection, float* eye, float* background);
    [DllImport(Library)] private static extern int r3d_render(nint engine, uint width, uint height, float* viewProjection, float* eye, float* background, byte* output);

    private nint _engine;
    private readonly object _gate = new();
    private ConsoleModel3D? _console;

    /// <summary>The node of every group that has a place of its own, and the node it stands in.</summary>
    private readonly Dictionary<Model3DGroup, (int Node, int Parent)> _nodes = new();
    private readonly List<Matrix3D> _world = [];

    /// <summary>How many triangles the console handed over is made of.</summary>
    public int Triangles { get; private set; }

    /// <summary>The graphics card in use and how it is driven.</summary>
    public string Card { get; }

    private Rust3D(nint engine)
    {
        _engine = engine;
        var text = stackalloc byte[256];
        Card = Marshal.PtrToStringUTF8((nint)text, (int)r3d_adapter(engine, text, 256)) ?? "";
    }

    /// <summary>True when the library is beside the program and speaks this version (asked once; says nothing about the card).</summary>
    public static bool Available => Found.Value;

    private static readonly Lazy<bool> Found = new(() =>
    {
        try { return r3d_abi() == Abi; }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException) { return false; }
    });

    /// <summary>The renderer started on this PC's graphics card; null (and why) when the library or a card is missing.</summary>
    public static Rust3D? Start(out string error)
    {
        error = "";
        try
        {
            if (r3d_abi() != Abi) { error = "ripieno_3d: versione diversa da quella attesa"; return null; }
            nint engine = r3d_create();
            if (engine != 0) return new Rust3D(engine);
            error = LastError();
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            error = e.Message;
        }
        return null;
    }

    private static string LastError()
    {
        var text = stackalloc byte[4096];
        return Marshal.PtrToStringUTF8((nint)text, (int)r3d_error(text, 4096)) ?? "";
    }

    private static void Check(int ok)
    {
        if (ok == 0) throw new InvalidOperationException("3D: " + LastError());
    }

    /// <summary>Hands the whole console over (replacing the one before) and follows its keys and knobs from now on.</summary>
    public void Load(ConsoleModel3D console)
    {
        lock (_gate)
        {
            if (_console != null) _console.Moved -= OnMoved;
            _console = console;
            r3d_clear(_engine);
            _nodes.Clear();
            _world.Clear();
            _world.Add(Matrix3D.Identity);
            _moved.Clear();

            // first every node's place, then the triangles: the renderer measures the scene with the places it knows
            var own = new HashSet<Model3DGroup>(console.FarOnly);
            Place(console.Model, 0, own);
            var matrices = new float[_world.Count * 16];
            for (int i = 0; i < _world.Count; i++) Write(_world[i], matrices.AsSpan(i * 16, 16));
            fixed (float* m = matrices) Check(r3d_set_nodes(_engine, m, (uint)_world.Count));

            Triangles = 0;
            var batches = new Dictionary<Finish3D, (List<Vertex> Vertices, List<uint> Indices)>();
            Collect(console.Model, 0, batches);
            foreach (var (finish, (vertices, indices)) in batches)
            {
                int material = AddMaterial(finish);
                Triangles += indices.Count / 3;
                var v = CollectionsMarshal.AsSpan(vertices);
                var i = CollectionsMarshal.AsSpan(indices);
                fixed (Vertex* pv = v)
                fixed (uint* pi = i)
                    Check(r3d_add_mesh(_engine, (uint)material, pv, (uint)v.Length, pi, (uint)i.Length));
            }
            console.Moved += OnMoved;
        }
    }

    /// <summary>Gives a node to every group placed by a transform of its own (keys, knobs, manuals) or hidden close up.</summary>
    private void Place(Model3DGroup group, int parent, HashSet<Model3DGroup> own)
    {
        int node = parent;
        if (group.Transform != null || own.Contains(group))
        {
            node = _world.Count;
            _world.Add((group.Transform?.Value ?? Matrix3D.Identity) * _world[parent]);
            _nodes[group] = (node, parent);
        }
        foreach (var child in group.Children)
            if (child is Model3DGroup inner) Place(inner, node, own);
    }

    private void Collect(Model3DGroup group, int parent, Dictionary<Finish3D, (List<Vertex>, List<uint>)> batches)
    {
        int node = _nodes.TryGetValue(group, out var placed) ? placed.Node : parent;
        foreach (var child in group.Children)
        {
            if (child is Model3DGroup inner) Collect(inner, node, batches);
            else if (child is GeometryModel3D { Geometry: { } mesh } piece)
            {
                var finish = piece.Material?.Finish ?? Grey;
                if (!batches.TryGetValue(finish, out var batch)) batches[finish] = batch = ([], []);
                Append(mesh, piece.Transform?.Value, (uint)node, batch.Item1, batch.Item2);
            }
        }
    }

    private static readonly Finish3D Grey = new("Grigio", Color.FromRgb(0x80, 0x80, 0x80));

    /// <summary>The triangles of one piece added to its material's lot; normals from the faces where the model gave none (blocks).</summary>
    private static void Append(MeshGeometry3D mesh, Matrix3D? place, uint node, List<Vertex> vertices, List<uint> indices)
    {
        int count = mesh.Positions.Count, first = vertices.Count;
        bool normals = mesh.Normals.Count == count, uv = mesh.TextureCoordinates.Count == count;
        Span<Vector3> faces = normals ? default : new Vector3[count];
        if (!normals)
        {
            var t = mesh.TriangleIndices;
            for (int i = 0; i + 2 < t.Count; i += 3)
            {
                Vector3 a = V(mesh.Positions[t[i]]), b = V(mesh.Positions[t[i + 1]]), c = V(mesh.Positions[t[i + 2]]);
                var face = Vector3.Cross(b - a, c - a);
                faces[t[i]] += face; faces[t[i + 1]] += face; faces[t[i + 2]] += face;
            }
        }
        for (int i = 0; i < count; i++)
        {
            var p = mesh.Positions[i];
            var n = normals ? mesh.Normals[i] : new Vector3D(faces[i].X, faces[i].Y, faces[i].Z);
            if (place is { } m) { p = m.Transform(p); n = m.Transform(n); }
            double length = Math.Sqrt(n.X * n.X + n.Y * n.Y + n.Z * n.Z);
            if (length < 1e-12) { n = new Vector3D(0, 1, 0); length = 1; }
            vertices.Add(new Vertex
            {
                X = (float)p.X, Y = (float)p.Y, Z = (float)p.Z,
                NormalX = (float)(n.X / length), NormalY = (float)(n.Y / length), NormalZ = (float)(n.Z / length),
                U = uv ? (float)mesh.TextureCoordinates[i].X : 0, V = uv ? (float)mesh.TextureCoordinates[i].Y : 0,
                Node = node,
            });
        }
        foreach (int i in mesh.TriangleIndices) indices.Add((uint)(first + i));
    }

    private static Vector3 V(Point3D p) => new((float)p.X, (float)p.Y, (float)p.Z);

    private int AddMaterial(Finish3D finish)
    {
        var picture = finish.Texture();
        var c = finish.Colour;
        // light is worked out in linear colour: the finish colours are sRGB; a picture brings its own colour
        float* colour = stackalloc float[4];
        colour[0] = picture != null ? 1 : Linear(c.R); colour[1] = picture != null ? 1 : Linear(c.G); colour[2] = picture != null ? 1 : Linear(c.B); colour[3] = 1;
        float gloss = (float)Math.Clamp(finish.Gloss, 0, 1), metal = (float)finish.Metal;
        var bumps = Bumps(finish);
        int material;
        fixed (byte* pixels = picture?.Pixels)
        fixed (byte* shape = bumps?.Pixels)
            material = r3d_add_material(_engine, colour, gloss, metal, pixels, (uint)(picture?.Width ?? 0), (uint)(picture?.Height ?? 0),
                shape, (uint)(bumps?.Width ?? 0), (uint)(bumps?.Height ?? 0));
        if (material < 0) throw new InvalidOperationException("3D: " + LastError());
        return material;
    }

    private static readonly Dictionary<Finish3D, (int Width, int Height, byte[] Pixels)?> BumpMaps = new();

    /// <summary>
    /// The small shape of a finish for the renderer: its normal map (<see cref="Finish3D.Bumps"/>) with, in the alpha, how
    /// rough each point is (<see cref="Finish3D.Relief"/>: 128 = the face's own, more = open pores where the shine breaks).
    /// Made once for a finish and kept for the run.
    /// </summary>
    private static (int Width, int Height, byte[] Pixels)? Bumps(Finish3D finish)
    {
        lock (BumpMaps)
        {
            if (BumpMaps.TryGetValue(finish, out var known)) return known;
            (int Width, int Height, byte[] Pixels)? made = null;
            if (finish.Bumps() is { } bumps)
            {
                var pixels = (byte[])bumps.Pixels.Clone();
                var relief = finish.Relief();
                for (int y = 0; y < bumps.Height; y++)
                    for (int x = 0; x < bumps.Width; x++)
                        pixels[(y * bumps.Width + x) * 4 + 3] = relief is { } r
                            ? r.Values[y * r.Height / bumps.Height * r.Width + x * r.Width / bumps.Width] : (byte)128;
                made = (bumps.Width, bumps.Height, pixels);
            }
            return BumpMaps[finish] = made;
        }
    }

    /// <summary>What is drawn (for a card that cannot keep up): shadows, contact shading, the mirrored room, the wood's relief; the rest of <paramref name="quality"/> is not followed yet.</summary>
    public void SetQuality(Quality3D quality)
    {
        lock (_gate)
            if (_engine != 0)
                r3d_set_quality(_engine, quality.Shadows ? 1 : 0, quality.ContactShadows ? 1 : 0, quality.Reflections ? 1 : 0, quality.WoodRelief ? 1 : 0);
    }

    private static float Linear(byte srgb) => (float)Math.Pow(srgb / 255.0, 2.2);

    /// <summary>The matrix as 16 numbers in the model's own layout (row vectors, the offset last), which the renderer reads as it is.</summary>
    private static void Write(Matrix3D m, Span<float> to)
    {
        to[0] = (float)m.M11; to[1] = (float)m.M12; to[2] = (float)m.M13; to[3] = (float)m.M14;
        to[4] = (float)m.M21; to[5] = (float)m.M22; to[6] = (float)m.M23; to[7] = (float)m.M24;
        to[8] = (float)m.M31; to[9] = (float)m.M32; to[10] = (float)m.M33; to[11] = (float)m.M34;
        to[12] = (float)m.OffsetX; to[13] = (float)m.OffsetY; to[14] = (float)m.OffsetZ; to[15] = (float)m.M44;
    }

    private readonly System.Collections.Concurrent.ConcurrentQueue<Model3DGroup> _moved = new();

    /// <summary>
    /// A key or a knob moved (on the interface thread): only noted here. The thread that draws sends it on before its next
    /// picture: the interface never waits for a drawing (the lesson of the first 3D, 26 Nov 2026).
    /// </summary>
    private void OnMoved(Model3DGroup group) => _moved.Enqueue(group);

    /// <summary>The moves noted since the last picture: each node's matrix sent again (the groups inside have no place of their own). Under the gate.</summary>
    private void ApplyMoves()
    {
        while (_moved.TryDequeue(out var group))
        {
            if (!_nodes.TryGetValue(group, out var placed)) continue;
            _world[placed.Node] = (group.Transform?.Value ?? Matrix3D.Identity) * _world[placed.Parent];
            Send(placed.Node, _world[placed.Node]);
        }
    }

    /// <summary>The kinds of window the renderer can draw into (<see cref="Attach"/>).</summary>
    public enum WindowKind : uint { Windows = 0, X11 = 1, MacOS = 2 }

    /// <summary>From now on <see cref="Present"/> draws straight into this window (pixels): the picture never leaves the card.</summary>
    /// <param name="vsync">Wait for the screen at every picture (the normal way); false only to time the drawing.</param>
    public void Attach(WindowKind kind, nint window, nint display, int width, int height, bool vsync = true)
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_engine == 0, this);
            Check(r3d_attach(_engine, (uint)kind, (nuint)window, (nuint)display, (uint)Math.Max(1, width), (uint)Math.Max(1, height), vsync ? 1 : 0));
        }
    }

    public void Resize(int width, int height)
    {
        lock (_gate) if (_engine != 0) r3d_resize(_engine, (uint)Math.Max(1, width), (uint)Math.Max(1, height));
    }

    /// <summary>Nothing is drawn into the window any more: to call before the window goes.</summary>
    public void Detach()
    {
        lock (_gate) if (_engine != 0) r3d_detach(_engine);
    }

    /// <summary>One picture drawn into the attached window and shown; false = not this time (window covered or just resized), ask again.</summary>
    public bool Present(CameraPose pose, int width, int height, Crop3D? crop = null)
    {
        var (camera, eye) = Camera(pose, width, height, crop);
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_engine == 0, this);
            ApplyMoves();
            int result;
            fixed (float* background = _background) result = r3d_present(_engine, (float*)&camera, (float*)&eye, background);
            Check(result);
            return result == 1;
        }
    }

    private void Send(int node, Matrix3D place)
    {
        float* m = stackalloc float[16];
        Write(place, new Span<float>(m, 16));
        r3d_set_node(_engine, (uint)node, m);
    }

    /// <summary>The parts seen only from afar (the bench) show from half way out: hidden ones are shrunk to nothing.</summary>
    public void ShowNear(double zoom)
    {
        lock (_gate)
        {
            if (_console == null) return;
            foreach (var group in _console.FarOnly)
                if (_nodes.TryGetValue(group, out var placed))
                    Send(placed.Node, zoom >= 0.5 ? _world[placed.Node] : default);
        }
    }

    /// <summary>One picture of the console from <paramref name="pose"/>, read back from the card.</summary>
    public Shot3D Render(CameraPose pose, int width, int height)
    {
        var pixels = new byte[width * height * 4];
        fixed (byte* p = pixels) Draw(pose, width, height, p);
        return new Shot3D(width, height, pixels);
    }

    /// <summary>The mean time of drawing one picture, in milliseconds, waiting for the card each time; not read back unless <paramref name="read"/>.</summary>
    public double Time(CameraPose pose, int width, int height, int frames, bool read)
    {
        byte[]? pixels = read ? new byte[width * height * 4] : null;
        fixed (byte* p = pixels)
        {
            Draw(pose, width, height, p);
            var clock = System.Diagnostics.Stopwatch.StartNew();
            for (int i = 0; i < frames; i++) Draw(pose, width, height, p);
            return clock.Elapsed.TotalMilliseconds / frames;
        }
    }

    /// <summary>What shows behind the model, linear: the dark of the church behind the organ (the first 3D's background) until told.</summary>
    private readonly float[] _background = [Linear(0x0C), Linear(0x0A), Linear(0x08)];

    /// <summary>What shows behind the model, as a colour of the screen (the themed console gives the wood its keyboards stand in).</summary>
    public void SetGround(byte red, byte green, byte blue)
    {
        lock (_gate) (_background[0], _background[1], _background[2]) = (Linear(red), Linear(green), Linear(blue));
    }

    /// <summary>The camera as the renderer wants it (view times projection, depth 0..1) and where it stands.</summary>
    private static (Matrix4x4 Camera, Vector3 Eye) Camera(CameraPose pose, int width, int height, Crop3D? crop = null)
    {
        var eye = new Vector3((float)pose.Position.X, (float)pose.Position.Y, (float)pose.Position.Z);
        var camera = ViewProjection(pose, crop?.Aspect ?? width / (double)height);
        if (crop is { } c)
        {
            // the part of the whole picture inside the crop fills the view: stretched and moved after the projection
            float sx = (float)(2 / (c.X1 - c.X0)), sy = (float)(2 / (c.Y1 - c.Y0));
            camera *= new Matrix4x4(sx, 0, 0, 0, 0, sy, 0, 0, 0, 0, 1, 0, (float)(-(c.X0 + c.X1) / 2) * sx, (float)(-(c.Y0 + c.Y1) / 2) * sy, 0, 1);
        }
        return (camera, eye);
    }

    /// <summary>
    /// The camera at <paramref name="pose"/> for a picture of <paramref name="aspect"/> (width over height), as the renderer
    /// wants it: a point of the scene times this, divided by its fourth number, is where it falls in the picture (-1..1
    /// across and up).
    /// </summary>
    internal static Matrix4x4 ViewProjection(CameraPose pose, double aspect)
    {
        var eye = new Vector3((float)pose.Position.X, (float)pose.Position.Y, (float)pose.Position.Z);
        var look = new Vector3((float)pose.Look.X, (float)pose.Look.Y, (float)pose.Look.Z);
        var up = new Vector3((float)pose.Up.X, (float)pose.Up.Y, (float)pose.Up.Z);
        return Matrix4x4.CreateLookAt(eye, eye + look, up)
            * Matrix4x4.CreatePerspectiveFieldOfView((float)(Camera3D.VerticalFieldOfView(aspect) * Math.PI / 180), (float)aspect, 20, 30000);
    }

    /// <summary>
    /// One picture of <paramref name="crop"/> (null = the whole) into <paramref name="pixels"/> (blue-green-red-alpha,
    /// at least <c>width * height * 4</c>): the view that shows the 3D as a picture of the page (28 Nov 2026).
    /// </summary>
    public void RenderInto(CameraPose pose, int width, int height, Crop3D? crop, byte[] pixels)
    {
        fixed (byte* p = pixels) Draw(pose, width, height, p, crop);
    }

    private void Draw(CameraPose pose, int width, int height, byte* output, Crop3D? crop = null)
    {
        var (camera, eye) = Camera(pose, width, height, crop);
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_engine == 0, this);
            ApplyMoves();
            fixed (float* background = _background)
                Check(r3d_render(_engine, (uint)width, (uint)height, (float*)&camera, (float*)&eye, background, output));
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_console != null) _console.Moved -= OnMoved;
            _console = null;
            if (_engine != 0) r3d_destroy(_engine);
            _engine = 0;
        }
    }
}

/// <summary>
/// A part of the whole picture a camera would draw, shown alone and filling the view: its edges in the picture (-1..1
/// across, -1..1 up) and the shape (width over height) of the whole picture the camera was aimed for.
/// </summary>
public readonly record struct Crop3D(double X0, double Y0, double X1, double Y1, double Aspect);