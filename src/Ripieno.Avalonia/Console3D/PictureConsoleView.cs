using System.Collections.Concurrent;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;

namespace Ripieno.Player.Controls.Organ3D;

/// <summary>
/// The 3D console as a still picture made off screen (6 Nov 2026; by Ripieno's own renderer since 1 Dec 2026, <see cref="Offscreen3D"/>): for the small pictures of the look
/// page. Nothing to play. 7 Nov 2026 (user: «lentissimo»): the picture is drawn once, when it is measured, at plain
/// resolution, and kept in memory and on disk under a key made of what it shows; with the key known the model is not even built.
/// </summary>
public sealed class PictureConsoleView : Border, IConsole3DView
{
    private const int Width3D = 960, Height3D = 540;

    /// <summary>The pictures made in this session, by key.</summary>
    private static readonly ConcurrentDictionary<string, Bitmap> Made = new();

    private readonly Image _image = new() { Stretch = Stretch.Uniform };
    private readonly TextBlock _making = new()
    {
        Text = global::Ripieno.L.T("Preparo l'anteprima 3D…"), Foreground = Brushes.Gray, FontSize = 14, IsVisible = false,
        HorizontalAlignment = global::Avalonia.Layout.HorizontalAlignment.Center, VerticalAlignment = global::Avalonia.Layout.VerticalAlignment.Center,
    };
    private Task? _drawing;

    /// <summary>Pictures being made in the background and made since the last idle moment (for a waiting box with a bar).</summary>
    private static int _started, _finished;
    private static readonly List<Task> Running = [];

    /// <summary>True while some picture is being made.</summary>
    public static bool Busy { get { lock (Running) return Running.Count > 0; } }

    /// <summary>Share of the pictures asked for that are made (0..1).</summary>
    public static double Fraction { get { lock (Running) return _started == 0 ? 1 : (double)_finished / _started; } }

    /// <summary>Ends when every picture asked for so far is made.</summary>
    public static Task AllMade() { lock (Running) return Task.WhenAll(Running.ToArray()); }
    private ConsoleModel3D? _console;
    private Func<ConsoleModel3D>? _build;
    private string? _key;
    private double _tilt = 45;
    private bool _dirty;

    public PictureConsoleView()
    {
        Background = new SolidColorBrush(global::Avalonia.Media.Color.FromRgb(0x0C, 0x0A, 0x08));
        Child = new Grid { Children = { _image, _making } };
    }

    public Control Element => this;

    public ConsoleModel3D? Console
    {
        get => _console;
        set
        {
            _console = value;
            _build = null;
            _key = null;
            Invalidate();
        }
    }

    /// <summary>
    /// The picture for <paramref name="key"/> (everything it depends on, the tilt aside): taken from memory or disk when
    /// made before, else <paramref name="build"/> makes the model and it is drawn.
    /// </summary>
    public void Show(string key, Func<ConsoleModel3D> build)
    {
        _console = null;
        _build = build;
        _key = key;
        Invalidate();
    }

    public double Zoom { get; set; }

    public double Tilt
    {
        get => _tilt;
        set
        {
            value = Math.Clamp(value, 0, 90);
            if (value == _tilt) return;
            _tilt = value;
            Invalidate();
        }
    }

    public (int Manual, int Midi)? KeyAt(global::Avalonia.Point point) => null;
    public int? KnobAt(global::Avalonia.Point point) => null;
    public double Yaw { get; set; }
    public Vector3D Pan { get; set; }
    public Point3D? PointAt(global::Avalonia.Point point) => null;

    private void Invalidate()
    {
        _dirty = true;
        InvalidateMeasure();
    }

    // drawn when measured: setting the model and then the tilt costs one picture, not two
    protected override global::Avalonia.Size MeasureOverride(global::Avalonia.Size constraint)
    {
        if (_dirty) Draw();
        return base.MeasureOverride(constraint);
    }

    /// <summary>
    /// The picture shown at once when made before; else the model is built and drawn in the background (26 Nov 2026, user:
    /// «sta diversi secondi e non si capisce»: it was drawn here, on the interface thread, and the window froze), with
    /// «Preparo l'anteprima 3D…» meanwhile. A picture asked for again while it is being made waits for that one.
    /// </summary>
    private void Draw()
    {
        _dirty = false;
        string? key = _key != null ? $"{AppInfo.Version}|{_key}|{_tilt:0.#}|{Width3D}x{Height3D}" : null;
        if (key != null && Remembered(key) is { } known) { _image.Source = known; _making.IsVisible = false; return; }
        var console = _console;
        var build = _build;
        double tilt = _tilt;
        if (console == null && build == null) { _image.Source = null; return; }
        _making.IsVisible = true;
        var drawing = Task.Run(() =>
        {
            var model = console ?? build!();
            var shot = Offscreen3D.Render(model, tilt, Width3D, Height3D, supersample: 1);
            if (key != null) PictureDiskCache.Save(FileOf(key), shot);
            return shot;
        });
        _drawing = drawing;
        lock (Running)
        {
            Running.Add(drawing);
            _started++;
        }
        drawing.ContinueWith(t => Dispatcher.UIThread.Post(() =>
        {
            lock (Running)
            {
                Running.Remove(t);
                _finished++;
                if (Running.Count == 0) _started = _finished = 0;
            }
            if (t.IsFaulted)
                // no 3D library or graphics card: the picture stays empty rather than stopping the look page
                Services.AudioLoadLog.AppendError("anteprima tastiere 3D", t.Exception!.InnerException ?? t.Exception);
            var picture = t.IsCompletedSuccessfully ? t.Result.ToBitmap() : null;
            if (picture != null && key != null) Made[key] = picture;
            // only if the view still wants this picture (another choice may have come in the meantime)
            if (!ReferenceEquals(_drawing, t)) return;
            _drawing = null;
            _making.IsVisible = false;
            _image.Source = picture;
        }), TaskScheduler.Default);
    }

    private static string FileOf(string key) => PictureDiskCache.FileOf("anteprime-3d", key);

    private static Bitmap? Remembered(string key)
    {
        if (Made.TryGetValue(key, out var known)) return known;
        return PictureDiskCache.Load(FileOf(key)) is { } image ? Made[key] = image : null;
    }
}
