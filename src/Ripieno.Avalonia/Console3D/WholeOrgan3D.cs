
namespace Ripieno.Player.Controls.Organ3D;

/// <summary>
/// The whole organ around the 3D console (6 Nov 2026, user: «il secondo passo sarebbe quello di costruire l'organo
/// intero»), parametric like the keyboards: the console cabinet (drawknob jambs angled towards the organist, music desk,
/// knee panel, sides, canopy, bench) and behind it the case (impost, two towers of the largest façade pipes, a middle
/// flat with its pipes in a V, cornices), the pipes in polished tin with conical feet and mouths. Added to the console's
/// model, so the keys and pedals keep sounding and answering the finger. Millimetres, as the console.
/// </summary>
public static class WholeOrgan3D
{
    private const double FloorBelowNaturals = 805, CabinetTop = 430, JambWidth = 360, KnobPitchY = 78, KnobPitchX = 120;
    private const double CaseWidth = 3000, TableThickness = 38;

    public static void Add(ConsoleModel3D console, int leftKnobs, int rightKnobs, ConsoleLook3D look, IReadOnlyList<(string Name, bool Reed)>? names = null)
    {
        var d = console.Dimensions;
        var wood = look.Case.Material();
        var caseWood = (look.Cabinet ?? look.Case).Material();
        var dark = new Finish3D("Interno", Color.FromRgb(0x16, 0x11, 0x0D)).Material();
        // the ebonised plinth and cornice bands of the user's photos
        var ebonised = new Finish3D("Ebanizzato", Color.FromRgb(0x22, 0x1D, 0x1A), Grain: 0.2, Gloss: 0.35).Material();
        var tin = Finish3D.Tin.Material();
        var knobWood = look.Sharps.Material();
        var porcelain = Finish3D.Porcelain.Material();
        var organ = new Model3DGroup();

        double inner = console.Width / 2 + d.NaturalGap, outer = inner + d.CheekWidth;
        double floor = d.NaturalThickness - FloorBelowNaturals;
        double topY = (console.Manuals - 1) * d.Rise + d.NaturalThickness;
        double top = topY + CabinetTop;
        double back = -(console.Manuals - 1) * d.Setback - d.NaturalLength - 420;
        double sideX = outer + JambWidth + 40;

        // ---- the console cabinet
        foreach (int side in new[] { -1, 1 })
        {
            // the big side boards, floor to canopy
            double x0 = side < 0 ? -sideX - 34 : sideX;
            organ.Children.Add(new Mesh3D().Block(x0, x0 + 34, floor, top + 30, back, 90).Model(wood));
            // the jamb, turned towards the organist, with its drawknobs
            int knobs = side < 0 ? leftKnobs : rightKnobs;
            organ.Children.Add(Jamb(console, side, outer, topY, -d.SlipHeight - TableThickness / 2, knobs, wood, knobWood, porcelain, names));
        }
        // back, knee panel, music desk, canopy
        organ.Children.Add(new Mesh3D().Block(-sideX, sideX, floor, top, back, back + 20).Model(wood));
        // the key table the manuals and the jambs stand on, from side board to side board and back to the cabinet's back
        // (23 Dec 2026, user, on an organ of one manual: «la tastiera giace nel vuoto»)
        organ.Children.Add(new Mesh3D().Block(-sideX, sideX, -d.SlipHeight - TableThickness, -d.SlipHeight, back + 20, 26).Model(wood));
        AddManualsSurround(organ, console, outer, sideX, topY, top, back, wood);
        // The knee board goes from side board to side board, the music desk from one wall beside the manuals to the other:
        // ending in the air, their ends turned away from the light were a dark slit in the wood behind (25 Dec 2026, user:
        // «c'è un buco»).
        // the knee board, set back over the pedal sharps' tails and high enough to see the sharps from the bench
        organ.Children.Add(new Mesh3D().Block(-sideX, sideX, floor + 330, -d.SlipHeight - 2, -330, -306).Model(wood));
        AddPedalSurround(organ, console, sideX, floor, wood);
        // (never further forward than the jambs' inner edge: with one manual the ledge would come out through them)
        const double ledge = 60;
        double deskZ = Math.Min(-(console.Manuals - 1) * d.Setback - d.NaturalLength - 30, JambInnerZ - 2 - ledge);
        AddCanopy(organ, outer, sideX, top, back, deskZ, wood);
        var desk = new Mesh3D().Block(-outer, outer, 0, 300, -14, 0).Model(wood);
        desk.Transform = Place(new Vector3D(1, 0, 0), -14, new Vector3D(0, topY + 90, deskZ + 40));
        organ.Children.Add(desk);
        organ.Children.Add(new Mesh3D().Block(-outer, outer, topY + 82, topY + 96, deskZ - 10, deskZ + ledge).Model(wood));
        // the bench, in front of the keys, over the pedals: seen from afar only (close up it would hide the pedals)
        double seat = floor + 600;
        var bench = new Model3DGroup();
        bench.Children.Add(new Mesh3D().Block(-680, 680, seat - 45, seat, 400, 720).Model(wood));
        foreach (double x in new[] { -680.0, 640.0 })
            bench.Children.Add(new Mesh3D().Block(x, x + 40, floor, seat - 45, 420, 700).Model(wood));
        organ.Children.Add(bench);
        console.FarOnly.Add(bench);

        // the church around it: a floor of pale stone slabs and a plastered wall behind the case, so the organ stands
        // somewhere and its shadows fall somewhere (the user's photos are taken in a light room, not in the dark)
        var loft = new Model3DGroup();
        double roomLeft = -CaseWidth / 2 - 3500, roomRight = CaseWidth / 2 + 3500, wall = back - 1100, roomFront = 3000;
        var stones = new[]
        {
            new Finish3D("Pietra", Color.FromRgb(0xA9, 0xA1, 0x94), Grain: 0.12, Gloss: 0.15).Material(),
            new Finish3D("Pietra scura", Color.FromRgb(0xA2, 0x9A, 0x8D), Grain: 0.12, Gloss: 0.15).Material(),
        };
        const double slab = 500;
        int row = 0;
        for (double z = wall; z < roomFront; z += slab, row++)
            for (double x = roomLeft; x < roomRight; x += slab)
                loft.Children.Add(new Mesh3D().Block(x + 2, x + slab - 2, floor - 30, floor, z + 2, Math.Min(roomFront, z + slab) - 2)
                    .Model(stones[(row + (int)Math.Round((x - roomLeft) / slab)) % 2]));
        loft.Children.Add(new Mesh3D().Block(roomLeft, roomRight, floor - 60, floor - 26, wall, roomFront).Model(dark));
        var plaster = new Finish3D("Intonaco", Color.FromRgb(0xB8, 0xB0, 0xA4), Grain: 0.05).Material();
        loft.Children.Add(new Mesh3D().Block(roomLeft, roomRight, floor - 60, floor + 8000, wall - 40, wall).Model(plaster));

        // ---- the case behind
        double caseFront = back - 20, impostTop = top + 30;
        organ.Children.Add(new Mesh3D().Block(-CaseWidth / 2, CaseWidth / 2, floor, impostTop, caseFront - 900, caseFront).Model(caseWood));
        // the impost cornice, ebonised, and a plinth all round the bottom
        organ.Children.Add(new Mesh3D().Block(-CaseWidth / 2 - 30, CaseWidth / 2 + 30, impostTop, impostTop + 50, caseFront - 920, caseFront + 30).Model(ebonised));
        organ.Children.Add(new Mesh3D().Block(-CaseWidth / 2 - 22, CaseWidth / 2 + 22, impostTop - 14, impostTop, caseFront - 910, caseFront + 18).Model(ebonised));
        organ.Children.Add(new Mesh3D().Block(-CaseWidth / 2 - 20, CaseWidth / 2 + 20, floor, floor + 110, caseFront - 920, caseFront + 20).Model(ebonised));
        // under the console's side boards only: the pedalboard in between stands on the floor
        foreach (double x in new[] { -sideX - 54, sideX - 20 })
            organ.Children.Add(new Mesh3D().Block(x, x + 74, floor, floor + 110, back, 110).Model(ebonised));
        // framed and panelled doors either side of the console
        double doorLeft = sideX + 34 + 70, doorRight = CaseWidth / 2 - 70;
        if (doorRight - doorLeft > 200)
            foreach (int side in new[] { -1, 1 })
                AddPanel(organ, side < 0 ? -doorRight : doorLeft, side < 0 ? -doorLeft : doorRight, floor + 190, impostTop - 110, caseFront, caseWood);
        AddUpperCase(organ, impostTop + 50, caseFront, caseWood, dark, tin, ebonised);

        console.Model.Children.Add(organ);
        // the camera frames the organ, not the whole floor around it
        console.FarBounds = console.Bounds;
        console.Model.Children.Add(loft);
    }

    /// <summary>
    /// The board that closes the cabinet above (27 Dec 2026, a reader of The Organ Forum: it reached out over the keys like
    /// a closed lid, «visually dangerous»): over the manuals it stops at the music desk, so they are open from above as on a
    /// real console; each side it comes forward over the jamb only, its edge following the jamb's face.
    /// </summary>
    private static void AddCanopy(Model3DGroup organ, double outer, double sideX, double top, double back, double deskZ, Material wood)
    {
        const double thickness = 30, overhang = 15;
        double side = sideX + 34, inner = JambInnerZ + overhang;
        double corner = inner + (side - outer) * Math.Tan(JambTurn * Math.PI / 180);
        // seen from above, x across and z towards the front, clockwise with z up
        Point[] outline =
        [
            new(-side, back), new(-side, corner), new(-outer, inner), new(-outer, deskZ),
            new(outer, deskZ), new(outer, inner), new(side, corner), new(side, back),
        ];
        var board = new Mesh3D().ExtrudeAcross(0, thickness, outline).Model(wood);
        board.Transform = Place(new Vector3D(1, 0, 0), 90, new Vector3D(0, top + thickness, 0));
        organ.Children.Add(board);
    }

    /// <summary>
    /// The wood the manuals are set in (26 Dec 2026, user: «dietro sembra ci sia il vuoto, io farei il dietro della tastiera
    /// lungo fino al legno così sembra tutto pieno»): solid behind the top manual, from the key table up to the music desk
    /// and back to the cabinet's back, and a wall each side from the cheeks out to the side boards, behind the jambs. Here
    /// and not in <see cref="ConsoleModel3D"/>: the themes that draw the keyboards alone must not get it.
    /// </summary>
    private static void AddManualsSurround(Model3DGroup organ, ConsoleModel3D console, double outer, double sideX, double topY, double top, double back, Material wood)
    {
        var d = console.Dimensions;
        double behindTop = -(console.Manuals - 1) * d.Setback - d.NaturalLength - 12;
        organ.Children.Add(new Mesh3D().Block(-outer, outer, -d.SlipHeight, topY + 82, back + 20, behindTop).Model(wood));
        foreach (int side in new[] { -1, 1 })
            organ.Children.Add(new Mesh3D().Block(side < 0 ? -sideX : outer, side < 0 ? -outer : sideX, -d.SlipHeight, top, back + 20, JambInnerZ - 2).Model(wood));
    }

    /// <summary>
    /// The wood that joins the pedalboard to the console (26 Dec 2026, user: «la pedaliera sembra staccata dall'organo»):
    /// a board from the knee board down to the floor, standing on the toe rail just behind the sharps, and a step each side
    /// that fills the floor between the pedalboard and the side boards, as far forward as the pedalboard comes.
    /// </summary>
    private static void AddPedalSurround(Model3DGroup organ, ConsoleModel3D console, double sideX, double floor, Material wood)
    {
        var pedals = console.Pedalboard?.Model.Bounds;
        // (3 mm behind the sharps' backs, which tip a little when pressed)
        double toes = pedals is { } p ? p.Z + PedalboardModel3D.Rail - 3 : -380;
        organ.Children.Add(new Mesh3D().Block(-sideX, sideX, floor, floor + 345, toes - 24, toes).Model(wood));
        // closes the step between the two boards, seen from below
        organ.Children.Add(new Mesh3D().Block(-sideX, sideX, floor + 330, floor + 350, toes - 10, -310).Model(wood));
        if (pedals is not { } b) return;
        const double step = 58;   // just under the pedalboard's own sides
        double front = b.Z + b.SizeZ - 6, right = b.X + b.SizeX;
        organ.Children.Add(new Mesh3D().Block(-sideX - 34, b.X, floor, floor + step, toes - 10, front).Model(wood));
        organ.Children.Add(new Mesh3D().Block(right, sideX + 34, floor, floor + step, toes - 10, front).Model(wood));
    }

    /// <summary>
    /// A framed panel on the front of the case: stiles and rails standing proud, the field between them a little back,
    /// with a narrow sunk bevel round it where the light catches.
    /// </summary>
    private static void AddPanel(Model3DGroup organ, double x0, double x1, double y0, double y1, double front, Material wood)
    {
        const double frame = 80, proud = 20, field = 8;
        organ.Children.Add(new Mesh3D().Block(x0, x0 + frame, y0, y1, front, front + proud).Model(wood));
        organ.Children.Add(new Mesh3D().Block(x1 - frame, x1, y0, y1, front, front + proud).Model(wood));
        organ.Children.Add(new Mesh3D().Block(x0 + frame, x1 - frame, y1 - frame, y1, front, front + proud).Model(wood));
        organ.Children.Add(new Mesh3D().Block(x0 + frame, x1 - frame, y0, y0 + frame * 1.4, front, front + proud).Model(wood));
        // the raised field: its face smaller than its base, so the edge slopes like a fielded panel
        var panel = new Mesh3D().Block(x0 + frame, x1 - frame, 0, field, -(y1 - frame - (y0 + frame * 1.4)), 0, 14, 14).Model(wood);
        panel.Transform = Place(new Vector3D(1, 0, 0), 90, new Vector3D(0, y0 + frame * 1.4, front));
        organ.Children.Add(panel);
    }

    /// <summary>How far the jambs are turned towards the organist (degrees) and where their middle stands.</summary>
    private const double JambTurn = 28, JambZ = -60;

    /// <summary>Where that puts the front edge of the jambs at the keys' side.</summary>
    private static readonly double JambInnerZ = JambZ - JambWidth / 2 * Math.Sin(JambTurn * Math.PI / 180);

    /// <summary>A jamb board turned <see cref="JambTurn"/>° towards the middle, the drawknobs in two columns on its face; its <paramref name="foot"/> goes into the key table.</summary>
    private static Model3DGroup Jamb(ConsoleModel3D console, int side, double outer, double topY, double foot, int knobs, Material wood, Material knobWood, Material porcelain, IReadOnlyList<(string Name, bool Reed)>? names)
    {
        var jamb = new Model3DGroup();
        double height = topY + CabinetTop - 40 + 90;
        jamb.Children.Add(new Mesh3D().Block(-JambWidth / 2, JambWidth / 2, foot, height - 90, -40, 0).Model(wood));
        // two columns while they fit; many stops (12 Nov 2026, user: «gli stop quando erano molti si sovrapponevano»)
        // take more columns, and past what the jamb can hold the knobs are made smaller so they never touch
        var (columns, rows, pitchX, pitch) = KnobGrid(knobs, height - 160);
        double size = Math.Min(1, Math.Min(pitchX, pitch) / KnobRoom);
        var faces = new List<(int Index, Point3D At)>();
        for (int k = 0; k < knobs; k++)
        {
            int column = k / rows, row = k % rows;
            double x = (column - (columns - 1) / 2.0) * pitchX;
            double y = height - 90 - 80 - row * pitch;
            // each knob in a group of its own: it slides out of the jamb when its stop is drawn
            var knob = new Model3DGroup();
            // the stop's name painted on the porcelain face (knobs are numbered left jamb first, as the console adds them)
            int index = console.KnobCount;
            var lettered = names != null && index < names.Count ? Finish3D.LetteredPorcelain(names[index].Name, names[index].Reed).Material() : null;
            var shank = Knob(new Point3D(x, y, 0), size, knobWood, porcelain, lettered, out var face, out var letters);
            knob.Children.Add(shank);
            knob.Children.Add(face);
            if (letters != null) knob.Children.Add(letters);
            console.AddKnob(knob, letters == null ? [shank, face] : [shank, face, letters]);
            faces.Add((index, new Point3D(x, y, 68 * size)));
            jamb.Children.Add(knob);
        }
        // turned so its face looks at the organist, standing just outside the cheeks
        jamb.Transform = Place(new Vector3D(0, 1, 0), side < 0 ? JambTurn : -JambTurn, new Vector3D(side * (outer + JambWidth / 2 + 20), 0, JambZ));
        // where each face is in the organ (the camera goes there to read a name)
        foreach (var (index, at) in faces) console.SetKnobFace(index, jamb.Transform.Transform(at));
        return jamb;
    }

    /// <summary>Room a knob needs from the next one, centre to centre: its widest collar is 42 mm across.</summary>
    private const double KnobRoom = 50;

    /// <summary>
    /// How the knobs of one jamb are laid out on a face <paramref name="room"/> mm high: columns, rows, and the distances
    /// between them. Two columns at the usual pitch while they fit; then as many columns as the jamb's width holds.
    /// </summary>
    internal static (int Columns, int Rows, double PitchX, double PitchY) KnobGrid(int knobs, double room)
    {
        const double usableWidth = JambWidth - 60;
        int maxColumns = (int)(usableWidth / KnobRoom) + 1;
        int columns = 2;
        while (columns < maxColumns && room / Math.Ceiling(knobs / (double)columns) < KnobRoom) columns++;
        int rows = Math.Max(1, (int)Math.Ceiling(knobs / (double)columns));
        double pitchX = columns <= 2 ? KnobPitchX : Math.Min(KnobPitchX, usableWidth / (columns - 1));
        double pitchY = Math.Min(KnobPitchY, room / rows);
        return (columns, rows, pitchX, pitchY);
    }

    /// <summary>Radius of the porcelain face: 35 mm across, big enough for a name readable from the bench.</summary>
    private const double FaceRadius = 17.5;

    /// <summary>
    /// A turned drawknob coming out of the jamb towards the organist, its porcelain face at the end. Its shank goes on
    /// into the jamb further than the knob is drawn (12 Nov 2026, user: «quando li tiri rimangono sospesi»): drawn out, the
    /// shank still comes out of the wood. <paramref name="size"/> below 1 makes it smaller, for a crowded jamb.
    /// </summary>
    private static GeometryModel3D Knob(Point3D at, double size, Material wood, Material porcelain, Material? lettered, out GeometryModel3D face, out GeometryModel3D? letters)
    {
        double inside = -(ConsoleModel3D.KnobPull + 6) / size;
        var turned = new List<Point>
        {
            new(0, inside), new(10, inside), new(10, 38), new(13, 42), new(19, 50), new(21, 58), new(20, 64), new(18.5, 67), new(0, 67),
        };
        var knob = new Mesh3D().Lathe(new Point3D(0, 0, 0), turned, 24).Model(wood);
        face = new Mesh3D().Lathe(new Point3D(0, 0, 0), [new(0, 66.5), new(FaceRadius, 66.5), new(FaceRadius, 68), new(0, 68)], 24).Model(porcelain);
        // the lettering: a flat disc just over the face, its picture the right way up once the knob is laid out of the jamb
        letters = lettered == null ? null : new Mesh3D().Disc(FaceRadius - 0.6, 68.15, 40).Model(lettered);
        // the lathe turns about y: the knob is laid along z, out of the jamb
        var place = Place(new Vector3D(1, 0, 0), 90, (Vector3D)at, size);
        knob.Transform = place;
        face.Transform = place;
        if (letters != null) letters.Transform = place;
        return knob;
    }

    private static Transform3D Place(Vector3D axis, double degrees, Vector3D offset, double size = 1)
    {
        var group = new Transform3DGroup();
        if (size != 1) group.Children.Add(new ScaleTransform3D(size, size, size));
        group.Children.Add(new RotateTransform3D(new AxisAngleRotation3D(axis, degrees)));
        group.Children.Add(new TranslateTransform3D(offset));
        return group;
    }

    /// <summary>
    /// The upper case: two towers at the sides with the largest pipes (highest in the middle of the tower), the middle
    /// flat with its pipes in a V, a dark inside behind the pipes, a toe board under them and a cornice above.
    /// </summary>
    private static void AddUpperCase(Model3DGroup organ, double y0, double front, Material wood, Material dark, Material tin, Material ebonised)
    {
        double half = CaseWidth / 2, stile = 110, towerWidth = 620, towerOut = 180;
        // the pipes decide the height: the case ends just above the towers' cornices
        var towerPipes = Enumerable.Range(0, 5).Select(i => 2700.0 - 260 * Math.Abs(i - 2)).ToArray();
        double towerCornice = y0 + 160 + towerPipes.Max() + 420;
        double yTop = towerCornice + 90 + 60;
        // the back of the case, dark, and the stiles at the sides
        organ.Children.Add(new Mesh3D().Block(-half, half, y0, yTop, front - 900, front - 860).Model(dark));
        foreach (double x in new[] { -half, half - stile })
            organ.Children.Add(new Mesh3D().Block(x, x + stile, y0, yTop, front - 900, front + towerOut).Model(wood));

        // towers
        foreach (int side in new[] { -1, 1 })
        {
            double x0 = side < 0 ? -half + stile : half - stile - towerWidth, z = front + towerOut;
            AddFlat(organ, x0, x0 + towerWidth, y0, z, towerPipes, wood, tin);
            double cornice = towerCornice;
            organ.Children.Add(new Mesh3D().Block(x0 - 30, x0 + towerWidth + 30, cornice, cornice + 90, front - 40, z + 50).Model(wood));
            organ.Children.Add(new Mesh3D().Block(x0, x0 + towerWidth, cornice - 260, cornice, z - 10, z + 10).Model(wood));
            // the tower's sides, back to the case
            foreach (double x in new[] { x0 - 30, x0 + towerWidth })
                organ.Children.Add(new Mesh3D().Block(x, x + 30, y0, cornice, front, z + 30).Model(wood));
        }

        // middle flat: shorter pipes, in a V (longest at the ends)
        double m0 = -half + stile + towerWidth + 30, m1 = half - stile - towerWidth - 30;
        int count = 11;
        var middle = Enumerable.Range(0, count).Select(i => 1550 + 95.0 * Math.Abs(i - (count - 1) / 2.0)).ToArray();
        AddFlat(organ, m0, m1, y0, front, middle, wood, tin);
        double middleCornice = y0 + 160 + middle.Max() + 420;
        organ.Children.Add(new Mesh3D().Block(m0 - 30, m1 + 30, middleCornice, middleCornice + 70, front - 40, front + 40).Model(wood));
        organ.Children.Add(new Mesh3D().Block(m0, m1, middleCornice - 220, middleCornice, front - 10, front + 10).Model(wood));
        // above the middle flat, up to the crowning cornice: a panelled board set back a little
        organ.Children.Add(new Mesh3D().Block(m0, m1, middleCornice + 70, yTop, front - 70, front - 50).Model(wood));
        // the crowning cornice across the whole case
        organ.Children.Add(new Mesh3D().Block(-half - 50, half + 50, yTop, yTop + 120, front - 940, front + towerOut + 70).Model(wood));
        organ.Children.Add(new Mesh3D().Block(-half - 34, half + 34, yTop - 22, yTop, front - 920, front + towerOut + 52).Model(ebonised));
    }

    /// <summary>A flat of façade pipes standing on a toe board, evenly spread across it.</summary>
    private static void AddFlat(Model3DGroup organ, double x0, double x1, double y0, double z, IReadOnlyList<double> lengths, Material wood, Material tin)
    {
        double board = y0 + 160;
        organ.Children.Add(new Mesh3D().Block(x0, x1, y0, board, z - 120, z + 20).Model(wood));
        double step = (x1 - x0) / lengths.Count;
        for (int i = 0; i < lengths.Count; i++)
        {
            double x = x0 + step * (i + 0.5);
            double r = Math.Min(step * 0.44, 75 * Math.Pow(lengths[i] / 2440, 0.8));
            AddPipe(organ, new Point3D(x, board, z - r - 4), r, lengths[i], tin);
        }
    }

    /// <summary>
    /// A façade pipe: a conical foot from the toe, the body, and the mouth facing the church (a dark opening with the
    /// pressed upper lip above it).
    /// </summary>
    private static void AddPipe(Model3DGroup organ, Point3D toe, double r, double body, Material tin)
    {
        double foot = Math.Max(220, r * 6);
        var profile = new List<Point> { new(r * 0.18, 0), new(r * 0.5, foot * 0.55), new(r, foot), new(r, foot + body) };
        organ.Children.Add(new Mesh3D().Lathe(toe, profile, 28).Model(tin));
        // the mouth: a dark slot just above the foot, a quarter of the circumference wide
        double mouthWidth = r * 1.4, mouthHeight = r * 0.55;
        var shadow = new Finish3D("Bocca", Color.FromRgb(0x10, 0x0E, 0x0C)).Material();
        organ.Children.Add(new Mesh3D().Block(toe.X - mouthWidth / 2, toe.X + mouthWidth / 2, toe.Y + foot + 4, toe.Y + foot + 4 + mouthHeight,
            toe.Z + r * 0.62, toe.Z + r * 0.98).Model(shadow));
    }
}
