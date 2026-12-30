using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Ripieno.Player;
using Ripieno.Player.Engine.Model;
using Ripieno.Player.Services;
using Ripieno.Player.Views;

namespace Ripieno.Avalonia.Pages;

/// <summary>
/// Every drawstop of the organ as a plain button, by keyboard, with its pistons (the WPF program's StopsView, the plain
/// list): the manuals from the top keyboard down to the pedal as they sit on a console, the general switches, then the
/// general combinations with Set and General Cancel, the swell boxes. Works for any .organ, also one whose panels cannot be
/// drawn. One column per keyboard, as many lanes as the height asks (<see cref="Controls.StopLanes"/>) so that everything
/// is at hand; right click connects a stop or
/// a piston to MIDI. The keys are played from the MIDI keyboards, or by touch on «Tastiere».
/// </summary>
internal static class OrganPage
{
    /// <summary>A button of the list: a stop (stays lit while drawn), a piston, or Set (lit while on).</summary>
    private sealed record Entry(string Name, Drawstop? Stop, Action? Press, Func<MidiLearning?>? Learn, bool IsSet = false);

    /// <param name="act">Runs an action on the organ under its lock (OrganSession.Do).</param>
    /// <param name="changed">Subscribes the page to the organ's changes.</param>
    /// <param name="session">For right click (MIDI); null = no right click (the shots).</param>
    public static Control Create(OrganController organ, string name, string? notice, Action<Action<OrganController>> act,
        Action<Action> changed, Action keyboards, Action silence, Action close, Action? metronome = null, Action? console = null,
        OrganSession? session = null, Action? song = null, Button? record = null)
    {
        var columns = Stops(organ, act, changed, session);
        var body = new DockPanel();
        var hint = Look.Text(notice ?? L.T("Tocca i registri e suona dalle tastiere MIDI, oppure apri «Tastiere» e suona toccando i tasti."), 15, Look.Muted);
        DockPanel.SetDock(hint, Dock.Top);
        body.Children.Add(hint);
        body.Children.Add(columns);
        var foot = new List<Button>();
        if (song != null) foot.Add(Look.Button(L.T("Brano"), clicked: song));
        if (metronome != null) foot.Add(Look.Button(L.T("Metronomo"), clicked: metronome));
        if (console != null) foot.Add(Look.Button(L.T("Console"), clicked: console));
        Button[] all = [.. foot, Look.Button(L.T("Tastiere"), clicked: keyboards), .. (record == null ? (Button[])[] : [record]), Look.Button(L.T("Silenzio"), clicked: silence), Look.Button(L.T("Chiudi l'organo"), primary: true, clicked: close)];
        return Look.Page(name, body, all);
    }

    /// <summary>
    /// The stops and pistons alone, a column per keyboard: the one plain list (owner), the body of the «Registri» page, the
    /// console when its theme is the plain list (<see cref="ConsolePage.List"/>) and its preview in «Aspetto».
    /// </summary>
    public static Control Stops(OrganController organ, Action<Action<OrganController>> act, Action<Action> changed, OrganSession? session)
    {
        Func<MidiLearning?>? Learn(Func<OrganSession, MidiLearning?> make) => session == null ? null : () => make(session);
        Entry StopEntry(Drawstop d) => new(d.Name, d, null, Learn(s => MidiLearning.ForStop(s, d)));

        var groups = new List<(string Title, List<Entry> Items)>();
        // Manuals from the top keyboard down to the pedal, as they sit on a console
        for (int mi = organ.Manuals.Count - 1; mi >= 0; mi--)
        {
            int manual = mi;
            var items = organ.Manuals[mi].PullableDrawstops.Select(StopEntry).ToList();
            items.AddRange(organ.Odf.Manuals[mi].Divisionals.Select((d, i) =>
                new Entry(d.Name, null, () => act(o => o.RecallDivisional(manual, i + 1)), Learn(s => MidiLearning.ForPiston(s, manual, i + 1)))));
            if (items.Count > 0) groups.Add((organ.Manuals[mi].Name, items));
        }
        var shared = organ.SharedDrawstops.Select(StopEntry).ToList();
        if (shared.Count > 0) groups.Add((L.T("Generali e interruttori"), shared));
        // Set: while it is on, a piston stores the registration instead of recalling it
        var generals = new List<Entry>
        {
            new("Set", null, () => act(o => o.SetMode = !o.SetMode), Learn(s => MidiLearning.ForPiston(s, -1, -2)), IsSet: true),
            new(L.T("Annulla generale (GC)"), null, () => act(o => o.GeneralCancel()), Learn(s => MidiLearning.ForPiston(s, -1, 0))),
        };
        generals.AddRange(organ.Odf.Generals.Select((g, i) => new Entry(g.Name, null, () => act(o => o.RecallGeneral(i + 1)), Learn(s => MidiLearning.ForPiston(s, -1, i + 1)))));
        groups.Add((L.T("Combinazioni generali"), generals));

        var lit = new List<(Entry Entry, Button View)>();
        var lanes = new Controls.StopLanes();
        foreach (var (groupTitle, entries) in groups)
        {
            var items = new List<Control>();
            foreach (var entry in entries)
            {
                // Never cut (rule of every page): a long name goes on two lines
                var view = Look.Button(new Controls.WordFit(new TextBlock { Text = entry.Name, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, FontSize = 15 }),
                    clicked: entry.Stop is { } stop ? () => act(_ => stop.Toggle()) : entry.Press);
                view.HorizontalAlignment = HorizontalAlignment.Stretch;
                view.MinWidth = 0;
                view.Margin = new Thickness(3);
                view.Padding = new Thickness(6, 4);
                if (entry.Stop is { IsReadOnly: true })
                {
                    view.IsEnabled = false;
                    ToolTip.SetTip(view, L.T("Comandato da un interruttore"));
                }
                else if (entry.Learn != null)
                {
                    ToolTip.SetTip(view, L.T("Clic destro: collega al MIDI"));
                    var learn = entry.Learn;
                    view.AddHandler(global::Avalonia.Input.InputElement.PointerPressedEvent, (_, e) =>
                    {
                        if (!e.GetCurrentPoint(view).Properties.IsRightButtonPressed) return;
                        _ = MidiLearnBox.Ask(TopLevel.GetTopLevel(view) as Window, learn());
                        e.Handled = true;
                    }, global::Avalonia.Interactivity.RoutingStrategies.Tunnel);
                }
                if (entry.Stop != null || entry.IsSet) lit.Add((entry, view));
                items.Add(view);
            }
            lanes.Add(Title(groupTitle), items);
        }

        // The swell boxes, a column of their own: a bar each, moved by the expression pedals too
        var swells = new List<(Slider Slider, int Enclosure)>();
        bool painting = false;
        if (organ.EnclosureCount > 0)
        {
            var items = new List<Control>();
            for (int e = 0; e < organ.EnclosureCount; e++)
            {
                int enclosure = e;
                var slider = Controls.BarSlider.Compact(new Slider { Minimum = 0, Maximum = 127, Value = organ.GetEnclosure(e), HorizontalAlignment = HorizontalAlignment.Stretch });
                slider.ValueChanged += (_, args) => { if (!painting) act(o => o.SetEnclosure(enclosure, (int)args.NewValue)); };
                swells.Add((slider, e));
                items.Add(new StackPanel
                {
                    Margin = new Thickness(3, 3, 3, 6),
                    Children = { new TextBlock { Text = organ.EnclosureName(e), Foreground = Look.Ink, FontSize = 13, TextWrapping = TextWrapping.Wrap }, slider },
                });
            }
            lanes.Add(Title(L.T("Casse espressive")), items);
        }

        void Paint()
        {
            foreach (var (entry, view) in lit) Look.Lit(view, entry.Stop?.IsEngaged ?? organ.SetMode, danger: entry.IsSet);
            painting = true;
            foreach (var (slider, e) in swells) slider.Value = organ.GetEnclosure(e);
            painting = false;
        }
        Paint();
        // The organ changes on the MIDI thread too: the page is painted on the UI thread, once for a burst of changes
        int pending = 0;
        changed(() =>
        {
            if (Interlocked.Exchange(ref pending, 1) == 1) return;
            Dispatcher.UIThread.Post(() => { Volatile.Write(ref pending, 0); Paint(); });
        });
        return lanes;
    }

    private static Control Title(string text) =>
        new Controls.WordFit(new TextBlock { Text = text, FontSize = 20, FontFamily = Look.Display, Foreground = Look.Brass, Margin = new Thickness(0, 0, 0, 6), TextWrapping = TextWrapping.Wrap });
}
