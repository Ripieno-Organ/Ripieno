using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Ripieno.Player;
using Ripieno.Player.Services;
using Ripieno.ScoreWriter.Editing;
using Ripieno.ScoreWriter.Engraving;
using Ripieno.ScoreWriter.Model;
using Ripieno.ScoreWriter.Playback;
using RenderOptions = Ripieno.ScoreWriter.Engraving.RenderOptions;

namespace Ripieno.Avalonia.ScoreWriter;

/// <summary>
/// «Scrivi», Ripieno's own score writer for the organ (30 Nov 2026, user: «iniziamo a creare un musescore nostro … fallo
/// più simile possibile a musescore»). Laid out as MuseScore 4: menus, the note input bar, the palettes on the left, the
/// pages in the middle, the status bar at the bottom; the same shortcuts. What is its own: the organ's keyboards write
/// the notes (each keyboard its staff) and the score is heard on the organ loaded. The music, the editing and MusicXML
/// are Ripieno.ScoreWriter (from the user's «Score Creator»); the drawing is Engraving\.
/// </summary>
internal sealed partial class ScoreWriterPage
{
    private readonly OrganSession _session;
    private readonly Editor _ed;
    private readonly ScorePlayer _player = new();
    private readonly ScorePagesView _view = new();
    private readonly ScrollViewer _scroller;
    private readonly TextBlock _status = StatusText(), _organStatus = StatusText(), _zoomText = StatusText();
    private RenderResult? _render;

    /// <summary>The page, to put in the window.</summary>
    public Control View { get; }

    /// <summary>A score has been changed and not saved: the work is open (the tab turns red, other pages wait; user, 1 Dec 2026).</summary>
    public bool WorkOpen => _ed.Dirty;

    /// <summary>
    /// A score is in the editor (saved in a file or with changes): «Partitura» takes back to it until «Chiudi partitura»
    /// (5 Dec 2026, user: back from «Torna all'organo», «Partitura» showed the black choice page instead of the score).
    /// </summary>
    public bool HasScore => _ed.Dirty || _ed.FilePath != null;

    /// <summary>«Chiudi partitura»: saved or let go, the writer is done and the window goes back to the organ.</summary>
    public event Action? Closed;

    /// <summary>The window the page stands in (for its boxes).</summary>
    private Window? Owner => TopLevel.GetTopLevel(View) as Window;

    /// <param name="saveFolder">Where a new score is saved without asking (a moment of the Canti), null = the organist chooses.</param>
    /// <param name="finished">«Fatto ›»: called with the score saved, null = no such button (opened from the console).</param>
    /// <param name="forCanto">Opened on a canto's music from the canto editor: «Fatto ›» goes back to that canto.</param>
    public ScoreWriterPage(OrganSession session, string? saveFolder = null, Func<string, Task>? finished = null, bool forCanto = false,
        Func<string, Task<string?>>? saved = null)
    {
        _session = session;
        ForCanto = forCanto;
        _saved = saved;
        _saveFolder = saveFolder;
        _finished = finished;
        _ed = new Editor(Score.Create(0, L.T("Senza titolo"), "", 0, new TimeSig(), 16));
        _ed.Changed += Refresh;
        _ed.Preview += OnPreview;
        _ed.Refused += why => Dispatcher.UIThread.Post(() => _status.Text = L.T(why));   // a chord too wide for a hand
        _player.Stopped += () => Dispatcher.UIThread.Post(() => { EndPlayhead(); UpdateChrome(); });
        _player.MeasureChanged += m => Dispatcher.UIThread.Post(() => _status.Text = L.F("Riproduzione… battuta {0}   (Spazio per fermare)", _ed.Score.MeasureNumber(m)));
        _view.PageClick += OnPageClick;
        _view.PageDoubleClick += OnPageDoubleClick;   // a double click on the words: typed there (ScoreWriterPage.LyricBox.cs)
        SetUpTimed();
        SetUpCommands();
        _scroller = new ScrollViewer
        {
            Content = PagesWithOverlay(), HorizontalScrollBarVisibility = global::Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = global::Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
        };

        // Ctrl + mouse wheel zooms (4 Dec 2026, user: «ingrandire anche con tenuto premuto control e rotella del mouse»),
        // keeping the point under the mouse where it is; the wheel alone still scrolls
        _scroller.AddHandler(InputElement.PointerWheelChangedEvent, OnWheelZoom, RoutingStrategies.Tunnel);
        // The middle button drags the sheet (4 Dec 2026, user: «il pan con il tasto centrale del mouse, la manina»)
        _scroller.AddHandler(InputElement.PointerPressedEvent, OnPanStart, RoutingStrategies.Tunnel);
        _scroller.AddHandler(InputElement.PointerMovedEvent, OnPanMove, RoutingStrategies.Tunnel);
        _scroller.AddHandler(InputElement.PointerReleasedEvent, OnPanEnd, RoutingStrategies.Tunnel);
        _scroller.AddHandler(InputElement.PointerCaptureLostEvent, (_, _) => EndPan(), RoutingStrategies.Bubble);

        var root = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,*,Auto"), ColumnDefinitions = new ColumnDefinitions("250,*,Auto"), Background = Look.Ground };
        Place(root, Menu(), 0, 0, 3);
        Place(root, WithDone(Toolbar()), 1, 0, 3);
        Place(root, Palettes(), 2, 0);
        Place(root, _scroller, 2, 1);
        Place(root, SideBar(), 2, 2);   // parts column on the right, the sheet stays in the middle
        Place(root, StatusBar(), 3, 0, 3);
        // Keys taken on the way down: the shortcuts win over the controls of the page, as in MuseScore
        root.AddHandler(InputElement.KeyDownEvent, OnKey, RoutingStrategies.Tunnel);
        root.AddHandler(InputElement.KeyUpEvent, OnKeyUp, RoutingStrategies.Tunnel);
        root.AttachedToVisualTree += (_, _) => { _session.Intercept = OnMidi; _view.Focus(); UpdateOrganStatus(); };
        // The music goes on when the page is left for the organ (5 Dec 2026, user: «se faccio play e vado nell'organo si interrompe,
        // lasciala andare»): it stops at «Chiudi partitura», at another page that plays and when the organ changes (StopMusic)
        root.DetachedFromVisualTree += (_, _) => { if (_session.Intercept == OnMidi) _session.Intercept = null; if (_timedOn) ToggleTimed(); };
        View = root;
        _ed.SelectMeasure(0, 0);   // the first bar chosen from the start
        Refresh();
    }

    private static void Place(Grid grid, Control child, int row, int column, int span = 1)
    {
        Grid.SetRow(child, row);
        Grid.SetColumn(child, column);
        Grid.SetColumnSpan(child, span);
        grid.Children.Add(child);
    }

    private static TextBlock StatusText() => new() { Foreground = Look.Ink, FontSize = 13, FontFamily = Look.Body, VerticalAlignment = VerticalAlignment.Center };

    /// <summary>MuseScore's status bar: what is selected on the left, the keyboards and the zoom on the right.</summary>
    private Control StatusBar()
    {
        var bar = new DockPanel { Margin = new Thickness(10, 4), LastChildFill = true };
        var right = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        right.Children.Add(Tool("−", L.T("Riduci (Ctrl+-)"), () => Zoom(1 / 1.15)));
        _zoomText.Width = 48;
        _zoomText.TextAlignment = TextAlignment.Center;
        right.Children.Add(_zoomText);
        right.Children.Add(Tool("+", L.T("Ingrandisci (Ctrl++)"), () => Zoom(1.15)));
        DockPanel.SetDock(right, Dock.Right);
        bar.Children.Add(right);
        _organStatus.Foreground = Look.Muted;
        _organStatus.Margin = new Thickness(0, 0, 18, 0);
        DockPanel.SetDock(_organStatus, Dock.Right);
        bar.Children.Add(_organStatus);
        _status.TextTrimming = TextTrimming.CharacterEllipsis;
        bar.Children.Add(_status);
        return new Border { Background = Look.Panel, BorderBrush = Look.Line, BorderThickness = new Thickness(0, 1, 0, 0), Child = bar };
    }

    // ---------- drawing ----------

    private void Refresh()
    {
        var opts = new RenderOptions { ShowInvisible = true };
        opts.Cursor = _ed.WritePlace;   // always where the next number or letter writes
        if (_ed.LyricNote is EventRef typed) opts.TypedLyric = (typed, _ed.LyricVerse);   // the box shows it, see-through
        opts.CursorDiatonic = _ed.WriteDiatonic;   // and on which line or space (Up/Down move it before writing)
        // Shift held: the cursor and the mark on the chord the note joins (also an existing chord chosen with a touch)
        if (_chordHeld && _ed.ChordPlace is EventRef chord) { opts.Cursor = chord; opts.CursorDiatonic = _ed.ChordDiatonic; }
        opts.PartBrush = PartBrushOf;   // the notes in the colour of their part, as the buttons of the side bar
        // Writing, the note just written stays in its part's colour (user, 1 Dec 2026: «sto in 2c e dovrebbe essere verde"):
        // the cursor and the mark say where one is. The orange of a selection is only for notes chosen to change them.
        var sel = _ed.SelectionRefs().ToHashSet();
        if (sel.Count > 0 && !_ed.InputMode)
        {
            opts.Selection = sel;
            opts.SingleSelected = _ed.Selected;
            opts.SelectedNote = _ed.NoteIndex;
        }
        _render = Engraver.Render(_ed.Score, opts);
        _view.SetResult(_render);
        UpdateChrome();
        EnsureVisible(opts);
        PlaceLyricBox();
    }

    private void UpdateChrome()
    {
        if (!_player.IsPlaying) _status.Text = _chordHeld ? ChordHint() : _ed.Describe();
        _zoomText.Text = $"{_view.Zoom * 100:0}%";
        UpdateOrganStatus();   // the staves may have changed (a score opened, a staff added or taken away)
        UpdateToolbar();
        FollowCopy();
    }

    /// <summary>What Shift + a key does now, in plain words (shown while Shift is held).</summary>
    private string ChordHint() => _ed.ChordDiatonic is int d && _ed.ChordRefusal(d) is string full ? L.T(full)
        : _ed.ChordPlace != null
        ? L.T("Maiusc: sposta il pallino con le frecce su/giù e lascia Maiusc per aggiungere la nota all'accordo (o premi un numero) · una lettera aggiunge quella nota sopra")
        : L.T("Maiusc: scrivi prima una nota, poi tenendo Maiusc aggiungi le altre note dell'accordo");

    private void EnsureVisible(RenderOptions opts)
    {
        if (_render == null) return;
        // What is being worked on: the syllable being typed, else the note chosen (outside note input), else the writing
        // cursor (4 Dec 2026, user: a click on stanza 1 on page 1 scrolled back to page 2, where the cursor had been left)
        (int Page, Rect Rect)? target = null;
        if (_ed.LyricNote is EventRef typed && _render.LyricPlaces.FirstOrDefault(p => p.Ref == typed) is { } place)
            target = (place.Page, new Rect(place.CenterX - 2 * place.Line, place.Top + _ed.LyricVerse * place.Line, 4 * place.Line, place.Line));
        if (target == null && !_ed.InputMode && opts.SingleSelected is EventRef r && _render.Hits.FirstOrDefault(h => h.Ref == r) is { } hit)
            target = (hit.Page, hit.Rect);
        if (target == null && _ed.InputMode) target = _render.CursorRect;   // the cursor only while writing notes
        if (target == null && opts.SingleSelected is EventRef s && _render.Hits.FirstOrDefault(h => h.Ref == s) is { } chosen)
            target = (chosen.Page, chosen.Rect);
        if (target is not (int page, Rect rect)) return;
        Dispatcher.UIThread.Post(() => ScrollToShow(page, rect), DispatcherPriority.Background);
    }

    /// <summary>The page scrolled only as much as needed to show <paramref name="rect"/> (the cursor, a note, the playing bar).</summary>
    private void ScrollToShow(int page, Rect rect)
    {
        var vr = _view.ToView(page, rect).Inflate(new Thickness(60, 80));
        var viewport = new Rect(_scroller.Offset.X, _scroller.Offset.Y, _scroller.Viewport.Width, _scroller.Viewport.Height);
        if (viewport.Contains(vr)) return;
        double x = _scroller.Offset.X, y = _scroller.Offset.Y;
        if (vr.Left < viewport.Left) x = vr.Left; else if (vr.Right > viewport.Right) x = vr.Right - viewport.Width;
        if (vr.Top < viewport.Top) y = vr.Top; else if (vr.Bottom > viewport.Bottom) y = vr.Bottom - viewport.Height;
        _scroller.Offset = new Vector(Math.Max(0, x), Math.Max(0, y));
    }

    private void Zoom(double factor)
    {
        _view.Zoom *= factor;
        UpdateChrome();
    }

    private (Point Mouse, Vector Offset)? _pan;
    private static readonly Cursor HandCursor = new(StandardCursorType.Hand);

    private void OnPanStart(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(_scroller).Properties.IsMiddleButtonPressed) return;
        e.Handled = true;
        _pan = (e.GetPosition(_scroller), _scroller.Offset);
        _scroller.Cursor = HandCursor;
        e.Pointer.Capture(_scroller);
    }

    private void OnPanMove(object? sender, PointerEventArgs e)
    {
        if (_pan is not { } pan) return;
        e.Handled = true;
        var moved = e.GetPosition(_scroller) - pan.Mouse;
        _scroller.Offset = new Vector(Math.Max(0, pan.Offset.X - moved.X), Math.Max(0, pan.Offset.Y - moved.Y));
    }

    private void OnPanEnd(object? sender, PointerReleasedEventArgs e)
    {
        if (_pan == null || e.InitialPressMouseButton != MouseButton.Middle) return;
        e.Handled = true;
        e.Pointer.Capture(null);
        EndPan();
    }

    private void EndPan()
    {
        _pan = null;
        _scroller.Cursor = null;
    }

    private void OnWheelZoom(object? sender, PointerWheelEventArgs e)
    {
        if (!e.KeyModifiers.HasFlag(KeyModifiers.Control) || e.Delta.Y == 0) return;
        e.Handled = true;
        double before = _view.Zoom;
        var onPage = e.GetPosition(_view);           // the point under the mouse, in the pages
        var inWindow = onPage - _scroller.Offset;    // and where it is in the visible part
        Zoom(Math.Pow(1.15, Math.Sign(e.Delta.Y)));
        double f = _view.Zoom / before;
        if (f == 1) return;
        _scroller.UpdateLayout();
        _scroller.Offset = new Vector(Math.Max(0, onPage.X * f - inWindow.X), Math.Max(0, onPage.Y * f - inWindow.Y));
    }

    // ---------- mouse ----------

    private void OnPageClick(int page, Point pt, KeyModifiers mods)
    {
        if (_render == null) return;
        bool shift = mods.HasFlag(KeyModifiers.Shift);
        // A note touched chooses its voice (3 Dec 2026, user: «devo poter scegliere, cliccando una nota, la voce da modificare»);
        // where two voices share the place the voice chosen wins. Rests answer only in the voice chosen, as the layer of a
        // drawing (user, 1 Dec 2026): the soprano under the contralto's empty bar is not picked up by a touch.
        var hit = _render.Hits.LastOrDefault(h => h.Page == page && h.Ref.Voice == _ed.Voice && h.Rect.Contains(pt) && h.NoteIndex >= 0)
            ?? _render.Hits.LastOrDefault(h => h.Page == page && h.Rect.Contains(pt) && h.NoteIndex >= 0)
            ?? _render.Hits.LastOrDefault(h => h.Page == page && h.Ref.Voice == _ed.Voice && h.Rect.Contains(pt));
        // Typing words: a note touched takes the box there, anything else ends the typing (what is in the box is kept)
        if (_ed.LyricNote != null)
        {
            if (hit is { NoteIndex: >= 0 } && _ed.MoveLyricTo(hit.Ref)) return;
            _ed.FinishLyricEntry(_lyricBox?.Text ?? "", emptyDeletes: false);
            return;
        }
        if (hit != null && hit.Ref.Voice != _ed.Voice) _ed.SetVoice(hit.Ref.Voice);
        // a note or rest clicked is selected (in note input the cursor goes there too)
        if (hit != null && !(_ed.InputMode && hit.NoteIndex < 0))
        {
            _ed.Select(hit.Ref, hit.NoteIndex, shift);
            return;
        }
        double sp = _render.Sp;
        var slot = _render.Slots
            .Where(s => s.Page == page && pt.X >= s.X0 && pt.X < s.X1 && pt.Y > s.StaffTop - 6 * sp && pt.Y < s.StaffTop + 10 * sp)
            .OrderBy(s => Math.Abs(pt.Y - (s.StaffTop + 2 * sp)))
            .FirstOrDefault();
        if (slot == null) { if (!_ed.InputMode) _ed.ExitInput(); return; }
        int tick = slot.Segs.Where(sg => sg.X <= pt.X + 0.8 * sp).Select(sg => sg.Tick).DefaultIfEmpty(0).Max();
        // Writing by playing (a tempo, tastiera rapida): the notes come from the organ, a touch only puts the cursor there
        if (_ed.InputMode && Method != WriteMethod.Classic)
        {
            _ed.SetCursorAt(slot.Measure, slot.Staff, tick);
            CursorMovedByHand();
            return;
        }
        if (_ed.InputMode)
        {
            int p = (int)Math.Round((pt.Y - slot.StaffTop) / (sp / 2));
            _ed.PlaceAt(slot.Measure, slot.Staff, tick, slot.TopDiatonicAt(tick) - p);
            return;
        }
        // An empty place of a bar: the whole bar is chosen, as in MuseScore (1 Dec 2026, user: «anche la battuta stessa la
        // posso scegliere con il touch screen»)
        // with Maiusc: the bars from the place chosen to this one, over every staff between (a block, as MuseScore)
        if (shift) _ed.ExtendBlock(slot.Measure, slot.Staff); else _ed.SelectMeasure(slot.Measure, slot.Staff);
    }
}
