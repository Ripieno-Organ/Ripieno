using System.Globalization;
using Ripieno.Player.Controls;
using Ripieno.Player.Services;
using Ripieno.Player.Themes;

namespace Ripieno.Player.Views;

/// <summary>
/// What the «Schermi» tab offers and how it remembers it, for both programs (WPF ScreensPage, Avalonia ScreensPage): the
/// views of the organ that can go on a screen or in a free window, the organ's own consoles and which one is the main
/// one, the texts of the page and the map of the screens. Nothing here draws (port rule: one source, docs/avalonia-port.md).
/// A screen's choice is the view's key, followed by "|theme" when the screen has a theme of its own; "" = nothing.
/// </summary>
public static class ScreenChoices
{
    /// <summary>A view that can go on a screen; <paramref name="Key"/> is what the settings remember.</summary>
    /// <param name="Themes">Themes the view can be drawn in on that screen (null = it has none to choose).</param>
    public sealed record ViewOption(string Key, string Title, IReadOnlyList<string>? Themes = null);

    /// <summary>What the main window can show (its consoles), the one in use and how to choose another.</summary>
    public sealed record MainScreen(IReadOnlyList<ViewOption> Options, Func<string> Current, Action<string> Choose);

    /// <summary>A screen that shows nothing of the organ.</summary>
    public const string Nothing = "";

    /// <summary>The key of the themed console, as a choice of the main screen and as a view.</summary>
    public const string ThemedKey = "console";

    /// <summary>The scrolling score: a view the WPF program has and the Avalonia one has not yet.</summary>
    public const string ScoreKey = "score";

    public static string Intro => L.T("Ogni schermo oltre a quello di Ripieno può mostrare a tutto schermo una parte dell'organo: " +
        "un pannello, la console a tema, solo i registri (tutti o una spalla) o le tastiere. Le scelte restano per questo organo.");
    public static string OnlyOneScreen => L.T("C'è un solo schermo collegato: collega il secondo monitor e torna qui. Intanto puoi aprire una vista in una finestra libera.");
    public static string FreeTitle => L.T("Finestre libere");
    public static string FreeHint => L.T("Si aprono in una finestra da spostare dove vuoi (F11 la porta a tutto schermo, Esc ferma le note).");
    public static string MainHere => L.T("Qui c'è la finestra principale di Ripieno");
    public static string MainAsk => L.T("Cosa mostra la finestra principale (il pulsante «Console»):");
    public static string ApplyText => L.T("Applica agli schermi");
    public static string NothingText => L.T("Niente");
    public static string ThemeAsMain => L.T("Tema come nella finestra principale");

    /// <summary>A screen's choice split into the view's key and its own theme.</summary>
    public static (string View, string? Theme) Split(string choice)
    {
        int bar = choice.IndexOf('|', StringComparison.Ordinal);
        return bar < 0 ? (choice, null) : (choice[..bar], choice[(bar + 1)..]);
    }

    /// <summary>The choice of a screen: the view, with its own theme when it has one (never a theme on nothing).</summary>
    public static string Join(string view, string? theme) => theme is { Length: > 0 } && view != Nothing ? view + "|" + theme : view;

    /// <summary>What «Applica agli schermi» keeps: only the screens that show something.</summary>
    public static Dictionary<string, string> Applied(IReadOnlyDictionary<string, string> choice) =>
        choice.Where(c => c.Value != Nothing).ToDictionary(c => c.Key, c => c.Value, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The organ's own consoles, as the «Console» button offers them: the panels of the .organ, then, for organs without a
    /// drawn console, GrandOrgue's built-in one and its other panels.
    /// </summary>
    public static List<ViewOption> OwnConsoles(OrganSession session)
    {
        var options = new List<ViewOption>();
        if (session.Organ is not { } organ) return options;
        // A composition: only the look chosen when it was made, never GrandOrgue's empty automatic console
        if (CompositionConsole.OriginalOf(session) != null) return [new(CompositionConsole.Key, CompositionConsole.Title)];
        if (!PanelsAreGoExtras(session))
            for (int i = 0; i < organ.Odf.Panels.Count; i++)
            {
                var panel = organ.Odf.Panels[i];
                options.Add(new($"panel:{i}", string.IsNullOrWhiteSpace(panel.Name) ? L.F("Pannello {0}", i + 1) : panel.Name));
            }
        if (GoPanelView.CanDraw(organ))
        {
            var titles = GoPanelView.PanelTitles(session);
            options.Add(new("go:0", L.T("Console originale")));
            for (int p = 1; p < titles.Count; p++) options.Add(new($"go:{p}", titles[p]));
        }
        return options;
    }

    /// <summary>
    /// An organ with no [Panel000] (Cracow) whose console GrandOrgue builds itself: its panels are the built-in console's
    /// extra ones (Panel001 = Â«go:1Â»...), already listed with it. 19 Nov 2026: Â«StopsÂ» and Â«InfoÂ» came twice, and the
    /// Â«panel:Â» copy was drawn by PanelCanvas (the counts differ, MainWindow.MakePanelView), where nothing could be pressed.
    /// </summary>
    private static bool PanelsAreGoExtras(OrganSession session) =>
        session.Organ is { } organ && organ.Odf.Panels.Count > 0 && GoPanelView.CanDraw(organ)
        && GoPanelView.PanelCount(session) == organ.Odf.Panels.Count + 1;

    /// <summary>Every view that can go on a screen or in a free window: the organ's panels, its built-in console, the themed views.</summary>
    public static List<ViewOption> ViewOptions(OrganSession session)
    {
        var organ = session.Organ!;
        bool composition = CompositionConsole.OriginalOf(session) != null;
        List<ViewOption> options = composition ? [new(CompositionConsole.Key, CompositionConsole.Title)]
            : PanelsAreGoExtras(session) ? [] : organ.Odf.Panels
            .Select((p, i) => new ViewOption($"panel:{i}", string.IsNullOrWhiteSpace(p.Name) ? L.F("Pannello {0}", i + 1) : p.Name))
            .ToList();
        if (!composition && GoPanelView.CanDraw(organ))
        {
            options.Add(new("go", L.T("Console originale")));
            var titles = GoPanelView.PanelTitles(session);
            for (int p = 1; p < titles.Count; p++) options.Add(new($"go:{p}", titles[p]));
        }
        var consoleThemes = ConsoleTheme.All().Where(t => t.Style != PieceStyle.List).Select(t => t.Name).ToList();
        options.Add(new(ThemedKey, L.T("Console a tema"), consoleThemes));
        options.Add(new("stops", L.T("Registri a tema (tutti)"), consoleThemes));
        options.Add(new("left", L.T("Registri a tema: spalla sinistra"), consoleThemes));
        options.Add(new("right", L.T("Registri a tema: spalla destra"), consoleThemes));
        options.Add(new("keys", L.T("Tastiere e pedaliera"), KeyboardTheme.BuiltIn.Select(t => t.Name).ToList()));
        options.Add(new(ScoreKey, L.T("Partitura che scorre")));
        return options;
    }

    /// <summary>A view of the organ's own (its panels, GrandOrgue's built-in console), not a themed one.</summary>
    public static bool IsOwnConsole(string key) =>
        key == "go" || key == CompositionConsole.Key || key.StartsWith("go:", StringComparison.Ordinal) || key.StartsWith("panel:", StringComparison.Ordinal);

    /// <summary>
    /// The views offered as free windows: with the organ's own view only its own consoles, with a theme only the themed
    /// views (1 Nov 2026, the user); the score with either.
    /// </summary>
    public static List<ViewOption> FreeOptions(IEnumerable<ViewOption> all, bool themed) =>
        all.Where(o => o.Key == ScoreKey || IsOwnConsole(o.Key) != themed).ToList();

    /// <summary>The title of a choice («Console a tema · Legno chiaro»), as a window and the map name it.</summary>
    public static string TitleOf(IEnumerable<ViewOption> options, string choice)
    {
        var (key, theme) = Split(choice);
        string title = options.FirstOrDefault(o => o.Key == key)?.Title ?? key;
        return theme != null ? $"{title} · {L.T(theme)}" : title;
    }

    /// <summary>The name of a screen on its row: number, size, and whether it is Windows' main one.</summary>
    public static string ScreenLine(MonitorInfo monitor) =>
        L.F("Schermo {0}  ·  {1}×{2}", monitor.Number, monitor.Bounds.Width, monitor.Bounds.Height) + (monitor.IsPrimary ? L.T("  ·  principale di Windows") : "");

    /// <summary>The caption of a screen on the map: «Ripieno» for the main window's, else what it shows («—» = nothing).</summary>
    public static string MapLabel(IReadOnlyList<ViewOption> options, string choice, bool main)
    {
        if (main) return "Ripieno";
        var (view, theme) = Split(choice);
        return (options.FirstOrDefault(o => o.Key == view)?.Title ?? "—") + (theme != null ? " · " + L.T(theme) : "");
    }

    /// <summary>The number on a screen of the map.</summary>
    public static string MapNumber(MonitorInfo monitor) => monitor.Number.ToString(CultureInfo.InvariantCulture);

    /// <summary>Whether this screen is the one holding the main window.</summary>
    public static bool IsMain(MonitorInfo monitor, string? mainDevice) => string.Equals(monitor.Device, mainDevice, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The screens as Windows arranges them, fitted in a map of <paramref name="width"/> x <paramref name="height"/>: each
    /// screen's place and size there, with a small gap around (empty when there is no screen or no room).
    /// </summary>
    public static List<(MonitorInfo Monitor, double X, double Y, double Width, double Height)> Map(IReadOnlyList<MonitorInfo> monitors, double width, double height)
    {
        var places = new List<(MonitorInfo, double, double, double, double)>();
        if (monitors.Count == 0 || width < 50 || height < 20) return places;
        int left = monitors.Min(m => m.Bounds.X), top = monitors.Min(m => m.Bounds.Y);
        int right = monitors.Max(m => m.Bounds.X + m.Bounds.Width), bottom = monitors.Max(m => m.Bounds.Y + m.Bounds.Height);
        double scale = Math.Min(width / Math.Max(1, right - left), height / Math.Max(1, bottom - top));
        foreach (var m in monitors)
            places.Add((m, (m.Bounds.X - left) * scale + 3, (m.Bounds.Y - top) * scale + 3,
                Math.Max(1, m.Bounds.Width * scale - 6), Math.Max(1, m.Bounds.Height * scale - 6)));
        return places;
    }

    /// <summary>
    /// The choices of the main screen: the organ's own consoles and the themed one (for a composition the themed one only
    /// once a look other than its original is chosen, <see cref="CompositionConsole.OffersThemed"/>).
    /// </summary>
    public static List<ViewOption> MainOptions(IReadOnlyList<ViewOption> ownConsoles, bool offersThemed = true) =>
        offersThemed ? [.. ownConsoles, new ViewOption(ThemedKey, L.T("Console a tema"))] : [.. ownConsoles];

    /// <summary>The key of the organ's own console that is the main one: the one chosen, else the tab last used, else GrandOrgue's or the first.</summary>
    public static string MainConsoleKey(OrganView view, IReadOnlyList<ViewOption> ownConsoles)
    {
        if (ownConsoles.Any(c => c.Key == view.MainConsole)) return view.MainConsole!;
        if (ownConsoles.FirstOrDefault(c => c.Title == view.Tab) is { } byTab) return byTab.Key;
        if (ownConsoles.FirstOrDefault(c => c.Key == "go:0") is { } go) return go.Key;
        return ownConsoles.Count > 0 ? ownConsoles[0].Key : ThemedKey;
    }

    /// <summary>What the main screen shows, as a key: <see cref="ThemedKey"/> or one of the organ's own consoles.</summary>
    public static string MainScreenKey(OrganView view, IReadOnlyList<ViewOption> ownConsoles) =>
        ConsoleLook.Themed(view, hasOwn: ownConsoles.Count > 0) ? ThemedKey : MainConsoleKey(view, ownConsoles);

    /// <summary>The main screen's choice: the themed console, or one of the organ's own as the main one (not saved here).</summary>
    public static void ChooseMain(OrganView view, IReadOnlyList<ViewOption> ownConsoles, string key)
    {
        if (key == ThemedKey) view.Themed = true;
        else if (ownConsoles.Any(c => c.Key == key))
        {
            view.Themed = false;
            view.MainConsole = key;
        }
    }

    /// <summary>The panel of the organ's own console a key stands for («panel:2», «go:1»), or null.</summary>
    public static int? PanelOf(string key) =>
        (key.StartsWith("go:", StringComparison.Ordinal) || key.StartsWith("panel:", StringComparison.Ordinal))
        && int.TryParse(key.AsSpan(key.IndexOf(':') + 1), NumberStyles.Integer, CultureInfo.InvariantCulture, out int panel) ? panel : key == "go" ? 0 : null;
}
