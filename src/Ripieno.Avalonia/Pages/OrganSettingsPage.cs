using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Ripieno.Player;
using Ripieno.Player.Services;

namespace Ripieno.Avalonia.Pages;

/// <summary>A tab of the organ settings.</summary>
internal enum OrganSettingsTab { Look, Voicing, Reset, Screens, Sound, Keyboards }

/// <summary>
/// «Impostazioni organo» (WPF MainWindow.OrganSettings): everything of the organ loaded, in tabs, opened from the console.
/// Ported: Aspetto (<see cref="ThemeGalleryPage"/>), Suono (<see cref="OrganSoundPage"/>), Intonazione (<see cref="VoicingPage"/>), Memorie e ripristino
/// (<see cref="OrganResetPage"/>), Schermi (<see cref="ScreensPage"/>). Every change is
/// heard or seen at once and saved for the organ, so the only button is the way back to the console (Esc too).
/// The tabs share one row with the organ's name instead of a title, so each tab keeps the room it had as a page.
/// </summary>
internal sealed class OrganSettingsPage
{
    private readonly OrganSession _session;
    private readonly Action _back;
    private readonly bool _hasOwn;
    private readonly Action<string> _reload;
    private readonly IScreensHost? _screens;
    private OrganSettingsTab[] _order = [];
    private UnderlineTabs? _tabStrip;
    private readonly Border _content = new();

    public Control View { get; }

    /// <param name="back">Back to the console, in the look chosen.</param>
    /// <param name="hasOwn">The organ has a console of its own (the «Aspetto» tab offers it).</param>
    /// <param name="reload">Loads the organ at this path again (a reset of memories, loading or MIDI links).</param>
    /// <param name="screens">The window that opens the views on other screens (null: the «Schermi» tab only keeps the choice).</param>
    public OrganSettingsPage(OrganSession session, Action back, bool hasOwn, Action<string> reload, OrganSettingsTab start = OrganSettingsTab.Look,
        IScreensHost? screens = null, bool framed = false)
    {
        _reload = reload;
        _screens = screens;
        _session = session;
        _back = back;
        _hasOwn = hasOwn;
        // The WPF order and tabs (19 Nov 2026): Suono, Intonazione, Aspetto, Schermi, Memorie e ripristino, over a line
        var tabs = new UnderlineTabs();
        _order = [OrganSettingsTab.Sound, OrganSettingsTab.Voicing, OrganSettingsTab.Look, OrganSettingsTab.Keyboards, OrganSettingsTab.Screens, OrganSettingsTab.Reset];
        foreach (string text in new[] { L.T("Suono"), L.T("Intonazione"), L.T("Aspetto"), L.T("Tastiere"), L.T("Schermi"), L.T("Memorie e ripristino") }) tabs.Add(text);
        tabs.Chosen += i => Show(_order[i]);
        _tabStrip = tabs;
        var title = new TextBlock
        {
            Text = L.F("Impostazioni organo · {0}", session.Organ?.Name ?? ""), FontSize = 22, FontFamily = Look.Display, Foreground = Look.Muted,
            VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right, TextTrimming = global::Avalonia.Media.TextTrimming.CharacterEllipsis,
        };
        var top = new DockPanel { Margin = new Thickness(0) };
        DockPanel.SetDock(tabs, Dock.Left);
        top.Children.Add(tabs);
        top.Children.Add(title);
        var body = new DockPanel();
        DockPanel.SetDock(top, Dock.Top);
        body.Children.Add(top);
        body.Children.Add(_content);
        // In the frame over the console (19 Nov 2026, as the WPF one) the frame has the title and Annulla / Salva
        if (framed) title.IsVisible = false;
        View = framed ? body : Look.Page(null, body, Look.Button(L.T("‹ Torna alla console"), primary: true, clicked: back));
        Show(start);
    }

    /// <summary>The tabs by their titles, in order (--confronto walks every tab).</summary>
    internal IReadOnlyList<string> TabTitles => [L.T("Suono"), L.T("Intonazione"), L.T("Aspetto"), L.T("Tastiere"), L.T("Schermi"), L.T("Memorie e ripristino")];

    /// <summary>Opens tab <paramref name="index"/>.</summary>
    internal void SelectTab(int index) => Show(_order[index]);

    private void Show(OrganSettingsTab tab)
    {
        _tabStrip?.Select(Array.IndexOf(_order, tab));
        _content.Child = tab switch
        {
            OrganSettingsTab.Voicing => _session.VoicingRanks != null
                ? new VoicingPage(_session).View
                : Look.Text(L.T("Questo organo non ha registri da intonare."), 17, Look.Muted),
            // each tab is made anew when shown: after a reset of the look, «Aspetto» shows the values put back
            OrganSettingsTab.Reset => OrganResetPage.Create(_session, _reload),
            OrganSettingsTab.Screens => new ScreensPage(_session, _screens).View,
            OrganSettingsTab.Sound => OrganSoundPage.Create(_session),
            OrganSettingsTab.Keyboards => new SettingsPage(_session, () => { }, organMidi: true).View,   // the general MIDI tab itself, for this organ
            _ => new ThemeGalleryPage(_session, _back, _hasOwn).Body,
        };
    }
}
