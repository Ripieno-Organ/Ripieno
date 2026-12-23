namespace Ripieno.Player.Controls;

/// <summary>
/// Where a picture that zooms inside its own frame stands (the scanned page beside the canto, 10 Nov 2026, user: «devo poter
/// ingrandire e ridurre anche il pdf o l'immagine originale rimanendo nella sua finestra»): zoom 1 = the whole page in the
/// frame; bigger, the page is dragged and never leaves a gap at an edge; smaller than the frame on one side, centred there.
/// Only numbers, in the frame's units: the view of each program places its picture at <see cref="Left"/>, <see cref="Top"/>,
/// <see cref="Width"/> x <see cref="Height"/> (the Avalonia twin of the WPF ZoomPicture's arithmetic).
/// </summary>
public sealed class ZoomFrame
{
    public const double MaxZoom = 6;
    private const double Step = 1.25;      // − / + buttons
    public const double WheelStep = 1.15;  // one notch of the wheel

    private double _frameW = 1, _frameH = 1, _pictureW, _pictureH;

    /// <summary>1 = the whole page in the frame, up to <see cref="MaxZoom"/>.</summary>
    public double Zoom { get; private set; } = 1;

    /// <summary>The picture's top-left corner in the frame (zero or negative when bigger than the frame).</summary>
    public double Left { get; private set; }
    public double Top { get; private set; }
    public double Width { get; private set; }
    public double Height { get; private set; }

    /// <summary>«100%», shown between − and +.</summary>
    public string Percent => $"{Math.Round(Zoom * 100)}%";

    /// <summary>A new picture (the next page of a scan): shown whole.</summary>
    public void SetPicture(double width, double height)
    {
        _pictureW = Math.Max(0, width);
        _pictureH = Math.Max(0, height);
        Zoom = 1;
        Place(0.5, 0.5);
    }

    /// <summary>The frame took another size: the point of the page at its centre stays at the centre.</summary>
    public void SetFrame(double width, double height)
    {
        var (cx, cy) = PictureAt(_frameW / 2, _frameH / 2);
        _frameW = Math.Max(1, width);
        _frameH = Math.Max(1, height);
        Place(cx, cy);
    }

    /// <summary>
    /// Zoom by <paramref name="factor"/> keeping the point of the page under (<paramref name="atX"/>, <paramref name="atY"/>)
    /// where it is (the fingers, the wheel, the centre for the buttons). False when already at the limit.
    /// </summary>
    public bool ZoomBy(double factor, double atX, double atY)
    {
        double old = Zoom;
        Zoom = Math.Clamp(Zoom * factor, 1, MaxZoom);
        if (Math.Abs(Zoom - old) < 1e-9) return false;
        var (u, v) = PictureAt(atX, atY);
        Size();
        Left = atX - u * Width;
        Top = atY - v * Height;
        Clamp();
        return true;
    }

    /// <summary>«+»: bigger around the centre of the frame.</summary>
    public bool ZoomIn() => ZoomBy(Step, _frameW / 2, _frameH / 2);

    /// <summary>«−»: smaller around the centre of the frame.</summary>
    public bool ZoomOut() => ZoomBy(1 / Step, _frameW / 2, _frameH / 2);

    /// <summary>«Adatta»: the whole page in the frame.</summary>
    public void Fit()
    {
        Zoom = 1;
        Place(0.5, 0.5);
    }

    /// <summary>Double tap: twice as big around the point touched, or back to the whole page when already zoomed.</summary>
    public void Toggle(double atX, double atY)
    {
        if (Zoom > 1.01) Fit();
        else ZoomBy(2, atX, atY);
    }

    /// <summary>The page dragged by (<paramref name="dx"/>, <paramref name="dy"/>), as far as it has more to show.</summary>
    public void Pan(double dx, double dy)
    {
        Left += dx;
        Top += dy;
        Clamp();
    }

    /// <summary>The picture placed so that the point (<paramref name="u"/>, <paramref name="v"/>) = (0..1, 0..1) of it is at the frame's centre.</summary>
    private void Place(double u, double v)
    {
        Size();
        Left = _frameW / 2 - u * Width;
        Top = _frameH / 2 - v * Height;
        Clamp();
    }

    /// <summary>Which point of the picture (0..1 on each side) is under the frame point (x, y).</summary>
    private (double U, double V) PictureAt(double x, double y) =>
        (Width > 0 ? (x - Left) / Width : 0.5, Height > 0 ? (y - Top) / Height : 0.5);

    private void Size()
    {
        double fit = _pictureW > 0 && _pictureH > 0 ? Math.Min(_frameW / _pictureW, _frameH / _pictureH) : 0;
        Width = _pictureW * fit * Zoom;
        Height = _pictureH * fit * Zoom;
    }

    /// <summary>Bigger than the frame: no gap at an edge; smaller: centred on that side.</summary>
    private void Clamp()
    {
        Left = Width <= _frameW ? (_frameW - Width) / 2 : Math.Clamp(Left, _frameW - Width, 0);
        Top = Height <= _frameH ? (_frameH - Height) / 2 : Math.Clamp(Top, _frameH - Height, 0);
    }
}
