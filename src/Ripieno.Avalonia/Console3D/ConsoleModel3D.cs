
namespace Ripieno.Player.Controls.Organ3D;

/// <summary>
/// A console of one or more manuals in 3D (6 Nov 2026, first model): every manual is the same parametric keyboard,
/// stacked as on a terraced console, each one <see cref="ManualDimensions.Rise"/> higher and
/// <see cref="ManualDimensions.Setback"/> further back than the one below. Millimetres throughout; x to the right,
/// y up, z towards the organist (the front of the lowest naturals is z = 0). Every key turns on its own pivot just behind
/// the visible part, so pressing it is one rotation.
/// </summary>
public sealed class ConsoleModel3D
{
    /// <summary>
    /// A pressed key tips down (13 Dec 2026, user: «nel 3d i tasti sono solo su e giù… il movimento che sembra che scende,
    /// come lo fa il tema speciale»): the pivot is just behind the visible key, under the name board, so the back stays
    /// where it is and the front goes down by <see cref="PressTravel"/> mm, naturals and sharps alike. With the pivot of
    /// a real key (160 mm behind, 8 mm) the back went down half as much as the front, and the key looked lowered, not tipped.
    /// </summary>
    private const double PivotBehind = 20, PressTravel = 10;

    private readonly Dictionary<(int Manual, int Midi), (AxisAngleRotation3D Angle, Model3DGroup Group, double Pressed)> _keys = new();

    /// <summary>A key or pedal moved: the group whose transform changed (a renderer of its own copies it).</summary>
    public event Action<Model3DGroup>? Moved;
    private readonly Dictionary<GeometryModel3D, (int Manual, int Midi)> _parts = new();

    public Model3DGroup Model { get; } = new();
    public ManualDimensions Dimensions { get; }
    public int Manuals { get; }
    public double Width { get; }
    public Rect3D Bounds => Model.Bounds;

    /// <summary>The keys and the pedalboard alone, what the camera frames when nearest (the whole organ added later lies outside).</summary>
    public Rect3D PlayBounds { get; }

    /// <summary>The manuals alone (no pedalboard): what the camera comes to when zoomed in past the keys and pedals.</summary>
    public Rect3D ManualBounds { get; }

    /// <summary>The pedal division's index in <see cref="Press"/> and <see cref="KeyOf"/>.</summary>
    public const int PedalIndex = -1;

    /// <summary>
    /// AGO console measures (Organ Supply sheet, 6 Nov 2026): the pedal naturals 29-1/2 in (750 mm) under the naturals of
    /// the lowest manual; the middle pedal sharps 8-1/2..10 in (about 235 mm) behind the front of the lowest manual.
    /// </summary>
    private const double PedalDrop = 750, PedalSharpsBehind = 235;

    public PedalboardModel3D? Pedalboard { get; }

    /// <summary>
    /// Parts seen only from afar (the bench): close up on the keys and the pedalboard they would stand between the eye and
    /// the pedals, so the renderer leaves them out when the zoom is near.
    /// </summary>
    public List<Model3DGroup> FarOnly { get; } = [];

    /// <summary>What the camera frames when furthest: the organ without the floor around it; null = <see cref="Bounds"/>.</summary>
    public Rect3D? FarBounds { get; set; }

    public ConsoleModel3D(int manuals, ConsoleLook3D look, ManualDimensions? dimensions = null, int lowest = 36, int highest = 96, PedalSpec3D? pedals = null)
    {
        // no manuals only for a pedalboard alone (the pedalboard drawn in perspective, 12 Nov 2026)
        Manuals = pedals != null ? Math.Max(0, manuals) : Math.Max(1, manuals);
        Dimensions = dimensions ?? new ManualDimensions();
        var d = Dimensions;
        var keys = ManualGeometry.Keys(d, lowest, highest);
        Width = ManualGeometry.Width(keys);
        double left = keys.Min(k => k.Left) - d.NaturalGap, right = keys.Max(k => k.Right) + d.NaturalGap;
        // centre the keys on x = 0, so the camera looks at the middle
        double shift = -(left + right) / 2;
        left += shift; right += shift;

        var naturals = look.Naturals.Material();
        var sharps = look.Sharps.Material();
        var wood = look.Case.Material();
        var shadow = new Finish3D("Fondo", Color.FromRgb(0x05, 0x04, 0x03)).Material();

        for (int m = 0; m < Manuals; m++)
        {
            double y = m * d.Rise, z = -m * d.Setback;
            var manual = new Model3DGroup { Transform = new TranslateTransform3D(0, y, z) };
            foreach (var key in keys)
                manual.Children.Add(KeyModel(m, key, shift, key.Sharp ? sharps : naturals));
            AddCase(manual, d, left, right, wood, shadow);
            Model.Children.Add(manual);

            if (m > 0)
            {
                // the body under this manual's slip, standing on the keys' bed of the manual below, behind its sharps' tops
                double bottom = y - d.Rise + d.NaturalThickness + d.SharpHeight + 1, top = y - d.SlipHeight;
                Model.Children.Add(new Mesh3D().Block(left - d.CheekWidth, right + d.CheekWidth, bottom, top, z - d.NaturalLength, z - 3).Model(wood));
            }
        }

        // the name board behind the top manual
        if (Manuals > 0) AddNameBoard(d, left, right, wood);

        ManualBounds = Model.Bounds;
        if (pedals != null)
        {
            // under keyboards the pedalboard's frame is always of the organ's wood, whoever asks for it (26 Dec 2026, user:
            // «deve essere sempre colorata uguale all'organo»); a pedalboard alone keeps the wood it is given
            if (Manuals > 0) pedals = pedals with { Case = look.Case };
            Pedalboard = new PedalboardModel3D(pedals);
            double heels = -PedalSharpsBehind + PedalboardModel3D.Length - PedalboardModel3D.MiddleSharpLength(pedals);
            Pedalboard.Model.Transform = new TranslateTransform3D(0, d.NaturalThickness - PedalDrop - PedalboardModel3D.Top, heels);
            Model.Children.Add(Pedalboard.Model);
        }
        PlayBounds = Model.Bounds;
    }

    private void AddNameBoard(ManualDimensions d, double left, double right, Material wood)
    {
        double topY = (Manuals - 1) * d.Rise, topZ = -(Manuals - 1) * d.Setback - d.NaturalLength;
        Model.Children.Add(new Mesh3D().Block(left - d.CheekWidth, right + d.CheekWidth, topY - d.SlipHeight, topY + 85, topZ - 12, topZ - 2).Model(wood));
    }

    /// <summary>Radius of the rounded edges of a natural (every edge, nose included) and of a sharp's top edges, mm.</summary>
    internal const double NaturalEdge = 0.6, SharpEdge = 1.4;

    private GeometryModel3D[] Parts(Key3D key,double shift, Material material, ManualDimensions d)
    {
        double l = key.Left + shift, r = key.Right + shift;
        if (key.Sharp)
        {
            // a tapered bar seen from the front, its top edges rounded, its front leaning back 7 mm as it rises
            double inset = (d.SharpBase - d.SharpTop) * d.NaturalWidth / 2, height = d.NaturalThickness + d.SharpHeight;
            double back = -d.NaturalLength, front = back + d.SharpLength;
            var section = Mesh3D.Fillet([new(l, 0), new(l + inset, height), new(r - inset, height), new(r, 0)], SharpEdge, 1, 2);
            return [new Mesh3D().ExtrudeAcross(back, y => front - 7 * y / height, new Vector3D(0, 7 / height, 1), section).Model(material)];
        }
        double split = -(d.NaturalLength - d.SharpLength);
        return
        [
            // the front, full width, with the profile of a real key front seen from the side, every edge softly rounded
            new Mesh3D().ExtrudeRounded(l, r, NaturalProfile(d, split), NaturalEdge).Model(material),
            // the tail between the sharps, reaching 2 mm into the front: two faces meeting edge to edge leave a hairline
            // crack of the dark key bed when drawn; overlapping on the same plane they read as one key
            new Mesh3D().ExtrudeRounded(key.TailLeft + shift, key.TailRight + shift,
                [new(-d.NaturalLength, 0), new(-d.NaturalLength, d.NaturalThickness), new(split + 2, d.NaturalThickness), new(split + 2, 0)],
                NaturalEdge).Model(material),
        ];
    }

    /// <summary>
    /// A natural's front seen from the side (z towards the organist, y up), clockwise, from the back of the front part to
    /// the foot of the front (6 Nov 2026, user: «davanti non sono diritti i tasti»).
    /// </summary>
    internal static IReadOnlyList<Point> NaturalProfile(ManualDimensions d, double back)
    {
        double t = d.NaturalThickness;
        var points = new List<Point> { new(back, 0), new(back, t) };
        switch (d.Front)
        {
            case KeyFront.Square:
                points.Add(new(0, t));
                points.Add(new(0, 0));
                break;
            case KeyFront.Angled70:
                points.Add(new(-0.4, t));
                points.Add(new(0, t - 0.6));
                points.Add(new(-(t - 0.6) / Math.Tan(70 * Math.PI / 180), 0));
                break;
            case KeyFront.Ems:
                Arc(points, 0, t, 3, convex: true);              // the nose
                Arc(points, 0, t - 3, 4, convex: false);         // the cove, back under the nose
                points.Add(new(-4, 3.5));
                Arc(points, -4, 3.5, 2, convex: true, bead: true); // a bead at the foot
                points.Add(new(-2, 0));
                break;
            default:
                Arc(points, 0, t, 2.5, convex: true);            // the nose
                points.Add(new(0, t - 5.5));
                Arc(points, 0, t - 5.5, 5.5, convex: false);     // the cove
                points.Add(new(-5.5, 0));
                break;
        }
        return points;
    }

    /// <summary>
    /// Adds a quarter round to a clockwise key profile. Convex: the nose, from the top going round the front corner at
    /// (front, top). Concave: a cove from (front, top) down and back under the key. Bead: a small convex round turning
    /// from the cove's back out and down.
    /// </summary>
    private static void Arc(List<Point> points, double front, double top, double radius, bool convex, bool bead = false)
    {
        const int steps = 4;
        for (int i = 0; i <= steps; i++)
        {
            double a = i * Math.PI / 2 / steps;
            Point p = bead
                ? new(front + radius * Math.Sin(a), top - radius + radius * Math.Cos(a))
                : convex
                    ? new(front - radius + radius * Math.Sin(a), top - radius + radius * Math.Cos(a))
                    : new(front - radius * Math.Sin(a), top - radius + radius * Math.Cos(a));
            if (points.Count == 0 || ((Vector)(points[^1] - p)).Length > 0.01) points.Add(p);
        }
    }

    private Model3DGroup KeyModel(int manual, Key3D key, double shift, Material material)
    {
        var d = Dimensions;
        var group = new Model3DGroup();
        foreach (var part in Parts(key, shift, material, d))
        {
            group.Children.Add(part);
            _parts[part] = (manual, key.Midi);
        }
        var angle = new AxisAngleRotation3D(new Vector3D(1, 0, 0), 0);
        group.Transform = new RotateTransform3D(angle, new Point3D(0, 0, -d.NaturalLength - PivotBehind));
        // the angle that takes this key's front down by the travel: a sharp is shorter, so it turns a little more
        double reach = (key.Sharp ? d.SharpLength : d.NaturalLength) + PivotBehind;
        _keys[(manual, key.Midi)] = (angle, group, Math.Atan(PressTravel / reach) * 180 / Math.PI);
        return group;
    }

    private static readonly Finish3D Felt = new("Panno rosso", Color.FromRgb(0x8E, 0x16, 0x18), Grain: 0.06);

    private static void AddCase(Model3DGroup manual, ManualDimensions d, double left, double right,
        Material wood, Material shadow)
    {
        // key bed under the keys, dark, so nothing behind shows between them
        manual.Children.Add(new Mesh3D().Block(left, right, -3, -0.2, -d.NaturalLength - 4, -2).Model(shadow));
        // the red cloth behind the keys, where they go under the name board (seen between the sharps' tails)
        manual.Children.Add(new Mesh3D().Block(left, right, -0.2, 7, -d.NaturalLength - 10, -d.NaturalLength - 1).Model(Felt.Material()));
        // the slip under the key fronts
        manual.Children.Add(new Mesh3D().Block(left - d.CheekWidth, right + d.CheekWidth, -d.SlipHeight, -1.5, -14, -3).Model(wood));
        // the cheeks at both ends, standing a little above the sharps
        foreach (double x in new[] { left - d.CheekWidth, right })
            manual.Children.Add(new Mesh3D().Block(x, x + d.CheekWidth, -d.SlipHeight, d.CheekHeight, -d.NaturalLength - 12, 2, 1.2, 4).Model(wood));
    }

    /// <summary>The key a piece of the model belongs to (for a finger or a click on the picture); null for the case.</summary>
    public (int Manual, int Midi)? KeyOf(GeometryModel3D part) =>
        _parts.TryGetValue(part, out var key) ? key : Pedalboard?.KeyOf(part) is { } pedal ? (PedalIndex, pedal) : null;

    /// <summary>Presses or releases a key: it turns down on its pivot. Unknown keys are ignored.</summary>
    public void Press(int manual, int midi, bool down)
    {
        if (manual == PedalIndex)
        {
            if (Pedalboard?.Find(midi) is { } pedal) Turn(pedal.Angle, pedal.Group, down ? pedal.Pressed : 0);
        }
        else if (_keys.TryGetValue((manual, midi), out var key))
            Turn(key.Angle, key.Group, down ? key.Pressed : 0);
    }

    // ------------------------------------------------------------------ keys seen going down and coming up (13 Dec 2026,
    // user: «per il 3d volevo l'animazione del tasto che scende e sale»). The one owner of the movement, for the «Organo
    // 3D» and the kits in perspective: the views only call Step at their own tick. The sound never waits for it.

    /// <summary>
    /// True in the views that play: a key takes <see cref="TravelMs"/> to go down or up, moved by <see cref="Step"/>.
    /// False (the pictures made in one go): a key is in its place at once.
    /// </summary>
    public bool Animated { get; set; }

    /// <summary>How long a key takes to go down or come up, and how often a view steps it while some move (30 pictures a second, 3 a press).</summary>
    public const double TravelMs = 100, StepMs = 33;

    private struct Motion
    {
        public AxisAngleRotation3D Angle;
        public Model3DGroup Group;
        public double From, To;
        public long Since;
    }

    // (a list kept for good and a struct: nothing is allocated while playing)
    private readonly List<Motion> _moving = new(64);

    /// <summary>Some key is on its way.</summary>
    public bool Moving => _moving.Count > 0;

    private void Turn(AxisAngleRotation3D angle, Model3DGroup group, double to)
    {
        if (!Animated)
        {
            angle.Angle = to;
            Moved?.Invoke(group);
            return;
        }
        // one step is counted as done already: the first picture after the press shows the key on its way
        var motion = new Motion { Angle = angle, Group = group, From = angle.Angle, To = to, Since = System.Diagnostics.Stopwatch.GetTimestamp() - (long)(StepMs / 1000 * System.Diagnostics.Stopwatch.Frequency) };
        for (int i = 0; i < _moving.Count; i++)
            if (ReferenceEquals(_moving[i].Group, group)) { _moving[i] = motion; return; }   // let go half way: back from where it is
        _moving.Add(motion);
    }

    /// <summary>Moves the keys on their way to where they are now; true while some are still moving.</summary>
    public bool Step()
    {
        if (_moving.Count == 0) return false;
        long now = System.Diagnostics.Stopwatch.GetTimestamp();
        for (int i = _moving.Count - 1; i >= 0; i--)
        {
            var m = _moving[i];
            double t = Math.Min(1, (now - m.Since) * 1000.0 / System.Diagnostics.Stopwatch.Frequency / TravelMs);
            // quick at first, slowing into the key bed
            m.Angle.Angle = m.From + (m.To - m.From) * t * (2 - t);
            Moved?.Invoke(m.Group);
            if (t >= 1)
            {
                _moving[i] = _moving[^1];
                _moving.RemoveAt(_moving.Count - 1);
            }
        }
        return _moving.Count > 0;
    }

    // ------------------------------------------------------------------ drawknobs (6 Nov 2026, user: «vai avanti con i
    // pomelli tirabili nel 3D»): each knob is a group of its own that slides out of the jamb when its stop is drawn

    /// <summary>How far a drawknob comes out of the jamb when drawn, as on a real console (1 to 1.5 in).</summary>
    public const double KnobPull = 32;

    private readonly List<(TranslateTransform3D Pull, Model3DGroup Group)> _knobs = new();
    private readonly Dictionary<GeometryModel3D, int> _knobParts = new();

    /// <summary>The drawknobs, numbered in the order they were added (left jamb first).</summary>
    public int KnobCount => _knobs.Count;

    /// <summary>Makes <paramref name="group"/> a drawknob that the finger can draw: its pieces answer <see cref="KnobOf"/>.</summary>
    public int AddKnob(Model3DGroup group, params GeometryModel3D[] parts)
    {
        var pull = new TranslateTransform3D();
        group.Transform = pull;
        int index = _knobs.Count;
        _knobs.Add((pull, group));
        foreach (var part in parts) _knobParts[part] = index;
        return index;
    }

    private readonly Dictionary<int, Point3D> _knobFaces = new();

    /// <summary>Where a knob's face is in the organ, pushed in (for the camera); null when unknown.</summary>
    public Point3D? KnobFace(int index) => _knobFaces.TryGetValue(index, out var p) ? p : null;

    public void SetKnobFace(int index, Point3D at) => _knobFaces[index] = at;

    /// <summary>The drawknob a piece of the model belongs to, or null.</summary>
    public int? KnobOf(GeometryModel3D part) => _knobParts.TryGetValue(part, out int index) ? index : null;

    /// <summary>Draws a knob out (on) or pushes it in (off). Unknown knobs are ignored.</summary>
    public void Pull(int index, bool drawn)
    {
        if ((uint)index >= (uint)_knobs.Count) return;
        var (pull, group) = _knobs[index];
        double z = drawn ? KnobPull : 0;
        if (pull.OffsetZ == z) return;
        pull.OffsetZ = z;
        Moved?.Invoke(group);
    }

    /// <summary>True when the knob stands out (drawn).</summary>
    public bool IsDrawn(int index) => (uint)index < (uint)_knobs.Count && _knobs[index].Pull.OffsetZ > 0;
}
