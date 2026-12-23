using System.Diagnostics;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Ripieno.Player.Services;

namespace Ripieno.Avalonia.Controls;

/// <summary>
/// Films the organ being played (the WPF program's ViewFrameGrabber): on the UI thread, at the film's frame rate, what
/// <c>view()</c> shows is drawn into a BGRA frame of the film's size (letterboxed, aspect kept) and handed to the film.
/// No screen capture: Ripieno draws its own page, so the touch boxes and other windows on top never appear in the film.
/// </summary>
internal sealed class WindowFrameGrabber : IDisposable
{
    private readonly Func<Visual?> _view;
    private readonly IVideoFrames _video;
    private readonly DispatcherTimer _timer;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly RenderTargetBitmap _target;
    private readonly VisualBrush _brush = new() { Stretch = Stretch.Uniform };
    private readonly byte[] _pixels;

    public WindowFrameGrabber(Func<Visual?> view, IVideoFrames video, int width = RecordingSession.VideoWidth, int height = RecordingSession.VideoHeight)
    {
        _view = view;
        _video = video;
        _target = new RenderTargetBitmap(new PixelSize(width, height));
        _pixels = new byte[width * height * 4];
        _timer = new DispatcherTimer(TimeSpan.FromSeconds(1.0 / RecordingSession.VideoFps), DispatcherPriority.Render, (_, _) => Grab());
        _timer.Start();
        Grab();
    }

    /// <summary>Draws <paramref name="view"/> into <paramref name="target"/>, centred on black with its aspect kept.</summary>
    public static void Draw(Visual? view, RenderTargetBitmap target, VisualBrush brush)
    {
        double width = target.PixelSize.Width, height = target.PixelSize.Height;
        using var dc = target.CreateDrawingContext();
        dc.FillRectangle(Brushes.Black, new Rect(0, 0, width, height));
        if (view is not { Bounds: { Width: > 0, Height: > 0 } bounds }) return;
        double scale = Math.Min(width / bounds.Width, height / bounds.Height);
        double w = bounds.Width * scale, h = bounds.Height * scale;
        brush.Visual = view;
        dc.FillRectangle(brush, new Rect((width - w) / 2, (height - h) / 2, w, h));
    }

    private unsafe void Grab()
    {
        Draw(_view(), _target, _brush);
        fixed (byte* p = _pixels)
            _target.CopyPixels(new PixelRect(_target.PixelSize), (nint)p, _pixels.Length, _target.PixelSize.Width * 4);
        _video.PushFrame(_pixels, _clock.Elapsed);
    }

    public void Dispose()
    {
        _timer.Stop();
        _target.Dispose();
    }
}
