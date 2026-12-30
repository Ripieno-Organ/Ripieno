using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Ripieno.Player;
using Ripieno.Player.Services;
using Ripieno.Player.Views;

namespace Ripieno.Avalonia.Pages;

/// <summary>What the picker is for: one file, several files, a folder, or where a file is saved and its name.</summary>
internal enum PickMode { Open, OpenMany, Folder, Save }

/// <summary>
/// One request to the picker. <see cref="Root"/> = the song archive (its top shows the moments as the Canti do);
/// <see cref="Kinds"/> = what the files end with (".wav", "*.organ"; for <see cref="PickMode.Folder"/> only what the folders
/// count, no file shown; empty = no count);
/// <see cref="AllInArchive"/> = inside the archive the loose music too; <see cref="Name"/> = the name proposed when saving
/// (with its extension); <see cref="Favourites"/> = where the favourites are kept: each file gets its star and the
/// picker its «Solo preferiti» (the song bar; <see cref="FavouriteCanti"/> is their owner).
/// </summary>
internal sealed record PickRequest(string Title, PickMode Mode, IReadOnlyCollection<string> Kinds)
{
    public string? Root { get; init; }
    public string? Start { get; init; }
    public bool AllInArchive { get; init; }
    public string? Name { get; init; }
    public string? Hint { get; init; }
    /// <summary>The hint while the folder open is <see cref="Root"/> or inside it; elsewhere it would not be true.</summary>
    public string? RootHint { get; init; }
    public PlayerSettings? Favourites { get; init; }
}

/// <summary>
/// THE way Ripieno chooses a file or a folder, instead of the system's file dialog (15 Nov 2026, user: scrolling that
/// dialog like a tablet risks dragging a folder into another; 5 Dec 2026, user: «tutte le volte che si apre o salva un
/// file in Ripieno usare la stessa modalità di canti»). Big tiles: folders first (framed in brass, with how many files
/// they hold), then the files of the kinds asked; «‹ Indietro» goes up, «Cartelle del PC» reaches the disks and the usual
/// folders, «Archivio dei canti» its moments in the order of the Mass. What it reads is <see cref="PieceFolders"/>;
/// nothing can be moved, renamed or deleted from here (a new folder can be made when choosing a folder or saving).
/// Not here: the organs to import and the standard folders (caches, organs, recordings) are chosen in the system's window
/// (<see cref="SystemFilePicker"/>).
/// </summary>
internal static class TouchFilePicker
{
    /// <summary>A piece to play from the song bar: the file chosen, or null.</summary>
    public static Task<string?> Ask(Window? owner, string title, string root, string? start, IReadOnlyCollection<string> extensions, PlayerSettings? favourites = null) =>
        Open(owner, new PickRequest(title, PickMode.Open, extensions) { Root = root, Start = start, Hint = PieceFolders.Hint, Favourites = favourites });

    /// <summary>One file (or, for <see cref="PickMode.Folder"/>, the folder; for <see cref="PickMode.Save"/>, the path to write), or null.</summary>
    public static async Task<string?> Open(Window? owner, PickRequest request) =>
        await Show(owner, request) is [var first, ..] ? first : null;

    /// <summary>The files chosen (one or more for <see cref="PickMode.OpenMany"/>), or null when left.</summary>
    public static async Task<IReadOnlyList<string>?> Show(Window? owner, PickRequest request)
    {
        var folders = new PieceFolders(request.Root, request.Kinds, request.AllInArchive, byMoments: request.Mode is PickMode.Open or PickMode.OpenMany);
        // The archive by moments is read before the page is drawn, off the screen's thread with «Leggo l'archivio dei
        // canti…» (21 Dec 2026, user: «Suona MIDI…» froze the screen while the server archive was read)
        if (folders.NeedsArchive)
        {
            try { await TouchChoice.WhileBusy(owner, WaitTexts.ReadingArchive, _ => folders.ReadArchive()); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { AudioLoadLog.AppendError("archivio dei canti non letto", ex); }
        }
        return await TouchBox.Show<IReadOnlyList<string>?>(owner, done =>
        {
            // The network folders chosen from here come back among the PC's places next time
            Action<IReadOnlyList<string>?> chosen = files => { if (files != null) NetworkPlaces.Remember(files); done(files); };
            // As the WPF picker: nine tenths of the window, at least 900 x 640
            double width = Math.Max(900, (owner?.Bounds.Width ?? 1000) * 0.9), height = Math.Max(640, (owner?.Bounds.Height ?? 700) * 0.9);
            return Create(request, folders, folders.StartAt(request.Start), chosen, owner, width, height);
        }, null);
    }

    /// <summary>The song bar's picker open on <paramref name="folder"/> (null = the PC's places): what the shots draw.</summary>
    public static Control Create(string title, PieceFolders folders, string? folder, Action<string> choose, Action cancel, double width = 1152, double height = 648, PlayerSettings? favourites = null) =>
        Create(new PickRequest(title, PickMode.Open, []) { Hint = PieceFolders.Hint, Favourites = favourites }, folders, folder,
            files => { if (files is [var f, ..]) choose(f); else cancel(); }, null, width, height);

    internal static Control Create(PickRequest request, PieceFolders folders, string? folder, Action<IReadOnlyList<string>?> done, Window? owner, double width, double height)
    {
        var frame = TouchBox.Frame(new Panel(), width);
        frame.Height = height;
        frame.Padding = new Thickness(26, 22, 26, 18);
        var state = new State(request, folders, done, owner) { Name = request.Name ?? "" };
        state.Show = at => frame.Child = Page(state, at);
        state.Show(folder);
        return frame;
    }

    /// <summary>What lives while the picker is open: the request, the files ticked, the name typed, how to redraw.</summary>
    private sealed class State(PickRequest request, PieceFolders folders, Action<IReadOnlyList<string>?> done, Window? owner)
    {
        public PickRequest Request => request;
        public PieceFolders Folders => folders;
        public Action<IReadOnlyList<string>?> Done => done;
        public Window? Owner => owner;
        public Action<string?> Show { get; set; } = _ => { };
        public List<string> Ticked { get; } = [];
        public bool Many { get; set; }
        public string Name { get; set; } = "";
        /// <summary>What «Cerca» holds; kept while the picker goes from folder to folder.</summary>
        public string Search { get; set; } = "";
        /// <summary>Which filling of the list is the newest: a slow search that ends late is dropped.</summary>
        public int Run { get; set; }
    }

    private static Control Page(State st, string? folder)
    {
        var request = st.Request;
        var folders = st.Folders;
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
        var (canGoUp, target) = folders.Up(folder);
        if (canGoUp)
        {
            var up = Big(L.T("‹ Indietro"), () => st.Show(target), 160);
            ToolTip.SetTip(up, L.T("Torna alla cartella sopra"));
            up.Margin = new Thickness(0, 0, 14, 0);
            DockPanel.SetDock(up, Dock.Left);
            head.Children.Add(up);
        }
        var pc = Big(L.T("💻  Cartelle del PC"), () => st.Show(null), 200);
        ToolTip.SetTip(pc, L.T("I dischi e le cartelle di questo computer"));
        pc.Margin = new Thickness(14, 0, 0, 0);
        DockPanel.SetDock(pc, Dock.Right);
        head.Children.Add(pc);
        if (folder == null && OperatingSystem.IsWindows())   // elsewhere a share is a mounted folder, found among the PC's
        {
            var network = Big(L.T("🌐  Cartella di rete…"), () => _ = OpenNetwork(st), 200);
            ToolTip.SetTip(network, L.T("Scrivi l'indirizzo di una cartella condivisa (\\\\SERVER\\Cartella) o di un server (\\\\SERVER)"));
            network.Margin = new Thickness(14, 0, 0, 0);
            DockPanel.SetDock(network, Dock.Right);
            head.Children.Add(network);
        }
        if (folders.Root is { } root && Directory.Exists(root))
        {
            var archive = Big(L.T("🎵  Archivio dei canti"), () => st.Show(root), 200);
            archive.Margin = new Thickness(14, 0, 0, 0);
            DockPanel.SetDock(archive, Dock.Right);
            head.Children.Add(archive);
        }
        head.Children.Add(new TextBlock
        {
            Text = folders.Breadcrumb(folder), FontSize = 18, FontWeight = FontWeight.SemiBold, Foreground = Look.Brass,
            VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis,
        });

        TextBox? nameBox = request.Mode == PickMode.Save ? NameBox(st) : null;
        var list = new StackPanel();
        Fill(st, folder, list, nameBox);

        var options = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 10), Spacing = 24 };
        if (!folders.FoldersOnly)
        {
            var filter = new CheckBox
            {
                Content = folders.Music ? L.T("Vedi solo cartelle con brani") : L.T("Vedi solo cartelle con file adatti"), IsChecked = onlyWithPieces,
                FontSize = 16, Foreground = Look.Ink,
            };
            ToolTip.SetTip(filter, L.T("Nasconde le cartelle vuote (0 brani)"));
            filter.IsCheckedChanged += (_, _) =>
            {
                if ((filter.IsChecked == true) == onlyWithPieces) return;
                onlyWithPieces = filter.IsChecked == true;
                st.Show(folder);
            };
            options.Children.Add(filter);
            if (request.Mode != PickMode.Folder) options.Children.Add(SearchBox(st, folder, list, nameBox));
        }
        if (request.Favourites != null)
        {
            var only = Big(FavouriteCanti.FilterText, () =>
            {
                FavouriteCanti.OnlyFavourites = !FavouriteCanti.OnlyFavourites;
                st.Show(folder);
            }, 0);
            only.MinHeight = 44;
            Look.Lit(only, FavouriteCanti.OnlyFavourites);
            ToolTip.SetTip(only, FavouriteCanti.FilterTip);
            options.Children.Add(only);
        }
        if (request.Mode == PickMode.OpenMany)
        {
            var many = new CheckBox { Content = L.T("Più file insieme"), IsChecked = st.Many, FontSize = 16, Foreground = Look.Ink };
            ToolTip.SetTip(many, L.T("Tocchi i file che servono (si accendono), poi «Apri i file scelti»"));
            many.IsCheckedChanged += (_, _) =>
            {
                st.Many = many.IsChecked == true;
                st.Ticked.Clear();
                st.Show(folder);
            };
            options.Children.Add(many);
        }

        var top = new StackPanel
        {
            Children =
            {
                new TextBlock { Text = request.Title, FontSize = 26, FontFamily = Look.Display, Foreground = Look.Ink, TextWrapping = TextWrapping.Wrap },
                new TextBlock { Text = (folder != null && folders.InRoot(folder) ? request.RootHint : null) ?? request.Hint ?? HintOf(request.Mode), FontSize = 14, Foreground = Look.Muted, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 16) },
                head,
                options,
            },
        };
        var page = new DockPanel();
        var foot = Foot(st, folder, nameBox);
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(foot, Dock.Bottom);
        page.Children.Add(top);
        page.Children.Add(foot);
        page.Children.Add(new ScrollViewer { Content = list, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        return page;
    }

    // The tiles of a folder, or with «Cerca» filled the pieces found: what changes while typing, without redrawing the
    // page (the box keeps its caret)
    private static void Fill(State st, string? folder, StackPanel list, TextBox? nameBox)
    {
        var request = st.Request;
        var folders = st.Folders;
        list.Children.Clear();
        int run = ++st.Run;
        if (PieceSearch.Words(st.Search).Length > 0)
        {
            string typed = st.Search;
            if (SearchScope(folders, folder) is not { } scope)
            {
                list.Children.Add(Look.Text(PieceSearch.NowhereToLook, 17));
                return;
            }
            list.Children.Add(Look.Text(PieceSearch.Searching, 17));
            var favourites = FavouriteCanti.OnlyFavourites ? request.Favourites : null;
            // Off the screen's thread: a whole archive or a server folder takes a while; a newer search or folder wins
            _ = Task.Run(() => folders.Matching(scope, typed, favourites)).ContinueWith(t => Dispatcher.UIThread.Post(() =>
            {
                if (run != st.Run) return;
                list.Children.Clear();
                var found = t.Status == TaskStatus.RanToCompletion ? t.Result : [];
                var tiles = new UniformGrid { Columns = 3, VerticalAlignment = VerticalAlignment.Top };
                foreach (string file in found)
                    tiles.Children.Add(FileTile(st, file, folder, nameBox, folders.FileText(file) + "  · " + folders.WhereText(file)));
                list.Children.Add(tiles);
                if (found.Count == 0)
                    list.Children.Add(Look.Text(PieceSearch.NoneFound(typed, folders.Music), 17));
            }), TaskScheduler.Default);
            return;
        }

        var grid = new UniformGrid { Columns = 3, VerticalAlignment = VerticalAlignment.Top };
        string? error = null;
        // «Solo preferiti» (the switch shared with the «Canti» page): the starred pieces of this folder and of those
        // inside it, with no folders to enter
        bool onlyFavourites = request.Favourites != null && FavouriteCanti.OnlyFavourites && folder != null;
        try
        {
            if (!onlyFavourites)
                foreach (var (name, path) in folders.FoldersOf(folder))
                    grid.Children.Add(FolderTile(folders, name, path, grid, () => st.Show(path)));
            if (folder != null && !folders.FoldersOnly && request.Mode != PickMode.Folder)
                foreach (string file in onlyFavourites ? folders.FavouritesIn(folder, request.Favourites!) : folders.PiecesOf(folder))
                    grid.Children.Add(FileTile(st, file, folder, nameBox, folders.FileText(file)));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            error = ex.Message;
        }
        list.Children.Add(grid);
        if (error != null || grid.Children.Count == 0)
            list.Children.Add(Look.Text(error != null ? L.F("Non riesco a leggere la cartella: {0}", error)
                : onlyFavourites ? FavouriteCanti.NoneHere
                : folders.FoldersOnly || request.Mode == PickMode.Folder ? L.T("Qui non ci sono altre cartelle.") : folders.Music ? L.T("Qui non ci sono brani né cartelle.") : L.T("Qui non ci sono file adatti né cartelle."), 17));
        // A network folder of the list that cannot be read now (server off, name changed): it can be taken off the list
        if (error != null && folder != null && NetworkPlaces.IsRemembered(folder))
        {
            var forget = Big(L.T("Togli dall'elenco delle cartelle di rete"), () => { NetworkPlaces.Forget(folder); st.Show(null); }, 0);
            forget.HorizontalAlignment = HorizontalAlignment.Left;
            forget.Margin = new Thickness(0, 12, 0, 0);
            list.Children.Add(forget);
        }
    }

    // One file's tile (with its star when the picker keeps favourites); `folder` = the one open, redrawn after a star
    private static Control FileTile(State st, string file, string? folder, TextBox? nameBox, string caption)
    {
        var (tile, _) = Tile(caption, file, () => { });
        tile.Click += (_, _) => FileTouched(st, file, folder, tile, nameBox);
        if (st.Ticked.Contains(file)) Look.Lit(tile, true);
        return st.Request.Favourites is { } settings ? FavouriteStar.Beside(tile, settings, file, () => st.Show(folder)) : tile;
    }

    // Where «Cerca» looks: inside the song archive the whole archive (every moment), elsewhere the folder open and those
    // inside it; on the PC's places the archive, when there is one. Null = nowhere to look (a server alone, no archive).
    private static string? SearchScope(PieceFolders folders, string? folder)
    {
        string? root = folders.Root is { } r && Directory.Exists(r) ? r : null;
        if (folder == null || (root != null && PieceFolders.Inside(folder, root))) return root;
        return NetworkPlaces.IsServer(folder) ? null : folder;
    }

    // «Cerca» (the shared box): the list follows what is typed; inside the archive it looks in every moment
    private static Control SearchBox(State st, string? folder, StackPanel list, TextBox? nameBox) =>
        Pages.SearchBox.Create(st.Search, typed => { st.Search = typed; Fill(st, folder, list, nameBox); },
            focus: st.Request.Mode is PickMode.Open or PickMode.OpenMany, music: st.Folders.Music);

    private static string HintOf(PickMode mode) => mode switch
    {
        PickMode.OpenMany => PieceFolders.ManyHint,
        PickMode.Folder => PieceFolders.FolderHint,
        PickMode.Save => PieceFolders.SaveHint,
        _ => PieceFolders.OpenHint,
    };

    // A file touched: chosen at once; ticked when several are chosen together; its name taken when saving
    private static void FileTouched(State st, string file, string? folder, Button tile, TextBox? nameBox)
    {
        if (st.Request.Mode == PickMode.Save)
        {
            if (nameBox != null) nameBox.Text = Path.GetFileName(file);
            return;
        }
        if (!st.Many) { st.Done([file]); return; }
        bool on = !st.Ticked.Remove(file);
        if (on) st.Ticked.Add(file);
        Look.Lit(tile, on);
        st.Show(folder ?? Path.GetDirectoryName(file));
    }

    private static TextBox NameBox(State st)
    {
        var box = Look.ClassicTextBox(420, 52);
        box.FontSize = 18;
        box.Text = st.Name;
        box.TextChanged += (_, _) => st.Name = box.Text ?? "";
        ToolTip.SetTip(box, L.T("Il nome del file"));
        return box;
    }

    // The bottom row: what ends the choice, by mode, and «Annulla»
    private static Control Foot(State st, string? folder, TextBox? nameBox)
    {
        var foot = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0), Spacing = 12 };
        var mode = st.Request.Mode;
        // A server alone holds only its shares: nothing is chosen, saved or made there
        if (folder != null && NetworkPlaces.IsServer(folder)) folder = null;
        if (mode is PickMode.Folder or PickMode.Save && folder != null)
        {
            var make = Big(L.T("Nuova cartella…"), () => _ = NewFolder(st, folder), 200);
            make.MinHeight = 56;
            foot.Children.Add(make);
        }
        if (nameBox != null)
        {
            nameBox.IsEnabled = folder != null;
            foot.Children.Add(nameBox);
        }
        Button? main = mode switch
        {
            PickMode.Folder => Primary(L.T("Scegli questa cartella"), () => { if (folder != null) st.Done([folder]); }),
            PickMode.Save => Primary(L.T("Salva qui"), () => _ = SaveHere(st, folder)),
            PickMode.OpenMany when st.Many => Primary(L.F("Apri i file scelti ({0})", st.Ticked.Count), () => { if (st.Ticked.Count > 0) st.Done(st.Ticked.ToList()); }),
            _ => null,
        };
        if (main != null)
        {
            main.IsEnabled = folder != null && (mode != PickMode.OpenMany || st.Ticked.Count > 0);
            foot.Children.Add(main);
        }
        var cancel = Big(L.T("Annulla"), () => st.Done(null), 220);
        cancel.MinHeight = 56;
        foot.Children.Add(cancel);
        return foot;
    }

    private static Button Primary(string text, Action clicked)
    {
        var button = Look.Classic(text, primary: true, clicked: clicked);
        button.FontSize = 17;
        button.MinHeight = 56;
        button.MinWidth = 220;
        return button;
    }

    // «Salva qui»: the name made safe and given the kind's extension; a file already there is replaced only when said so
    private static async Task SaveHere(State st, string? folder)
    {
        if (folder == null) return;
        string name = string.Concat(st.Name.Trim().Split(Ripieno.Core.Io.FileNames.Invalid));
        if (name.Length == 0) return;
        if (st.Request.Kinds.FirstOrDefault() is { } kind && kind.TrimStart('*') is var ext && !name.EndsWith(ext, StringComparison.OrdinalIgnoreCase))
            name += ext;
        string path = Path.Combine(folder, name);
        if (File.Exists(path) && !await TouchChoice.Confirm(st.Owner, L.T("File già presente"),
                L.F("In questa cartella c'è già «{0}». Lo sostituisco?", name), L.T("Sostituisci"), L.T("Annulla")))
            return;
        st.Done([path]);
    }

    // «Cartella di rete…»: the address typed («\\SERVER\Organi», «//SERVER/Organi» or «SERVER» alone), checked off the
    // screen's thread (a server switched off answers late), remembered and opened
    private static async Task OpenNetwork(State st)
    {
        if (await TouchText.Ask(st.Owner, L.T("Cartella di rete"),
                L.T("L'indirizzo della cartella condivisa, per esempio \\\\SERVER\\Organi, oppure solo \\\\SERVER per vederne le cartelle:"), @"\\") is not { } typed)
            return;
        string path = typed.Trim().Replace('/', '\\').TrimEnd('\\');
        if (path.Length == 0) return;
        if (!path.StartsWith(@"\\", StringComparison.Ordinal)) path = @"\\" + path.TrimStart('\\');
        string? problem = await Task.Run(() =>
        {
            try
            {
                if (NetworkPlaces.IsServer(path)) return NetworkPlaces.SharesOf(path).Any() ? null : L.T("Il server non mostra cartelle condivise.");
                return Directory.Exists(path) ? null : L.T("Cartella non raggiungibile (indirizzo sbagliato, server spento o rete assente?).");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { return ex.Message; }
        });
        if (problem != null)
        {
            await TouchChoice.Tell(st.Owner, L.T("Cartella di rete"), L.F("Non riesco ad aprire «{0}»: {1}", path, problem));
            return;
        }
        NetworkPlaces.Remember([path]);
        st.Show(path);
    }

    private static async Task NewFolder(State st, string folder)
    {
        if (await TouchText.Ask(st.Owner, L.T("Nuova cartella"), L.F("Il nome della cartella nuova dentro «{0}»:", Path.GetFileName(folder.TrimEnd('\\'))), "") is not { } typed) return;
        string name = string.Concat(typed.Trim().Split(Ripieno.Core.Io.FileNames.Invalid));
        if (name.Length == 0) return;
        string made = Path.Combine(folder, name);
        try
        {
            Directory.CreateDirectory(made);
            st.Show(made);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            await TouchChoice.Tell(st.Owner, L.T("Nuova cartella"), L.F("Non riesco a creare la cartella: {0}", ex.Message));
        }
    }

    /// <summary>The «only folders with files» filter; kept while the picker is open on other folders and between openings.</summary>
    private static bool onlyWithPieces;

    private static Button FolderTile(PieceFolders folders, string name, string path, Panel tiles, Action open)
    {
        var (button, text) = Tile(folders.FolderText(name, null), path, open);
        text.FontWeight = FontWeight.SemiBold;
        button.BorderBrush = Look.Brass;
        button.BorderThickness = new Thickness(2);
        // How many files it holds, counted off the UI thread (a server folder can be slow); disks are not counted, nor
        // anything when a folder is chosen
        if (!folders.FoldersOnly && PieceFolders.Counted(path))
            _ = Task.Run(() => folders.Count(path)).ContinueWith(t =>
            {
                if (t.Status != TaskStatus.RanToCompletion || t.Result is not { } count) return;   // not read whole: no «0 brani»
                Dispatcher.UIThread.Post(() =>
                {
                    text.Text = folders.FolderText(name, count);
                    if (count.Count > 0) return;
                    // Empty folder: switched off, dark grey, so it does not catch the eye (or gone with the filter)
                    if (onlyWithPieces) { tiles.Children.Remove(button); return; }
                    text.Foreground = Brushes.DimGray;
                    text.FontWeight = FontWeight.Normal;
                    button.BorderBrush = new SolidColorBrush(Color.FromRgb(0x3A, 0x3A, 0x3A));
                    button.BorderThickness = new Thickness(1);
                    button.Opacity = 0.55;
                });
            }, TaskScheduler.Default);
        return button;
    }

    /// <summary>A button of the picker as the WPF one: the plain look, 17 type, 52 high.</summary>
    private static Button Big(string text, Action clicked, double minWidth)
    {
        var button = Look.Classic(text, clicked: clicked);
        button.FontSize = 17;
        button.MinHeight = 52;
        button.MinWidth = minWidth;
        return button;
    }

    private static (Button Button, TextBlock Text) Tile(string caption, string path, Action clicked)
    {
        var text = new TextBlock { Text = caption, FontSize = 17, TextWrapping = TextWrapping.Wrap };
        var button = Look.Classic(text, clicked: clicked);
        button.MinHeight = 52;
        button.HorizontalAlignment = HorizontalAlignment.Stretch;
        button.HorizontalContentAlignment = HorizontalAlignment.Left;
        button.MinWidth = 0;
        button.Padding = new Thickness(14, 6);
        button.Margin = new Thickness(0, 0, 6, 8);
        ToolTip.SetTip(button, path);
        return (button, text);
    }
}
