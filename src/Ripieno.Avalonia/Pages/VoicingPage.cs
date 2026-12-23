using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Ripieno.Player;
using Ripieno.Player.Services;
using Ripieno.Player.Views;

namespace Ripieno.Avalonia.Pages;

/// <summary>
/// Impostazioni organo › Intonazione, rebuilt on the WPF tab (19 Nov 2026; SettingsView «Intonazione» + VoicingPanel):
/// the title, the stops in a list on the left; once a stop is picked, its loudness and tuning, «Registro come in
/// origine», the notes of the stop as buttons and, once a note is picked, its own loudness and tuning with «Ascolta».
/// What it does: <see cref="VoicingModel"/>, the same as the WPF; here only the drawing.
/// </summary>
internal sealed class VoicingPage
{
    private readonly VoicingModel _model;
    private readonly ListBox _stopList = new() { Width = 300, Margin = new Thickness(0, 0, 24, 0), Background = Look.Panel, Foreground = Look.Ink, BorderBrush = Look.Line, BorderThickness = new Thickness(1) };
    private readonly TextBlock _stopTitle = new() { FontSize = 20, Foreground = Look.Ink, Margin = new Thickness(0, 0, 0, 4) };
    private readonly Slider _stopGain = DbSlider(), _stopCents = CentsSlider(), _noteGain = DbSlider(), _noteCents = CentsSlider();
    private readonly TextBlock _stopGainText = Value(), _stopCentsText = Value(), _noteGainText = Value(), _noteCentsText = Value();
    private readonly WrapPanel _notes = new() { Margin = new Thickness(0, 8, 0, 8) };
    private readonly TextBlock _noteTitle = new() { FontSize = 16, Foreground = Look.Ink, Margin = new Thickness(0, 4, 0, 4) };
    private readonly ToggleButton _listen;
    private readonly StackPanel _noteBox = new() { IsVisible = false };
    private readonly Dictionary<int, Button> _noteButtons = [];
    private readonly StackPanel _right = new() { IsVisible = false };
    private bool _filling;

    // «Intonazione fine»: always shown, moving only for the stops rebuilt from their harmonics
    private readonly Slider[] _fine = VoicingModel.FineMoves.Select(_ => FineSlider()).ToArray();
    private readonly TextBlock[] _fineText = VoicingModel.FineMoves.Select(_ => Value(52)).ToArray();
    private readonly TextBlock _fineNote = Look.Muted13("");
    private readonly ToggleButton _wholeOrgan;
    private readonly Button _fineReset;
    private readonly global::Avalonia.Threading.DispatcherTimer _fineLater = new() { Interval = TimeSpan.FromMilliseconds(120) };

    public Control View { get; }

    public VoicingPage(OrganSession session)
    {
        _model = new VoicingModel(session);
        foreach (var stop in _model.Stops)
            _stopList.Items.Add(new ListBoxItem { Content = stop.Title, Padding = new Thickness(8, 7), FontSize = 14, Foreground = Look.Ink, MinHeight = 0 });
        // Avalonia's names of the colours of a list (the WPF ones left the stop picked in Windows' blue, 23 Dec 2026)
        foreach (string state in new[] { "Low", "Medium", "High" }) _stopList.Resources[$"SystemControlHighlightListAccent{state}Brush"] = Look.PanelHi;
        _stopList.Resources["SystemControlHighlightListLowBrush"] = Look.Ground;
        _stopList.SelectionChanged += (_, _) => ShowStop(_stopList.SelectedIndex);

        _right.Children.Add(_stopTitle);
        _right.Children.Add(Muted(L.T("Il volume e l'accordatura del registro intero valgono per tutte le sue canne; quelli di una nota si aggiungono. "
            + "Si sentono subito (l'accordatura dalla nota successiva) e restano salvati per questo organo.")));
        _right.Children.Add(SliderRow(L.T("Volume del registro"), _stopGain, _stopGainText));
        _right.Children.Add(SliderRow(L.T("Accordatura del registro"), _stopCents, _stopCentsText));
        var resetStop = Look.Classic(L.T("Registro come in origine"), clicked: () =>
        {
            _fineLater.Stop();
            _model.ResetStop();
            ShowStop(_model.Stop);
        });
        resetStop.Height = 40;
        resetStop.HorizontalAlignment = HorizontalAlignment.Left;
        resetStop.Margin = new Thickness(0, 4, 0, 12);
        _right.Children.Add(resetStop);
        _right.Children.Add(new TextBlock { Text = L.T("Le note del registro"), FontSize = 16, Foreground = Look.Ink });
        _right.Children.Add(_notes);

        _listen = Toggle(L.T("Ascolta"), 110, L.T("Fa suonare la nota scelta mentre muovi i cursori"));
        _listen.IsCheckedChanged += (_, _) => _model.Listen(_listen.IsChecked == true);
        _noteBox.Children.Add(_noteTitle);
        _noteBox.Children.Add(SliderRow(L.T("Volume della nota"), _noteGain, _noteGainText));
        _noteBox.Children.Add(SliderRow(L.T("Accordatura della nota"), _noteCents, _noteCentsText));
        var resetNote = Look.Classic(L.T("Nota come il registro"), clicked: () => { _noteGain.Value = 0; _noteCents.Value = 0; });
        resetNote.Height = 40;
        _noteBox.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 0), Children = { _listen, resetNote } });
        _right.Children.Add(_noteBox);

        // loudness is heard on the note sounding; a new tuning needs the note started again
        _stopGain.ValueChanged += (_, _) => StopChanged(retune: false);
        _stopCents.ValueChanged += (_, _) => StopChanged(retune: true);
        _noteGain.ValueChanged += (_, _) => NoteChanged(retune: false);
        _noteCents.ValueChanged += (_, _) => NoteChanged(retune: true);

        // The fine voicing: a box of its own at the right, there whatever stop is picked (user, 23 Nov 2026: «compare sempre
        // tutto... almeno si vede subito, se no non si sa che esistono»)
        _wholeOrgan = Toggle(L.T("Tutto l'organo"), 130, L.T("I cursori valgono per tutti i registri ricostruiti dalle armoniche; quelli di un registro si aggiungono"));
        _wholeOrgan.IsCheckedChanged += (_, _) =>
        {
            _model.WholeOrgan = _wholeOrgan.IsChecked == true;
            ShowFine();
        };
        _fineReset = Look.Classic(L.T("Come l'originale"), clicked: () =>
        {
            foreach (var slider in _fine) slider.Value = 0;
        });
        _fineReset.Height = 40;
        var fineBox = new StackPanel { Width = 400, Margin = new Thickness(24, 0, 0, 0) };
        fineBox.Children.Add(new TextBlock { Text = L.T("Intonazione fine"), FontSize = 20, Foreground = Look.Ink, Margin = new Thickness(0, 0, 0, 4) });
        _fineNote.TextWrapping = TextWrapping.Wrap;
        _fineNote.Margin = new Thickness(0, 0, 0, 12);
        fineBox.Children.Add(_fineNote);
        for (int i = 0; i < _fine.Length; i++)
        {
            var (name, tip, _, _) = VoicingModel.FineMoves[i];
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("110,*,Auto"), Margin = new Thickness(0, 4) };
            var label = new TextBlock { Text = L.T(name), FontSize = 14, Foreground = Look.Ink, VerticalAlignment = VerticalAlignment.Center };
            ToolTip.SetTip(label, L.T(tip));
            ToolTip.SetTip(_fine[i], L.T(tip));
            row.Children.Add(label);
            Grid.SetColumn(_fine[i], 1);
            Grid.SetColumn(_fineText[i], 2);
            row.Children.Add(_fine[i]);
            row.Children.Add(_fineText[i]);
            fineBox.Children.Add(row);
            _fine[i].ValueChanged += (_, _) => FineChanged();
        }
        fineBox.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0), Children = { _wholeOrgan, _fineReset } });
        // The sound is made again a moment after the slider stops, not at every step of it
        _fineLater.Tick += async (_, _) =>
        {
            _fineLater.Stop();
            var fine = new Ripieno.Core.Synthesis.FineVoicing();
            for (int i = 0; i < _fine.Length; i++) VoicingModel.FineMoves[i].Set(fine, _fine[i].Value / 100);
            await _model.SetFine(fine);
        };
        ShowFine();

        var title = new TextBlock { Text = L.T("Intonazione dei registri e delle canne"), FontFamily = Look.Display, FontSize = 34, Foreground = Look.Ink, Margin = new Thickness(0, 40, 0, 12) };
        Control content;
        if (_model.Stops.Count == 0) content = Muted(L.T("Questo organo non ha registri da intonare."));
        else
        {
            var detail = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto") };
            detail.Children.Add(_stopList);
            var scroll = new ScrollViewer { Content = _right };
            Grid.SetColumn(scroll, 1);
            detail.Children.Add(scroll);
            Grid.SetColumn(fineBox, 2);
            detail.Children.Add(fineBox);
            content = detail;
        }
        var page = new Grid { Margin = new Thickness(24, 12), RowDefinitions = new RowDefinitions("Auto,*") };
        page.Children.Add(title);
        Grid.SetRow(content, 1);
        page.Children.Add(content);
        // Nothing keeps sounding once the page is left
        page.DetachedFromVisualTree += (_, _) => _listen.IsChecked = false;
        View = page;
    }

    private static Slider DbSlider() => Look.ClassicSlider(new Slider
    {
        Minimum = VoicingModel.MinDb, Maximum = VoicingModel.MaxDb, TickFrequency = 0.5, IsSnapToTickEnabled = true,
        SmallChange = 0.5, LargeChange = 3, VerticalAlignment = VerticalAlignment.Center, MinHeight = 0, Height = 26,
    });

    private static Slider CentsSlider() => Look.ClassicSlider(new Slider
    {
        Minimum = -VoicingModel.MaxCents, Maximum = VoicingModel.MaxCents, TickFrequency = 1, IsSnapToTickEnabled = true,
        SmallChange = 1, LargeChange = 10, VerticalAlignment = VerticalAlignment.Center, MinHeight = 0, Height = 26,
    });

    /// <summary>A button that stays pressed, brass while it is.</summary>
    private static ToggleButton Toggle(string text, double minWidth, string tip)
    {
        var toggle = new ToggleButton
        {
            Content = text, MinWidth = minWidth, Height = 40, Margin = new Thickness(0, 0, 8, 0), FontSize = 14, Foreground = Look.Ink, Background = Brushes.Transparent,
            BorderBrush = Look.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
        };
        foreach (string state in new[] { "Checked", "CheckedPointerOver", "CheckedPressed" })
        {
            toggle.Resources["ToggleButtonBackground" + state] = Look.Brass;
            toggle.Resources["ToggleButtonForeground" + state] = Look.OnBrass;
        }
        ToolTip.SetTip(toggle, tip);
        return toggle;
    }

    private static Slider FineSlider() => Look.ClassicSlider(new Slider
    {
        Minimum = -100, Maximum = 100, TickFrequency = 5, IsSnapToTickEnabled = true,
        SmallChange = 5, LargeChange = 25, VerticalAlignment = VerticalAlignment.Center, MinHeight = 0, Height = 26,
    });

    /// <summary>The fine sliders for what they act on now (the stop picked or the whole organ), off where there is nothing to move.</summary>
    private void ShowFine()
    {
        _fineLater.Stop();   // a change still waiting belonged to what was shown before
        bool enabled = _model.FineEnabled;
        _fineNote.Text = !_model.WholeOrgan && _model.Stop >= 0 && !_model.StopIsLive
            ? L.T("Questo registro è a campioni: qui si regolano volume e accordatura.")
            : L.T("Solo per i registri ricostruiti dalle armoniche (Organo Ripieno Fourier).");
        _filling = true;
        var fine = _model.Fine;
        for (int i = 0; i < _fine.Length; i++)
        {
            _fine[i].Value = enabled ? Math.Round(VoicingModel.FineMoves[i].Get(fine) * 100) : 0;
            _fine[i].IsEnabled = enabled;
            _fine[i].Opacity = enabled ? 1 : 0.4;
        }
        _filling = false;
        _fineReset.IsEnabled = enabled;
        _wholeOrgan.IsEnabled = _model.HasLive;
        UpdateTexts();
    }

    private void FineChanged()
    {
        UpdateTexts();
        if (_filling) return;
        _fineLater.Stop();
        _fineLater.Start();
    }

    private static TextBlock Value(double width = 80) => new() { Width = width, FontSize = 14, Foreground = Look.Ink, VerticalAlignment = VerticalAlignment.Center, TextAlignment = TextAlignment.Right };

    private static TextBlock Muted(string text)
    {
        var muted = Look.Muted13(text);
        muted.TextWrapping = TextWrapping.Wrap;
        muted.Margin = new Thickness(0, 0, 0, 12);
        muted.MaxWidth = 760;
        muted.HorizontalAlignment = HorizontalAlignment.Left;
        return muted;
    }

    private static Grid SliderRow(string label, Slider slider, TextBlock value)
    {
        // As wide as the room between the list and the fine voicing leaves, up to 760
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("220,*,Auto"), Margin = new Thickness(0, 4), MaxWidth = 760, HorizontalAlignment = HorizontalAlignment.Stretch };
        row.Children.Add(new TextBlock { Text = label, FontSize = 14, Foreground = Look.Ink, VerticalAlignment = VerticalAlignment.Center });
        Grid.SetColumn(slider, 1);
        Grid.SetColumn(value, 2);
        row.Children.Add(slider);
        row.Children.Add(value);
        return row;
    }

    private void ShowStop(int index)
    {
        _listen.IsChecked = false;
        _model.PickStop(index);
        _right.IsVisible = index >= 0;
        ShowFine();
        if (index < 0) return;
        var item = _model.Stops[index];
        _stopTitle.Text = $"{item.Stop.Name}  ·  {item.Manual.Name}";
        _filling = true;
        var adjust = _model.StopAdjust;
        _stopGain.Value = adjust.GainDb;
        _stopCents.Value = adjust.Cents;
        _filling = false;
        UpdateTexts();
        FillNotes();
    }

    private void FillNotes()
    {
        _notes.Children.Clear();
        _noteButtons.Clear();
        _noteBox.IsVisible = false;
        foreach (var note in _model.Notes())
        {
            var button = Look.Classic(note.Name, clicked: () => ShowNote(note));
            button.Width = 64;
            button.Height = 40;
            button.FontSize = 13;
            button.Padding = new Thickness(0);
            button.Margin = new Thickness(0, 0, 4, 4);
            button.IsEnabled = note.HasPipe;
            Mark(button, note.Key);
            _notes.Children.Add(button);
            _noteButtons[note.Key] = button;
        }
    }

    /// <summary>The note picked has a brass frame; a note with a voicing of its own is written in bold.</summary>
    private void Mark(Button button, int key)
    {
        button.BorderBrush = key == _model.Key ? Look.Brass : Look.Line;
        bool voiced = _model.IsVoiced(key);
        button.FontWeight = voiced ? FontWeight.Bold : FontWeight.Normal;
        ToolTip.SetTip(button, voiced ? L.T("Nota intonata a parte") : null);
    }

    private void ShowNote(VoicingModel.NoteItem note)
    {
        _model.PickNote(note.Key);
        _noteBox.IsVisible = true;
        _noteTitle.Text = L.F("Nota {0}", note.Name);
        foreach (var (key, button) in _noteButtons) Mark(button, key);
        _filling = true;
        var adjust = _model.NoteAdjust;
        _noteGain.Value = adjust.GainDb;
        _noteCents.Value = adjust.Cents;
        _filling = false;
        UpdateTexts();
        // «Ascolta» pressed before any note was picked: the note sounds now
        if (_listen.IsChecked == true) _model.Listen(true);
    }

    private void StopChanged(bool retune)
    {
        UpdateTexts();
        if (!_filling) _model.SetStop(_stopGain.Value, _stopCents.Value, retune);
    }

    private void NoteChanged(bool retune)
    {
        UpdateTexts();
        if (_filling || _model.Key < 1) return;
        _model.SetNote(_noteGain.Value, _noteCents.Value, retune);
        if (_noteButtons.TryGetValue(_model.Key, out var button)) Mark(button, _model.Key);
    }

    private void UpdateTexts()
    {
        _stopGainText.Text = VoicingModel.Db(_stopGain.Value);
        _stopCentsText.Text = VoicingModel.Cents(_stopCents.Value);
        _noteGainText.Text = VoicingModel.Db(_noteGain.Value);
        _noteCentsText.Text = VoicingModel.Cents(_noteCents.Value);
        for (int i = 0; i < _fine.Length; i++) _fineText[i].Text = $"{_fine[i].Value:+0;-0;0}";
    }
}
