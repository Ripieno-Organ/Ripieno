using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Ripieno.Player;
using Ripieno.Player.Controls;

namespace Ripieno.Avalonia.Controls;

/// <summary>
/// A picture (the scanned page beside the canto) that zooms in and out inside its own frame, the Avalonia twin of the WPF
/// ZoomPicture (10 Nov 2026, user: «devo poter ingrandire e ridurre anche il pdf o l'immagine originale rimanendo nella
/// sua finestra»): − / % / + / «Adatta» on a dark bar at the top right, the wheel, two fingers, a double tap; dragged with
/// one finger or the mouse when bigger than the frame. Where the page stands is <see cref="ZoomFrame"/>, shared.
/// </summary>
internal sealed class ZoomPicture : Grid
{
    private readonly ZoomFrame _frame = new();
    private readonly Image _image = new() { Stretch = Stretch.Fill };
    private readonly Canvas _canvas = new() { Background = Brushes.White, ClipToBounds = true };
    private readonly TextBlock _percent = new() { Width = 56, TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center, FontSize = 15, Foreground = Brushes.Black };
    private IPointer? _dragPointer;
    private Point _dragLast;
    private double _pinchScale = 1;

    public ZoomPicture()
    {
        _canvas.Children.Add(_image);
        Children.Add(_canvas);
        DragScroll.SetIsEnabled(this, false);   // the page has its own drag
        RenderOptions.SetBitmapInterpolationMode(_image, BitmapInterpolationMode.HighQuality);

        var bar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
        bar.Children.Add(Small("−", L.T("Riduci la pagina"), () => _frame.ZoomOut()));
        bar.Children.Add(new Border { Background = new SolidColorBrush(Color.FromArgb(220, 255, 255, 255)), CornerRadius = new CornerRadius(6), Child = _percent });
        bar.Children.Add(Small("+", L.T("Ingrandisci la pagina"), () => _frame.ZoomIn()));
        var fit = Look.Button(L.T("Adatta"), clicked: () => { _frame.Fit(); Apply(); });
        fit.MinWidth = 0;
        ToolTip.SetTip(fit, L.T("Tutta la pagina nel riquadro"));
        bar.Children.Add(fit);
        // 14 Nov 2026, user: light button text on the white page could not be seen; the bar gets the dark ground
        Children.Add(new Border
        {
            Background = Look.Ground, CornerRadius = new CornerRadius(8), Padding = new Thickness(4), Margin = new Thickness(6),
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Child = bar,
        });

        _canvas.PropertyChanged += (_, e) =>
        {
            if (e.Property != BoundsProperty) return;
            _frame.SetFrame(_canvas.Bounds.Width, _canvas.Bounds.Height);
            Apply();
        };
        _canvas.PointerWheelChanged += (_, e) =>
        {
            e.Handled = true;
            var at = e.GetPosition(_canvas);
            if (_frame.ZoomBy(e.Delta.Y > 0 ? ZoomFrame.WheelStep : 1 / ZoomFrame.WheelStep, at.X, at.Y)) Apply();
        };
        _canvas.DoubleTapped += (_, e) =>
        {
            e.Handled = true;
            var at = e.GetPosition(_canvas);
            _frame.Toggle(at.X, at.Y);
            Apply();
        };
        _canvas.PointerPressed += OnPressed;
        _canvas.PointerMoved += OnMoved;
        _canvas.PointerReleased += (_, e) => { if (e.Pointer == _dragPointer) _dragPointer = null; };
        _canvas.PointerCaptureLost += (_, e) => { if (e.Pointer == _dragPointer) _dragPointer = null; };
        // Two fingers: Avalonia's pinch gives the scale since the fingers came down, applied here step by step
        _canvas.GestureRecognizers.Add(new PinchGestureRecognizer());
        _canvas.AddHandler(InputElement.PinchEvent, (_, e) =>
        {
            e.Handled = true;
            _dragPointer = null;
            double step = e.Scale / _pinchScale;
            _pinchScale = e.Scale;
            if (_frame.ZoomBy(step, e.ScaleOrigin.X, e.ScaleOrigin.Y)) Apply();
        });
        _canvas.AddHandler(InputElement.PinchEndedEvent, (_, _) => _pinchScale = 1);
        Apply();
    }

    /// <summary>The picture shown (the page of the scan the bar is printed on): whole, as a new page always is.</summary>
    public Bitmap? Source
    {
        get => _image.Source as Bitmap;
        set
        {
            (_image.Source as IDisposable)?.Dispose();
            _image.Source = value;
            _frame.SetPicture(value?.Size.Width ?? 0, value?.Size.Height ?? 0);
            Apply();
        }
    }

    /// <summary>«+», as the button does (the shots show a zoomed page with it).</summary>
    public void ZoomIn()
    {
        if (_frame.ZoomIn()) Apply();
    }

    /// <summary>A narrow button of Ripieno (finger high) for − and +.</summary>
    private Button Small(string text, string tip, Func<bool> zoom)
    {
        var b = Look.Button(text, clicked: () => { if (zoom()) Apply(); });
        b.MinWidth = 52;
        b.Padding = new Thickness(0);
        b.FontSize = 20;
        ToolTip.SetTip(b, tip);
        return b;
    }

    private void Apply()
    {
        Canvas.SetLeft(_image, _frame.Left);
        Canvas.SetTop(_image, _frame.Top);
        _image.Width = _frame.Width;
        _image.Height = _frame.Height;
        _percent.Text = _frame.Percent;
    }

    private void OnPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(_canvas).Properties.IsLeftButtonPressed || _dragPointer != null) return;
        _dragPointer = e.Pointer;
        _dragLast = e.GetPosition(_canvas);
    }

    private void OnMoved(object? sender, PointerEventArgs e)
    {
        if (e.Pointer != _dragPointer) return;
        var now = e.GetPosition(_canvas);
        _frame.Pan(now.X - _dragLast.X, now.Y - _dragLast.Y);
        _dragLast = now;
        Apply();
    }
}
