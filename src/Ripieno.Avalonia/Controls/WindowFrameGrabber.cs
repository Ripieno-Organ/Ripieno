using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Rendering.Composition;
using Ripieno.Player.Services;

namespace Ripieno.Avalonia.Controls;

/// <summary>
/// Films the organ being played (the WPF program's ViewFrameGrabber): at the film's frame rate, what <c>view()</c> shows
/// becomes a BGRA frame of the film's size (letterboxed, aspect kept) and is handed to the film.
/// No screen capture: Ripieno draws its own page, so the touch boxes and other windows on top never appear in the film.
/// The page is drawn by the window's own compositor, on its render thread (25 Dec 2026: drawn again on the UI thread, a
/// console took 65 ms a frame and the film showed 8 pictures a second while the live window was smooth); the UI thread
/// only fits the finished picture into the frame and copies it.
/// </summary>
internal sealed class WindowFrameGrabber : IFilmPictures
{
    private readonly Func<Visual?> _view;
    private readonly IVideoFrames _video;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly RenderTargetBitmap _target;
    private readonly VisualBrush _brush = new() { Stretch = Stretch.Uniform };
    private readonly byte[] _pixels;
    private readonly Action<DrawingContext>? _over;
    private bool _stopped;

    public WindowFrameGrabber(Func<Visual?> view, IVideoFrames video, int width = RecordingSession.VideoWidth, int height = RecordingSession.VideoHeight,
        Action<DrawingContext>? over = null)
    {
        _view = view;
        _over = over;
        _video = video;
        _target = new RenderTargetBitmap(new PixelSize(width, height));
        _pixels = new byte[width * height * 4];
        _ = Run();
    }

    /// <summary>Frames really handed to the film, and those a second since the start: what the film truly shows.</summary>
    public int Frames { get; private set; }
    public double FramesPerSecond => Frames / Math.Max(0.001, _clock.Elapsed.TotalSeconds);

    public double LongestWait { get; private set; }

    /// <summary>Draws <paramref name="view"/> into <paramref name="target"/>, centred on black with its aspect kept; <paramref name="over"/> draws on the finished frame (the pointer of a guided film).</summary>
    public static void Draw(Visual? view, RenderTargetBitmap target, VisualBrush brush, Action<DrawingContext>? over = null)
    {
        using var dc = target.CreateDrawingContext();
        if (view is not { Bounds: { Width: > 0, Height: > 0 } bounds }) { Fit(dc, target, default); return; }
        brush.Visual = view;
        dc.FillRectangle(brush, Fit(dc, target, bounds.Size));
        over?.Invoke(dc);
    }

    /// <summary>The frame made black, and where a picture of <paramref name="size"/> goes in it: centred, its aspect kept.</summary>
    private static Rect Fit(DrawingContext dc, RenderTargetBitmap target, Size size)
    {
        double width = target.PixelSize.Width, height = target.PixelSize.Height;
        dc.FillRectangle(Brushes.Black, new Rect(0, 0, width, height));
        if (size.Width <= 0 || size.Height <= 0) return default;
        double scale = Math.Min(width / size.Width, height / size.Height);
        double w = size.Width * scale, h = size.Height * scale;
        return new Rect((width - w) / 2, (height - h) / 2, w, h);
    }

    /// <summary>One frame for each slot of the film's rate, asked when the window has just drawn; never more than <see cref="MostFlying"/> on their way.</summary>
    private async Task Run()
    {
        long last = -1;
        while (!_stopped)
        {
            var view = _view();
            if (view != null && TopLevel.GetTopLevel(view) is { } top)
            {
                var drawn = new TaskCompletionSource();
                top.RequestAnimationFrame(_ => drawn.TrySetResult());
                await Task.WhenAny(drawn.Task, Task.Delay(100));   // a window that draws nothing still gives its frames
            }
            else await Task.Delay(30);
            var at = _clock.Elapsed;
            long slot = at.Ticks * RecordingSession.VideoFps / TimeSpan.TicksPerSecond;
            if (_stopped || slot == last) continue;
            last = slot;
            if (_flying < MostFlying) _ = Fly(view, at);
        }
    }

    /// <summary>
    /// Pictures asked and not yet come back. The compositor hands one over for each of its commits, two or three of its
    /// own frames after it was asked (25 Dec 2026, read in Avalonia's Compositor): waited for one at a time they were half
    /// as many, so the next is asked while one is on its way. More than two would only come back as the same picture.
    /// </summary>
    private int _flying;
    private const int MostFlying = 2;
    private TimeSpan _pushed = TimeSpan.MinValue;

    private async Task Fly(Visual? view, TimeSpan at)
    {
        _flying++;
        try { await Grab(view, at); }
        catch (Exception ex) when (ex is InvalidOperationException or OperationCanceledException or NotSupportedException)
        {
            // the page left the window while its picture was being made: the film keeps the frame before
        }
        finally { _flying--; }
    }

    private async Task Grab(Visual? view, TimeSpan at)
    {
        if (view != null && ElementComposition.GetElementVisual(view) is { } composed)
        {
            using var picture = await composed.Compositor.CreateCompositionVisualSnapshot(composed, 1);
            if (_stopped || at <= _pushed) return;   // never back in time
            using var dc = _target.CreateDrawingContext();
            dc.DrawImage(picture, Fit(dc, _target, picture.Size));
            _over?.Invoke(dc);
        }
        else Draw(view, _target, _brush, _over);
        Push(at);
    }

    private unsafe void Push(TimeSpan at)
    {
        fixed (byte* p = _pixels)
            _target.CopyPixels(new PixelRect(_target.PixelSize), (nint)p, _pixels.Length, _target.PixelSize.Width * 4);
        if (Blank(_pixels)) return;
        _video.PushFrame(_pixels, at);
        if (Frames++ > 0) LongestWait = Math.Max(LongestWait, (at - _pushed).TotalSeconds);
        _pushed = at;
    }

    /// <summary>
    /// A page just put in place of another comes out black until the window has drawn it, two to four tenths of a second
    /// (23 Dec 2026, seen in the video 07): the film keeps the page before. No page of Ripieno is pure black; three
    /// points of the grid may be the pointer.
    /// </summary>
    internal static bool Blank(ReadOnlySpan<byte> bgra)
    {
        const int points = 199;   // odd steps: the points do not fall in a column
        int lit = 0;
        for (int i = 0; i < points; i++)
        {
            int at = (int)((long)i * (bgra.Length / 4) / points) * 4;
            if ((bgra[at] | bgra[at + 1] | bgra[at + 2]) != 0 && ++lit > 3) return false;
        }
        return true;
    }

    public void Dispose()
    {
        _stopped = true;
        _clock.Stop();
        _target.Dispose();
    }
}
