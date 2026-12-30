using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Ripieno.Avalonia.Pages;
using Ripieno.Player.Engine.Model;
using Ripieno.Player.Services;
using Ripieno.Player.Themes;

namespace Ripieno.Player.Controls.Organ3D;

/// <summary>
/// The keyboards, or the pedalboard, of the themed console drawn live by Ripieno's own 3D (27 Nov 2026, user: «le
/// tastiere 3d reale da usare come tema al posto del prospettico che usava 30 mega di immagini»): the real model seen
/// from the organist's place at the kit's tilt, in the place where the themed console used to lay the pictures cut from
/// the first 3D. The keys follow what sounds; a finger or the mouse on a key plays it, a right click links its keyboard
/// to MIDI. Nothing to turn or zoom here: it is a part of the console, not the «Organo 3D» page.
/// </summary>
public sealed class LiveKeys3D : Panel
{
    private readonly OrganSession _session;
    private readonly ConsoleLook3D _look;
    private readonly Pedalboard3DTheme? _pedalboard;
    private readonly double _tilt;
    private readonly Color _ground;
    private readonly Rust3DView _view = new();
    private readonly Image _waiting = new() { Stretch = Stretch.Fill };
    private readonly DispatcherTimer _timer;
    private OrganController? _builtFor;
    private ConsoleModel3D? _console;
    private List<ManualControl> _manuals = [];
    private bool[][] _down = [];
    private (int Manual, int Midi)? _held;

    /// <param name="pedalboard">The pedalboard to draw; null = the manuals.</param>
    /// <param name="ground">What shows round the model where it does not fill its place: the wood it stands in.</param>
    public LiveKeys3D(OrganSession session, ConsoleLook3D look, double tilt, Pedalboard3DTheme? pedalboard, Color ground)
    {
        _session = session;
        _look = look;
        _tilt = tilt;
        _pedalboard = pedalboard;
        _view.Ground = ground;
        _ground = ground;
        // Always light, on every card and before any is measured (28 Dec 2026, user, on a GT 710 where a picture with
        // everything on took 76 ms and the keys went down after the sound): no reflections, shadows, contact shading or
        // wood relief here. The key comes before the beauty; «Organo 3D» keeps its own choice (Console3DQuality).
        _view.Quality = Quality3D.Light;
        // the small picture of the same keyboards at once, until the 3D has drawn its first picture (28 Nov 2026: the 3D
        // takes about 2 s to start, and the place stayed empty)
        Children.Add(_waiting);
        Children.Add(_view);
        ClipToBounds = true;
        _timer = new DispatcherTimer(TimeSpan.FromMilliseconds(40), DispatcherPriority.Background, (_, _) => Follow());
        AttachedToVisualTree += (_, _) => _timer.Start();
        DetachedFromVisualTree += (_, _) => _timer.Stop();
        // the 3D view would take the plain events for itself: this part of the console listens first
        AddHandler(PointerPressedEvent, OnPressed, RoutingStrategies.Tunnel);
        AddHandler(PointerMovedEvent, OnMoved, RoutingStrategies.Tunnel);
        AddHandler(PointerReleasedEvent, OnReleased, RoutingStrategies.Tunnel);
        AddHandler(PointerCaptureLostEvent, (_, _) => Let(), RoutingStrategies.Tunnel);
        _view.Pictured += OnPictured;
        Build();
    }

    /// <summary>The model on screen (for the checks).</summary>
    internal ConsoleModel3D? Model => _console;

    /// <summary>How much darker than the centre wood the ground round the live keyboards is (the console shades its keyboards' bed about so).</summary>
    private const double BedShade = 0.55;

    /// <summary>How many pictures the 3D has shown (for the checks).</summary>
    public int Shown => _view.Shown;

    /// <summary>The model: the organ's manuals (top one last, as the 3D stacks them) or its pedalboard alone.</summary>
    private void Build()
    {
        var organ = _session.Organ;
        _builtFor = organ;
        _manuals = [];
        _down = [];
        _console = null;
        if (organ != null && organ.Manuals.Count > 0)
        {
            // Only the console's keyboards (ConsoleKeyboards): the ODF's helper manuals are not drawn
            var keyboards = organ.ConsoleManuals;
            bool hasPedal = organ.Odf.HasPedals && organ.ConsoleManualIndexes[0] == 0;
            if (_pedalboard != null)
            {
                if (hasPedal && keyboards.Count > 1)
                {
                    var pedal = keyboards[0];
                    _manuals = [pedal];
                    int first = pedal.FirstAccessibleMidiNote;
                    // at least the 32 pedals of the picture shown meanwhile (PerspectiveSnapsMaker), more when the organ has more
                    _console = new ConsoleModel3D(0, _look, pedals: _pedalboard.Make(Math.Min(first, 36), Math.Max(first + pedal.AccessibleKeyCount - 1, 67))) { Animated = true };
                }
            }
            else
            {
                _manuals = keyboards.Skip(hasPedal ? 1 : 0).ToList();
                if (_manuals.Count == 0) _manuals = [keyboards[0]];
                // at least the 61 keys of the picture shown meanwhile (PerspectiveSnapsMaker), more when the organ has more
                _console = new ConsoleModel3D(_manuals.Count, _look, null, Math.Min(_manuals.Min(m => m.FirstAccessibleMidiNote), PerspectiveKeyboard.ManualLowest),
                    Math.Max(_manuals.Max(m => m.FirstAccessibleMidiNote + m.AccessibleKeyCount - 1), PerspectiveKeyboard.ManualHighest)) { Animated = true };
            }
            _down = _manuals.Select(m => new bool[m.AccessibleKeyCount]).ToArray();
        }
        _waiting.Clip = null;
        _waiting.Source = _console == null ? null
            : _pedalboard != null ? PerspectiveSnaps.Pedals(_pedalboard.Name)
            : PerspectiveSnaps.Manuals(_look.Name, _manuals.Count);
        _view.Console = _console;
        _view.Zoom = 0;
        _view.Tilt = _tilt;
        _points = null;
        _laid = null;
        LayIn(_place);
    }

    private Rect? _place, _laid;
    private System.Numerics.Vector3[]? _points;

    /// <summary>Every corner of the model, where it stands in the scene with the keys at rest.</summary>
    internal static void Gather(Model3D model, Matrix3D place, List<System.Numerics.Vector3> into)
    {
        var here = model.Transform is { } t ? t.Value * place : place;
        if (model is Model3DGroup group)
            foreach (var child in group.Children) Gather(child, here, into);
        else if (model is GeometryModel3D { Geometry: { } mesh })
            foreach (var corner in mesh.Positions)
            {
                var p = here.Transform(corner);
                into.Add(new System.Numerics.Vector3((float)p.X, (float)p.Y, (float)p.Z));
            }
    }

    /// <summary>
    /// The part laid in <paramref name="place"/> of the console (27 Nov 2026, user: «dobbiamo riempire se no perde tutto
    /// il bello», «non si deve notare che sono appiccicate dal 3d»): the camera is aimed as for the whole place, then only
    /// the rectangle the model really covers is shown, as large as the place allows, and the window is cut along the
    /// model's outline, so the console's own wood shows right up to the keyboards.
    /// </summary>
    internal void LayIn(Rect? place)
    {
        _place = place;
        IsVisible = _console != null && place is { Width: > 8, Height: > 8 };
        if (!IsVisible || _console is not { } console || place is not { } at || at == _laid) return;
        _laid = at;
        if (_points == null)
        {
            var corners = new List<System.Numerics.Vector3>();
            Gather(console.Model, Matrix3D.Identity, corners);
            _points = [.. corners];
        }
        // the camera is aimed as for the pictures shown meanwhile (PerspectiveSnapsMaker), not for the window: the 3D and the
        // picture it replaces are then the same, whatever the proportions of the window
        double aspect = _pedalboard != null ? PerspectiveSnapsMaker.PedalPlaceAspect : PerspectiveSnapsMaker.ShapeOf(console, _tilt);
        var camera = Rust3D.ViewProjection(Camera3D.For(console, 0, _tilt, aspect), aspect);
        var seen = new List<Point>(_points.Length);
        double x0 = double.MaxValue, y0 = double.MaxValue, x1 = double.MinValue, y1 = double.MinValue;
        foreach (var corner in _points)
        {
            var v = System.Numerics.Vector4.Transform(new System.Numerics.Vector4(corner, 1), camera);
            if (v.W <= 0) continue;
            double x = v.X / v.W, y = v.Y / v.W;
            seen.Add(new Point(x, y));
            x0 = Math.Min(x0, x); x1 = Math.Max(x1, x);
            y0 = Math.Min(y0, y); y1 = Math.Max(y1, y);
        }
        if (seen.Count < 3 || x1 - x0 < 1e-6 || y1 - y0 < 1e-6) return;
        // as wide as the place, or as high when the model is taller than the place is
        double shape = (x1 - x0) * aspect / (y1 - y0);
        double width = at.Width, height = width / shape;
        if (height > at.Height && _pedalboard != null)
        {
            // the pedalboard is cut, not shrunk (28 Nov 2026, user): as wide as the place, its far end shown, the bars
            // towards the bench left out
            double keep = at.Height / height;
            // the picture shown while the 3D starts is cut the same way: whole size, standing at the top, the rest clipped
            _waiting.VerticalAlignment = global::Avalonia.Layout.VerticalAlignment.Top;
            _waiting.Height = height;
            ClipToBounds = true;
            y0 = y1 - (y1 - y0) * keep;
            for (int i = 0; i < seen.Count; i++) seen[i] = new Point(seen[i].X, Math.Max(seen[i].Y, y0));
            height = at.Height;
        }
        else if (height > at.Height) { height = at.Height; width = height * shape; }
        Canvas.SetLeft(this, at.X + (at.Width - width) / 2);
        Canvas.SetTop(this, at.Y + (at.Height - height) / 2);
        Width = width;
        Height = height;
        _view.Crop = new Crop3D(x0, y0, x1, y1, aspect);
        var hull = Hull(seen.Select(p => new Point((p.X - x0) / (x1 - x0) * width, (y1 - p.Y) / (y1 - y0) * height)).ToList());
        _view.Shape = hull;
        UseRealSnap(width, height, hull);
    }

    // ------------------------------------------------------------------ the picture shown while the 3D starts = the real 3D
    // 28 Nov 2026, user: the snap shipped with Ripieno was not the same as the live 3D that replaced it (the concave
    // pedalboard «appena è apparsa quella 3d è scomparso qualcosa»): «conviene fare lo snap di quello reale». The first
    // picture the live 3D shows with every key at rest is kept on this PC for this place (kit, keyboards, compass, size,
    // wood round it) and shown from then on, cut along the same outline: the 3D then takes over a picture of itself. The
    // shipped snap is shown only the very first time. Taken again at every start, so a change of the 3D quality follows.

    private string? _snapFile;
    private bool _snapTaken;

    /// <summary>Where this PC keeps the real pictures of the live keyboards.</summary>
    internal static string SnapFolder => Path.Combine(OrganSession.WorkFolder, "Anteprime3D");

    /// <summary>The file of the real picture for this place: everything that changes what the 3D draws is in its name.</summary>
    private string SnapFileFor(double width, double height)
    {
        var c = _ground;
        string what = string.Join("|", _pedalboard?.Name ?? _look.Name, _manuals.Count, _manuals.Count > 0 ? _manuals.Min(m => m.FirstAccessibleMidiNote) : 0,
            _manuals.Count > 0 ? _manuals.Max(m => m.FirstAccessibleMidiNote + m.AccessibleKeyCount) : 0, Math.Round(_tilt, 2),
            (int)Math.Round(width), (int)Math.Round(height), $"{c.R:X2}{c.G:X2}{c.B:X2}");
        string code = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(what)), 0, 8);
        return Path.Combine(SnapFolder, (_pedalboard != null ? "pedaliera-" : "tastiere-") + code + ".png");
    }

    /// <summary>The real picture of this place, when this PC has one: shown whole in the place and cut as the 3D is.</summary>
    private void UseRealSnap(double width, double height, List<Point> hull)
    {
        _snapFile = SnapFileFor(width, height);
        _snapTaken = false;
        if (!File.Exists(_snapFile) || _view.Shown > 0) return;
        try
        {
            _waiting.Source = new global::Avalonia.Media.Imaging.Bitmap(_snapFile);
            _waiting.Height = double.NaN;
            _waiting.VerticalAlignment = global::Avalonia.Layout.VerticalAlignment.Stretch;
            var outline = new StreamGeometry();
            using (var g = outline.Open())
            {
                g.BeginFigure(hull[0], true);
                for (int i = 1; i < hull.Count; i++) g.LineTo(hull[i]);
                g.EndFigure(true);
            }
            _waiting.Clip = outline;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        {
            AudioLoadLog.AppendError("anteprima reale del 3D non letta " + _snapFile, ex);
        }
    }

    /// <summary>A picture of the live 3D: the first with every key at rest is kept (encoded away from the interface thread).</summary>
    private void OnPictured(global::Avalonia.Media.Imaging.WriteableBitmap picture)
    {
        if (_snapTaken || _snapFile is not { } file || _view.Shown < 2 || _held != null || _console is { Moving: true } || _down.Any(d => d.Any(x => x))) return;
        _snapTaken = true;
        int w = picture.PixelSize.Width, h = picture.PixelSize.Height;
        var pixels = new byte[w * h * 4];
        using (var frame = picture.Lock())
            for (int y = 0; y < h; y++)
                System.Runtime.InteropServices.Marshal.Copy(frame.Address + y * frame.RowBytes, pixels, y * w * 4, w * 4);
        _ = Task.Run(() =>
        {
            try
            {
                Directory.CreateDirectory(SnapFolder);
                using var bitmap = new SkiaSharp.SKBitmap(new SkiaSharp.SKImageInfo(w, h, SkiaSharp.SKColorType.Bgra8888, SkiaSharp.SKAlphaType.Premul));
                System.Runtime.InteropServices.Marshal.Copy(pixels, 0, bitmap.GetPixels(), pixels.Length);
                using var data = bitmap.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
                string temp = file + ".tmp";
                File.WriteAllBytes(temp, data.ToArray());
                File.Move(temp, file, overwrite: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                AudioLoadLog.AppendError("anteprima reale del 3D non salvata " + file, ex);
            }
        });
    }

    /// <summary>The outline that holds all the points with no dent (convex hull, Andrew's chain).</summary>
    private static List<Point> Hull(List<Point> points)
    {
        points.Sort((a, b) => a.X != b.X ? a.X.CompareTo(b.X) : a.Y.CompareTo(b.Y));
        static double Turn(Point o, Point a, Point b) => (a.X - o.X) * (b.Y - o.Y) - (a.Y - o.Y) * (b.X - o.X);
        var hull = new List<Point>();
        for (int pass = 0; pass < 2; pass++)
        {
            int start = hull.Count;
            foreach (var p in pass == 0 ? points : Enumerable.Reverse(points))
            {
                while (hull.Count >= start + 2 && Turn(hull[^2], hull[^1], p) <= 0) hull.RemoveAt(hull.Count - 1);
                hull.Add(p);
            }
            hull.RemoveAt(hull.Count - 1);
        }
        return hull;
    }

    /// <summary>The number the model gives a keyboard of <see cref="_manuals"/>.</summary>
    private int ModelIndex(int manual) => _pedalboard != null ? ConsoleModel3D.PedalIndex : manual;

    private ManualControl? ManualOf(int modelIndex) =>
        _pedalboard != null ? modelIndex == ConsoleModel3D.PedalIndex && _manuals.Count > 0 ? _manuals[0] : null
        : modelIndex >= 0 && modelIndex < _manuals.Count ? _manuals[modelIndex] : null;

    /// <summary>Keys follow what sounds; only keys that changed move (nothing allocated while playing).</summary>
    private void Follow()
    {
        if (_waiting.IsVisible && _view.Shown > 0) _waiting.IsVisible = false;
        if (!ReferenceEquals(_session.Organ, _builtFor)) Build();
        if (_console == null) return;
        for (int m = 0; m < _manuals.Count; m++)
        {
            var manual = _manuals[m];
            var down = _down[m];
            for (int k = 0; k < down.Length; k++)
            {
                bool now = manual.IsKeyDown(k + manual.FirstAccessibleLogicalKey - 1);
                if (now == down[k]) continue;
                down[k] = now;
                _console.Press(ModelIndex(m), manual.FirstAccessibleMidiNote + k, now);
            }
        }
        // the keys on their way go on; while some move this is called more often
        var tick = TimeSpan.FromMilliseconds(_console.Step() ? ConsoleModel3D.StepMs : 40);
        if (_timer.Interval != tick) _timer.Interval = tick;
    }

    private void Sound((int Manual, int Midi) key, bool on)
    {
        if (ManualOf(key.Manual) is not { } manual) return;
        // the model always shows the whole keyboard of its picture (61 keys, 32 pedals): keys the organ does not have are mute
        if (key.Midi < manual.FirstAccessibleMidiNote || key.Midi >= manual.FirstAccessibleMidiNote + manual.AccessibleKeyCount) return;
        _session.Do(_ => manual.SetMidiNoteState(key.Midi, on ? 100 : 0));
    }

    private void OnPressed(object? sender, PointerPressedEventArgs e)
    {
        var at = e.GetPosition(_view);
        if (_view.KeyAt(at) is not { } key) return;
        e.Handled = true;
        // a right click on a keyboard links it to a MIDI keyboard, as on the rest of the console
        if (e.GetCurrentPoint(_view).Properties.IsRightButtonPressed)
        {
            if (_session.Organ is { } organ && ManualOf(key.Manual) is { } manual)
                _ = MidiLearnBox.Ask(TopLevel.GetTopLevel(this) as Window, Ripieno.Player.Views.MidiLearning.ForManual(_session, organ.Manuals.IndexOf(manual)));
            return;
        }
        _held = key;
        Sound(key, true);
        e.Pointer.Capture(this);
    }

    /// <summary>The finger slides along the keyboard: the key left stops, the one reached sounds.</summary>
    private void OnMoved(object? sender, PointerEventArgs e)
    {
        if (_held is not { } held) return;
        if (_view.KeyAt(e.GetPosition(_view)) is not { } key || key.Manual != held.Manual || key.Midi == held.Midi) return;
        Sound(held, false);
        Sound(key, true);
        _held = key;
    }

    private void OnReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (_held == null) return;
        Let();
        if (ReferenceEquals(e.Pointer.Captured, this)) e.Pointer.Capture(null);
        e.Handled = true;
    }

    /// <summary>The key held is let go (the finger lifted, or taken away by another window: it must not stay down).</summary>
    private void Let()
    {
        if (_held is { } held) Sound(held, false);
        _held = null;
    }

    /// <summary>
    /// True when the keyboards of <paramref name="keys"/> are drawn live by the 3D in the themed console: the kits «in
    /// prospettiva», where Ripieno's own renderer is at hand.
    /// </summary>
    public static bool Wanted(KeyboardTheme keys) =>
        keys.Model == KeyModel.Perspective && Rust3D.Available;

    /// <summary>
    /// The themed console with its keyboards (and its pedalboard, when that too is of a kit in perspective) drawn live:
    /// the console keeps drawing everything else and says where the keyboards go; the 3D parts are laid there, over it.
    /// </summary>
    public static (Control View, Action Refresh) Over(OrganSession session, ThemedConsole console, KeyboardTheme keys, PedalboardTheme pedals, ConsoleTheme drawn)
    {
        var look = ConsoleLook3D.All.FirstOrDefault(l => l.Name == keys.PerspectiveLook) ?? ConsoleLook3D.All[0];
        // round the model the wood of the console's centre, as dark as the bed the console paints under its keyboards
        var ground = KeyboardPainter.Shade(Paint.ParseColor(drawn.CentreWood, Colors.Gray), BedShade);
        var manuals = new LiveKeys3D(session, look, keys.PerspectiveTilt, null, ground);
        var pedalboard = pedals.PerspectivePedals != null
            ? new LiveKeys3D(session, look, pedals.PerspectiveTilt, Pedalboard3DTheme.Named(pedals.PerspectivePedals), ground) : null;
        console.LiveManuals = true;
        console.LivePedals = pedalboard != null;
        var over = new Canvas();
        over.Children.Add(manuals);
        if (pedalboard != null) over.Children.Add(pedalboard);
        void Place()
        {
            manuals.LayIn(console.ManualsArea);
            pedalboard?.LayIn(console.PedalArea);
            console.Repaint();
        }
        // the console tells from inside its own drawing: the parts are moved just after it
        console.Arranged += () => Dispatcher.UIThread.Post(Place, DispatcherPriority.Render);
        Place();
        var view = new Panel();
        view.Children.Add(console);
        view.Children.Add(over);
        return (view, console.Refresh);
    }
}
