using Avalonia.Controls;
using Ripieno.Avalonia.Pages;
using Ripieno.Player;
using Ripieno.Player.Services;

namespace Ripieno.Avalonia;

/// <summary>
/// «Liturgia» and «Prove» (WPF MainWindow.Organist): pages of the organ loaded, opened from the console; the organ keeps
/// sounding underneath. The Liturgia page is kept while the same organ is loaded (the canto on the stand, the repertoire
/// open), as in the WPF program; leaving «Prove» stops what it plays. Esc goes back to the console.
/// </summary>
public sealed partial class MainWindow
{
    private LiturgyPage? _liturgy;
    private RehearsalPage? _rehearsal;
    private object? _liturgyOrgan;   // the organ the pages were made for: another organ = new pages

    /// <summary>The Liturgia page (button «Liturgia» of the console).</summary>
    internal async void ShowLiturgy(OrganSession session)
    {
        // Work open or music of the Canti: PageDoors decides (8 Nov 2026, user: music of the Canti is stopped there first)
        if (!await MayOpen(session, Ripieno.Player.Views.Door.Liturgy)) return;
        PagesFor(session);
        // What the organ page's bar is playing gives way to the Liturgia (user, 8 Nov 2026)
        session.SilenceBarPiece();
        // The cantos of the repertoire read ahead off the screen's thread, with the bar when it takes a while (6 Dec 2026, user:
        // «tutte le cose che ci impiega più di un secondo fa una finestra per dire cosa stai facendo»)
        if (_liturgy == null)
        {
            await Pages.TouchChoice.WhileBusy(this, Ripieno.Player.Views.WaitTexts.OpeningLiturgy, _ => Ripieno.Player.Views.OrganistStand.Prepare(session.Settings),
                () => L.T("Leggo i canti della scaletta"));
            if (session.Organ == null) return;
        }
        // In the frame over the console: its «‹ Torna all'organo» is the way back (WPF)
        _liturgy ??=new LiturgyPage(session, []) { OpenCanti = moment => OpenCanti(session, moment, fromLiturgy: true) };
        ShowOverlay(session, L.T("Liturgia – repertorio della Messa"), _liturgy.View);
    }

    /// <summary>«Canti», «Liturgia» and «Prove» of the console, as in the top bar of the WPF console.</summary>
    private Button[] PageButtons(OrganSession session)
    {
        var rehearsal = Look.Button(L.T("Prove"), clicked: () => ShowRehearsal(session));
        ToolTip.SetTip(rehearsal, L.T("Prove del coro: fai suonare soprano, contralto, tenore e basso, da soli o con l'organo, più piano e dalla battuta che vuoi"));
        var write = Look.Button(L.T("Editor partiture"), clicked: () => OpenScrivi(session));
        ToolTip.SetTip(write, L.T("Scrivi o correggi una partitura per organo, come in MuseScore: le note si scrivono con le tastiere dell'organo"));
        return [Look.Button(L.T("Canti"), clicked: () => OpenCanti(session)), Look.Button(L.T("Liturgia"), clicked: () => ShowLiturgy(session)), rehearsal, write];
    }

    /// <summary>
    /// The console with the buttons of the other pages on a row above it, at the right (as the WPF console's top bar):
    /// with them in the bar at the bottom eleven buttons did not fit in 1280 units and the last ones went off the screen.
    /// </summary>
    internal static Control WithPageButtons(Control console, Button[] pages)
    {
        var row = new StackPanel { Orientation = global::Avalonia.Layout.Orientation.Horizontal, Spacing = 12,
            HorizontalAlignment = global::Avalonia.Layout.HorizontalAlignment.Right, Margin = new global::Avalonia.Thickness(0, 0, 0, 10) };
        foreach (var button in pages) row.Children.Add(button);
        var dock = new DockPanel();
        DockPanel.SetDock(row, Dock.Top);
        dock.Children.Add(row);
        dock.Children.Add(console);
        return dock;
    }

    /// <summary>
    /// «Prove» (buttons of the console and of the Liturgia page): whether it opens is PageDoors' (a Liturgia canto that has
    /// started is stopped after the organist agrees, music of the Canti holds to the Canti); leaving the page stops what it plays.
    /// </summary>
    internal async void ShowRehearsal(OrganSession session)
    {
        if (!await MayOpen(session, Ripieno.Player.Views.Door.Rehearsal)) return;
        PagesFor(session);
        session.SilenceBarPiece();
        _rehearsal ??= new RehearsalPage(session, []);
        ShowOverlay(session, L.T("Prove – le voci del coro, da sole o con l'organo"), _rehearsal.View);
    }

    private void Show(Control page, OrganSession session)
    {
        _organChanged = null;
        _host.Child = page;
        _escBack = (page, () => ShowConsole(session));
    }

    /// <summary>The pages belong to one organ: another organ loaded = it is made again.</summary>
    private void PagesFor(OrganSession session)
    {
        if (ReferenceEquals(_liturgyOrgan, session.Organ)) return;
        _rehearsal?.Drop();
        (_liturgy, _rehearsal, _liturgyOrgan) = (null, null, session.Organ);
    }
}
