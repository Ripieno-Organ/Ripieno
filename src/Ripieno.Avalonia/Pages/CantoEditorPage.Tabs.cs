using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Ripieno.Player;
using Ripieno.Player.Controls;
using Ripieno.Player.Engine.Liturgy;
using Ripieno.Player.Views;

namespace Ripieno.Avalonia.Pages;

/// <summary>
/// The rows of the canto editor under the score, as the WPF editor (MarkBar, OrderBar, SoundBar): the bars chosen are
/// marked as a part, the order of the parts, the sound and the breaths. Buttons and labels of <see cref="CantoEditing"/>.
/// </summary>
internal sealed partial class CantoEditorPage
{
    private Control _markBar = null!, _orderBar = null!, _soundBar = null!;

    // ------------------------------------------------------------------ «Le battute scelte sono:»

    private readonly TextBlock _sectionText = new() { FontSize = 14, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
    private Button _earlier = null!, _later = null!;

    private Control MarkBar()
    {
        var bar = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
        bar.Children.Add(Label(L.T("Le battute scelte sono:")));
        foreach (var kind in Enum.GetValues<CantoSectionKind>())
        {
            var c = BarStrip.KindColours[(int)kind];
            var b = Plain(L.T(kind.ToString()), 44, () => _ed.Mark(kind), CantoEditing.KindTip(kind));
            b.MinWidth = 120;
            b.Margin = new Thickness(0, 0, 6, 0);
            var fill = new SolidColorBrush(Color.FromArgb(150, c.R, c.G, c.B)).ToImmutable();
            b.Background = fill;
            b.BorderBrush = new SolidColorBrush(Color.FromRgb(c.R, c.G, c.B)).ToImmutable();
            b.Resources["ButtonBackgroundPointerOver"] = Look.PanelHi;
            b.Resources["ButtonBorderBrushPointerOver"] = b.BorderBrush;
            bar.Children.Add(b);
        }
        var clear = Plain(L.T("Togli (non si suonano)"), 44, _ed.ClearSelection, L.T("Cancella la scelta fatta sulle battute selezionate: escono da ogni sezione e la Liturgia le salta (finali alternativi, battute vuote)"));
        clear.Margin = new Thickness(0, 0, 6, 0);
        bar.Children.Add(clear);
        var restart = Plain(L.T("Ricomincia"), 44, () => _ = _ed.Restart(), L.T("Cancella tutte le sezioni: si riparte da zero o dalla bozza di Ripieno"));
        restart.Margin = new Thickness(0, 0, 18, 0);
        bar.Children.Add(restart);
        _earlier = Plain(L.T("◀  Un tempo prima"), 44, () => _ed.Shift(-1), L.T("La sezione scelta comincia un tempo prima (attacco in levare): la sezione prima finisce un tempo prima"));
        _later = Plain(L.T("Un tempo dopo  ▶"), 44, () => _ed.Shift(1), L.T("La sezione scelta comincia un tempo dopo"));
        _later.Margin = new Thickness(6, 0, 0, 0);
        bar.Children.Add(_earlier);
        bar.Children.Add(_later);
        bar.Children.Add(_sectionText);
        return bar;
    }

    private void ShowParts()
    {
        _sectionText.Text = _ed.SectionText;
        ToolTip.SetTip(_sectionText, _ed.SectionText);
        _earlier.IsEnabled = _later.IsEnabled = _ed.HasSection;
    }

    // ------------------------------------------------------------------ «Ordine:»

    private Button _refrainFirst = null!, _refrainEach = null!, _interlude = null!;
    private readonly TextBlock _orderText = new() { FontSize = 15, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(12, 0, 0, 0) };
    private readonly TextBlock _phraseBreath = Value(L.T("Il respiro del coro alle pause di fine frase: l'accordo si tiene sopra la pausa e tace solo per questo tempo, uguale a qualsiasi velocità. Tocca per tornare al respiro normale (0,4 s)"));

    private Control OrderBar()
    {
        _refrainFirst = Toggle(L.T("Ritornello all'inizio"), L.T("Il coro canta il ritornello una volta prima della prima strofa"), () => _ed.SetRefrainFirst(!_ed.RefrainFirst));
        _refrainEach = Toggle(L.T("Ritornello dopo ogni strofa"), L.T("Dopo ogni strofa il coro canta il ritornello"), () => _ed.SetRefrainEach(!_ed.RefrainEach));
        _interlude = Toggle(L.T("Interludio tra le strofe"), L.T("L'organo suona l'interludio dopo ogni strofa"), () => _ed.SetInterlude(!_ed.InterludeBetween));
        var label = Label(L.T("Ordine:"));
        var toggles = new StackPanel { Orientation = Orientation.Horizontal, Children = { _refrainFirst, _refrainEach, _interlude } };
        // The breath at the rests of every voice at the end of a phrase, in seconds (11 Nov 2026), right of the order
        var breath = Stepper(L.T("Respiro a fine frase"), _phraseBreath, ToolTip.GetTip(_phraseBreath) as string ?? "",
            () => _ed.SetPhraseBreath(_ed.PhraseBreath - 0.1), () => _ed.SetPhraseBreath(_ed.PhraseBreath + 0.1), () => _ed.SetPhraseBreath(null),
            L.T("Un decimo di secondo in meno"), L.T("Un decimo di secondo in più"));
        var bar = new DockPanel();
        DockPanel.SetDock(label, Dock.Left);
        DockPanel.SetDock(toggles, Dock.Left);
        DockPanel.SetDock(breath, Dock.Right);
        bar.Children.Add(label);
        bar.Children.Add(toggles);
        bar.Children.Add(breath);
        bar.Children.Add(_orderText);
        return bar;
    }

    private void ShowOrder()
    {
        _refrainFirst.IsEnabled = _refrainEach.IsEnabled = _ed.HasRefrain;
        _interlude.IsEnabled = _ed.HasInterlude;
        BarToggle.Set(_refrainFirst, _ed.RefrainFirst);
        BarToggle.Set(_refrainEach, _ed.RefrainEach);
        BarToggle.Set(_interlude, _ed.InterludeBetween);
        _orderText.Text = _ed.OrderText;
        ToolTip.SetTip(_orderText, _ed.OrderText);
        _phraseBreath.Text = _ed.PhraseBreathText;
    }

    // ------------------------------------------------------------------ «Suono:»

    private readonly List<Button> _sounds = [];
    private Button _pedal = null!, _attack = null!, _writeIntro = null!, _hands = null!, _response = null!, _refrainStops = null!, _lastStops = null!;
    private readonly TextBlock _refrainBreath = Value(L.T("Tocca per togliere la pausa"));
    private readonly TextBlock _stanzaBreath = Value(L.T("Il respiro del coro prima di ogni strofa (anche dopo il ritornello): l'ultima nota si tiene, poi il silenzio scelto qui. Tocca per tornare al respiro normale (½ tempo)"));
    private readonly TextBlock _transpose = Value(L.T("La tonalità in cui l'organo suona questo canto: la partitura resta scritta com'è. Si salva nel canto e vale solo per lui. Tocca per tornare alla tonalità scritta"), 140);

    /// <summary>"Suono: Automatico Dolce Flauti … Ripieno · Strofa → ritornello − ½ tempo + · Prima della strofa − normale + · pedaliera, attacco, tonalità".</summary>
    private Control SoundBar()
    {
        var bar = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        var label = Label(L.T("Suono:"));
        ToolTip.SetTip(label, L.T("Il suono del canto su qualsiasi organo: Ripieno lo trova fra i registri di ogni organo. Su un organo dove hai memorizzato i registri valgono quelli."));
        bar.Children.Add(label);
        foreach (var (sound, text, tip) in CantoEditing.Sounds)
        {
            var b = Toggle(L.T(text), L.F("{0}. Vale su ogni organo dove non hai memorizzato i registri.", L.T(tip)), () => _ed.SetSound(sound));
            _sounds.Add(b);
            bar.Children.Add(b);
        }
        // The stops a part has of its own, right after the canto's sound (26 Dec 2026)
        _refrainStops = Plain(_ed.PartLabel(CantoPart.Ritornello), 40, () => _ = _ed.ChoosePart(CantoPart.Ritornello),
            L.T("Altri registri per il ritornello: Ripieno li accende da solo quando suona il canto, e alla strofa rimette quelli di prima"));
        _refrainStops.Margin = new Thickness(10, 0, 0, 0);
        bar.Children.Add(_refrainStops);
        _lastStops = Plain(_ed.PartLabel(CantoPart.UltimaStrofa), 40, () => _ = _ed.ChoosePart(CantoPart.UltimaStrofa),
            L.T("Altri registri per l'ultima strofa (e il ritornello che la segue): Ripieno li accende da solo quando suona il canto"));
        _lastStops.Margin = new Thickness(6, 0, 12, 0);
        bar.Children.Add(_lastStops);
        string silence = L.T("Il silenzio fra le due parti, in tempi: segue la velocità");
        bar.Children.Add(Stepper(L.T("Strofa → ritornello"), _refrainBreath, silence, () => _ed.StepRefrainBreath(-0.5), () => _ed.StepRefrainBreath(0.5), () => _ed.SetRefrainBreath(0),
            L.T("Mezzo tempo in meno"), L.T("Mezzo tempo in più")));
        bar.Children.Add(Stepper(L.T("Prima della strofa"), _stanzaBreath, silence, () => _ed.StepStanzaBreath(-0.5), () => _ed.StepStanzaBreath(0.5), () => _ed.SetStanzaBreath(null),
            L.T("Mezzo tempo in meno"), L.T("Mezzo tempo in più")));
        _pedal = Plain(_ed.PedalLabel, 40, () => _ = _ed.ChoosePedal(), L.T("Quale rigo suona la pedaliera: di solito nessuno (chiave di violino e di basso su una tastiera), il pedale solo se la partitura ha il suo rigo"));
        _pedal.Margin = new Thickness(18, 0, 0, 0);
        bar.Children.Add(_pedal);
        _attack = Plain(_ed.AttackLabel, 40, () => _ = _ed.ChooseAttack(), L.T("Come l'organo comincia prima del coro: niente, l'introduzione segnata, le prime battute della strofa o un'intonazione inventata da Ripieno. In Liturgia si fa esattamente questo."));
        _attack.Margin = new Thickness(10, 0, 0, 0);
        bar.Children.Add(_attack);
        _response = Plain(_ed.ResponseLabel, 40, () => _ = _ed.ChooseResponse(), L.T("Salmo responsoriale, Preghiera dei fedeli: in Liturgia il canto si suona, aspetta la lettura e con «Di nuovo» si rifà da capo, finché non premi «Ferma ora»"));
        _response.Margin = new Thickness(10, 0, 0, 0);
        bar.Children.Add(_response);
        _writeIntro = Plain(L.T("Duplica come introduzione"), 40, () => _ = _ed.WriteAttackIntoCanto(),
            L.T("Tocca prima le battute da duplicare (la prima e l'ultima; di solito la prima battuta). Vengono copiate in testa alla partitura, senza parole, come «Introduzione»: le vedi prima che entri il coro e le puoi cambiare con «Note»"));
        _writeIntro.Margin = new Thickness(6, 0, 0, 0);
        bar.Children.Add(_writeIntro);
        _hands = Plain(_ed.HandsLabel, 40, () => _ = _ed.ChooseHands(), L.T("Brano d'organo: le mani sulla stessa tastiera, o un rigo su una seconda tastiera (trio)"));
        _hands.Margin = new Thickness(10, 0, 0, 0);
        bar.Children.Add(_hands);
        bar.Children.Add(Stepper(L.T("Tonalità"), _transpose, ToolTip.GetTip(_transpose) as string ?? "",
            () => _ed.SetTranspose(_ed.Canto.Transpose - 1), () => _ed.SetTranspose(_ed.Canto.Transpose + 1), () => _ed.SetTranspose(0),
            L.T("Un semitono più basso"), L.T("Un semitono più alto")));
        return bar;
    }

    private void ShowSound()
    {
        for (int i = 0; i < _sounds.Count; i++) BarToggle.Set(_sounds[i], _ed.SoundChosen(i));
        _refrainBreath.Text = _ed.RefrainBreathText;
        _stanzaBreath.Text = _ed.StanzaBreathText;
        _pedal.Content = _ed.PedalLabel;
        _attack.Content = _ed.AttackLabel;
        _transpose.Text = _ed.TransposeText;
        _hands.Content = _ed.HandsLabel;
        _hands.IsVisible = _ed.ShowsHands;
        _attack.IsVisible = _ed.ShowsAttack;
        _response.Content = _ed.ResponseLabel;
        _response.IsVisible = _ed.ShowsResponse;
        _refrainStops.Content = _ed.PartLabel(CantoPart.Ritornello);
        _refrainStops.IsVisible = _ed.ShowsPart(CantoPart.Ritornello);
        _lastStops.Content = _ed.PartLabel(CantoPart.UltimaStrofa);
        _lastStops.IsVisible = _ed.ShowsPart(CantoPart.UltimaStrofa);
        _writeIntro.IsVisible = _ed.ShowsWriteIntro;
    }
}

/// <summary>
/// The «Momenti» box (it was «Anche per…»): one button per moment of the catalogue, touched to tick or untick it, every
/// moment alike and at least one; which moments and what it says are <see cref="CantoEditing"/>'s.
/// </summary>
internal static class CantoMomentsBox
{
    /// <summary>The moments ticked (in the order of the celebration, never none) and the season (null = «Tutto l'anno»).</summary>
    public sealed record Choice(List<string> Moments, string? Season);

    /// <summary>The moments and the season chosen; null = cancelled. <paramref name="season"/>: the one written now, null/"" = none.</summary>
    public static Task<Choice?> Ask(Window? owner, string title, IReadOnlyList<string> current, string? season) =>
        TouchBox.Show<Choice?>(owner, done => Content(title, current, season, done), null);

    public static Control Content(string title, IReadOnlyList<string> current, string? season, Action<Choice?> done)
    {
        // One season at a time (the list is CantoEditing's); one written that the list lacks is offered too
        string chosenSeason = string.IsNullOrWhiteSpace(season) ? CantoEditing.WholeYear : season.Trim();
        var seasons = CantoEditing.AllSeasons.ToList();
        if (!seasons.Contains(chosenSeason, StringComparer.CurrentCultureIgnoreCase)) seasons.Add(chosenSeason);
        var seasonGrid = new global::Avalonia.Controls.Primitives.UniformGrid { Columns = 4 };
        var seasonButtons = new List<(string Season, Button Button)>();
        void ShowSeasons()
        {
            foreach (var (s, b) in seasonButtons)
            {
                bool on = string.Equals(s, chosenSeason, StringComparison.CurrentCultureIgnoreCase);
                b.Content = (on ? "✓ " : "") + L.T(s);
                Look.Lit(b, on);
            }
        }
        // «Tutto l'anno» first (it is no season), the others in alphabetical order
        foreach (string s in seasons.OrderBy(s => s == CantoEditing.WholeYear ? 0 : 1).ThenBy(s => L.T(s), StringComparer.CurrentCultureIgnoreCase))
        {
            var b = Look.Button(L.T(s));
            b.HorizontalAlignment = HorizontalAlignment.Stretch;
            b.HorizontalContentAlignment = HorizontalAlignment.Left;
            b.Margin = new Thickness(0, 0, 8, 8);
            b.FontSize = 15;
            b.Click += (_, _) => { chosenSeason = s; ShowSeasons(); };
            seasonButtons.Add((s, b));
            seasonGrid.Children.Add(b);
        }
        ShowSeasons();

        var ticked = current.Select(Ripieno.Player.Services.CantoLibrary.CatalogueName).ToHashSet(StringComparer.CurrentCultureIgnoreCase);
        var moments = CantoEditing.AllMoments;
        var grid = new global::Avalonia.Controls.Primitives.UniformGrid { Columns = 4 };
        // Shown in alphabetical order (20 Dec 2026, user), written in the order of the rite
        foreach (string moment in moments.OrderBy(m => L.T(m), StringComparer.CurrentCultureIgnoreCase))
        {
            var button = Look.Button(L.T(moment));
            button.HorizontalAlignment = HorizontalAlignment.Stretch;
            button.HorizontalContentAlignment = HorizontalAlignment.Left;
            button.Margin = new Thickness(0, 0, 8, 8);
            button.FontSize = 15;
            void Show()
            {
                bool on = ticked.Contains(moment);
                button.Content = (on ? "✓ " : "") + L.T(moment);
                Look.Lit(button, on);
            }
            Show();
            button.Click += (_, _) => { if (!ticked.Remove(moment)) ticked.Add(moment); Show(); };
            grid.Children.Add(button);
        }
        var stack = new StackPanel();
        stack.Children.Add(TouchBox.Title(L.F("Momenti · {0}", title)));
        stack.Children.Add(new TextBlock { Text = CantoEditing.MomentsText, FontSize = 14, Foreground = Look.Muted, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 16) });
        stack.Children.Add(new ScrollViewer { Content = grid, MaxHeight = 340 });
        stack.Children.Add(new TextBlock { Text = CantoEditing.SeasonText, FontSize = 14, Foreground = Look.Muted, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 12, 0, 8) });
        stack.Children.Add(seasonGrid);
        var buttons = new global::Avalonia.Controls.Primitives.UniformGrid { Columns = 2, Margin = new Thickness(0, 8, 0, 0) };
        // At least one moment: with none ticked «Fatto» waits (the text above says so)
        var ok = TouchBox.Row(L.T("Fatto"), primary: true, () =>
        {
            if (ticked.Count > 0)
                done(new Choice(moments.Where(ticked.Contains).ToList(), chosenSeason == CantoEditing.WholeYear ? null : chosenSeason));
        });
        ok.Margin = new Thickness(0, 0, 6, 0);
        var cancel = TouchBox.Row(L.T("Annulla"), primary: false, () => done(null));
        cancel.Margin = new Thickness(6, 0, 0, 0);
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        stack.Children.Add(buttons);
        return TouchBox.Frame(stack, 1100);
    }
}
