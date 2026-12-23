using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Ripieno.ScoreWriter.Engraving;

namespace Ripieno.Avalonia.ScoreWriter;

/// <summary>
/// The pages of the score one under the other on a grey desk, as MuseScore's page view, with zoom; a click is told in
/// page units. Ported from Score Creator's ScoreView (WPF).
/// </summary>
internal sealed class ScorePagesView : Control
{
    private const double Gap = 24;
    private static readonly IBrush Desk = new ImmutableSolidColorBrush(Color.FromRgb(0x5E, 0x62, 0x69));
    private static readonly IBrush Shadow = new ImmutableSolidColorBrush(Color.FromArgb(0x50, 0, 0, 0));
    private static readonly IBrush Paper = new ImmutableSolidColorBrush(Color.FromRgb(0xFF, 0xFF, 0xFF));
    private RenderResult? _r;
    private double _zoom = 1.25;

    public ScorePagesView() { Focusable = true; }

    /// <summary>Page index, point on the page, keys held.</summary>
    public event Action<int, Point, KeyModifiers>? PageClick;

    /// <summary>A double click: page index and point on the page (the words under a note open for typing there).</summary>
    public event Action<int, Point>? PageDoubleClick;

    public double Zoom
    {
        get => _zoom;
        set { _zoom = Math.Clamp(value, 0.3, 4); InvalidateMeasure(); InvalidateVisual(); }
    }

    private static readonly IBrush PlayheadBrush = new ImmutableSolidColorBrush(Color.FromArgb(0xC0, 0xF0, 0x8A, 0x00));
    private (int Page, Rect Rect)? _playhead;

    /// <summary>The bar that runs over the system while the score plays (page units), null = none. Only the bar moves, the pages stay.</summary>
    public (int Page, Rect Rect)? Playhead
    {
        get => _playhead;
        set { if (_playhead == value) return; _playhead = value; InvalidateVisual(); }
    }

    public void SetResult(RenderResult r)
    {
        bool sizeChanged = _r == null || _r.Pages.Count != r.Pages.Count;
        _r = r;
        if (sizeChanged) InvalidateMeasure();
        InvalidateVisual();
    }

    private double PW => (_r?.PageWidth ?? 793.7) * _zoom;
    private double PH => (_r?.PageHeight ?? 1122.5) * _zoom;
    private double PageLeft => Math.Max(Gap, (Bounds.Width - PW) / 2);
    private double PageTop(int i) => Gap + i * (PH + Gap);

    protected override Size MeasureOverride(Size available)
    {
        int n = _r?.Pages.Count ?? 1;
        double w = PW + 2 * Gap;
        if (!double.IsInfinity(available.Width)) w = Math.Max(w, available.Width);
        return new Size(w, n * (PH + Gap) + Gap);
    }

    public override void Render(DrawingContext dc)
    {
        dc.DrawRectangle(Desk, null, new Rect(Bounds.Size));
        if (_r == null) return;
        for (int i = 0; i < _r.Pages.Count; i++)
        {
            var rect = new Rect(PageLeft, PageTop(i), PW, PH);
            dc.DrawRectangle(Shadow, null, new Rect(rect.X + 4, rect.Y + 4, rect.Width, rect.Height));
            dc.DrawRectangle(Paper, null, rect);
            using (dc.PushTransform(Matrix.CreateScale(_zoom, _zoom) * Matrix.CreateTranslation(rect.X, rect.Y)))
                _r.Pages[i].Draw(dc);
        }
        if (_playhead is (int page, Rect bar) && page < _r.Pages.Count) dc.DrawRectangle(PlayheadBrush, null, ToView(page, bar));
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        Focus();
        if (_r == null || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        var p = e.GetPosition(this);
        int page = (int)Math.Floor((p.Y - Gap) / (PH + Gap));
        if (page < 0 || page >= _r.Pages.Count) return;
        var local = new Point((p.X - PageLeft) / _zoom, (p.Y - PageTop(page)) / _zoom);
        if (e.ClickCount == 2 && PageDoubleClick != null) PageDoubleClick(page, local);
        else PageClick?.Invoke(page, local, e.KeyModifiers);
        e.Handled = true;
    }

    /// <summary>A rectangle of a page in this control's units (to scroll it into view).</summary>
    public Rect ToView(int page, Rect r) =>
        new(PageLeft + r.X * _zoom, PageTop(page) + r.Y * _zoom, r.Width * _zoom, r.Height * _zoom);
}
