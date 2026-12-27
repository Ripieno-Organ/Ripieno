using System.Globalization;
using Ripieno.Player.Engine.Layout;
using Ripieno.Player.Engine.Model;
using Ripieno.Player.Services;
using Ripieno.Player.Themes;

namespace Ripieno.Player.Controls;

/// <summary>
/// A whole console generated from the organ: drawstops on the two jambs, and in the centre the keyboards with their key
/// slips of combination pistons, the expression shoes and the pedalboard, all drawn in the chosen theme (see
/// <see cref="ConsoleLayout"/>). This part is what the console is, draws and does when touched: ONE source for both
/// programs (18 Nov 2026). The view part is ThemedConsole.cs in the WPF program (a FrameworkElement, mouse, MIDI learn)
/// and Controls/ThemedConsole.Avalonia.cs in the Avalonia one; each gives <see cref="Redraw"/> and <see cref="Refresh"/>.
/// </summary>
public sealed partial class ThemedConsole
{
    /// <summary>What part of the console is drawn: a second screen can hold the stops alone, or one jamb.</summary>
    public enum ConsolePart { Whole, Stops, LeftJamb, RightJamb }

    private readonly OrganSession _session;
    private readonly List<(string Prefix, List<Drawstop> Stops, string Title)> _groups = new();
    // The organ's own panel: where each stop is, which divisions go left, the column (or row) of each stop
    private readonly string? _organPath;
    private Dictionary<Drawstop, PixelRect>? _places;
    private int _panelWidth;
    private int? _split;
    private List<IReadOnlyList<int>?>? _lines;
    private readonly List<(Rect Area, Drawstop Stop, string Prefix, int Number)> _pieces = new();
    private readonly KeyboardPainter _keys;
    private readonly ConsoleFurniture _furniture;
    private ConsoleTheme _theme;
    private KeyboardTheme? _keyLook;
    private StopOrientation _orientation;
    private bool _showKeyboards = true;
    private (ManualControl Manual, int Note)? _held;
    private ConsoleFurniture.ShoeHit? _dragShoe;
    private bool _titleOnWood;

    /// <param name="organPath">The .organ whose main panel gives the arrangement of the stops; null = the session's organ.</param>
    public ThemedConsole(OrganSession session, ConsoleTheme theme, StopOrientation orientation, string? organPath = null)
    {
        _organPath = organPath ?? session.Loaded?.OrganPath;
        _session = session;
        _theme = theme;
        _orientation = orientation;
        _keys = new KeyboardPainter(KeyboardTheme.BuiltIn[0]);
        _furniture = new ConsoleFurniture(theme);
        ClipToBounds = true;
        CollectGroups();
        FollowOriginalPanel();
        ApplySavedOrder();
    }

    public void SetTheme(ConsoleTheme theme, StopOrientation orientation)
    {
        _theme = theme;
        _orientation = orientation;
        FollowOriginalPanel();
        ApplySavedOrder();
        _keys.Theme = _keyLook ?? KeyboardTheme.BuiltIn[0];
        _furniture.Theme = theme;
        Redraw();
    }

    /// <summary>The pedalboard chosen apart from the keyboards; null = the first one.</summary>
    public PedalboardTheme? Pedals
    {
        get => _keys.Pedals;
        set
        {
            _keys.Pedals = value;
            Redraw();
        }
    }

    /// <summary>The keyboards chosen apart from the stops' theme; null = the first ones.</summary>
    public KeyboardTheme? KeyLook
    {
        get => _keyLook;
        set
        {
            _keyLook = value;
            _keys.Theme = value ?? KeyboardTheme.BuiltIn[0];
            Redraw();
        }
    }

    private ConsolePart _part;

    /// <summary>The whole console, or only stops (all of them or one jamb's) filling the window.</summary>
    public ConsolePart Part
    {
        get => _part;
        set
        {
            _part = value;
            Redraw();
        }
    }

    /// <summary>Keyboards, pistons and pedalboard in the centre (on), or the stops alone filling the window.</summary>
    public bool ShowKeyboards
    {
        get => _showKeyboards;
        set
        {
            _showKeyboards = value;
            Redraw();
        }
    }

    private void CollectGroups()
    {
        var organ = _session.Organ;
        if (organ == null) return;
        // Titles in the language the stops are named in
        var language = DivisionTitle.DetectLanguage(organ.Manuals.SelectMany(m => m.PullableDrawstops).Select(d => d.Name));
        // Pedal first, then the manuals from the lowest up: left jamb to right jamb
        // only the manuals whose stops the console shows (OrganController.StopManualIndexes: copies for other panels left out)
        foreach (int i in organ.StopManualIndexes)
        {
            var manual = organ.Manuals[i];
            var stops = manual.PullableDrawstops.Where(Useful).ToList();
            int number = organ.Odf.HasPedals ? i : i + 1;   // 1 = first manual above the pedal
            if (stops.Count > 0) _groups.Add((DivisionPrefix(manual.Name), stops, DivisionTitle.For(manual.Name, language, number)));
        }
        var shared = organ.SharedDrawstops.Where(Useful).ToList();
        if (shared.Count > 0) _groups.Add(("", shared, DivisionTitle.General(language)));
    }

    /// <summary>
    /// Puts the divisions on the jambs and the stops in the columns (rows when horizontal) of the organ's own main
    /// panel, as far as it places them; called again when the orientation changes.
    /// </summary>
    private void FollowOriginalPanel()
    {
        if (_places == null)
        {
            var organ = _session.Organ;
            var scene = organ == null ? null : StopSceneOf(_organPath, organ);
            if (organ == null || scene == null) return;
            _places = OriginalStopOrder.Places(organ, scene);
            _panelWidth = scene.Width;
        }
        PixelRect? PlaceOf(Drawstop d) => _places.TryGetValue(d, out var r) ? r : null;
        if (OriginalStopOrder.Sides(_groups.Select(g => (IReadOnlyList<PixelRect?>)g.Stops.Select(PlaceOf).ToList()).ToList(), _panelWidth) is { } sides)
        {
            var ordered = sides.Order.Select(i => _groups[i]).ToList();
            _groups.Clear();
            _groups.AddRange(ordered);
            _split = sides.LeftCount;
        }
        _lines = new List<IReadOnlyList<int>?>();
        foreach (var (_, stops, _) in _groups)
        {
            var lines = OriginalStopOrder.Lines(stops.Select(PlaceOf).ToList(), _orientation == StopOrientation.Vertical,
                stops.Select(s => s is CouplerControl).ToList());
            var ordered = lines.Order.Select(i => stops[i]).ToList();
            stops.Clear();
            stops.AddRange(ordered);
            _lines.Add(lines.Lines);
        }
    }

    /// <summary>The organ's own main panel, where the stops are placed (read from its .organ, or from the panels already prepared).</summary>
    private static GoPanelScene? StopSceneOf(string? path, OrganController organ) => GoPanelView.StopScene(path, organ);

    /// <summary>Hauptwerk sets carry switches that drive nothing ("KEY_ACT"): no knob for those.</summary>
    private static bool Useful(Drawstop d) => d is not SwitchControl s || s.ControlsOthers;

    /// <summary>Every piece the organist can draw, in the console's order: pedal, the manuals from the lowest up, the general ones.</summary>
    internal static IEnumerable<Drawstop> Drawable(OrganController organ) =>
        organ.StopManualIndexes.SelectMany(i => organ.Manuals[i].PullableDrawstops.Where(Useful)).Concat(organ.SharedDrawstops.Where(Useful));

    /// <summary>"Pedal" -> "PED.", "Hauptwerk" -> "HW.", "Positiv" -> "POS."; otherwise the first three letters.</summary>
    public static string DivisionPrefix(string manualName)
    {
        string n = manualName.Trim().ToLowerInvariant();
        (string Key, string Prefix)[] ordinal =
        [
            ("first", "I."), ("primo", "I."), ("second", "II."), ("secondo", "II."), ("third", "III."), ("terzo", "III."),
            ("fourth", "IV."), ("quarto", "IV."), ("fifth", "V."), ("quinto", "V."),
        ];
        foreach (var (key, prefix) in ordinal)
            if (n.StartsWith(key, StringComparison.Ordinal)) return prefix;
        (string Key, string Prefix)[] known =
        [
            ("ped", "PED."), ("haupt", "HW."), ("hw", "HW."), ("grand", "G.O."), ("great", "GT."), ("posit", "POS."),
            ("rückpos", "RP."), ("ruckpos", "RP."), ("brust", "BW."), ("ober", "OW."), ("schwell", "SW."), ("swell", "SW."),
            ("récit", "REC."), ("recit", "REC."), ("choir", "CH."), ("solo", "SOLO"), ("organo", "ORG."), ("grand'", "G.O."),
        ];
        foreach (var (key, prefix) in known)
            if (n.StartsWith(key, StringComparison.Ordinal)) return prefix;
        var letters = new string(manualName.Where(char.IsLetter).Take(3).ToArray()).ToUpperInvariant();
        return letters.Length == 0 ? "" : letters + ".";
    }

    private static int Naturals(ManualControl m) =>
        Enumerable.Range(m.FirstAccessibleMidiNote, m.AccessibleKeyCount).Count(n => (n % 12) is not (1 or 3 or 6 or 8 or 10));

    // ------------------------------------------------------------------ drawing

    // Everything but the keys, drawn once and replayed while only keys move: a whole pass makes megabytes of
    // brushes and text, and at every frame of a key's movement that kept the garbage collector stopping the audio
    private DrawingGroup? _still;
    private ConsoleGeometry? _geometry;
    private (Size Size, double Dip, int Version, int Enclosures) _stillKey;
    private bool _stillDirty = true;

    /// <summary>
    /// The whole console at <paramref name="size"/>: the still part (made again only when more than the keys changed) and
    /// the keys over it. Returns false when there is nothing to draw.
    /// </summary>
    private bool DrawConsole(DrawingContext dc, Size size, double dip)
    {
        if (!PrepareStill(size, dip)) return false;
        Paint.Replay(dc, _still!);
        DrawKeys(dc, dip);
        return true;
    }

    /// <summary>
    /// Makes the still part again when more than the keys changed (size, a stop, a combination, a shoe). False when there
    /// is nothing to draw (no organ, no room).
    /// </summary>
    private bool PrepareStill(Size size, double dip)
    {
        var organ = _session.Organ;
        if (size.Width < 10 || size.Height < 10 || organ == null) return false;
        if (StillChanged(size, dip) is { } key)
        {
            var still = new DrawingGroup();
            using (var sdc = still.Open()) _geometry = DrawStill(sdc, organ, size, dip);
            Arranged?.Invoke();
            Paint.Freeze(still);
            _still = still;
            _stillKey = key;
            _stillDirty = false;
        }
        return true;
    }

    /// <summary>What the still part depends on when it must be made again, null when the one made is still right (no allocation).</summary>
    private (Size, double, int, int)? StillChanged(Size size, double dip)
    {
        var organ = _session.Organ;
        int enclosures = 0;
        if (organ != null)
            for (int e = 0; e < organ.EnclosureCount; e++) enclosures = enclosures * 31 + organ.GetEnclosure(e);
        var key = (size, dip, _session.StateVersion, enclosures);
        return _stillDirty || _still == null || _geometry == null || key != _stillKey ? key : null;
    }

    /// <summary>
    /// The manuals / the pedalboard are drawn live by the 3D laid over this console (27 Nov 2026, LiveKeys3D): their
    /// places are kept and told (<see cref="ManualsArea"/>, <see cref="PedalArea"/>), nothing is painted in them. The
    /// pistons that lie on the case fronts of manuals in perspective are not shown then (the 3D covers them).
    /// </summary>
    public bool LiveManuals { get; set; }

    public bool LivePedals { get; set; }

    /// <summary>The still part was laid out again: the places of the keyboards may have moved. Called from inside the drawing.</summary>
    public event Action? Arranged;

    /// <summary>Where the manuals stand, cheeks included: from the top manual's keys to the foot of the lowest one.</summary>
    public Rect? ManualsArea
    {
        get
        {
            if (_geometry is not { Manuals.Count: > 0 } g) return null;
            var top = R(g.Manuals[0].Keys);
            var last = g.Manuals[^1];
            double cheeks = g.Manuals[0].Unit, bottom = Math.Max(R(last.Keys).Bottom, R(last.Slip).Bottom);
            return new Rect(top.X - cheeks, top.Y, top.Width + 2 * cheeks, bottom - top.Y);
        }
    }

    /// <summary>Where the pedalboard stands.</summary>
    public Rect? PedalArea => _geometry is { Centre: not null, Pedal: { } pedal } ? R(pedal.Area) : null;

    /// <summary>The keyboards and the pedalboard over the still part, where it placed them.</summary>
    private void DrawKeys(DrawingContext dc, double dip)
    {
        var organ = _session.Organ;
        if (organ == null || _geometry == null) return;
        _keys.Dip = dip;
        _keys.Clear();
        // a kit in perspective without the live 3D (previews, other screens): one small picture of all its manuals (28 Nov 2026)
        bool snap = !LiveManuals && ManualsArea is { } all && _keys.DrawManualsSnap(dc, all, _geometry.Manuals.Count);
        for (int i = 0; i < _geometry.Manuals.Count && !LiveManuals && !snap; i++)
        {
            var place = _geometry.Manuals[i];
            var manual = organ.Manuals[place.Manual];
            _keys.DrawManual(dc, manual, R(place.Keys), place.Unit, R(place.Slip).Bottom, manual.Name, top: i == 0);
        }
        // the pistons of manuals in perspective lie on their case fronts, so over the pictures of the keyboards
        if (_slipsOver != null && !LiveManuals && !snap) Paint.Replay(dc, _slipsOver);
        if (_geometry.Centre != null && !LivePedals && _geometry.Pedal is { } pedal)
            _keys.DrawPedalboard(dc, organ.Manuals[pedal.Manual], R(pedal.Area), organ.Manuals[pedal.Manual].Name);
    }

    /// <summary>The console without its keys: background, jambs, furniture, key slips, shoes and stops.</summary>
    private ConsoleGeometry DrawStill(DrawingContext dc, OrganController organ, Size size, double dip)
    {
        _furniture.Dip = dip;
        _furniture.Clear();
        var special = SpecialSet.Owning(_theme.Special);
        var keySet = SpecialSet.Owning(_keys.Theme.Sprites);
        if (special == null) DrawBackground(dc, size);

        // Only the console's keyboards: the ODF's helper manuals are not drawn (ConsoleKeyboards)
        var console = organ.ConsoleManualIndexes;
        bool pedal = organ.Odf.HasPedals && console.Contains(0);
        var manuals = console.Where(i => !(pedal && i == 0)).Reverse().ToList();
        // One jamb alone keeps the divisions the whole console puts on that side
        var counts = _groups.Select(g => g.Stops.Count).ToList();
        int split = _split ?? ConsoleLayout.Split(counts);
        if (_part == ConsolePart.LeftJamb) counts = counts.Select((n, i) => i < split ? n : 0).ToList();
        if (_part == ConsolePart.RightJamb) counts = counts.Select((n, i) => i >= split ? n : 0).ToList();
        double header = !_theme.DivisionTitles ? 0 : _orientation == StopOrientation.Vertical ? 0.6 : 0.42;
        var geometry = ConsoleLayout.Arrange(size.Width, size.Height, counts,
            manuals.Select(i => Perspective ? KeyboardPainter.PerspectiveNaturals(organ.Manuals[i]) : Naturals(organ.Manuals[i])).ToList(), manuals,
            pedal ? (0, Naturals(organ.Manuals[0])) : null, organ.ExpressionPedals.Count,
            _part == ConsolePart.Whole && _showKeyboards && _theme.ShowKeyboards, _theme.Aspect, _orientation, header,
            KeyboardPainter.PhotoKeyLength(_keys.Theme), split, _lines, Stack(manuals.Count, manuals.Count == 0 ? 0 : manuals.Max(i => KeyboardPainter.PerspectiveNaturals(organ.Manuals[i]))),
            keySet?.Slip ?? ConsoleLayout.SlipDepth, keySet != null ? 0 : ConsoleLayout.ManualGap);

        // a special set: its picture laid around what was placed, stops and pedals moved into its panels and bays
        if (special != null)
            geometry = DrawSpecialGround(dc, special, geometry, size, pedal ? organ.Manuals[0] : null, (left, right) =>
                ConsoleLayout.Jambs(counts, left, right, split, _theme.Aspect, _orientation, header, _lines, Math.Min(size.Width, size.Height) * ConsoleLayout.MaxPieceShare));

        // Titles are written on the jamb wood when there is one, else on the theme's background
        _titleOnWood = geometry.LeftJamb != null && _theme.BackgroundImage == null;
        if (special == null && geometry.LeftJamb is { } lj && geometry.RightJamb is { } rj && _theme.BackgroundImage == null)
        {
            _furniture.DrawJamb(dc, R(lj));
            _furniture.DrawJamb(dc, R(rj));
        }
        if (geometry.Centre is { } centre)
            DrawCentre(dc, organ, geometry, R(centre));

        DrawStops(dc, geometry, dip);
        return geometry;
    }

    private static Rect R(LayoutRect r) => new(r.X, r.Y, r.Width, r.Height);

    /// <summary>
    /// Manuals in perspective touch one another as on a real console and in the 3D (13 Nov 2026, user: «le tastiere così
    /// sono staccate e nell'organo non sono staccate … praticamente come sono nel 3d, attaccate»), for any number of them.
    /// </summary>
    private ManualStack? Stack(int count, int naturals)
    {
        if (KeyboardPainter.PerspectiveStack(_keys.Theme) is not { } p) return null;
        double top = p.Depth(true), depth = p.Depth(false), band = p.Band;
        // the small picture of the manuals is as wide as the keyboards with their cheeks: the room reserved for them gets
        // the picture's own proportions, so it is drawn as large as the width allows and not shrunk to a too low room
        if (count > 0 && PerspectiveSnaps.Manuals(_keys.Theme.PerspectiveLook, count) is { } picture)
        {
            var (w, h) = Paint.Pixels(picture);
            double k = (naturals + 2.0) * h / w / (top + (count - 1) * depth);
            top *= k; depth *= k; band *= k;
        }
        return new ManualStack(top, depth, band);
    }

    private bool Perspective => _keys.Theme.Model == KeyModel.Perspective;

    /// <summary>With manuals in perspective: their pistons, drawn after the keyboards (made with the still part).</summary>
    private DrawingGroup? _slipsOver;

    /// <summary>
    /// Joined tablets: every piece of a division grows around its centre up to the next column and row, so the pieces
    /// touch with no gap; a division of one column or one row keeps its size across.
    /// </summary>
    internal static void Join(List<Rect> pieces)
    {
        static double Pitch(IEnumerable<double> centres)
        {
            var at = centres.Select(c => Math.Round(c, 1)).Distinct().OrderBy(c => c).ToList();
            double pitch = double.MaxValue;
            for (int i = 1; i < at.Count; i++) pitch = Math.Min(pitch, at[i] - at[i - 1]);
            return pitch;
        }
        if (pieces.Count < 2) return;
        double across = Pitch(pieces.Select(p => p.X + p.Width / 2)), down = Pitch(pieces.Select(p => p.Y + p.Height / 2));
        for (int i = 0; i < pieces.Count; i++)
        {
            var p = pieces[i];
            double w = across < double.MaxValue ? Math.Max(p.Width, across) : p.Width;
            double h = down < double.MaxValue ? Math.Max(p.Height, down) : p.Height;
            pieces[i] = new Rect(p.X + p.Width / 2 - w / 2, p.Y + p.Height / 2 - h / 2, w, h);
        }
    }

    /// <summary>The stops drawn on the right jamb this time (DrawStops), mirrored by StopPainter.Picture.</summary>
    private readonly HashSet<Drawstop> _rightSide = new();

    private void DrawStops(DrawingContext dc, ConsoleGeometry geometry, double dip)
    {
        _pieces.Clear();
        _rightSide.Clear();
        int number = 1;
        // which jamb a division stands on: a turned knob looks towards its own side (StopPainter.Picture)
        double mid = geometry.Centre is { } c ? c.X + c.Width / 2
            : geometry.Groups.Count == 0 ? 0 : (geometry.Groups.Min(g => g.Area.X) + geometry.Groups.Max(g => g.Area.X + g.Area.Width)) / 2;
        foreach (var group in geometry.Groups)
        {
            var (prefix, stops, title) = _groups[group.Group];
            // (a jamb drawn alone, beside the 3D organ or on a screen of its own, is all of its side: 25 Dec 2026)
            bool right = _part == ConsolePart.RightJamb || _part != ConsolePart.LeftJamb && group.Area.X + group.Area.Width / 2 > mid;
            if (_theme.DivisionTitles) DrawTitle(dc, title, R(group.Header), dip);
            var areas = group.Pieces.Select(R).ToList();
            if (_theme.Style == PieceStyle.JoinedTablet) Join(areas);
            for (int i = 0; i < areas.Count; i++)
            {
                if (right) _rightSide.Add(stops[i]);
                _pieces.Add((areas[i], stops[i], prefix, number++));
            }
        }

        // Every name as large as its own piece allows (8 Dec 2026, user: «le scritte sempre al massimo per leggerle meglio»;
        // before, one size for the whole console, the median, kept the short names small)
        foreach (var (area, stop, prefix, n) in _pieces)
            DrawPiece(dc, area, stop, prefix, n, BestFontSize(Label(stop, prefix), TextArea(area), dip), dip);
        DrawPicked(dc);
    }

    /// <summary>The division's name over its stops, with a rule under it that marks where the division starts.</summary>
    /// <summary>
    /// The brass plate of a theme's picture (<see cref="ConsoleTheme.TitlePlate"/>) over <paramref name="plate"/>: each end,
    /// with its screw, keeps its shape (three tenths of the picture on either side), only the plain middle is stretched:
    /// it is the same on every column, so the joins never show (12 Dec 2026, user: «le targhette hanno una riga tagliata»).
    /// </summary>
    private static void PlatePicture(DrawingContext dc, Bitmap picture, Rect plate)
    {
        double pw = picture.Size.Width, ph = picture.Size.Height, endPx = pw * 0.3;
        double end = Math.Min(plate.Width / 2, endPx * plate.Height / ph);
        // the middle first, a little under both ends, from the middle of the plain part (no edge of it is ever sampled)
        Paint.ImagePart(dc, picture, new Rect(pw * 0.45, 0, pw * 0.1, ph), pw, new Rect(plate.X + end - 2, plate.Y, plate.Width - 2 * end + 4, plate.Height));
        Paint.ImagePart(dc, picture, new Rect(0, 0, endPx, ph), pw, new Rect(plate.X, plate.Y, end, plate.Height));
        Paint.ImagePart(dc, picture, new Rect(pw - endPx, 0, endPx, ph), pw, new Rect(plate.Right - end, plate.Y, end, plate.Height));
    }

    private void DrawTitle(DrawingContext dc, string title, Rect band, double dip)
    {
        if (band.Width < 10 || band.Height < 4) return;
        var colour = ConsoleTheme.ParseColor(_titleOnWood && _theme.HeaderColor == null ? "#EAD9AE" : _theme.TitleColor, Colors.Ivory);
        var brush = Paint.Solid(colour);
        double size = band.Height * 0.55;
        FormattedText Make(double em) => Paint.Text(title, _theme.Font, em, brush, dip, weight: 600);
        var ft = Make(size);
        if (_theme.BrassTitles)
        {
            // Engraved on a brass plate screwed to the jamb: the plate as wide as the name plus room for its two screws
            double plateHeight = band.Height * 0.78;
            size = plateHeight * 0.5;
            Color engraved = Colors.Black;
            FormattedText Engrave(double em) => Paint.Text(title, _theme.Font, em, Paint.Solid(engraved), dip, weight: 600);
            ft = Engrave(size);
            while (size > 5 && ft.Width + plateHeight * 1.3 > band.Width * 0.94) ft = Engrave(size *= 0.92);
            double plateWidth = ft.Width + plateHeight * 1.3;
            var plate = new Rect(band.X + (band.Width - plateWidth) / 2, band.Y + (band.Height - plateHeight) / 2, plateWidth, plateHeight);
            if (_theme.Image(_theme.TitlePlate) is { } picture) PlatePicture(dc, picture, plate);
            else engraved = StopPainter.BrassPlate(dc, plate);
            ft = Engrave(size);
            dc.DrawText(ft, new Point(plate.X + (plate.Width - ft.Width) / 2, plate.Y + (plate.Height - ft.Height) / 2));
            return;
        }
        while (size > 5 && ft.Width > band.Width * 0.94) ft = Make(size *= 0.92);
        double ruleY = band.Bottom - band.Height * 0.16;
        dc.DrawText(ft, new Point(band.X + (band.Width - ft.Width) / 2, ruleY - band.Height * 0.06 - ft.Height));
        // The rule fades out at its ends, with a small diamond in the middle
        var clear = Color.FromArgb(0, colour.R, colour.G, colour.B);
        var rule = Paint.Linear(new GradientStops { new GradientStop(clear, 0), new GradientStop(colour, 0.2), new GradientStop(colour, 0.8), new GradientStop(clear, 1) }, 0);
        double thick = Math.Max(1, band.Height * 0.05);
        dc.DrawRectangle(rule, null, new Rect(band.X, ruleY - thick / 2, band.Width, thick));
        double d = thick * 2.2, cx = band.X + band.Width / 2;
        dc.DrawGeometry(brush, null, Paint.Path(true, true, new Point(cx, ruleY - d), new Point(cx + d, ruleY), new Point(cx, ruleY + d), new Point(cx - d, ruleY)));
    }

    private void DrawCentre(DrawingContext dc, OrganController organ, ConsoleGeometry g, Rect centre)
    {
        // no keyboards = an empty area (no width): the furniture leaves the keyboards' bed out
        var keyboards = g.Manuals.Count == 0 ? default
            : new Rect(centre.X, g.Manuals[0].Keys.Y - 6, centre.Width, g.Manuals[^1].Slip.Y + g.Manuals[^1].Slip.Height - g.Manuals[0].Keys.Y + 12);
        // (a special set has the centre and the desk in its background)
        if (_theme.Special == null) _furniture.DrawCentre(dc, centre, keyboards);
        if (g.Desk is { } desk && _theme.Special == null) _furniture.DrawDesk(dc, R(desk));
        if (g.NamePlate is { } plate) _furniture.DrawNamePlate(dc, R(plate), organ.Name);

        // manuals in perspective: no slip of their own, the pistons go on the case front (drawn over the keyboards)
        var over = Perspective ? new DrawingGroup() : null;
        var odc = over?.Open();
        for (int i = 0; i < g.Manuals.Count; i++)
        {
            var place = g.Manuals[i];
            int mi = place.Manual;
            var slip = R(place.Slip);
            var divisionals = organ.Odf.Manuals[mi].Divisionals
                .Select((d, k) => new Piston((k + 1).ToString(CultureInfo.InvariantCulture), d.Name, () => _session.Do(o => o.RecallDivisional(mi, k + 1)), mi, k + 1, Piston.LastRecalled(() => _session.Organ, mi, k + 1)))
                .ToList();
            var generals = i == g.Manuals.Count - 1 ? Generals(organ) : [];
            if (odc != null) _furniture.DrawSlip(odc, slip, divisionals, generals, bare: true);
            else _furniture.DrawSlip(dc, slip, divisionals, generals, keys: _keys.Theme);
        }
        if (odc != null)
        {
            ((IDisposable)odc).Dispose();
            Paint.Freeze(over!);
        }
        _slipsOver = over;

        if (g.Shoes is { } shoes)
        {
            var toeStuds = g.Pedal is { } p && p.Manual < organ.Odf.Manuals.Count
                ? organ.Odf.Manuals[p.Manual].Divisionals
                    .Select((d, k) => new Piston((k + 1).ToString(CultureInfo.InvariantCulture), d.Name, () => _session.Do(o => o.RecallDivisional(p.Manual, k + 1)), p.Manual, k + 1, Piston.LastRecalled(() => _session.Organ, p.Manual, k + 1)))
                    .ToList()
                : [];
            if (g.Manuals.Count == 0) toeStuds.AddRange(Generals(organ));
            var values = organ.ExpressionPedals.Select(e => (e, organ.EnclosureName(e), organ.GetEnclosure(e))).ToList();
            double unit = g.Manuals.Count > 0 ? g.Manuals[0].Unit : R(shoes).Height * 0.2;
            _furniture.DrawShoes(dc, R(shoes), values, toeStuds, unit * 0.5);
        }
    }

    /// <summary>The general pistons of the organ and General Cancel, at the right of the lowest key slip.</summary>
    private List<Piston> Generals(OrganController organ)
    {
        var list = organ.Odf.Generals
            .Select((gen, k) => new Piston((k + 1).ToString(CultureInfo.InvariantCulture), gen.Name, () => _session.Do(o => o.RecallGeneral(k + 1)), -1, k + 1, Piston.LastRecalled(() => _session.Organ, -1, k + 1)))
            .ToList();
        list.Add(new Piston("S", L.T("Set: con Set acceso, un pistone memorizza la registrazione invece di richiamarla"), () => _session.Do(o => o.SetMode = !o.SetMode), -1, -2,
            () => _session.Organ?.SetMode == true));
        list.Add(new Piston("0", L.T("Annulla generale (GC)"), () => _session.Do(o => o.GeneralCancel())));
        return list;
    }

    /// <summary>The engraved name (see <see cref="StopLabel"/>), with the theme's division prefix in front.</summary>
    private string Label(Drawstop stop, string prefix)
    {
        string text = StopLabel.Parse(_session.Organ?.EngravedName(stop) ?? stop.Name).Text(_theme.FootageOnOwnLine, broken: true);
        // "8'" becomes "8 VOET" / "8 Fuß" on the plates that spell the foot out
        if (_theme.FootageWord is { } word && text.EndsWith("'")) text = text[..^1] + " " + word;
        return _theme.DivisionPrefix && prefix.Length > 0 ? prefix + " " + text : text;
    }

    private Rect TextArea(Rect r)
    {
        var a = _theme.TextArea;
        return new Rect(r.X + a[0] * r.Width, r.Y + a[1] * r.Height, a[2] * r.Width, a[3] * r.Height);
    }

    private void DrawBackground(DrawingContext dc, Size size)
    {
        var area = new Rect(size);
        if (_theme.BackgroundImage is { } picture)
        {
            if (_theme.TileBackground) dc.DrawRectangle(Paint.Tiled(picture, Paint.Pixels(picture).Width), null, area);
            else Paint.Image(dc, picture, area);
            return;
        }
        if (_theme.Ground != GroundStyle.Wood)
        {
            WoodSurface.Ground(dc, _theme, area);
            dc.DrawRectangle(Paint.Radial(Color.FromArgb(0, 0, 0, 0), Color.FromArgb(90, 0, 0, 0), radiusX: 0.75, radiusY: 0.75), null, area);
            return;
        }
        switch (_theme.Style)
        {
            case PieceStyle.PaperCard:
                Paint.Image(dc, ThemeTextures.Parchment, area);
                break;
            case PieceStyle.Modern:
                dc.DrawRectangle(Paint.Linear(Color.FromRgb(0x24, 0x27, 0x2C), Color.FromRgb(0x15, 0x17, 0x1A), 90), null, area);
                break;
            default:
                Paint.Image(dc, ThemeTextures.WoodOf(ConsoleTheme.ParseColor(_theme.JambWood, Colors.SaddleBrown), vertical: true), area);
                break;
        }
        // A soft vignette pulls the eye to the centre, as on a lit console
        dc.DrawRectangle(Paint.Radial(Color.FromArgb(0, 0, 0, 0), Color.FromArgb(110, 0, 0, 0), radiusX: 0.75, radiusY: 0.75), null, area);
    }

    private void DrawPiece(DrawingContext dc, Rect r, Drawstop stop, string prefix, int number, double fontSize, double dip)
    {
        bool on = stop.IsEngaged;
        var onPicture = _theme.Image(_theme.StopOn);
        Color textColor = ConsoleTheme.ParseColor(_theme.TextColor, Colors.Black);

        var text = onPicture != null ? StopPainter.Picture(dc, _theme, onPicture, r, on, _rightSide.Contains(stop)) : (Rect?)null;
        if (onPicture == null) textColor = StopPainter.Draw(dc, _theme, ref r, on, number, dip);
        if (_theme.ReedColor != null && StopPainter.IsReed(stop.Name)) textColor = ConsoleTheme.ParseColor(_theme.ReedColor, textColor);
        if (_theme.Style == PieceStyle.LampPorcelain && onPicture == null) textColor = StopPainter.FamilyInk(stop.Name);

        int initial = _theme.DivisionPrefix && prefix.Length > 0 ? prefix.Length + 1 : 0;
        Color? initialColor = _theme.InitialColor == null ? null : ConsoleTheme.ParseColor(_theme.InitialColor, textColor);
        // full ink on and off (8 Dec 2026, user: the names looked grey; off pieces were lettered at 70%)
        DrawLabel(dc, Label(stop, prefix), initial, text ?? TextArea(r), fontSize, textColor, initialColor, 1, dip);
    }

    private FormattedText Text(string text, double size, double wrapWidth, Brush brush, double dip)
    {
        // Bold: thin lettering on a plate is unreadable from the bench (user, 1 Nov 2026; 8 Dec 2026 «più in nero»)
        if (_theme.SmallCaps) text = text.ToUpperInvariant();
        var ft = Paint.Text(text, _theme.Font, size, brush, dip, _theme.Italic, 700);
        ft.TextAlignment = TextAlignment.Center;
        if (wrapWidth > 0) ft.MaxTextWidth = wrapWidth;
        StyleLines(ft, text, size);
        // The first letter in a font of its own, a little larger (the gilt gothic capital of the English knobs), here so that
        // the label is measured with it; with a division prefix the first letter is further on: DrawLabel styles it there
        if (_theme.InitialFont is { } initialFont && !_theme.DivisionPrefix && text.Length > 0) Initial(ft, initialFont, 0, size);
        return ft;
    }

    /// <summary>One letter in the font given and a fifth larger (ConsoleTheme.InitialFont).</summary>
    private static void Initial(FormattedText ft, string font, int index, double size)
    {
        ft.SetFontFamily(RipienoFonts.Family(font), index, 1);
        ft.SetFontSize(size * 1.2, index, 1);
    }

    /// <summary>The narrowest the label can be wrapped to without breaking a word.</summary>
    private double MinWidth(FormattedText ft, string text, double size, Brush brush, double dip) =>
        Paint.MinWidth(ft, _theme.SmallCaps ? text.ToUpperInvariant() : text, word => Text(word, size, 0, brush, dip));

    /// <summary>
    /// The footage line smaller than the name, and for small capitals the first letter of each word of
    /// the name taller than the rest, as a sign-writer letters a plate.
    /// </summary>
    private void StyleLines(FormattedText ft, string text, double size)
    {
        if (!_theme.SmallCaps && _theme.FootageScale >= 1) return;
        int nl = text.IndexOf('\n');
        int nameEnd = nl < 0 ? text.Length : nl;
        if (_theme.SmallCaps)
        {
            ft.SetFontSize(size * 0.8, 0, nameEnd);
            for (int i = 0; i < nameEnd; i++)
                if (char.IsLetter(text[i]) && (i == 0 || text[i - 1] is ' ' or '-' or '.')) ft.SetFontSize(size * 1.12, i, 1);
        }
        if (nl >= 0 && _theme.FootageScale < 1) ft.SetFontSize(size * _theme.FootageScale, nl + 1, text.Length - nl - 1);
    }

    private static readonly Brush Measure = Paint.Solid(Colors.Black);

    /// <summary>The largest size at which the label fits its area, as written or with long names wrapped (never cut).</summary>
    private double BestFontSize(string text, Rect area, double dip)
    {
        if (area.Width < 4 || area.Height < 4) return 4;
        int lines = text.Count(c => c == '\n') + 1;
        double one = area.Height * 0.72 / lines;
        while (one > 4)
        {
            var ft = Text(text, one, 0, Measure, dip);
            if (ft.WidthIncludingTrailingWhitespace <= area.Width && ft.Height <= area.Height) break;
            one *= 0.95;
        }
        if (!text.Contains(' ')) return one;
        double two = area.Height * 0.5 / lines;
        while (two > 4)
        {
            var ft = Text(text, two, area.Width, Measure, dip);
            if (ft.Height <= area.Height && MinWidth(ft, text, two, Measure, dip) <= area.Width) break;
            two *= 0.95;
        }
        return Math.Max(one, two);
    }

    /// <summary>The name at the console's lettering size, on one line when it fits; the stop's first letter in the accent colour.</summary>
    private void DrawLabel(DrawingContext dc, string text, int initialIndex, Rect area, double size, Color color, Color? initialColor, double opacity, double dip)
    {
        if (area.Width < 4 || area.Height < 4) return;
        var brush = new SolidColorBrush(color) { Opacity = opacity };
        var ft = Text(text, size, 0, brush, dip);
        bool wrap = ft.WidthIncludingTrailingWhitespace > area.Width;
        if (wrap)
        {
            ft = Text(text, size, area.Width, brush, dip);
            while (size > 4 && (ft.Height > area.Height || MinWidth(ft, text, size, brush, dip) > area.Width))
            {
                size *= 0.95;
                ft = Text(text, size, area.Width, brush, dip);
            }
        }
        if (initialColor is { } ic && initialIndex < text.Length)
            ft.SetForegroundBrush(new SolidColorBrush(ic) { Opacity = opacity }, initialIndex, 1);
        if (_theme.InitialFont is { } initialFont && _theme.DivisionPrefix && initialIndex < text.Length) Initial(ft, initialFont, initialIndex, size);
        // Centred in the area's width: WPF centres a text with no width on the point given, Avalonia starts it there,
        // so the width is always given and the text drawn from the area's left edge (the same picture in WPF)
        if (!wrap) ft.MaxTextWidth = area.Width;
        dc.DrawText(ft, new Point(area.X, area.Y + (area.Height - ft.Height) / 2));
    }


    // ------------------------------------------------------------------ playing

    /// <summary>Drawstops already switched during this press: sliding over more of them switches each once, as in GrandOrgue.</summary>
    private HashSet<Drawstop>? _swept;

    /// <summary>A finger or the mouse goes down at <paramref name="p"/>: true when it took something (the view keeps the pointer).</summary>
    private bool Press(Point p)
    {
        _swept = null;
        if (_arranging) return PressArranging(p);
        if (_furniture.PistonAt(p) is { } piston)
        {
            _furniture.Pressed = piston.Piston;
            piston.Piston.Press();
        }
        else if (_furniture.ShoeAt(p) is { } shoe)
        {
            _dragShoe = shoe;
            _session.Do(o => o.SetEnclosure(shoe.Enclosure, ConsoleFurniture.ShoeValue(shoe, p)));
        }
        else if (_keys.KeyAt(p) is { } key)
        {
            _held = key;
            _session.Do(_ => key.Manual.SetMidiNoteState(key.Note, 100));
        }
        else
        {
            var piece = _pieces.FirstOrDefault(x => x.Area.Contains(p));
            if (piece.Stop == null) return false;
            _session.Do(_ => piece.Stop.Toggle());
            _swept = [piece.Stop];
        }
        Redraw();
        return true;
    }

    /// <summary>The pressed finger moves: a shoe follows it, a held key slides (glissando), stops passed over switch once.</summary>
    private void Drag(Point p)
    {
        if (_dragShoe is { } shoe)
        {
            _session.Do(o => o.SetEnclosure(shoe.Enclosure, ConsoleFurniture.ShoeValue(shoe, p)));
            Redraw();
        }
        else if (_held is { } held && _keys.KeyAt(p) is { } key && key.Manual == held.Manual && key.Note != held.Note)
        {
            // Glissando: sliding over the keyboard moves the held note
            _held = key;
            _session.Do(_ =>
            {
                held.Manual.SetMidiNoteState(held.Note, 0);
                key.Manual.SetMidiNoteState(key.Note, 100);
            });
            Refresh();
        }
        else if (_swept != null && _pieces.FirstOrDefault(x => x.Area.Contains(p)).Stop is { } stop && _swept.Add(stop))
        {
            _session.Do(_ => stop.Toggle());
            Redraw();
        }
    }

    /// <summary>The finger leaves: the held key goes up, the pressed piston comes back.</summary>
    private void Release()
    {
        if (_held is { } held) _session.Do(_ => held.Manual.SetMidiNoteState(held.Note, 0));
        _held = null;
        _dragShoe = null;
        _swept = null;
        _furniture.Pressed = null;
        Redraw();
    }

    /// <summary>The stop, or the keyboard and its note, a press at <paramref name="p"/> would play (the guided film looks for its places with it).</summary>
    internal (Drawstop? Stop, ManualControl? Manual, int Note) PlayedAt(Point p) =>
        _keys.KeyAt(p) is { } key ? (null, key.Manual, key.Note) : (_pieces.FirstOrDefault(x => x.Area.Contains(p)).Stop, null, 0);

    /// <summary>What a right click at <paramref name="p"/> connects to MIDI: a piston, a shoe, a keyboard or a stop; null for nothing.</summary>
    private Views.MidiLearning? LearningAt(Point p)
    {
        var organ = _session.Organ;
        if (organ == null) return null;
        if (_furniture.PistonAt(p) is { Piston: { Number: >= 0 or -2 } piston }) return Views.MidiLearning.ForPiston(_session, piston.Manual, piston.Number);
        if (_furniture.ShoeAt(p) is { } shoe) return Views.MidiLearning.ForEnclosure(_session, shoe.Enclosure);
        if (_keys.KeyAt(p) is { } key) return Views.MidiLearning.ForManual(_session, organ.Manuals.IndexOf(key.Manual));
        if (_pieces.FirstOrDefault(x => x.Area.Contains(p)).Stop is { } stop) return Views.MidiLearning.ForStop(_session, stop);
        return null;
    }

    /// <summary>The wheel over a shoe opens or closes it; true when it was over one.</summary>
    private bool Wheel(Point p, double delta)
    {
        if (_furniture.ShoeAt(p) is not { } shoe) return false;
        _session.Do(o => o.SetEnclosure(shoe.Enclosure, o.GetEnclosure(shoe.Enclosure) + Math.Sign(delta) * 8));
        Redraw();
        return true;
    }
}
