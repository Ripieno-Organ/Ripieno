using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Ripieno.Player;
using Ripieno.Player.Services;
using Ripieno.Player.Views;

namespace Ripieno.Avalonia.Pages;

/// <summary>
/// «Canti» (WPF Views/CantiPage.cs, 6 Nov 2026, user decision): where hymns are imported, set up and saved as confirmed
/// cantos in the archive; the Liturgia then only picks among these. Left the moments (tags inside the cantos since 19 Dec
/// 2026, filtered by celebration, each with its count), right the cantos of the moment shown: the confirmed ones under
/// their season or composer, then the files still to set up. What it reads and decides is <see cref="CantiFolders"/>.
/// The buttons stand in the bar at the bottom: «Importa un brano…», «‹ Liturgia» when opened from there, the way back.
/// </summary>
internal sealed class CantiPage
{
    private readonly OrganSession _session;
    private readonly Action _back;
    private readonly UniformGrid _moments = new() { Columns = 1, VerticalAlignment = VerticalAlignment.Top };
    private readonly TextBlock _archive = new() { FontSize = 12, FontFamily = Look.Body, Foreground = Look.Muted, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 10) };
    private readonly TextBlock _title = new() { FontSize = 24, FontFamily = Look.Display, Foreground = Look.Ink, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
    private readonly Border _list = new();
    private readonly Grid _main = new() { ColumnDefinitions = new ColumnDefinitions("320,*") };
    private readonly Border _frame = new();
    private Control _page = null!;          // the page itself, shown again when the canto editor closes
    private CantoEditorPage? _editor;      // the canto editor shown in place of the page, null = none

    /// <summary>A canto is open in the editor: the work is not closed (saved or left) yet.</summary>
    internal bool EditorOpen => _editor != null;
    private readonly Button _liturgy;
    private readonly Button _tidy;
    private string? _root;       // the archive shown, null = none
    private string? _moment;     // the moment shown by catalogue name (CantiFolders.NoMoment = «Senza momento»), null = no archive
    private readonly Button _toFixButton;                // «Da sistemare (n)» above the moments, whatever the moment (CantiFolders.ToFixEverywhere)
    private IReadOnlyList<string> _loose = [];           // the files of the archive never prepared, read behind the page with the index
    private bool _looseRead;                             // they have been read: until then «Da sistemare» may look empty and is not
    private List<CantiPiece> _toFix = [];                // what that list shows
    private IReadOnlyList<CantoTagged> _all = [];        // the archive's index (CantoLibrary.All), read again after every change
    private List<CantiMoment> _shownMoments = [];        // the moments on the left with their counts
    private double _laidOutWidth;
    private string _search = "";                 // what «Cerca» holds (the rule is PieceSearch's)

    /// <summary>The celebration the moments are filtered by (kept while Ripieno is open, as in the WPF page); null = every moment.</summary>
    private static string? _celebration;

    /// <summary>The page, to put in the window's <see cref="PageHost"/>.</summary>
    public Control View => _frame;

    /// <summary>Back to the Liturgia, when the page was opened from there (null = no button).</summary>
    public Action? BackToLiturgy
    {
        get => _backToLiturgy;
        set { _backToLiturgy = value; _liturgy.IsVisible = value != null; }
    }
    private Action? _backToLiturgy;

    /// <summary>
    /// «Nuovo brano…»: the window opens «Scrivi» on an empty score that saves in the folder given and, at «Fatto ›», calls
    /// back with the music written (30 Nov 2026, user: «al posto di importare fa nuovo»). Null = no button.
    /// </summary>
    public Action<string, Func<string, Task>>? WriteNew { get; set; }

    /// <summary>«Modifica nell'Editor partiture» of the canto editor: the window opens «Scrivi» on the music file, «Fatto ›» calls back with it.</summary>
    public Action<string, Func<string, Task<string?>>>? EditInScrivi { get; set; }

    /// <summary>The music written in «Scrivi» set up as a canto, as an imported file (the canto editor opens on it).</summary>
    public Task TakeWritten(string music) => Import(music);

    private Action<string>? _reading;   // the Partitura waits for a piece to read: a tile touched goes there
    private Action? _readingCancelled;

    /// <summary>
    /// «Apri da leggere…» of the Partitura (30 Nov 2026, user: «fa come in canti se no non si sa cosa sta facendo»): the same
    /// moments and folders, a piece touched is handed to <paramref name="read"/> instead of the canto editor.
    /// </summary>
    public void PickToRead(Action<string> read, Action cancelled)
    {
        _reading = read;
        _readingCancelled = cancelled;
        DrawMoments(_moment);
    }

    /// <summary>Back to the page's own use (opened from the console, the Liturgia).</summary>
    public void StopPicking()
    {
        if (_reading == null) return;
        _reading = null;
        _readingCancelled = null;
        DrawMoments(_moment);
    }

    /// <param name="back">Back to the organ («‹ Torna all'organo»).</param>
    public CantiPage(OrganSession session, Action back)
    {
        _session = session;
        _back = back;
        _liturgy = Look.Classic(L.T("‹ Liturgia"), clicked: () => BackToLiturgy?.Invoke());
        ToolTip.SetTip(_liturgy, CantiFolders.BackTip);
        _liturgy.IsVisible = false;
        _toFixButton = Look.Classic("", clicked: () => DrawMoments(CantiFolders.ToFixEverywhere));
        ToolTip.SetTip(_toFixButton, CantiFolders.ToFixEverywhereTip);
        _toFixButton.FontSize = 16;
        _toFixButton.MinHeight = 44;
        _toFixButton.HorizontalAlignment = HorizontalAlignment.Stretch;
        _toFixButton.Margin = new Thickness(0, 10, 0, 0);
        _toFixButton.IsVisible = false;
        _tidy = Look.Classic(CantiFolders.TidyText, clicked: () => _ = Tidy());
        ToolTip.SetTip(_tidy, CantiFolders.TidyTip);
        _tidy.HorizontalAlignment = HorizontalAlignment.Stretch;
        _tidy.MinHeight = 40;
        _tidy.IsVisible = false;
        _main.Children.Add(MomentsColumn());
        var right = CantiColumn();
        Grid.SetColumn(right, 1);
        _main.Children.Add(right);
        // In the frame over the console with the WPF page's own margins (the frame has none)
        _frame.Child = _page = _main;
        // A window made narrower or wider: as many columns of moments as now fit
        _main.PropertyChanged += (_, e) =>
        {
            if (e.Property != Visual.BoundsProperty || Math.Abs(_main.Bounds.Width - _laidOutWidth) < 1) return;
            _laidOutWidth = _main.Bounds.Width;
            if (_moments.Columns != CantiFolders.MomentColumns(_shownMoments.Count, Width)) DrawMoments(_moment);
        };
    }

    /// <summary>The page's width, as the WPF page's ActualWidth (until it is laid out: the window's, less the frame's margins).</summary>
    private double Width => _main.Bounds.Width > 0 ? _main.Bounds.Width : (Owner?.Bounds.Width ?? PageHost.ReferenceWidth) - 82;

    private Window? Owner => TopLevel.GetTopLevel(_frame) as Window;

    /// <summary>Shows <paramref name="moment"/> (by its name or one of its folder names), else the one shown before or the first with cantos.</summary>
    public void Show(string? moment) => FillMoments(moment != null ? CantoLibrary.CatalogueName(moment) : _moment, changed: false);

    // ------------------------------------------------------------------ moments

    private Control MomentsColumn()
    {
        var head = new StackPanel { Margin = new Thickness(0, 0, 0, 6) };
        head.Children.Add(new TextBlock { Text = L.T("Momenti"), FontSize = 20, FontFamily = Look.Display, Foreground = Look.Ink });
        head.Children.Add(_archive);
        // While cantos still lie in the old moment folders: «Sistema l'archivio…» (ArchiveTidy, the owner)
        head.Children.Add(_tidy);
        // 18 Dec 2026, user: the archive is only the one of Impostazioni › Cartelle, not changed from here (no «Cartella dei canti…»)
        // 7 Nov 2026, user: a filter by celebration as in the Liturgia (Domenica…), its moments in the order of the rite
        var filter = Look.ClassicCombo(double.NaN, 40);
        filter.Height = double.NaN;
        filter.Margin = new Thickness(0, 8, 0, 0);
        filter.FontSize = 15;
        filter.HorizontalAlignment = HorizontalAlignment.Stretch;
        ToolTip.SetTip(filter, CantiFolders.FilterTip);
        var names = CantiFolders.Filters;
        foreach (string name in names) filter.Items.Add(L.T(name));
        filter.SelectedIndex = Math.Max(0, names.ToList().IndexOf(_celebration ?? CantiFolders.AllMoments));
        filter.SelectionChanged += (_, _) =>
        {
            _celebration = filter.SelectedIndex > 0 ? names[filter.SelectedIndex] : null;
            ReadMoments();
            DrawMoments(_moment);
        };
        head.Children.Add(filter);
        head.Children.Add(_toFixButton);
        DockPanel.SetDock(head, Dock.Top);
        // 14 Nov 2026, user: shrunk to fit the moments were too small; full size, and the column scrolls
        var column = new DockPanel { Margin = new Thickness(28, 22, 18, 18) };
        column.Children.Add(head);
        column.Children.Add(new ScrollViewer { Content = _moments, Margin = new Thickness(0, 12, 0, 0), AllowAutoHide = false });
        _moments.Width = 254;
        _moments.HorizontalAlignment = HorizontalAlignment.Left;
        return column;
    }

    /// <summary>The archive read again (after «Elimina», «Momenti…», an import, the editor), then the moments and <paramref name="select"/>.</summary>
    /// <remarks>
    /// 20 Dec 2026, user: the server archive opened slowly since the tags. Opening the page (<paramref name="changed"/>
    /// false) shows at once what this PC's index already knows (CantoLibrary.Known) and reads the archive off the UI thread
    /// behind it, drawn again only if something differs; after a change, or the first time on this PC, the reading waits
    /// with the busy bar (shown only when it lasts), so the list is never the one of before the change.
    /// 20 Dec 2026, user: the first time the page looked empty for ten seconds, «non si sa cosa stia facendo»: with
    /// nothing known yet the list says the index is being built (the bar needs the window, not there yet at the first
    /// Show), and every reading says so under the archive's path.
    /// </remarks>
    private void FillMoments(string? select, bool changed = true)
    {
        _root = CantiFolders.PrepareRoot(_session.Settings);
        _archive.Text = _root ?? CantiFolders.NoArchive;
        if (_root is not { } root) { _all = []; _loose = []; DrawAll(select); return; }
        var known = CantoLibrary.Known(root);
        if (known == null) ShowBuildingIndex();
        else if (!changed) { _all = known; DrawAll(select); }
        _ = ReadArchive(root, select, wait: changed || known == null);
    }

    /// <summary>The page while the index is built the first time on this PC: no moments yet, the list says why.</summary>
    private void ShowBuildingIndex()
    {
        _all = [];
        _loose = [];
        _shownMoments = [];
        _toFixButton.IsVisible = false;
        _moments.Children.Clear();
        _title.Text = L.T("Canti");
        _list.Child = Body(CantiFolders.BuildingIndexText, 18, wrap: true);
    }

    private int _archiveReads;   // the latest reading of the archive: an older one that ends later is not shown

    private async Task ReadArchive(string root, string? select, bool wait)
    {
        int reading = ++_archiveReads;
        _archive.Text = root + "\n" + WaitTexts.Line(WaitTexts.ReadingArchive);
        IReadOnlyList<CantoTagged>? fresh = null;
        IReadOnlyList<string> loose = [];
        try
        {
            if (wait) await TouchChoice.WhileBusy(Owner, WaitTexts.ReadingArchive, _ => { fresh = CantoLibrary.All(root); loose = CantiFolders.AllLooseFiles(fresh, root); });   // after a change: a walk of its own, never one begun before it
            else
            {
                fresh = await CantoLibrary.Walk(root);
                loose = await Task.Run(() => CantiFolders.AllLooseFiles(fresh, root));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AudioLoadLog.AppendError("archivio dei canti non letto", ex);
        }
        if (reading != _archiveReads || root != _root) return;
        _archive.Text = root;
        _looseRead = true;
        if (fresh == null) { if (wait) DrawAll(select); return; }
        if (!wait && !(_moment == CantiFolders.ToFixEverywhere && _toFix.Count == 0) && CantoLibrary.SameIndex(fresh, _all) && loose.SequenceEqual(_loose)) return;
        _all = fresh;
        _loose = loose;
        DrawAll(wait ? select : _moment);
    }

    private void DrawAll(string? select)
    {
        _tidy.IsVisible = CantiFolders.NeedsTidy(_all);
        ReadMoments();
        DrawMoments(select);
    }

    /// <summary>The moments on the left counted again: the archive, the celebration or «Brani d'organo» changed.</summary>
    private void ReadMoments()
    {
        _shownMoments = _root == null ? [] : CantiFolders.Moments(_all, _root, _celebration);
        _toFix = _root == null ? [] : CantiFolders.ToFix(_all, _root, _loose);
    }

    /// <summary>The moments' buttons with <paramref name="select"/> lit (not among them = the first that has cantos), then its cantos.</summary>
    private void DrawMoments(string? select)
    {
        _moments.Children.Clear();
        bool toFix = select == CantiFolders.ToFixEverywhere && (_toFix.Count > 0 || !_looseRead);
        _toFixButton.IsVisible = _toFix.Count > 0;
        _toFixButton.Content = CantiFolders.MomentLabel(new CantiMoment(CantiFolders.ToFixEverywhere, _toFix.Count));
        Look.Lit(_toFixButton, toFix);
        if (_root == null) { ShowMoment(null); return; }
        var moments = _shownMoments;
        static bool Same(string a, string b) => string.Equals(a, b, StringComparison.CurrentCultureIgnoreCase);
        if (!toFix && select != null && !moments.Any(m => Same(m.Name, select))) select = null;
        select ??= (moments.FirstOrDefault(m => m.Count > 0) ?? moments.FirstOrDefault())?.Name;
        int columns = CantiFolders.MomentColumns(moments.Count, Width);
        int rows = CantiFolders.MomentRows(moments.Count, columns);
        _moments.Columns = columns;
        _moments.Rows = rows;
        _moments.Width = columns == 1 ? 254 : columns * CantiFolders.MomentCellWidth;
        _main.ColumnDefinitions[0].Width = new GridLength((columns == 1 ? 300 : columns * CantiFolders.MomentCellWidth + 46) + 20);   // + the scroll bar
        // Read down each column, as the Liturgia's list: the grid fills by rows, so the moments are placed column by column
        var cells = new Control[rows * columns];
        for (int k = 0; k < cells.Length; k++) cells[k] = new Border();
        for (int k = 0; k < moments.Count; k++)
        {
            string name = moments[k].Name;
            // The moment shown is a «Primary» button (brass, text centred), the others plain; 16 type, 44 high
            bool on = select != null && Same(name, select);
            var button = Look.Classic(CantiFolders.MomentLabel(moments[k]), primary: on, clicked: () => DrawMoments(name));
            button.FontSize = 16;
            button.MinHeight = 44;
            button.HorizontalAlignment = HorizontalAlignment.Stretch;
            button.VerticalAlignment = VerticalAlignment.Stretch;
            if (!on) button.HorizontalContentAlignment = HorizontalAlignment.Left;
            button.Margin = new Thickness(0, 0, 6, 6);
            cells[CantiFolders.MomentCell(k, rows, columns)] = button;
        }
        foreach (var cell in cells) _moments.Children.Add(cell);
        ShowMoment(select);
    }

    // ------------------------------------------------------------------ cantos of a moment

    private Control CantiColumn()
    {
        // The buttons on the right of the title, as the WPF page: «Importa un brano…» and «‹ Liturgia» when opened from there
        var import = Look.Classic(L.T("Importa un brano…"), primary: true, clicked: () => _ = Import(null));
        ToolTip.SetTip(import, CantiFolders.ImportTip);
        import.MinHeight = 44;
        import.MinWidth = 200;
        import.Margin = new Thickness(10, 0, 0, 0);
        _liturgy.MinHeight = 44;
        _liturgy.MinWidth = 140;
        _liturgy.Margin = new Thickness(10, 0, 0, 0);
        var write = Look.Classic(L.T("Nuovo brano…"), clicked: WriteNewPiece);
        ToolTip.SetTip(write, L.T("Scrivi un brano da zero, con le tastiere dell'organo o con il mouse, come in MuseScore"));
        write.MinHeight = 44;
        write.MinWidth = 160;
        write.Margin = new Thickness(10, 0, 0, 0);
        // 11 Dec 2026, user: «in alto da filtrare solo i preferiti» (the switch is FavouriteCanti's, shared with «Scegli canto…»)
        var favourites = Look.Classic(FavouriteCanti.FilterText);
        favourites.Click += (_, _) =>
        {
            FavouriteCanti.OnlyFavourites = !FavouriteCanti.OnlyFavourites;
            Look.Lit(favourites, FavouriteCanti.OnlyFavourites);
            ShowMoment(_moment);
        };
        Look.Lit(favourites, FavouriteCanti.OnlyFavourites);
        ToolTip.SetTip(favourites, FavouriteCanti.FilterTip);
        favourites.MinHeight = 44;
        favourites.Margin = new Thickness(0, 0, 10, 8);
        // 19 Dec 2026: with hundreds of organ pieces in the one folder, the cantos alone at a touch (the switch is CantiFolders')
        var organ = Look.Classic(CantiFolders.OrganPiecesText);
        organ.Click += (_, _) =>
        {
            CantiFolders.ShowOrganPieces = !CantiFolders.ShowOrganPieces;
            Look.Lit(organ, CantiFolders.ShowOrganPieces);
            ReadMoments();
            DrawMoments(_moment);
        };
        Look.Lit(organ, CantiFolders.ShowOrganPieces);
        ToolTip.SetTip(organ, CantiFolders.OrganPiecesTip);
        organ.MinHeight = 44;
        organ.Margin = new Thickness(0, 0, 10, 8);
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
        DockPanel.SetDock(_liturgy, Dock.Right);
        DockPanel.SetDock(import, Dock.Right);
        DockPanel.SetDock(write, Dock.Right);
        head.Children.Add(_liturgy);
        head.Children.Add(import);
        head.Children.Add(write);
        head.Children.Add(_title);
        var hint = new TextBlock { Text = CantiFolders.Hint, FontSize = 12, FontFamily = Look.Body, Foreground = Look.Muted, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) };
        // «Cerca» (the shared box, 18 Dec 2026): the cantos of every moment of the archive that match on any field
        var search = SearchBox.Create(_search, typed =>
        {
            _search = typed;
            ShowMoment(_moment);
        }, focus: false);
        search.Margin = new Thickness(0, 0, 10, 8);
        // What narrows the list stands in one row under the title: «Cerca», «Solo preferiti», «Brani d'organo» (on a
        // narrow page the two switches go under the box: beside the title they pushed it off the screen)
        var filters = new WrapPanel { Margin = new Thickness(0, 0, 0, 4), Children = { search, favourites, organ } };
        DockPanel.SetDock(head, Dock.Top);
        DockPanel.SetDock(filters, Dock.Top);
        DockPanel.SetDock(hint, Dock.Bottom);
        var column = new DockPanel { Margin = new Thickness(10, 22, 28, 18) };
        column.Children.Add(head);
        column.Children.Add(filters);
        column.Children.Add(hint);
        column.Children.Add(_list);
        return column;
    }

    private void ShowMoment(string? moment)
    {
        _moment = moment;
        _title.Text = moment == null ? L.T("Canti") : CantiFolders.MomentTitle(moment);
        ToolTip.SetTip(_title, _title.Text);
        if (moment == null || _root is not { } root)
        {
            _list.Child = Body(CantiFolders.ChooseArchiveText, 18, wrap: true);
            return;
        }
        var panel = new StackPanel();
        if (_reading != null) panel.Children.Add(ReadingBar());
        bool Starred(CantiPiece c) => FavouriteCanti.Is(_session.Settings, c.Path);
        string[] words = PieceSearch.Words(_search);
        if (words.Length > 0)
        {
            // «Cerca» filled: the matching cantos of the whole archive under their moments (with «Solo preferiti» only the starred ones)
            var found = CantiFolders.Found(_all, words).Where(c => !FavouriteCanti.OnlyFavourites || Starred(c)).ToList();
            panel.Children.Add(Section(PieceSearch.FoundHeading(found.Count), Look.Brass));
            panel.Children.Add(found.Count == 0 ? Note(PieceSearch.NoneFound(_search)) : Tiles(found));
        }
        else
        {
            var listing = moment == CantiFolders.ToFixEverywhere ? new CantiListing([], _toFix) : CantiFolders.ListFor(_all, root, moment);
            if (FavouriteCanti.OnlyFavourites)
            {
                // «Solo preferiti»: the starred cantos of the moment, nothing else
                var favourites = (moment == CantiFolders.ToFixEverywhere ? listing.Loose : listing.Confirmed).Where(Starred).ToList();
                panel.Children.Add(Section(CantiFolders.FavouritesHeading(favourites.Count), Look.Brass));
                panel.Children.Add(favourites.Count == 0 ? Note(FavouriteCanti.NoneHere) : Tiles(favourites));
            }
            else if (listing.Empty)
            {
                _list.Child = HowToImport(moment);
                return;
            }
            else
            {
                if (moment != CantiFolders.ToFixEverywhere) panel.Children.Add(Section(L.F("Confermati ({0})", listing.Confirmed.Count), Look.Brass));
                if (moment != CantiFolders.ToFixEverywhere) panel.Children.Add(listing.Confirmed.Count == 0 ? Note(CantiFolders.NoConfirmed) : Tiles(listing.Confirmed));
                if (listing.Loose.Count > 0)
                {
                    panel.Children.Add(Section(L.F("Da sistemare ({0})", listing.Loose.Count), Look.Danger));
                    panel.Children.Add(Tiles(listing.Loose));
                }
            }
        }
        // 7 Nov 2026, user: with 41 pieces the shrunk list was unreadable; the tiles keep their size and the list scrolls
        _list.Child = new ScrollViewer { Content = panel, Padding = new Thickness(0, 0, 8, 0), AllowAutoHide = false };
    }

    /// <summary>The Partitura waits for a piece: what to touch, and «Annulla».</summary>
    private DockPanel ReadingBar()
    {
        var bar = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
        var cancel = Look.Classic(L.T("Annulla"), clicked: () => { var c = _readingCancelled; StopPicking(); c?.Invoke(); });
        cancel.MinHeight = 48;
        cancel.MinWidth = 140;
        DockPanel.SetDock(cancel, Dock.Right);
        bar.Children.Add(cancel);
        bar.Children.Add(Body(L.T("Tocca il canto o il brano da leggere in Partitura: l'organo non suona, la partitura segue quello che suoni tu."), 17, Look.Brass, wrap: true));
        return bar;
    }

    /// <summary>The star beside a confirmed canto; with «Solo preferiti» on, one taken out leaves the list.</summary>
    private Button StarButton(string path) => FavouriteStar.Button(_session.Settings, path, now =>
    {
        if (!FavouriteCanti.OnlyFavourites || now) return false;
        ShowMoment(_moment);
        return true;
    });

    /// <summary>An empty moment: the steps written large, the import button after the first one.</summary>
    private Control HowToImport(string moment)
    {
        var (heading, steps, importText, note) = CantiFolders.HowToImport(moment);
        var panel = new StackPanel { MaxWidth = 760, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 10, 0, 0) };
        var head = Body(heading, 20, wrap: true);
        head.Margin = new Thickness(0, 0, 0, 16);
        panel.Children.Add(head);
        for (int i = 0; i < steps.Length; i++)
        {
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
            var number = new TextBlock { Text = (i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture), FontSize = 26, Width = 40, Foreground = Look.Brass, FontFamily = Look.Display };
            row.Children.Add(number);
            var step = Body(steps[i], 17, wrap: true);
            step.VerticalAlignment = VerticalAlignment.Center;
            row.Children.Add(step);
            panel.Children.Add(row);
            if (i == 0)
            {
                var import = Look.Classic(importText, primary: true, clicked: () => _ = Import(null));
                import.FontSize = 18;
                import.MinHeight = 60;
                import.MinWidth = 360;
                import.HorizontalAlignment = HorizontalAlignment.Left;
                import.Margin = new Thickness(40, 2, 0, 18);
                panel.Children.Add(import);
            }
        }
        panel.Children.Add(Note(note));
        return new ScrollViewer { Content = panel };
    }

    /// <summary>Text of the page in the WPF program's type (Segoe UI), ink unless told.</summary>
    private static TextBlock Body(string text, double size, IBrush? colour = null, bool wrap = false) => new()
    {
        Text = text, FontSize = size, FontFamily = Look.Body, Foreground = colour ?? Look.Ink, TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap,
    };

    private static TextBlock Section(string text, IBrush colour) =>
        new() { Text = text, FontSize = 18, FontFamily = Look.Body, FontWeight = FontWeight.SemiBold, Foreground = colour, Margin = new Thickness(0, 6, 0, 8) };

    private static TextBlock Note(string text)
    {
        var note = Body(text, 15, Look.Muted, wrap: true);
        note.Margin = new Thickness(0, 0, 0, 12);
        return note;
    }

    /// <summary>A tile of the list (WPF): a plain button 340 wide, 52 high, whose text is left-aligned and may take two lines.</summary>
    private static Button Tile(Control content, Action clicked)
    {
        var button = Look.Classic(content, clicked: clicked);
        button.Width = 340;
        button.MinHeight = 52;
        button.HorizontalContentAlignment = HorizontalAlignment.Left;
        button.Padding = new Thickness(12, 4);
        return button;
    }

    /// <summary>One tile per canto; a confirmed one opens in the editor (and has its «Momenti…»), a loose one is imported; both can be removed.</summary>
    private Control Tiles(IEnumerable<CantiPiece> items)
    {
        var stack = new StackPanel { Margin = new Thickness(0, 0, 0, 12) };
        foreach (var group in items.GroupBy(i => i.Group))
        {
            if (group.Key.Length > 0)
            {
                var name = Body(CantiFolders.FolderShown(group.Key), 14, Look.Muted);
                name.Margin = new Thickness(0, 4, 0, 6);
                stack.Children.Add(name);
            }
            var wrap = new WrapPanel();
            foreach (var item in group)
            {
                var text = new StackPanel();
                text.Children.Add(new TextBlock { Text = (item.Confirmed && !item.ToFix ? "✓ " : "") + item.Title, FontSize = 16, TextWrapping = TextWrapping.Wrap });   // the whole title, on two lines if needed
                // Second line: a loose file's kind, an organ piece's form and collection, «da rivedere» for a canto sent back
                string under = item.ToFix ? CantiFolders.ToFixNote : item.Confirmed ? item.Detail : item.Kind;
                if (under.Length > 0) text.Children.Add(new TextBlock { Text = under, FontSize = 11, Foreground = Look.Muted, TextTrimming = TextTrimming.CharacterEllipsis });
                string path = item.Path;
                bool confirmed = item.Confirmed;
                var button = Tile(text, () =>
                {
                    if (_reading is { } read) { _reading = null; _readingCancelled = null; read(path); }
                    else if (confirmed) Edit(path, null);
                    else _ = Import(path);
                });
                ToolTip.SetTip(button, path);
                // 14 Nov 2026, user: pieces not wanted can be removed, «Da sistemare» and confirmed alike
                var remove = Look.Classic(new TextBlock { Text = "", FontFamily = Look.Icons, FontSize = 16 }, clicked: () => _ = Remove(path));
                remove.MinWidth = 52;
                remove.MinHeight = 52;
                remove.Padding = new Thickness(0);
                ToolTip.SetTip(remove, CantiFolders.RemoveTip);
                var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Margin = new Thickness(0, 0, 14, 8), Children = { button } };
                if (confirmed)
                {
                    row.Children.Add(StarButton(path));
                    // The moments a confirmed canto is sung at are tags inside it: changed here without opening it
                    var moments = Look.Classic(CantiFolders.MomentsText, clicked: () => _ = ChooseMoments(path));
                    moments.MinHeight = 52;
                    moments.Padding = new Thickness(12, 0);
                    ToolTip.SetTip(moments, CantiFolders.MomentsTip);
                    row.Children.Add(moments);
                    // 21 Dec 2026, user: a confirmed canto with something to look at again goes back «Da sistemare», and back
                    bool toFix = item.ToFix;
                    var mark = Look.Classic(toFix ? CantiFolders.ConfirmText : CantiFolders.ToFixText, clicked: () => _ = SetToFix(path, !toFix));
                    mark.MinHeight = 52;
                    mark.Padding = new Thickness(12, 0);
                    ToolTip.SetTip(mark, toFix ? CantiFolders.ConfirmTip : CantiFolders.ToFixTip);
                    row.Children.Add(mark);
                }
                row.Children.Add(remove);
                wrap.Children.Add(row);
            }
            stack.Children.Add(wrap);
        }
        return stack;
    }

    // ------------------------------------------------------------------ bin, moments, «Sistema l'archivio»

    private async Task Remove(string path)
    {
        var (title, text, yes, no) = CantiFolders.RemoveQuestion(path);
        if (!await TouchChoice.Confirm(Owner, title, text, yes, no)) return;
        if (CantiFolders.Remove(_session.Settings, path) is { } error) await TouchChoice.Tell(Owner, L.T("Non riesco a eliminare il brano"), error);
        FillMoments(_moment);
    }

    /// <summary>«Momenti…»: the same box as the editor's, written into the canto at once (CantoLibrary.SetMoments, the owner).</summary>
    private async Task ChooseMoments(string path)
    {
        if (await CantoMomentsBox.Ask(Owner, CantoLibrary.TitleOf(path), CantoLibrary.MomentsOf(_session.Settings, path), CantoLibrary.SeasonOf(_session.Settings, path)) is not { } chosen) return;
        if (CantoLibrary.SetMoments(_session.Settings, path, chosen.Moments, chosen.Season) is { } error) await TouchChoice.Tell(Owner, L.T("Non riesco a scrivere i momenti"), error);
        FillMoments(_moment);
    }

    /// <summary>«Da sistemare» / «Confermato» on a confirmed canto: the mark written into it (CantoLibrary.SetToFix, the owner).</summary>
    private async Task SetToFix(string path, bool on)
    {
        if (CantoLibrary.SetToFix(path, on) is { } error) await TouchChoice.Tell(Owner, L.T("Non riesco a scrivere nel canto"), error);
        FillMoments(_moment);
    }

    /// <summary>«Sistema l'archivio…»: the dry run, the question with what goes and what stays, then the move (ArchiveTidy, the owner).</summary>
    private async Task Tidy()
    {
        if (_root is not { } root) return;
        try
        {
            TidyPlan? plan = null;
            await TouchChoice.WhileBusy(Owner, CantiFolders.TidyText, _ => plan = ArchiveTidy.Plan(root));
            var (title, text, yes, no) = CantiFolders.TidyQuestion(plan!);
            if (!await TouchChoice.Confirm(Owner, title, text, yes, no)) return;
            TidyOutcome? outcome = null;
            await TouchChoice.WhileBusy(Owner, CantiFolders.TidyText, _ => outcome = ArchiveTidy.Apply(plan!));
            var (doneTitle, doneText) = CantiFolders.TidyDone(outcome!);
            await TouchChoice.Tell(Owner, doneTitle, doneText);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AudioLoadLog.AppendError("archivio non sistemato", ex);
            await TouchChoice.Tell(Owner, L.T("Non riesco a sistemare l'archivio"), ex.Message);
        }
        FillMoments(_moment);
    }

    // ------------------------------------------------------------------ import and edit

    /// <summary>The moment shown, as a new canto gets it; null where the list shown is of no moment.</summary>
    private string? MomentToGive => _moment is { Length: > 0 } moment && moment != CantiFolders.ToFixEverywhere ? moment : null;

    /// <summary>
    /// A file read into a canto (<paramref name="file"/> = one of «Da sistemare», null = chosen now): it goes in the
    /// archive's one folder (<see cref="CantiFolders.TargetFor"/>), then the canto editor opens on the music read - or,
    /// for a canto already confirmed (copied, or a «Solo musica» saved at once), the list again; one that says no moment
    /// gets the moment shown.
    /// </summary>
    private async Task Import(string? file)
    {
        if (_root is not { } root)
        {
            var (title, text) = CantiFolders.NoArchiveToImport;
            await TouchChoice.Tell(Owner, title, text);
            return;
        }
        if (Owner is not { } owner) return;
        string target = CantiFolders.TargetFor(file, root);
        string? brought = await ImportScore(owner, target, file);
        if (brought == null) return;
        if (brought.EndsWith(Ripieno.Player.Engine.Liturgy.CantoPackage.Extension, StringComparison.OrdinalIgnoreCase))
        {
            if (MomentToGive is { } moment && CantoLibrary.MomentsOf(_session.Settings, brought).Count == 0
                && CantoLibrary.SetMoments(_session.Settings, brought, [moment]) is { } error)
                await TouchChoice.Tell(Owner, L.T("Non riesco a scrivere i momenti"), error);
            FillMoments(_moment);
        }
        else Edit(brought, target, Ripieno.Player.Engine.Liturgy.Canto.Beside(brought)?.MusicOnly == true);
    }

    /// <summary>«Nuovo brano…»: «Scrivi» on an empty score saved where an import would go.</summary>
    private void WriteNewPiece()
    {
        if (WriteNew != null && _root is { } root) WriteNew(root, TakeWritten);
    }

    /// <summary>
    /// The one hook to the score import flow (<see cref="ScoreImportFlow"/>).
    /// Returns the path to go on with: a .cantoRipieno already saved in <paramref name="targetFolder"/>, or the music to set
    /// up in the canto editor; null when nothing was imported.
    /// </summary>
    private Task<string?> ImportScore(Window owner, string targetFolder, string? file)
        => ScoreImportFlow.Run(owner, targetFolder, file, _session.Settings);

    /// <summary>The canto editor in place of the page; when it closes the lists come back up to date.</summary>
    private void Edit(string path, string? saveFolder, bool wholePiece = false)
    {
        if (_editor != null) return;
        var item = CantiFolders.ItemFor(MomentToGive, path);
        // Opened from «Cerca» while another moment is shown: the canto's moment is its own main one (19 Dec 2026:
        // a hymn of the Ingresso found from «Gloria» was tried in one pass). CantoLibrary.MomentOf, the owner
        if (CantoLibrary.MomentOf(_session.Settings, path) is { } own) item.Moment = own;
        try
        {
            _editor = new CantoEditorPage(_session, item, saveFolder, CloseEditor);
            _editor.Editing.OpenInScrivi = EditInScrivi;
            if (wholePiece) _editor.Editing.WholePiece();
            // A new canto is of the moment shown until «Momenti» says otherwise (the tag is saved with it)
            if (MomentToGive is { } shown && _editor.Editing.Moments.Count == 0) _editor.Editing.Canto.SetMoments([shown]);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or System.Xml.XmlException)
        {
            AudioLoadLog.AppendError("canto non aperto", ex);
            _ = TouchChoice.Tell(Owner, L.T("Non riesco a leggere il brano"), ex.Message);
            return;
        }
        _frame.Child = _editor.View;
    }

    /// <summary>
    /// A confirmed canto chosen in the Editor partiture's «Apri…»: its editor opens here and sends the music to the Editor
    /// partiture, as its «Modifica nell'Editor partiture» does (the saves go back into the canto).
    /// </summary>
    public void EditInScoreEditor(string canto)
    {
        if (_editor != null) CloseEditor();
        Edit(canto, null);
        if (_editor?.Editing is { CanOpenInScrivi: true } editing) _ = editing.SendToScrivi();
    }

    /// <summary>The comparison walk (--confronto): the editor opened on a confirmed canto (null = not opened), then closed.</summary>
    internal CantoEditorPage? EditForComparison(string path)
    {
        Edit(path, null);
        return _editor;
    }

    internal void CloseEditorForComparison() => CloseEditor();

    /// <summary>Before the page goes away (another organ, Ripieno closed): the canto open with changes asks as its «Chiudi» does. False = stay.</summary>
    internal async Task<bool> CanLeave() => _editor is not { Editing.Dirty: true } editor || await editor.Close();

    private void CloseEditor()
    {
        _editor = null;
        _frame.Child = _page;
        FillMoments(_moment);
    }
}
