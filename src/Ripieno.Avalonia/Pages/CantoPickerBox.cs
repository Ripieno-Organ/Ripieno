using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Ripieno.Player;
using Ripieno.Player.Services;
using Ripieno.Player.Views;
using Shared = Ripieno.Player.Views.CantoPicker;

namespace Ripieno.Avalonia.Pages;

/// <summary>
/// «Scegli canto…» of the Liturgia and of «Prove» (the WPF CantoPicker): only the confirmed cantos of the moment, one big
/// button each; the subfolders (Tutto l'anno, Natale…) walked as in Windows - folders first, a folder touched shows
/// what is inside, «‹ Indietro» goes up; it opens on the repertoire's season. What it shows and says is the shared
/// <see cref="Shared"/> (LiturgyChoices.cs); here only the layout, in a <see cref="TouchBox"/>.
/// </summary>
internal static class CantoPickerBox
{
    /// <summary>
    /// The choice; <paramref name="canOpenCanti"/> = offer «Prepara un canto in «Canti»…» (the Liturgia page; not the «Prove»).
    /// <paramref name="settings"/> = where the favourites are (<see cref="FavouriteCanti"/>): their star and «Solo preferiti».
    /// </summary>
    public static Task<Shared.Choice> Ask(Window? owner, string moment, IReadOnlyList<CantoEntry> cantos, string? current, string? repertoire, bool canOpenCanti, PlayerSettings? settings) =>
        TouchBox.Show<Shared.Choice>(owner, done => Create(moment, cantos, current, repertoire, canOpenCanti, done, settings), default);

    /// <summary>The box open on the folder the picker starts from: what the shots draw (without <paramref name="settings"/>: no favourites).</summary>
    public static Control Create(string moment, IReadOnlyList<CantoEntry> cantos, string? current, string? repertoire, bool canOpenCanti, Action<Shared.Choice> done, PlayerSettings? settings = null)
    {
        var frame = TouchBox.Frame(new Panel(), 1180);
        frame.Height = 660;
        frame.Padding = new Thickness(26, 22, 26, 18);
        string start = Shared.StartFolder(cantos, current, repertoire);
        var search = new Search();
        void Show(string sub)
        {
            // «Solo preferiti» (the switch shared with the «Canti» page): only the starred cantos and the folders holding them
            var shown = settings != null && FavouriteCanti.OnlyFavourites ? FavouriteCanti.Only(settings, cantos, c => c.Path) : cantos;
            // a folder with no favourite inside opens on the moment's top instead of an empty page
            if (sub.Length > 0 && Shared.FoldersIn(shown, sub).Count == 0 && Shared.CantosIn(shown, sub).Count == 0) sub = "";
            frame.Child = Page(moment, cantos, shown, current, sub, canOpenCanti, settings, Show, done, search);
        }
        Show(start);
        return frame;
    }

    /// <summary>What «Cerca» holds while the box is open (kept from folder to folder).</summary>
    private sealed class Search { public string Typed { get; set; } = ""; }

    private static Control Page(string moment, IReadOnlyList<CantoEntry> all, IReadOnlyList<CantoEntry> cantos, string? current, string sub, bool canOpenCanti,
        PlayerSettings? settings, Action<string> show, Action<Shared.Choice> done, Search search)
    {
        // Only the list changes while typing: the box keeps its caret
        var bodyHost = new Border();
        bodyHost.Child = Body(moment, all, cantos, current, sub, settings, show, done, search.Typed);
        var top = new StackPanel
        {
            Children =
            {
                TouchBox.Title(Shared.Title(moment)),
                new TextBlock { Text = Shared.Hint, FontSize = 14, Foreground = Look.Muted, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 16) },
            },
        };
        if (all.Count > 0)
        {
            var box = SearchBox.Create(search.Typed, typed =>
            {
                search.Typed = typed;
                bodyHost.Child = Body(moment, all, cantos, current, sub, settings, show, done, typed);
            }, focus: true);
            box.HorizontalAlignment = HorizontalAlignment.Left;
            box.Margin = new Thickness(0, 0, 0, 12);
            top.Children.Add(box);
        }
        var foot = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        if (settings != null && all.Count > 0)
        {
            var only = Look.Button(FavouriteCanti.FilterText, big: true, clicked: () =>
            {
                FavouriteCanti.OnlyFavourites = !FavouriteCanti.OnlyFavourites;
                show(sub);
            });
            Look.Lit(only, FavouriteCanti.OnlyFavourites);
            ToolTip.SetTip(only, FavouriteCanti.FilterTip);
            foot.Children.Add(only);
        }
        if (canOpenCanti)
        {
            var canti = Look.Button(Shared.CantiText, big: true, clicked: () => done(new Shared.Choice(null, true)));
            ToolTip.SetTip(canti, Shared.CantiTip);
            foot.Children.Add(canti);
        }
        foot.Children.Add(Look.Button(L.T("Annulla"), big: true, clicked: () => done(default)));
        var page = new DockPanel();
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(foot, Dock.Bottom);
        page.Children.Add(top);
        page.Children.Add(foot);
        page.Children.Add(bodyHost);
        return page;
    }

    // The folders and cantos of `sub`, or with «Cerca» filled the cantos of the whole moment that match (every subfolder)
    private static Control Body(string moment, IReadOnlyList<CantoEntry> all, IReadOnlyList<CantoEntry> cantos, string? current, string sub,
        PlayerSettings? settings, Action<string> show, Action<Shared.Choice> done, string typed)
    {
        Control body;
        string[] words = PieceSearch.Words(typed);
        if (all.Count == 0) body = Look.Text(Shared.Empty(moment), 18);
        else if (words.Length > 0)
        {
            var found = cantos.Where(c => PieceSearch.Matches(c.SearchText, words)).ToList();
            var tiles = new UniformGrid { Columns = 3, VerticalAlignment = VerticalAlignment.Top };
            foreach (var canto in found)
            {
                var tile = Tile(Shared.CantoText(canto, current) + (canto.Group.Length > 0 ? "  · " + CantiFolders.FolderShown(canto.Group) : ""),
                    Shared.CantoTip(canto), () => done(new Shared.Choice(canto.Path, false)));
                if (Shared.IsCurrent(canto, current)) Look.Lit(tile, true);
                tiles.Children.Add(settings != null ? FavouriteStar.Beside(tile, settings, canto.Path, () => show(sub)) : tile);
            }
            var stack = new StackPanel();
            stack.Children.Add(found.Count == 0 ? Look.Text(PieceSearch.NoneFound(typed), 18) : tiles);
            body = new ScrollViewer { Content = stack, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        }
        else if (cantos.Count == 0) body = Look.Text(FavouriteCanti.NoneHere, 18);
        else
        {
            var head = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
            if (sub.Length > 0)
            {
                var up = Look.Button(Shared.UpText, clicked: () => show(Shared.Parent(sub)));
                ToolTip.SetTip(up, Shared.UpTip);
                up.Margin = new Thickness(0, 0, 14, 0);
                DockPanel.SetDock(up, Dock.Left);
                head.Children.Add(up);
            }
            head.Children.Add(new TextBlock
            {
                Text = Shared.Crumb(moment, sub), FontSize = 18, FontWeight = FontWeight.SemiBold, Foreground = Look.Brass,
                VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis,
            });
            var tiles = new UniformGrid { Columns = 3, VerticalAlignment = VerticalAlignment.Top };
            foreach (var folder in Shared.FoldersIn(cantos, sub))
            {
                var tile = Tile(Shared.FolderText(cantos, folder, current), null, () => show(folder.Sub));
                tile.BorderBrush = Look.Brass;
                tile.BorderThickness = new Thickness(2);
                tiles.Children.Add(tile);
            }
            foreach (var canto in Shared.CantosIn(cantos, sub))
            {
                var tile = Tile(Shared.CantoText(canto, current), Shared.CantoTip(canto), () => done(new Shared.Choice(canto.Path, false)));
                if (Shared.IsCurrent(canto, current)) Look.Lit(tile, true);
                tiles.Children.Add(settings != null ? FavouriteStar.Beside(tile, settings, canto.Path, () => show(sub)) : tile);
            }
            // Many cantos in one folder: three buttons a row at full size, the list scrolls (7 Nov 2026, user: shrunk = unreadable)
            var list = new ScrollViewer { Content = tiles, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            var stack = new DockPanel();
            DockPanel.SetDock(head, Dock.Top);
            stack.Children.Add(head);
            stack.Children.Add(list);
            body = stack;
        }
        return body;
    }

    private static Button Tile(string caption, string? tip, Action clicked)
    {
        var button = Look.Button(new TextBlock { Text = caption, FontSize = 17, TextWrapping = TextWrapping.Wrap }, clicked: clicked);
        button.HorizontalAlignment = HorizontalAlignment.Stretch;
        button.HorizontalContentAlignment = HorizontalAlignment.Left;
        button.MinWidth = 0;
        button.MinHeight = 56;
        button.Padding = new Thickness(14, 6);
        button.Margin = new Thickness(0, 0, 6, 8);
        if (tip != null) ToolTip.SetTip(button, tip);
        return button;
    }
}
