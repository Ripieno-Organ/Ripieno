using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Ripieno.Player;
using Ripieno.Player.Views;

namespace Ripieno.Avalonia.Pages;

/// <summary>
/// A scanned page before Ripieno's reader reads it, on Avalonia (the WPF ScanCropper): the page shown whole, a finger draws
/// a rectangle round the hymn or takes a whole page or a half; the chosen part is then shown alone with Â«Leggi questo /
/// Cambia riquadroÂ» (8 Nov 2026). Several pages (a PDF, several photos) are leafed with â—€ â–¶, the arrow keys or the strip
/// of small pages, and each one is put in or out of the hymn. What is chosen and what is said is the shared
/// <see cref="ScanChoice"/>; the cut is the shared <see cref="ScanCut"/> on SkiaSharp pictures.
/// </summary>
internal sealed class ScanCropperPage
{
    private readonly ScanChoice _choice;
    private readonly string _outputFolder;
    private readonly Window? _owner;
    private readonly Action<IReadOnlyList<string>?> _done;
    private readonly PageView _view = new();
    private readonly TextBlock _hint = new() { FontSize = 15, Foreground = Look.Muted, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10) };
    private readonly TextBlock _pageLabel = new() { FontSize = 20, Foreground = Look.Ink, VerticalAlignment = VerticalAlignment.Center };
    private readonly Border _outMark;
    private readonly Button[] _choosing, _confirming;
    private readonly UniformGrid _choosingRow, _confirmingRow;
    private readonly Button? _include;
    private readonly Border?[] _thumbs;
    private SkiaScanPicture? _picture;   // the page on screen as the cut reads it, decoded when first needed
    private bool _closed;

    /// <summary>The page, for a window or a shot.</summary>
    public Control View { get; }

    /// <summary>
    /// Shows <paramref name="pages"/> over <paramref name="owner"/> and ends with the PNG of the chosen part of every page of the
    /// hymn, in page order (one page: in <paramref name="outputFolder"/>, several: each in its Â«paginaNÂ» folder); null when the
    /// organist gives up or the first page cannot be opened (and was told so).
    /// </summary>
    public static async Task<IReadOnlyList<string>?> AskPages(Window owner, IReadOnlyList<string> pages, string outputFolder, string name)
    {
        if (pages.Count == 0) return null;
        if (FirstPage(pages[0]) is not { } first)
        {
            await TouchChoice.Tell(owner, ScanChoice.CannotOpenImage, pages[0]);
            return null;
        }
        return await TouchBox.Show<IReadOnlyList<string>?>(owner, done => new ScanCropperPage(owner, pages, outputFolder, name, first, done).View, null, whole: true);
    }

    /// <summary>The first page's picture, or null when it cannot be read.</summary>
    public static Bitmap? FirstPage(string path)
    {
        try { return Ripieno.Player.Services.SkiaPictures.Open(path); }   // TIFF too
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or InvalidOperationException) { return null; }
    }

    /// <param name="owner">Where its questions are asked (null in the shots).</param>
    /// <param name="first">The first page, already read.</param>
    /// <param name="done">What it gave: the cuts, or null.</param>
    public ScanCropperPage(Window? owner, IReadOnlyList<string> pages, string outputFolder, string name, Bitmap first, Action<IReadOnlyList<string>?> done)
    {
        _owner = owner;
        _outputFolder = outputFolder;
        _done = done;
        _choice = new ScanChoice(pages, name);
        _thumbs = new Border?[pages.Count];
        _view.Picture = first;
        _choice.ShowPage(0, first.PixelSize.Width, first.PixelSize.Height);
        if (_choice.TwoPages) _choice.TwoPages = ScanCut.LooksTwoPages(PictureNow());
        _view.Dragged += (x1, y1, x2, y2) => { _choice.Drag(x1, y1, x2, y2); _view.Frame = _choice.Now.Chosen; };
        _view.Released += () => { _choice.Release(); ShowState(); };

        _outMark = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(200, 60, 40, 30)), Padding = new Thickness(16, 8), Margin = new Thickness(0, 12, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, IsHitTestVisible = false, IsVisible = false,
            Child = new TextBlock { Text = ScanChoice.LeftOut, FontSize = 22, Foreground = Brushes.White },
        };
        var picture = new Grid { Children = { _view, _outMark } };

        // As the WPF window (Views/ScanCropper.cs): one row of equal buttons at the foot, 17 type, 60 high
        var choosingRow = new UniformGrid { Rows = 1, Margin = new Thickness(0, 12, 0, 0) };
        var confirmingRow = new UniformGrid { Rows = 1, Margin = new Thickness(0, 12, 0, 0) };
        Button Make((string Text, string Tip) what, Action click, bool primary = false, UniformGrid? into = null)
        {
            var button = Look.Classic(what.Text, primary, click);
            button.FontSize = 17;
            button.MinHeight = 60;
            button.HorizontalAlignment = HorizontalAlignment.Stretch;
            button.VerticalAlignment = VerticalAlignment.Stretch;
            button.Margin = new Thickness(0, 0, 10, 0);
            ToolTip.SetTip(button, what.Tip);
            (into ?? choosingRow).Children.Add(button);
            return button;
        }
        var choosing = new List<Button>
        {
            Make(ScanChoice.WholeButton, () => { _choice.Whole(); ShowState(); }),
            Make(ScanChoice.LeftButton, () => { _choice.Half(true); ShowState(); }),
            Make(ScanChoice.RightButton, () => { _choice.Half(false); ShowState(); }),
        };
        if (_choice.Several)
        {
            _include = Make((_choice.IncludeText, ScanChoice.IncludeTip), () => { _choice.ToggleIncluded(); ShowState(); });
            choosing.Add(_include);
        }
        choosing.Add(Make(_choice.ReadButton, () => _ = Read(), primary: true));
        choosing.Add(Make(ScanChoice.CancelButton, () => Close(null)));
        choosing[^1].Margin = new Thickness(0);
        // What the rectangle holds, alone on screen: read it, go on to the next page, or draw it again
        var confirming = new List<Button> { Make(_choice.ReadThisButton, () => _ = Read(), primary: true, into: confirmingRow) };
        if (_choice.Several) confirming.Add(Make(ScanChoice.NextPageButton, () => GoTo(_choice.Current + 1), into: confirmingRow));
        confirming.Add(Make(ScanChoice.RedrawButton, () => { _choice.Redraw(); ShowState(); }, into: confirmingRow));
        confirming.Add(Make(ScanChoice.CancelButton, () => Close(null), into: confirmingRow));
        confirming[^1].Margin = new Thickness(0);
        _choosing = [.. choosing];
        _confirming = [.. confirming];
        _choosingRow = choosingRow;
        _confirmingRow = confirmingRow;

        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
        _pageLabel.Margin = new Thickness(14, 0, 14, 0);
        DockPanel.SetDock(_pageLabel, Dock.Right);
        head.Children.Add(_pageLabel);
        head.Children.Add(new TextBlock { Text = _choice.Title, FontSize = 24, FontFamily = Look.Display, Foreground = Look.Ink, TextTrimming = TextTrimming.CharacterEllipsis });
        var body = new DockPanel { Margin = new Thickness(18) };
        DockPanel.SetDock(head, Dock.Top);
        DockPanel.SetDock(_hint, Dock.Top);
        DockPanel.SetDock(choosingRow, Dock.Bottom);
        DockPanel.SetDock(confirmingRow, Dock.Bottom);
        body.Children.Add(head);
        body.Children.Add(_hint);
        body.Children.Add(choosingRow);
        body.Children.Add(confirmingRow);
        if (_choice.Several)
        {
            var strip = PageStrip();
            DockPanel.SetDock(strip, Dock.Bottom);
            body.Children.Add(strip);
        }
        body.Children.Add(picture);

        // The whole window, as the WPF one: Ripieno's ground under it, drawn at its real size
        View = new Border { Background = Look.Ground, Child = body };
        View.Classes.Add(PageHost.Unscaled);
        View.Tag = this;   // the checks find the page from its view
        View.KeyDown += (_, e) =>
        {
            if (!_choice.Several) return;
            if (e.Key is Key.Left or Key.PageUp) { GoTo(_choice.Current - 1); e.Handled = true; }
            else if (e.Key is Key.Right or Key.PageDown) { GoTo(_choice.Current + 1); e.Handled = true; }
        };
        ShowState();
    }

    /// <summary>The choice as it stands, shown: the page or the chosen part alone, the buttons of the moment, the words.</summary>
    private void ShowState()
    {
        bool confirming = _choice.Confirming;
        _view.Shown = confirming ? ChosenPart() : null;
        _view.Frame = confirming ? null : _choice.Now.Chosen;
        _view.Drawing = !confirming;
        _choosingRow.IsVisible = !confirming;
        _confirmingRow.IsVisible = confirming;
        _hint.Text = _choice.Hint;
        _pageLabel.Text = _choice.PageLabel;
        _outMark.IsVisible = _choice.ShowsLeftOut;
        if (_include != null) _include.Content = _choice.IncludeText;
        for (int i = 0; i < _thumbs.Length; i++)
        {
            if (_thumbs[i] is not { } thumb) continue;
            bool now = i == _choice.Current, included = _choice.Pages[i].Included;
            thumb.BorderBrush = included ? Look.Brass : Brushes.Transparent;
            thumb.BorderThickness = new Thickness(now ? 5 : 3);
            thumb.Opacity = included || now ? 1 : 0.45;
            thumb.Background = now ? new SolidColorBrush(Color.FromArgb(110, 201, 164, 92)) : Brushes.Transparent;
        }
    }

    /// <summary>The page on screen as the cut reads it (decoded once, when first needed).</summary>
    private SkiaScanPicture PictureNow() => _picture ??= SkiaScanPicture.Load(_choice.Now.Path);

    /// <summary>What the chosen part will be once cut (trimmed to the staves for a half), as a picture to show.</summary>
    private Bitmap? ChosenPart()
    {
        try
        {
            var part = ScanCut.Chosen(PictureNow(), _choice.Now.Chosen, _choice.Now.HandDrawn);
            using var stream = new MemoryStream(part.Png());
            return new Bitmap(stream);
        }
        catch (Exception ex) when (ex is IOException or NotSupportedException or ArgumentException or InvalidOperationException)
        {
            Ripieno.Player.Services.AudioLoadLog.AppendError("riquadro della scansione non mostrato", ex);
            return null;
        }
    }

    private void GoTo(int index)
    {
        index = _choice.Target(index);
        if (index == _choice.Current) return;
        Bitmap next;
        try { next = Ripieno.Player.Services.SkiaPictures.Open(_choice.Pages[index].Path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or InvalidOperationException)
        {
            _ = TouchChoice.Tell(_owner, ScanChoice.CannotOpenPage, ex.Message);
            return;
        }
        // Only the page on screen is held in memory: a book of a hundred pages would not fit
        _picture?.Dispose();
        _picture = null;
        _view.Picture = next;
        _choice.ShowPage(index, next.PixelSize.Width, next.PixelSize.Height);
        if (_choice.TwoPages) _choice.TwoPages = ScanCut.LooksTwoPages(PictureNow());
        ShowState();
        _thumbs[index]?.BringIntoView();
    }

    private async Task Read()
    {
        if (_choice.AsksWhichHalf)
        {
            var (question, why, answers) = ScanChoice.WhichHalf;
            int which = await TouchChoice.Ask(_owner, question, why, answers);
            if (which is 0 or 1) { _choice.Half(which == 0); ShowState(); return; }
            if (which != 2) return;
        }
        var chosen = _choice.ToRead;
        if (chosen.Count == 0)
        {
            await TouchChoice.Tell(_owner, ScanChoice.NothingChosen.Title, ScanChoice.NothingChosen.Message);
            return;
        }
        var cuts = new List<string>();
        try
        {
            foreach (var page in chosen)
            {
                bool now = page == _choice.Now;
                var picture = now ? PictureNow() : SkiaScanPicture.Load(page.Path);
                try { cuts.Add(ScanCut.Cut(picture, page.Chosen, page.HandDrawn, page.Path, _choice.FolderFor(_outputFolder, page))); }
                finally { if (!now) picture.Dispose(); }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            await TouchChoice.Tell(_owner, ScanChoice.CannotCut, ex.Message);
            return;
        }
        Close(cuts);
    }

    private void Close(IReadOnlyList<string>? cuts)
    {
        if (_closed) return;
        _closed = true;
        _picture?.Dispose();
        _picture = null;
        _done(cuts);
    }

    /// <summary>
    /// â—€, the small pages in a row (touch one to open it; framed in brass when it is part of the hymn) and â–¶. The small pictures
    /// are made after the page shows, one at a time, so a whole book opens at once.
    /// </summary>
    private Control PageStrip()
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        FillStrip(row);
        var scroll = new ScrollViewer { Content = row, HorizontalScrollBarVisibility = global::Avalonia.Controls.Primitives.ScrollBarVisibility.Auto, VerticalScrollBarVisibility = global::Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
        Button Arrow((string Text, string Tip) what, Action click, double size = 26)
        {
            var b = Look.Classic(what.Text, clicked: click);
            b.FontSize = size;
            b.MinWidth = 90;
            b.MinHeight = 60;
            b.VerticalAlignment = VerticalAlignment.Center;
            ToolTip.SetTip(b, what.Tip);
            return b;
        }
        // 3 Dec 2026: the page on screen moved one place, the strip drawn again in the new order
        void Move(int by)
        {
            if (!_choice.Move(by)) return;
            FillStrip(row);
            ShowState();
            _thumbs[_choice.Current]?.BringIntoView();
        }
        var back = Arrow(ScanChoice.PreviousArrow, () => GoTo(_choice.Current - 1));
        back.Margin = new Thickness(0, 0, 10, 0);
        var earlier = Arrow(ScanChoice.MoveEarlier, () => Move(-1), 17);
        earlier.Margin = new Thickness(0, 0, 10, 0);
        var later = Arrow(ScanChoice.MoveLater, () => Move(+1), 17);
        later.Margin = new Thickness(10, 0, 0, 0);
        var forward = Arrow(ScanChoice.NextArrow, () => GoTo(_choice.Current + 1));
        forward.Margin = new Thickness(10, 0, 0, 0);
        var dock = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
        DockPanel.SetDock(back, Dock.Left);
        DockPanel.SetDock(earlier, Dock.Left);
        DockPanel.SetDock(forward, Dock.Right);
        DockPanel.SetDock(later, Dock.Right);
        dock.Children.Add(back);
        dock.Children.Add(earlier);
        dock.Children.Add(forward);
        dock.Children.Add(later);
        dock.Children.Add(scroll);
        return dock;
    }

    /// <summary>The small pages in <paramref name="row"/>, in the hymn's order as it stands.</summary>
    private void FillStrip(StackPanel row)
    {
        row.Children.Clear();
        foreach (var page in _choice.Pages)
        {
            var image = new Image { Height = 96, Stretch = Stretch.Uniform };
            var stack = new StackPanel
            {
                Children =
                {
                    new Border { Background = Brushes.White, Child = image, MinWidth = 60, MinHeight = 96 },
                    new TextBlock { Text = ScanChoice.Number(page), FontSize = 13, HorizontalAlignment = HorizontalAlignment.Center, Foreground = Look.Ink },
                },
            };
            var thumb = new Border { Child = stack, Padding = new Thickness(2), CornerRadius = new CornerRadius(4), Cursor = new Cursor(StandardCursorType.Hand) };
            int index = page.Number - 1;
            thumb.PointerReleased += (_, _) => GoTo(_choice.Pages.ToList().IndexOf(page));
            _thumbs[index] = thumb;
            row.Children.Add(thumb);
            Dispatcher.UIThread.Post(() =>
            {
                // the page may have closed meanwhile
                if (_closed) return;
                try
                {
                    using var file = File.OpenRead(page.Path);
                    image.Source = Ripieno.Player.Services.SkiaPictures.IsTiff(file) ? Ripieno.Player.Services.SkiaPictures.Open(file) : Bitmap.DecodeToWidth(file, 90);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or InvalidOperationException) { }   // the number is enough
            }, DispatcherPriority.Background);
        }
    }

    /// <summary>
    /// The page drawn whole in its room (ratio kept, centred) with the rectangle being drawn over it; a finger drags the
    /// rectangle, measured in the picture's own pixels. With <see cref="Shown"/> set, that picture alone (the chosen part).
    /// </summary>
    private sealed class PageView : Control
    {
        private Point? _start;
        private Bitmap? _picture, _shown;
        private PixelBox? _frame;
        private static readonly IPen FramePen = new Pen(Look.Brass, 3);
        private static readonly IBrush FrameFill = new SolidColorBrush(Color.FromArgb(40, 201, 164, 92));

        public PageView() { ClipToBounds = true; Controls.DragScroll.SetIsEnabled(this, false); }   // the finger draws the cut here

        /// <summary>From where to where the finger went, in picture pixels.</summary>
        public event Action<double, double, double, double>? Dragged;
        public event Action? Released;

        /// <summary>The page.</summary>
        public Bitmap? Picture { get => _picture; set { _picture = value; InvalidateVisual(); } }
        /// <summary>The picture shown in place of the page (the chosen part alone), or null.</summary>
        public Bitmap? Shown { get => _shown; set { _shown = value; InvalidateVisual(); } }
        public PixelBox? Frame { get => _frame; set { _frame = value; InvalidateVisual(); } }
        /// <summary>The finger draws a rectangle (not while the chosen part is shown alone).</summary>
        public bool Drawing { get; set; } = true;

        private static Rect Fit(Bitmap picture, Size room)
        {
            double scale = Math.Min(room.Width / picture.PixelSize.Width, room.Height / picture.PixelSize.Height);
            double w = picture.PixelSize.Width * scale, h = picture.PixelSize.Height * scale;
            return new Rect((room.Width - w) / 2, (room.Height - h) / 2, w, h);
        }

        public override void Render(DrawingContext context)
        {
            var picture = _shown ?? _picture;
            if (picture == null || Bounds.Width <= 0 || Bounds.Height <= 0) return;
            var place = Fit(picture, Bounds.Size);
            context.DrawImage(picture, new Rect(picture.Size), place);
            if (_shown != null || _frame is not { } f) return;
            double k = place.Width / picture.PixelSize.Width;
            context.DrawRectangle(FrameFill, FramePen, new Rect(place.X + f.X * k, place.Y + f.Y * k, f.Width * k, f.Height * k));
        }

        private Point ToPicture(Point p)
        {
            var place = Fit(_picture!, Bounds.Size);
            double k = _picture!.PixelSize.Width / place.Width;
            return new Point(Math.Clamp((p.X - place.X) * k, 0, _picture.PixelSize.Width), Math.Clamp((p.Y - place.Y) * k, 0, _picture.PixelSize.Height));
        }

        protected override void OnPointerPressed(PointerPressedEventArgs e)
        {
            base.OnPointerPressed(e);
            if (!Drawing || _picture == null || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
            _start = ToPicture(e.GetPosition(this));
            e.Pointer.Capture(this);
            e.Handled = true;
        }

        protected override void OnPointerMoved(PointerEventArgs e)
        {
            base.OnPointerMoved(e);
            if (_start is not { } start || _picture == null) return;
            var end = ToPicture(e.GetPosition(this));
            Dragged?.Invoke(start.X, start.Y, end.X, end.Y);
        }

        protected override void OnPointerReleased(PointerReleasedEventArgs e)
        {
            base.OnPointerReleased(e);
            if (_start == null) return;
            _start = null;
            e.Pointer.Capture(null);
            Released?.Invoke();
        }

        /// <summary>A drag from <paramref name="from"/> to <paramref name="to"/> (fractions of the page), as a finger would: for the shots.</summary>
        public void Drag(Point from, Point to)
        {
            if (_picture == null) return;
            double w = _picture.PixelSize.Width, h = _picture.PixelSize.Height;
            Dragged?.Invoke(from.X * w, from.Y * h, to.X * w, to.Y * h);
            Released?.Invoke();
        }
    }

    /// <summary>A rectangle drawn from <paramref name="from"/> to <paramref name="to"/> (fractions of the page), for the shots and checks.</summary>
    public void Draw(Point from, Point to) => _view.Drag(from, to);

    /// <summary>The choice behind the page, for the checks.</summary>
    public ScanChoice Choice => _choice;

    /// <summary>A button of the page by its text, for the checks.</summary>
    public Button? ButtonNamed(string text) => _choosing.Concat(_confirming).FirstOrDefault(b => Equals(b.Content, text));
}
