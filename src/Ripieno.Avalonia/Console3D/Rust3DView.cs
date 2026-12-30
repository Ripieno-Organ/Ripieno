using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Platform;
using Ripieno.Player.Services;

namespace Ripieno.Player.Controls.Organ3D;

/// <summary>
/// The 3D console on the screen, drawn by Ripieno's own renderer (<see cref="Rust3D"/>, 27 Nov 2026) straight into a
/// window of its own inside the page: the picture never leaves the graphics card and is never read back. A thread of
/// its own draws, only when something moved (a key, a knob, the camera) and in step with the screen; the interface
/// never waits for it. The window lets the mouse and the fingers through to the page, which works out what is under
/// them on the model (<see cref="Picking3D"/>), as with the first 3D.
/// <para>Being a real window, nothing of the page can be drawn over it: what stood over the picture goes beside it.</para>
/// </summary>
public sealed class Rust3DView : Panel, IConsole3DView
{
    private sealed class Host : NativeControlHost
    {
        public Action<IPlatformHandle>? Created;
        public Action? Destroying;

        protected override IPlatformHandle CreateNativeControlCore(IPlatformHandle parent)
        {
            var handle = base.CreateNativeControlCore(parent);
            // Windows: neither this window nor the holder Avalonia wraps it in may take the mouse or a finger: a disabled
            // window hands them to the nearest enabled one above it, which must be the program's own window (27 Nov 2026:
            // with only the inner one disabled they stopped at the holder and the organ could not be turned)
            if (OperatingSystem.IsWindows())
                for (nint window = handle.Handle; window != 0 && window != GetAncestor(window, Root); window = GetParent(window))
                    EnableWindow(window, false);
            Created?.Invoke(handle);
            return handle;
        }

        protected override void DestroyNativeControlCore(IPlatformHandle control)
        {
            Destroying?.Invoke();
            base.DestroyNativeControlCore(control);
        }
    }

    [DllImport("user32.dll")] private static extern bool EnableWindow(nint window, bool enable);
    [DllImport("user32.dll")] private static extern bool IsWindowEnabled(nint window);
    [DllImport("user32.dll")] private static extern nint GetParent(nint window);
    [DllImport("user32.dll")] private static extern nint GetAncestor(nint window, uint which);
    private const uint Root = 2;

    /// <summary>
    /// True when the mouse and the fingers fall through to the page (Windows: every window from the 3D's own up to the
    /// program's is disabled; elsewhere not checked). For the checks of <c>--temi</c>.
    /// </summary>
    public bool LetsPointerThrough
    {
        get
        {
            nint window;
            lock (_camera) window = _window?.Window ?? 0;
            if (!OperatingSystem.IsWindows() || window == 0) return true;
            for (; window != 0 && window != GetAncestor(window, Root); window = GetParent(window))
                if (IsWindowEnabled(window)) return false;
            return true;
        }
    }
    [DllImport("libX11.so.6")] private static extern nint XOpenDisplay(nint name);

    private readonly Host _host = new();
    private readonly AutoResetEvent _wake = new(false);
    private CancellationTokenSource? _running;

    // set by the interface, read by the drawing thread
    private volatile ConsoleModel3D? _console;
    private volatile bool _consoleStale = true, _dirty = true;
    private double _tilt = 35, _zoom, _yaw;
    private Vector3D _pan;
    private readonly object _camera = new();
    private volatile int _width, _height;
    private (Rust3D.WindowKind Kind, nint Window, nint Display)? _window;
    private volatile bool _windowStale;

    /// <summary>Why the renderer could not draw here (no usable graphics card); null while it works.</summary>
    public static string? Failed { get; private set; }

    /// <summary>The graphics card in use, once the renderer has started.</summary>
    public static string? Card { get; private set; }

    public Rust3DView()
    {
        // a ground of its own: the page finds the view under the finger even where the window is not yet shown
        Background = new SolidColorBrush(Color.FromRgb(0x0C, 0x0A, 0x08));
        if (AsPicture) Children.Add(_layer = new PictureLayer(this) { IsHitTestVisible = false });
        else Children.Add(_host);
        _host.Created = handle =>
        {
            Rust3D.WindowKind? kind = handle.HandleDescriptor switch
            {
                "HWND" => Rust3D.WindowKind.Windows,
                "XID" => Rust3D.WindowKind.X11,
                "NSView" => Rust3D.WindowKind.MacOS,
                _ => null,
            };
            if (kind == null) { Failed = "3D: finestra di tipo sconosciuto (" + handle.HandleDescriptor + ")"; return; }

            nint display = kind == Rust3D.WindowKind.X11 ? XOpenDisplay(0) : 0;
            lock (_camera) _window = (kind.Value, handle.Handle, display);
            ApplyShape();
            _windowStale = true;
            Redraw();
        };
        _host.Destroying = () =>
        {
            // the drawing thread is told and waited for: the surface must go before its window
            lock (_camera) _window = null;
            _windowStale = true;
            _detached.Reset();
            _wake.Set();
            if (_running != null) _detached.Wait(500);
        };
        AttachedToVisualTree += (_, _) =>
        {
            var running = _running = new CancellationTokenSource();
            Measure3D();
            Task.Factory.StartNew(() => DrawLoop(running.Token), running.Token, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        };
        DetachedFromVisualTree += (_, _) =>
        {
            _running?.Cancel();
            _running = null;
            _wake.Set();
        };
        SizeChanged += (_, _) => Measure3D();
    }

    private readonly ManualResetEventSlim _detached = new(true);

    /// <summary>
    /// True (the default since 28 Nov 2026): the 3D is drawn off screen, read back and shown as a picture of the page, so
    /// boxes, frames and blurs of Avalonia stand over it like over anything else (user: «il 3d dovrebbe essere sempre in
    /// secondo piano»). Reading back costs 0.5-1.4 ms a picture on the GT 710 at the keyboards' sizes. RIPIENO_3D_FINESTRA=1
    /// = the window of its own as before (the picture never leaves the card, but it always stays in front).
    /// </summary>
    public static bool AsPicture { get; } = Environment.GetEnvironmentVariable("RIPIENO_3D_FINESTRA") != "1";

    // the picture mode: the drawing thread fills _back, the interface copies it into _picture and draws that
    private byte[] _back = [];
    private (int Width, int Height) _backSize;
    private global::Avalonia.Media.Imaging.WriteableBitmap? _picture;
    private volatile bool _handing;
    private volatile bool _backReduced;

    /// <summary>A whole picture slower than this makes the view turn in jerks: while it turns, fewer points are drawn.</summary>
    private const double SlowMs = 20;

    /// <summary>
    /// How much of each side is drawn while the camera moves, after a picture of <paramref name="part"/> took
    /// <paramref name="ms"/> (27 Dec 2026: an Intel UHD 620 on a screen at 200 % turned the organ at 7 pictures a second).
    /// Down by fixed steps until the card keeps up, never up again before the camera rests: the size does not change at
    /// every picture. The whole picture comes back at rest; keys and knobs alone are always drawn whole.
    /// </summary>
    internal static double MovingPart(double part, double ms)
    {
        if (ms <= SlowMs) return part;
        double wanted = part * Math.Sqrt(Own3DTrial.SmoothMs / ms);
        foreach (double step in new[] { 0.8, 0.65, 0.5 })
            if (step < part && step <= wanted) return step;
        return 0.4;
    }

    /// <summary>The picture just drawn into the bitmap the page shows (interface thread).</summary>
    private void TakePicture()
    {
        try
        {
            var (w, h) = _backSize;
            // (a picture and its size that do not go together: a drawing thread that was ending, nothing to show)
            if (w < 2 || h < 2 || _back.Length < w * h * 4) return;
            if (_picture == null || _picture.PixelSize.Width != w || _picture.PixelSize.Height != h)
            {
                _picture?.Dispose();
                _picture = new global::Avalonia.Media.Imaging.WriteableBitmap(new PixelSize(w, h), new global::Avalonia.Vector(96, 96),
                    global::Avalonia.Platform.PixelFormat.Bgra8888, global::Avalonia.Platform.AlphaFormat.Premul);
            }
            using (var frame = _picture.Lock())
                for (int y = 0; y < h; y++)
                    Marshal.Copy(_back, y * w * 4, frame.Address + y * frame.RowBytes, w * 4);
            _layer?.InvalidateVisual();
            if (!_backReduced) Pictured?.Invoke(_picture);
        }
        finally { _handing = false; }
    }

    /// <summary>A picture just shown in the picture mode (interface thread): who keeps a copy of the real 3D listens here.</summary>
    public event Action<global::Avalonia.Media.Imaging.WriteableBitmap>? Pictured;

    /// <summary>What shows the picture in the picture mode (a panel cannot draw itself).</summary>
    private sealed class PictureLayer(Rust3DView owner) : Control
    {
        public override void Render(DrawingContext context) => owner.DrawPicture(context);
    }

    private PictureLayer? _layer;

    private void DrawPicture(DrawingContext context)
    {
        if (_picture is not { } picture) return;
        // A picture of the size before (the view just grew or shrank): never stretched, as high as the view and in the
        // middle, as the camera frames the organ, until the next one is drawn (25 Dec 2026, user: «viene schiacciato»)
        double wide = Bounds.Height * picture.PixelSize.Width / picture.PixelSize.Height;
        var area = Math.Abs(wide - Bounds.Width) <= 2 ? new Rect(Bounds.Size) : new Rect((Bounds.Width - wide) / 2, 0, wide, Bounds.Height);
        if (_shape is { Count: >= 3 } shape)
        {
            var outline = new StreamGeometry();
            using (var g = outline.Open())
            {
                g.BeginFigure(shape[0], true);
                for (int i = 1; i < shape.Count; i++) g.LineTo(shape[i]);
                g.EndFigure(true);
            }
            using (context.PushGeometryClip(outline))
                context.DrawImage(picture, area);
        }
        else
            using (context.PushClip(new Rect(Bounds.Size)))
                context.DrawImage(picture, area);
    }

    public Control Element => this;

    public ConsoleModel3D? Console
    {
        get => _console;
        set
        {
            if (_console != null) _console.Moved -= OnMoved;
            _console = value;
            if (value != null) value.Moved += OnMoved;
            _consoleStale = true;
            Redraw();
        }
    }

    private void OnMoved(Model3DGroup _) => Redraw();

    private volatile Action<Own3DTrial>? _trial;
    private volatile string? _trialKnown;

    /// <summary>
    /// Asks for the graphics card to be measured with the organ on screen (once the renderer has started and the organ
    /// is there), unless it is the card <paramref name="known"/> was measured on. <paramref name="done"/> gets the
    /// answer on the drawing thread. Meanwhile the organ shows, drawn light.
    /// </summary>
    public void TryCard(string? known, Action<Own3DTrial> done)
    {
        _trialKnown = known;
        _trial = done;
        Redraw();
    }

    /// <summary>The card measured: the whole organ at the view's size drawn off screen, waiting for the card at each picture.</summary>
    private Own3DTrial Measure(Rust3D rust, ConsoleModel3D console, (int Width, int Height) size)
    {
        const double zoom = 0.4, tilt = 20;
        const int pictures = 12;
        var pose = Camera3D.For(console, zoom, tilt, size.Width / (double)size.Height);
        rust.ShowNear(zoom);
        double Time(Quality3D quality)
        {
            rust.SetQuality(quality);
            return rust.Time(pose, size.Width, size.Height, pictures, read: false);
        }
        var trial = new Own3DTrial { Card = rust.Card, When = DateTime.Now };
        trial.FullMs = Time(Quality3D.Full);
        trial.NoContactMs = Time(new Quality3D { ContactShadows = false });
        trial.LightMs = Time(Quality3D.Light);
        return trial;
    }

    private volatile uint _ground = 0x0C0A08;
    private volatile bool _groundStale;

    /// <summary>What shows behind the model where it does not fill the view (the dark of the church until told).</summary>
    public Color Ground
    {
        set
        {
            _ground = (uint)(value.R << 16 | value.G << 8 | value.B);
            _groundStale = true;
            Background = new SolidColorBrush(value);
            Redraw();
        }
    }

    private volatile Quality3D? _quality;
    private volatile bool _qualityStale;

    /// <summary>What is drawn (shadows, contact shading, reflections, wood relief), for a card that cannot keep up; everything until told.</summary>
    public Quality3D Quality
    {
        set
        {
            _quality = value.Copy();
            _qualityStale = true;
            Redraw();
        }
    }

    public double Tilt { get => _tilt; set { lock (_camera) _tilt = Math.Clamp(value, -10, 90); Redraw(); } }

    public double Zoom { get => _zoom; set { lock (_camera) _zoom = Math.Clamp(value, Camera3D.MinZoom, 1); Redraw(); } }

    public double Yaw { get => _yaw; set { lock (_camera) _yaw = Math.IEEERemainder(value, 360); Redraw(); } }

    public Vector3D Pan { get => _pan; set { lock (_camera) _pan = value; Redraw(); } }

    private void Redraw()
    {
        _dirty = true;
        _wake.Set();
    }

    /// <summary>The window's size in pixels, from the view's size on screen (worked out here: the drawing thread may not read the layout).</summary>
    private void Measure3D()
    {
        if (Bounds.Width < 2 || Bounds.Height < 2) return;
        double scale = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;
        _width = Math.Max(2, (int)Math.Round(Bounds.Width * scale));
        _height = Math.Max(2, (int)Math.Round(Bounds.Height * scale));
        Redraw();
    }

    private (GeometryModel3D Part, Point3D Point)? Hit(global::Avalonia.Point point)
    {
        if (_console is not { } console || Bounds.Width <= 0 || Bounds.Height <= 0) return null;
        if (_crop is not { } c)
            return Picking3D.Hit(console, Camera3D.For(console, _zoom, _tilt, Bounds.Width / Bounds.Height, _yaw, _pan), Bounds.Width, Bounds.Height, point, _zoom);
        // the view shows a part of a larger picture: the point is looked for in that whole picture
        double wholeWidth = Bounds.Width * 2 / (c.X1 - c.X0), wholeHeight = Bounds.Height * 2 / (c.Y1 - c.Y0);
        var inWhole = new global::Avalonia.Point((c.X0 + 1) / 2 * wholeWidth + point.X, (1 - c.Y1) / 2 * wholeHeight + point.Y);
        return Picking3D.Hit(console, Camera3D.For(console, _zoom, _tilt, c.Aspect, _yaw, _pan), wholeWidth, wholeHeight, inWhole, _zoom);
    }

    private Crop3D? _crop;

    /// <summary>The view shows only this part of the picture the camera would draw, filling itself with it (null = the whole picture).</summary>
    public Crop3D? Crop
    {
        get => _crop;
        set
        {
            lock (_camera) _crop = value;
            Redraw();
        }
    }

    [DllImport("gdi32.dll")] private static extern nint CreatePolygonRgn(int[] points, int count, int mode);
    [DllImport("user32.dll")] private static extern int SetWindowRgn(nint window, nint region, bool redraw);

    private IReadOnlyList<global::Avalonia.Point>? _shape;

    /// <summary>
    /// The outline of what the view shows, in its own units (null = the whole rectangle): outside it the 3D's window is
    /// cut away and the page under it shows, so a model laid on a painted console has no box round it (27 Nov 2026,
    /// user: «non si deve notare che sono appiccicate dal 3d»). Windows only for now.
    /// </summary>
    public IReadOnlyList<global::Avalonia.Point>? Shape
    {
        set
        {
            _shape = value;
            // where the window is cut away the page must show, not this view's own ground (still there for the finger)
            if (value != null) Background = Brushes.Transparent;
            ApplyShape();
            _layer?.InvalidateVisual();
        }
    }

    private void ApplyShape()
    {
        if (!OperatingSystem.IsWindows()) return;
        nint window;
        lock (_camera) window = _window?.Window ?? 0;
        if (window == 0) return;
        double scale = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;
        // the window itself and the holder Avalonia wraps it in: both cut the same way (each owns its region)
        for (; window != 0 && window != GetAncestor(window, Root); window = GetParent(window))
        {
            nint region = 0;
            if (_shape is { Count: >= 3 } shape)
            {
                var points = new int[shape.Count * 2];
                for (int i = 0; i < shape.Count; i++)
                {
                    points[i * 2] = (int)Math.Round(shape[i].X * scale);
                    points[i * 2 + 1] = (int)Math.Round(shape[i].Y * scale);
                }
                region = CreatePolygonRgn(points, shape.Count, 2);
            }
            SetWindowRgn(window, region, true);
        }
    }

    public (int Manual, int Midi)? KeyAt(global::Avalonia.Point point) => Hit(point) is { } hit ? _console!.KeyOf(hit.Part) : null;

    public int? KnobAt(global::Avalonia.Point point) => Hit(point) is { } hit ? _console!.KnobOf(hit.Part) : null;

    public Point3D? PointAt(global::Avalonia.Point point) => Hit(point)?.Point;

    /// <summary>How many pictures were shown since the view started (for the checks).</summary>
    public int Shown => _shown;

    private volatile int _shown;

    /// <summary>What the drawing thread last did, for the checks.</summary>
    public string DebugState => $"voluto {_width}x{_height}, disegnato {_drawn.Width}x{_drawn.Height} in {_drawMs:0.0} ms, rifiuti {_refused}";

    private double _drawMs;   // the last picture, read back included

    private (int Width, int Height) _drawn;
    private int _restarts;
    private volatile int _refused;

    /// <summary>
    /// The drawing thread: starts the renderer (the interface does not wait for it), then sleeps until something moved and
    /// shows one picture of the organ as it stands now. Showing waits for the screen, so it never draws faster than it.
    /// </summary>
    private static bool _failureTold;

    /// <summary>
    /// The 3D that does not start is said to the user, once a run, with the card's own reason (28 Dec 2026: on a PC without
    /// Vulkan the place of the organ stayed black and nothing said why).
    /// </summary>
    private void TellFailed(string why)
    {
        if (_failureTold) return;
        _failureTold = true;
        global::Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            if (TopLevel.GetTopLevel(this) is Window owner)
                _ = Ripieno.Avalonia.Pages.TouchChoice.Tell(owner, L.T("Organo 3D"),
                    L.F("L'organo in 3D non si può disegnare su questo computer: la scheda grafica o il suo driver non lo permettono. Scegli un altro aspetto della console in «Aspetto»; il suono non cambia.\n\nDettaglio: {0}", why));
        });
    }

    private void DrawLoop(CancellationToken stop)
    {
        Rust3D? rust = null;
        ConsoleModel3D? loaded = null;
        bool attached = false;
        (int Width, int Height) size = default;
        (double, double, double, Vector3D, Crop3D?)? shownFrom = null;   // the camera of the last picture
        double part = 1;          // of each side, while the camera moves (MovingPart)
        bool reduced = false;     // the last picture had fewer points: a whole one follows when the camera rests
        try
        {
            rust = Rust3D.Start(out string error);
            if (rust == null)
            {
                Failed = error;
                AudioLoadLog.AppendNote("organo 3D", "il motore 3D non parte: " + error);
                TellFailed(error);
                return;
            }
            Card = rust.Card;
            AudioLoadLog.AppendNote("organo 3D", "motore 3D di Ripieno su " + rust.Card);
            while (!stop.IsCancellationRequested)
            {
                if (!reduced) _wake.WaitOne();
                else if (!_wake.WaitOne(120)) _dirty = true;
                if (stop.IsCancellationRequested) break;
                if (_windowStale)
                {
                    _windowStale = false;
                    (Rust3D.WindowKind Kind, nint Window, nint Display)? window;
                    lock (_camera) window = _window;
                    if (attached) rust.Detach();
                    attached = false;
                    _detached.Set();
                    if (window is { } w && _width >= 2)
                    {
                        rust.Attach(w.Kind, w.Window, w.Display, _width, _height);
                        size = (_width, _height);
                        attached = true;
                        _dirty = true;
                    }
                    // the window is there but the view has no size yet (a part laid out later): tried again at the next wake
                    else if (window != null) _windowStale = true;
                }
                var console = _console;
                bool ready = AsPicture ? _width >= 2 && _height >= 2 : attached;
                if (!ready || !_dirty || console == null) continue;
                _dirty = false;
                if (_consoleStale || !ReferenceEquals(loaded, console))
                {
                    _consoleStale = false;
                    rust.Load(console);
                    loaded = console;
                }
                if (size != (_width, _height))
                {
                    size = (_width, _height);
                    if (!AsPicture) rust.Resize(size.Width, size.Height);
                }
                double zoom, tilt, yaw;
                Vector3D pan;
                Crop3D? crop;
                lock (_camera) (zoom, tilt, yaw, pan, crop) = (_zoom, _tilt, _yaw, _pan, _crop);
                if (_trial is { } done)
                {
                    _trial = null;
                    if (rust.Card != _trialKnown)
                    {
                        // the organ first, drawn light, so that the page is not empty while the card is measured
                        double z0, t0, y0;
                        Vector3D p0;
                        lock (_camera) (z0, t0, y0, p0) = (_zoom, _tilt, _yaw, _pan);
                        rust.SetQuality(Quality3D.Light);
                        rust.ShowNear(z0);
                        if (!AsPicture && rust.Present(Camera3D.For(console, z0, t0, size.Width / (double)size.Height, y0, p0), size.Width, size.Height)) _shown++;
                        var trial = Measure(rust, console, size);
                        rust.SetQuality(_quality ?? Quality3D.Full);
                        done(trial);
                    }
                }
                if (_groundStale)
                {
                    _groundStale = false;
                    uint ground = _ground;
                    rust.SetGround((byte)(ground >> 16), (byte)(ground >> 8), (byte)ground);
                }
                if (_qualityStale && _quality is { } quality)
                {
                    _qualityStale = false;
                    rust.SetQuality(quality);
                }
                rust.ShowNear(zoom);
                _drawn = size;
                if (AsPicture)
                {
                    // one picture at a time: the next is drawn once the page has taken this one (the page's own pace)
                    while (_handing && !stop.IsCancellationRequested) Thread.Sleep(2);
                    // (the view left the page: the picture may be the next drawing thread's by now)
                    if (stop.IsCancellationRequested) break;
                    if (_back.Length < size.Width * size.Height * 4) _back = new byte[size.Width * size.Height * 4];
                    var pose = Camera3D.For(console, zoom, tilt, crop?.Aspect ?? size.Width / (double)size.Height, yaw, pan);
                    var from = (zoom, tilt, yaw, pan, crop);
                    bool first = shownFrom == null;   // it makes the card's pictures ready too: its time says nothing
                    bool moving = shownFrom != null && !shownFrom.Equals(from);
                    shownFrom = from;
                    var points = moving && part < 1 ? (Width: Math.Max(2, (int)Math.Round(size.Width * part)), Height: Math.Max(2, (int)Math.Round(size.Height * part))) : size;
                    reduced = points != size;
                    long began = System.Diagnostics.Stopwatch.GetTimestamp();
                    rust.RenderInto(pose, points.Width, points.Height, crop, _back);
                    _drawMs = System.Diagnostics.Stopwatch.GetElapsedTime(began).TotalMilliseconds;
                    if (!first) part = MovingPart(reduced ? part : 1, _drawMs);
                    _drawn = _backSize = points;
                    _backReduced = reduced;
                    _handing = true;
                    global::Avalonia.Threading.Dispatcher.UIThread.Post(TakePicture, global::Avalonia.Threading.DispatcherPriority.Render);
                    _shown++;
                }
                else if (rust.Present(Camera3D.For(console, zoom, tilt, crop?.Aspect ?? size.Width / (double)size.Height, yaw, pan), size.Width, size.Height, crop)) _shown++;
                else
                {
                    // covered or just resized: asked again shortly, without spinning
                    _refused++;
                    Thread.Sleep(30);
                    Redraw();
                }
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Failed = ex.Message;
            AudioLoadLog.AppendError("organo 3D: il motore 3D si è fermato", ex);
            // The graphics card may be back in a moment (driver started again, screen changed): tried again a few times,
            // with a new engine, instead of a still picture until the page is closed (7 Dec 2026)
            if (!stop.IsCancellationRequested && _restarts >= 3) TellFailed(ex.Message);
            if (!stop.IsCancellationRequested && _restarts++ < 3)
                Task.Delay(3000, stop).ContinueWith(_ =>
                {
                    _dirty = true;
                    _windowStale = true;
                    Task.Factory.StartNew(() => DrawLoop(stop), stop, TaskCreationOptions.LongRunning, TaskScheduler.Default);
                    _wake.Set();
                }, stop, TaskContinuationOptions.OnlyOnRanToCompletion, TaskScheduler.Default);
        }
        finally
        {
            try { if (attached) rust?.Detach(); }
            catch (ObjectDisposedException) { }
            _detached.Set();
            rust?.Dispose();
        }
    }
}
