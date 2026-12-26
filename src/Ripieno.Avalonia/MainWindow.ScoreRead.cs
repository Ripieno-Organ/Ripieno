using System.IO;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Threading;
using Ripieno.Avalonia.Pages;
using Ripieno.Player;
using Ripieno.Player.Engine.Midi;
using Ripieno.Player.Services;
using Ripieno.Player.Views;

namespace Ripieno.Avalonia;

/// <summary>
/// The «Partitura» tab: the scrolling score with a bar on top to open a canto or a piece only to read it while the organist
/// plays (30 Nov 2026, user: «lo scopo iniziale era di far vedere la partitura per essere suonata»). Nothing sounds; the
/// score waits for the first key, scrolls at the canto's speed and stops soon after the organist does (ScoreView.ReadAlong.cs).
/// </summary>
public sealed partial class MainWindow
{
    private Control? _scorePage;
    private readonly TextBlock _readText = new() { Foreground = Look.Ink, FontSize = 14, VerticalAlignment = VerticalAlignment.Center, TextWrapping = global::Avalonia.Media.TextWrapping.Wrap };
    private Button? _readRestart, _readClose, _readAdvance, _readSheet, _readMarker, _readSlower, _readQuicker, _readBack, _readOn, _readStaves, _readMetronome;

    private Control? _scoreChoices, _readBar;

    /// <summary>
    /// The score with its bar (made with the organ's page). 2 Dec 2026, user: the black page with three paragraphs of
    /// explanation was confusing; with nothing to show the tab offers two choices instead («Apri/Modifica partiture
    /// MusicXML» = «Scrivi», «Apri un canto/musica» = to play along); a MIDI playing or a piece being read shows the score at once.
    /// </summary>
    private Control ScorePage(OrganSession session, Ripieno.Player.Controls.ScoreView score)
    {
        (_readText.Parent as Panel)?.Children.Remove(_readText);
        _readRestart = Look.Classic(L.T("Dall'inizio"), clicked: score.RestartReading);
        ToolTip.SetTip(_readRestart, L.T("Torna all'inizio del brano: riparte al primo tasto"));
        _readClose = Look.Classic(L.T("Chiudi"), clicked: score.StopReading);
        ToolTip.SetTip(_readClose, L.T("Chiude il brano da leggere: la partitura torna a seguire quello che suona l'organo"));
        // 19 Dec 2026, user: «dà più scelte possibili all'utente»: what moves the score, how the sheet is shown, the place
        // marked or not, the pages turned by hand. The choices and their words belong to ScoreView (ReadAlong/Pages)
        _readAdvance = Look.Classic("", clicked: () => _ = ChooseAdvance(score));
        ToolTip.SetTip(_readAdvance, L.T("Che cosa fa avanzare la partitura mentre suoni"));
        _readSheet = Look.Classic("", clicked: () => _ = ChooseSheet(score));
        ToolTip.SetTip(_readSheet, L.T("Come vedi il foglio: nastro che scorre, pagine ferme o righe che salgono"));
        _readMarker = Look.Classic("", clicked: () => score.ReadMarker = !score.ReadMarker);
        ToolTip.SetTip(_readMarker, L.T("Segna o no sulla partitura il punto dove sei arrivato"));
        _readStaves = Look.Classic("", clicked: () => _ = ChooseStaves(score));
        ToolTip.SetTip(_readStaves, Ripieno.Player.Controls.ScoreView.HowStaves);
        _readSlower = Look.Classic("−", clicked: () => score.ChangeReadPace(-1));
        ToolTip.SetTip(_readSlower, L.T("Più lento"));
        _readQuicker = Look.Classic("+", clicked: () => score.ChangeReadPace(1));
        ToolTip.SetTip(_readQuicker, L.T("Più svelto"));
        _readMetronome = Look.Classic(L.T("= metronomo"), clicked: () => score.PaceFromMetronome());
        ToolTip.SetTip(_readMetronome, L.T("Prende il tempo dal metronomo: la partitura va ai suoi battiti al minuto"));
        _readBack = Look.Classic("‹", clicked: () => score.TurnPage(-1));
        _readOn = Look.Classic("›", clicked: () => score.TurnPage(1));
        ToolTip.SetTip(_readBack, Ripieno.Player.Controls.ScoreView.HowToTurn);
        ToolTip.SetTip(_readOn, Ripieno.Player.Controls.ScoreView.HowToTurn);
        // A piston or a toe stud of the console turns the page: connected as the buttons of the registration bar are
        foreach (var (button, direction) in new[] { (_readBack, -1), (_readOn, 1) })
            button.AddHandler(PointerPressedEvent, (_, e) =>
            {
                if (!e.GetCurrentPoint(button).Properties.IsRightButtonPressed) return;
                _ = MidiLearnBox.Ask(this, MidiLearning.ForTarget(session, ControlMidi.PageTarget(direction)));
                e.Handled = true;
            }, global::Avalonia.Interactivity.RoutingStrategies.Tunnel);
        var bar = new DockPanel { LastChildFill = true };
        foreach (var b in new[] { _readRestart, _readClose, _readAdvance, _readSlower, _readQuicker, _readMetronome, _readStaves, _readSheet, _readMarker, _readBack, _readOn })
        {
            b.Margin = new Thickness(0, 0, 8, 0);
            DockPanel.SetDock(b, Dock.Left);
            bar.Children.Add(b);
        }
        _readText.Margin = new Thickness(8, 0, 0, 0);
        bar.Children.Add(_readText);
        _readBar = new Border { Background = Look.Ground, BorderBrush = Look.Line, BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(10, 6), Child = bar };
        var withScore = new DockPanel();
        DockPanel.SetDock(_readBar, Dock.Top);
        withScore.Children.Add(_readBar);
        withScore.Children.Add(score);
        _scoreChoices = ScoreChoices(session, score);
        score.ReadingChanged += () => { ShowReading(score); ShowScoreOrChoices(session, score); };
        ShowReading(score);
        ShowScoreOrChoices(session, score);
        return new Grid { Children = { withScore, _scoreChoices } };
    }

    /// <summary>The three choices of an empty Partitura, big and in the middle (touch screen), shrunk on a small one.</summary>
    private Control ScoreChoices(OrganSession session, Ripieno.Player.Controls.ScoreView score)
    {
        Button Choice(string glyph, string title, string line, Action clicked)
        {
            var b = Look.Classic(new StackPanel
            {
                Spacing = 10,
                Children =
                {
                    new TextBlock { Text = glyph, FontFamily = Look.Icons, FontSize = 36, Foreground = Look.Brass, HorizontalAlignment = HorizontalAlignment.Center },
                    new TextBlock { Text = title, FontSize = 22, FontWeight = global::Avalonia.Media.FontWeight.SemiBold, Foreground = Look.Ink, HorizontalAlignment = HorizontalAlignment.Center, TextWrapping = global::Avalonia.Media.TextWrapping.Wrap, TextAlignment = global::Avalonia.Media.TextAlignment.Center },
                    new TextBlock { Text = line, FontSize = 14, Foreground = Look.Muted, TextWrapping = global::Avalonia.Media.TextWrapping.Wrap, TextAlignment = global::Avalonia.Media.TextAlignment.Center },
                },
            }, clicked: clicked);
            b.Width = 340;
            b.MinHeight = 200;
            b.Margin = new Thickness(12);
            b.Padding = new Thickness(18);
            b.HorizontalContentAlignment = HorizontalAlignment.Center;
            b.VerticalContentAlignment = VerticalAlignment.Center;
            return b;
        }
        var row = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Children =
            {
                Choice("\uF3DE",L.T("Apri/Modifica partiture MusicXML"), L.T("Nell'Editor partiture: una partitura nuova o un file MusicXML da correggere, con le tastiere dell'organo o con il mouse"), () => OpenScrivi(session)),
                Choice("\uF42F",L.T("Apri un canto/musica"), L.T("Da suonare tu: l'organo non suona, la partitura segue le tue note e il tuo tempo"), () => OpenToRead(session, score)),
            },
        };
        return new Border
        {
            Background = Look.GroundDeep,
            Child = new Viewbox { Stretch = global::Avalonia.Media.Stretch.Uniform, StretchDirection = global::Avalonia.Media.StretchDirection.DownOnly, Margin = new Thickness(16), Child = row },
        };
    }

    /// <summary>The score when there is something to show (a MIDI or canto playing, a piece to read), else the three choices.</summary>
    private void ShowScoreOrChoices(OrganSession session, Ripieno.Player.Controls.ScoreView score)
    {
        if (_scoreChoices == null || _readBar == null) return;
        bool reading = score.ReadingName != null;
        // 12 Dec 2026, user: a MIDI heard to its end stays on the bar, but its score has scrolled past the last bar and
        // the page looked empty: a finished piece that is not playing counts as nothing to show, the choices come back
        bool songShown = session.Song is { } song && (song.Playing || !song.Finished);
        _scoreChoices.IsVisible = !reading && !songShown;
        _readBar.IsVisible = reading;
    }

    /// <summary>
    /// «Apri/Modifica partiture MusicXML» (2 Dec 2026, user: «apre il nostro score editor e lì ci chiede nuovo o apri»):
    /// «Scrivi» on the score in progress, else it asks «Nuova partitura» or «Apri…». A canto's music is corrected from the
    /// Canti instead (canto editor › Altro › «Modifica nell'Editor partiture»), so its sections and stanzas stay with it.
    /// </summary>
    /// <remarks>The one door to the editor: the Partitura's choice and the console's «Editor partiture» button.</remarks>
    private async void OpenScrivi(OrganSession session)
    {
        if (session.Organ == null) return;
        if (ScoreInEditor != null) { ReopenScoreWork(session); return; }   // the score left in the editor first
        // A piece on the stand, a canto or music of the Canti: PageDoors (2 Dec 2026, user: «se hai qualcosa aperto da
        // liturgia canti o prove del coro non fa aprire»)
        if (!await MayOpen(session, Door.Editor)) return;
        ShowScoreWriter(session);
        _scoreWriter?.AskStart();
    }

    private void ShowReading(Ripieno.Player.Controls.ScoreView score)
    {
        bool reading = score.ReadingName != null;
        if (_readRestart != null) _readRestart.IsVisible = reading;
        if (_readClose != null) _readClose.IsVisible = reading;
        var advance = score.ReadAdvance;
        bool steady = advance == ReadAlongAdvance.Steady, byHand = advance == ReadAlongAdvance.ByHand;
        if (_readAdvance != null) _readAdvance.Content = L.F("Avanza: {0}", Ripieno.Player.Controls.ScoreView.AdvanceName(advance));
        if (_readSheet != null) _readSheet.Content = L.F("Foglio: {0}", Ripieno.Player.Controls.ScoreView.SheetName(score.ReadSheet));
        if (_readMarker != null)
        {
            _readMarker.Content = score.ReadMarker ? L.T("Segnaposto: sì") : L.T("Segnaposto: no");
            _readMarker.IsVisible = !byHand;   // turned by hand there is no place reached to mark
        }
        if (_readStaves != null)
        {
            var staves = score.ReadStaves;
            int played = staves.Count(s => s.Played);
            _readStaves.Content = played == staves.Count ? L.T("Righi: tutti") : L.F("Righi: {0} di {1}", played, staves.Count);
            // One part only, or nothing listened to: nothing to choose
            _readStaves.IsVisible = staves.Count > 1 && (advance is ReadAlongAdvance.Melody or ReadAlongAdvance.AllNotes);
        }
        if (_readSlower != null) _readSlower.IsVisible = steady;
        if (_readMetronome != null) _readMetronome.IsVisible = steady;
        if (_readQuicker != null) _readQuicker.IsVisible = steady;
        string name = score.ReadingName ?? "";
        string how = Ripieno.Player.Controls.ScoreView.HowFromConsole + "\n" + Ripieno.Player.Controls.ScoreView.HowToRead
                     + "\n" + Ripieno.Player.Controls.ScoreView.AdvanceHow(advance) + "\n" + Ripieno.Player.Controls.ScoreView.HowToTurn;
        ToolTip.SetTip(_readText, how);
        string pace = score.ReadPace is { } p ? L.F(" · tempo {0:0}%", p * 100) : "";
        _readText.Text = score.ReadingState switch
        {
            null => how,
            _ when byHand => L.F("«{0}»: giri tu le pagine", name),
            ReadAlongState.Waiting when steady => L.F("«{0}»: ferma, parte al primo tasto e va a tempo", name) + pace,
            ReadAlongState.Waiting => L.F("«{0}»: ferma, parte quando attacchi il brano", name) + "\n" + Ripieno.Player.Controls.ScoreView.AdvanceHow(advance),
            ReadAlongState.Following when steady => L.F("«{0}»: va a tempo", name) + pace,
            ReadAlongState.Following => L.F("«{0}»: segue le note e il tempo che suoni", name),
            ReadAlongState.Stopped when steady => L.F("«{0}»: ferma, riparte al primo tasto", name) + pace,
            ReadAlongState.Stopped => L.F("«{0}»: ti sei fermato, riparte quando riprendi (anche da una strofa più avanti)", name),
            _ => L.F("«{0}»: finito, riparte se riattacchi dall'inizio", name),
        };
    }

    private async Task ChooseAdvance(Ripieno.Player.Controls.ScoreView score)
    {
        var all = Enum.GetValues<ReadAlongAdvance>();
        string how = string.Join("\n\n", all.Select(a => Ripieno.Player.Controls.ScoreView.AdvanceName(a) + ". " + Ripieno.Player.Controls.ScoreView.AdvanceHow(a)));
        int chosen = await TouchChoice.Choose(this, L.T("Che cosa fa avanzare la partitura"), how, Array.IndexOf(all, score.ReadAdvance), all.Select(Ripieno.Player.Controls.ScoreView.AdvanceName).ToArray());
        if (chosen >= 0) score.ReadAdvance = all[chosen];
    }

    /// <summary>The box of the staves: one row a part, touched to say «lo suono» or «non lo suono», then «Fatto».</summary>
    private Task ChooseStaves(Ripieno.Player.Controls.ScoreView score) => TouchBox.Show(this, done =>
    {
        var stack = new StackPanel();
        stack.Children.Add(TouchBox.Title(L.T("Quali righi suoni")));
        stack.Children.Add(new TextBlock { Text = Ripieno.Player.Controls.ScoreView.HowStaves, FontSize = 15, Foreground = Look.Muted, TextWrapping = global::Avalonia.Media.TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 22) });
        var rows = new List<(string Name, Button Row)>();
        void Show()
        {
            var now = score.ReadStaves;
            foreach (var (name, row) in rows)
                row.Content = now.First(s => s.Name == name).Played ? L.F("✓  {0}: lo suono", name) : L.F("—  {0}: non lo suono", name);
        }
        foreach (var (name, _) in score.ReadStaves)
        {
            var row = TouchBox.Row("", primary: false, () =>
            {
                score.PlayStaff(name, !score.ReadStaves.First(s => s.Name == name).Played);
                Show();
            });
            rows.Add((name, row));
            stack.Children.Add(row);
        }
        Show();
        stack.Children.Add(TouchBox.Row(L.T("Fatto"), primary: true, () => done(true)));
        return TouchBox.Frame(stack, 560);
    }, false);

    private async Task ChooseSheet(Ripieno.Player.Controls.ScoreView score)
    {
        var all = Enum.GetValues<Ripieno.Player.Services.ScoreSheet>();
        string how = string.Join("\n\n", all.Select(s => Ripieno.Player.Controls.ScoreView.SheetName(s) + ". " + Ripieno.Player.Controls.ScoreView.SheetHow(s)))
                     + "\n\n" + Ripieno.Player.Controls.ScoreView.HowToTurn;
        int chosen = await TouchChoice.Choose(this, L.T("Come vedi il foglio"), how, Array.IndexOf(all, score.ReadSheet), all.Select(Ripieno.Player.Controls.ScoreView.SheetName).ToArray());
        if (chosen >= 0) score.ReadSheet = all[chosen];
    }

    /// <summary>The keys that turn the score read while the Partitura is shown (a page-turner pedal sends these): true when taken.</summary>
    private bool TurnKey(global::Avalonia.Input.Key key)
    {
        if (_score is not { ReadingName: not null } score || _scoreTab?.IsChecked != true || !score.IsEffectivelyVisible) return false;
        switch (key)
        {
            case global::Avalonia.Input.Key.PageDown or global::Avalonia.Input.Key.Right: score.TurnPage(1); return true;
            case global::Avalonia.Input.Key.PageUp or global::Avalonia.Input.Key.Left: score.TurnPage(-1); return true;
            case global::Avalonia.Input.Key.Home: score.RestartReading(); return true;
            default: return false;
        }
    }

    private async void OpenToRead(OrganSession session, Ripieno.Player.Controls.ScoreView score)
    {
        // 30 Nov 2026, user: «fa come in canti se no non si sa cosa sta facendo»: the piece is chosen on the Canti page
        // (moments and folders, its «Leggo l'archivio dei canti…» while the archive is read), the one way to walk them
        if (!await MayOpen(session, Door.ReadAlong)) return;
        session.SilenceBarPiece();
        ShowCanti(session, then: page => page.PickToRead(file => _ = ReadFileAsync(session, score, file), CloseOverlays));
    }

    private async Task ReadFileAsync(OrganSession session, Ripieno.Player.Controls.ScoreView score, string file)
    {
        CloseOverlays();
        if (_scoreTab != null) _scoreTab.IsChecked = true;
        _readText.Text = L.F("Apro «{0}»…", Path.GetFileNameWithoutExtension(file));
        try
        {
            var (music, speed) = await Task.Run(() => OrganSession.ReadAlongPiece(file));
            Dispatcher.UIThread.Post(() => score.ReadAlong(music, speed, Path.GetFileNameWithoutExtension(file)));
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or FormatException
                                       or System.Xml.XmlException or ArgumentException or InvalidOperationException)
        {
            AudioLoadLog.AppendError("brano da leggere non letto", ex);
            ShowReading(score);
            await TouchChoice.Tell(this, L.T("Brano non letto"), L.F("Non riesco a leggere il brano: {0}", ex.Message));
        }
    }
}
