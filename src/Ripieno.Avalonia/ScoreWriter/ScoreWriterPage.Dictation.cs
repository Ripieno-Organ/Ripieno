using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Ripieno.Avalonia.Pages;
using Ripieno.Player;
using Ripieno.ScoreWriter.Lyrics;

namespace Ripieno.Avalonia.ScoreWriter;

/// <summary>
/// «Parole della strofa»: the words of a stanza said, sung over the music or pasted; Ripieno cuts them into syllables
/// and, once checked in the box, puts them on the notes from the note selected - with nothing selected, from the first
/// note of the sung line. Said (no music), from stanza 2 on, when stanza 1 is there, the syllables go where stanza 1 has
/// one (its held notes and notes without words stay so): no time needed. Sung over the music, every stanza goes where it
/// was sung, stanza 1 only a hint (19 Dec 2026): the moments come from the voice itself (<see cref="SungTake"/>). The box
/// shows how many syllables there are and how many notes take one, so a missing or extra syllable shows at once.
/// </summary>
internal sealed partial class ScoreWriterPage
{
    private async Task Dictate()
    {
        StopPlaying();
        if (!_ed.EnsureLyricStart())
        {
            await TouchChoice.Tell(Owner, L.T("Nessuna nota"), L.T("Scrivi prima la melodia: le parole vanno sulle sue note."));
            return;
        }
        await TouchBox.Show<bool>(Owner, done => DictationBox(done), false);
    }

    private Control DictationBox(Action<bool> done)
    {
        var dictation = new Dictation();
        var cancel = new CancellationTokenSource();
        int notes = _ed.LyricNoteCount();
        var firstStanza = _ed.SyllablePattern(0);
        string firstText = _ed.LyricsTextFromSelection(0);
        // Stanza 1 already written: the box starts on the first stanza still empty
        int start = 0;
        while (start < 5 && _ed.SyllablePattern(start) != null) start++;
        var verse = new ComboBox { ItemsSource = new[] { "1", "2", "3", "4", "5", "6" }, SelectedIndex = start, MinHeight = 40, FontSize = 15 };
        // The notes the words go on: stanza 1's syllables for the other stanzas, else every note in a row
        List<bool>? Model() => verse.SelectedIndex > 0 ? firstStanza : null;
        string Flow(string text) => Model() is { } model
            ? SungLyrics.LikeFirstStanza(model, text, firstText)
            : SungLyrics.LikeFirstStanza(Enumerable.Repeat(true, notes).ToList(), text);
        var status = new TextBlock { Foreground = Look.Muted, FontSize = 14, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 6) };
        var words = new TextBox
        {
            AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Height = 150, FontSize = 18, Background = Look.PanelHi, Foreground = Look.Ink,
            BorderBrush = Look.Line, CaretBrush = Look.Ink, Watermark = L.T("Le parole dettate compaiono qui, divise in sillabe; oppure incolla qui la strofa e premi «Dividi in sillabe»"),
        };
        var count = new TextBlock { Foreground = Look.Ink, FontSize = 14, Margin = new Thickness(0, 6, 0, 12) };
        void Count()
        {
            var pieces = Ripieno.ScoreWriter.Editing.Editor.Syllables(words.Text ?? "");
            int syllables = pieces.Count(x => x.Length > 0);
            var model = Model();
            int places = model?.Count(x => x) ?? notes;
            count.Text = model != null
                ? L.F("{0} sillabe · {1} nella strofa 1", syllables, places)
                : L.F("{0} sillabe · {1} note dalla prima", syllables, notes);
            count.Foreground = model != null ? (syllables != places ? Look.Danger : Look.Ink) : pieces.Count > notes ? Look.Danger : Look.Ink;
        }
        words.TextChanged += (_, _) => Count();
        verse.SelectionChanged += (_, _) => Count();
        Count();
        // Pasted text (from a PDF, a site): cut into syllables and laid like stanza 1
        var cutButton = TouchBox.Row(L.T("✂ Dividi in sillabe"), primary: false, () =>
        {
            var plain = (words.Text ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
                .Select(w => w.Replace("-", "").Replace("_", "")).Where(w => w.Length > 0);
            words.Text = Flow(string.Join(" ", plain));
        });
        ToolTip.SetTip(cutButton, L.T("Prende il testo della casella (anche incollato), lo divide in sillabe e lo mette come la strofa 1 (dalla strofa 2 in poi)"));

        var record = TouchBox.Row(L.T("● Registra (solo la voce)"), primary: true, () => { });
        var sing = TouchBox.Row(L.T("♪ Canta con la musica"), primary: false, () => { });
        ToolTip.SetTip(sing, L.T("L'organo suona dalla battuta della prima nota e tu canti la strofa: ogni parola va sulla nota su cui l'hai cantata. Meglio con le cuffie, così il microfono sente solo la voce."));
        sing.IsEnabled = _session.Organ != null && Dictation.CanRecord;
        record.IsEnabled = Dictation.CanRecord;
        if (!Dictation.CanRecord) status.Text = L.T("Su questo sistema il microfono non si può ancora usare (per ora solo Windows): incolla il testo e premi «Dividi in sillabe».");
        // While the stanza is said or sung the box shrinks to a strip with the time and «Fine» (user, 4 Dec 2026: «riduci a
        // icona la registrazione con uno stop»): the score shows, with the bar running over it while the organ plays
        Action<bool> shrink = _ => { };
        var stripText = new TextBlock { Foreground = Look.Ink, FontSize = 15, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10) };
        bool withMusic = false;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        timer.Tick += (_, _) =>
        {
            status.Text = L.F("Sto ascoltando… {0:0} s   (premi «Fine» quando hai finito la strofa)", dictation.Seconds);
            stripText.Text = L.F("● Sto ascoltando… {0:0} s", dictation.Seconds) + (withMusic ? "   " + L.T("canta seguendo la stanghetta") : "");
        };
        Button? running = null;            // the button that started what is going on
        bool busy = false;                 // writing the words of a take
        // The speech model downloaded at once, while the stanza is said (not after the take)
        if (Dictation.CanRecord && Dictation.FoundModel() == null && Dictation.SpaceProblem() == null)
        {
            var fetch = Dictation.Model();
            var shown = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
            shown.Tick += (_, _) =>
            {
                if (fetch.IsCompleted)
                {
                    shown.Stop();
                    if (running == null && fetch.IsCompletedSuccessfully && status.Text?.StartsWith(L.T("Scarico il riconoscimento vocale"), StringComparison.Ordinal) == true)
                        status.Text = L.T("Riconoscimento vocale pronto.");
                    return;
                }
                if (running == null && !busy && Dictation.Fetched is double f)
                    status.Text = L.F("Scarico il riconoscimento vocale (una volta sola, 190 MB)… {0:0}%", f * 100) + "  " + L.T("Intanto puoi già dettare.");
            };
            shown.Start();
        }
        List<SungNote> heardNotes = [];   // the notes as the music plays them, for a take sung over it
        double musicAtMs = 0;              // where the music's start falls on the recording's clock
        Action? musicEnded = null;

        bool counting = false;             // «3 2 1 Vai!» shown before the take starts

        // A count before the take (user, 4 Dec 2026: «fammi un conto alla rovescia 3 2 1 vai»): one beat of the score's tempo
        // each, in the strip already shrunk, so the organist sees the bar where the music starts; «Fine» during it = no take
        async void Begin(Button button, bool music)
        {
            if (Dictation.SpaceProblem() is { } full) { status.Text = full; return; }
            running = button;
            withMusic = music;
            (button == record ? sing : record).IsEnabled = false;
            button.Content = L.T("■ Fine");
            stripText.Text = "";
            shrink(true);
            counting = true;
            int beat = (int)Math.Clamp(60000.0 / Math.Max(20, _ed.Score.Tempo), 500, 1200);
            stripText.FontSize = 40;
            stripText.FontWeight = FontWeight.Bold;
            foreach (string count in new[] { "3", "2", "1" })
            {
                stripText.Text = count;
                await Task.Delay(beat);
                if (running != button || !counting) return;   // «Fine» or the box closed during the count
            }
            counting = false;
            stripText.Text = L.T("Vai!");
            try { dictation.Start(); }
            catch (Exception ex) when (ex is NAudio.MmException or InvalidOperationException)
            {
                running = null;
                stripText.FontSize = 15;
                stripText.FontWeight = FontWeight.Normal;
                shrink(false);
                Restore(button);
                status.Text = L.F("Il microfono non risponde: {0}", ex.Message);
                return;
            }
            if (music)
            {
                // The notes' moments from the start of the music, as ScorePlayer plays them (fermatas and «rit.» too)
                heardNotes = _ed.LyricNotesHeard();
                musicEnded = () => Dispatcher.UIThread.Post(() => { if (running == button) _ = End(); });
                _player.Stopped += musicEnded;
                int part = _ed.Selected!.Value.Staff;
                PlayFrom(_ed.Selected!.Value.Measure, heard: _singAlong switch
                {
                    SingAlong.Part => s => s == part,
                    SingAlong.Organ => s => !_ed.Score.IsSung(s),
                    _ => null,
                });
            }
            // only the voice: the bar runs over the score all the same, silent, to read along (user, 4 Dec 2026)
            else PlayFrom(_ed.Selected!.Value.Measure, silent: true);
            // «Vai!» stays a beat, then the time of the take
            DispatcherTimer.RunOnce(() =>
            {
                if (running != button) return;
                stripText.FontSize = 15;
                stripText.FontWeight = FontWeight.Normal;
                timer.Start();
            }, TimeSpan.FromMilliseconds(beat));
        }

        // Both buttons as they are after a take (or a take that did not start)
        void Restore(Button button)
        {
            record.IsEnabled = true;
            sing.IsEnabled = _session.Organ != null;
            button.IsEnabled = true;
            button.Content = button == record ? L.T("● Registra di nuovo (solo la voce)") : L.T("♪ Canta di nuovo con la musica");
        }

        async Task End()
        {
            if (running is not { } button) return;
            running = null;
            timer.Stop();
            stripText.FontSize = 15;
            stripText.FontWeight = FontWeight.Normal;
            shrink(false);
            if (counting)
            {
                // stopped during «3 2 1»: nothing was recorded
                counting = false;
                Restore(button);
                status.Text = "";
                return;
            }
            if (musicEnded != null) { _player.Stopped -= musicEnded; musicEnded = null; }
            // the two clocks side by side: the music started this long after the microphone, and is heard later by the
            // sound card's delay (19 Dec 2026: the lag was never counted, a whole stanza could slide a note)
            if (withMusic && _player.StartedAt != 0)
                musicAtMs = (_player.StartedAt - dictation.StartedAt) * 1000.0 / System.Diagnostics.Stopwatch.Frequency + _session.Audio.LatencyMs;
            StopPlaying();
            button.IsEnabled = false;
            var sound = dictation.Stop();
            if (sound.Length < Dictation.Rate / 3)
            {
                status.Text = L.T("Non ho sentito la voce: controlla che il microfono sia acceso e riprova.");
                Restore(button);
                return;
            }
            busy = true;
            try
            {
                var fetch = Dictation.Model();
                while (!fetch.IsCompleted)
                {
                    status.Text = L.F("Scarico il riconoscimento vocale (una volta sola, 190 MB)… {0:0}%", (Dictation.Fetched ?? 0) * 100);
                    await Task.WhenAny(fetch, Task.Delay(300, cancel.Token));
                }
                string model = await fetch;
                status.Text = L.T("Scrivo le parole…");
                var heard = await Task.Run(() => Dictation.TranscribeWords(model, sound, _ed.Score.Title, cancel.Token));
                string text;
                if (withMusic)
                {
                    // Sung: each syllable where it was sung, stanza 1 (when this is another) only a hint
                    var take = new SungTake(musicAtMs, heardNotes, Model(), Model() != null ? firstText : null);
                    text = (await Task.Run(() => take.Place(sound, Dictation.Rate, heard))).Text;
                    _ = Task.Run(() => Dictation.KeepTake(sound, take));
                }
                // Said: stanza 1 there and another stanza, its notes say where every syllable goes
                else text = Flow(string.Join(" ", HeardWords.Clean(heard, sound.Length * 1000.0 / Dictation.Rate).Select(w => w.Word)));
                words.Text = text;
                status.Text = text.Length == 0 ? L.T("Non ho sentito parole: riprova più vicino al microfono.")
                    : withMusic ? L.T("Una sillaba per nota; «_» dove l'hai tenuta su più note, «‿» due parole su una nota: controlla, poi «Metti sulle note».")
                    : Model() != null ? L.T("Le sillabe seguono le note della strofa 1 («_» = nota senza sillaba): controlla, poi «Metti sulle note».")
                    : L.T("Controlla le sillabe, poi «Metti sulle note».");
            }
            catch (Exception ex)
            {
                // Any failure is said in the box (3 Dec 2026: Whisper's DLL not found left the box silent, «non fa nulla»)
                status.Text = L.F("Non è riuscito: {0}", ex.Message);
            }
            finally
            {
                busy = false;
                record.IsEnabled = true;
                sing.IsEnabled = _session.Organ != null;   // only reached where recording works
                record.Content = L.T("● Registra di nuovo (solo la voce)");
                sing.Content = L.T("♪ Canta di nuovo con la musica");
            }
        }

        record.Click += (_, _) => { if (running == null) Begin(record, music: false); else if (running == record) _ = End(); };
        sing.Click += (_, _) => { if (running == null) Begin(sing, music: true); else if (running == sing) _ = End(); };

        void Leave(bool put)
        {
            cancel.Cancel();
            counting = false;   // a count going on stops: no take starts in a box that is gone
            timer.Stop();
            if (musicEnded != null) _player.Stopped -= musicEnded;
            if (running != null) StopPlaying();   // the music or the silent bar of a take still going
            dictation.Dispose();
            if (put && !string.IsNullOrWhiteSpace(words.Text))
                _ed.SetLyricsFromSelection(Math.Max(0, verse.SelectedIndex), words.Text.Replace("\r", " ").Replace("\n", " "), keepRest: true);
            done(put);
        }

        var head = new DockPanel { Margin = new Thickness(0, 12, 0, 0) };
        var verseRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
        verseRow.Children.Add(new TextBlock { Text = L.T("Strofa"), Foreground = Look.Ink, FontSize = 15, VerticalAlignment = VerticalAlignment.Center });
        verseRow.Children.Add(verse);
        DockPanel.SetDock(verseRow, Dock.Right);
        head.Children.Add(verseRow);
        head.Children.Add(new TextBlock
        {
            Text = L.F("Le parole partono da: {0} (prima nota della selezione). Per partire da un'altra nota, selezionala prima di aprire.", _ed.LyricStartText()),
            Foreground = Look.Muted, FontSize = 14, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0),
        });
        var buttons = new UniformGrid { Columns = 2, Margin = new Thickness(0, 6, 0, 0) };
        var put = TouchBox.Row(L.T("Metti sulle note"), primary: false, () => Leave(true));
        var leave = TouchBox.Row(L.T("Annulla"), primary: false, () => Leave(false));
        put.Margin = new Thickness(0, 0, 6, 12);
        leave.Margin = new Thickness(6, 0, 0, 12);
        buttons.Children.Add(put);
        buttons.Children.Add(leave);
        // What the organ plays while one sings (user, 4 Dec 2026: «dai la possibilità di suonare tutto, solo il canto, solo
        // l'organo ... se devo dettare contralto tenore basso deve suonare quella parte»): the part being dictated by default
        var partStaff = _ed.Selected is { } sel ? sel.Staff : -1;
        string partName = partStaff >= 0 && !string.IsNullOrEmpty(_ed.Score.Staves[partStaff].Name)
            ? L.F("Solo {0}", _ed.Score.Staves[partStaff].Name) : L.T("Solo la parte che detti");
        var hearPart = Look.Chip(partName);
        var hearOrgan = Look.Chip(L.T("Solo l'organo"));
        var hearAll = Look.Chip(L.T("Tutto"));
        void LightHear()
        {
            Look.ChipLit(hearPart, _singAlong == SingAlong.Part);
            Look.ChipLit(hearOrgan, _singAlong == SingAlong.Organ);
            Look.ChipLit(hearAll, _singAlong == SingAlong.All);
        }
        hearPart.Click += (_, _) => { _singAlong = SingAlong.Part; LightHear(); };
        hearOrgan.Click += (_, _) => { _singAlong = SingAlong.Organ; LightHear(); };
        hearAll.Click += (_, _) => { _singAlong = SingAlong.All; LightHear(); };
        LightHear();
        var hear = new StackPanel
        {
            Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 12),
            Children =
            {
                new TextBlock { Text = L.T("Con la musica suona:"), Foreground = Look.Muted, FontSize = 14, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) },
                hearPart, hearOrgan, hearAll,
            },
        };
        var stack = new StackPanel { Children = { TouchBox.Title(L.T("Parole della strofa")), head, status, record, sing, hear, words, count, cutButton, buttons } };
        var frame = TouchBox.Frame(stack, 760);
        var strip = new StackPanel { Children = { stripText, TouchBox.Row(L.T("■ Fine"), primary: true, () => { if (running != null) _ = End(); }) } };
        shrink = small =>
        {
            frame.Child = small ? strip : stack;
            frame.Width = small ? 460 : 760;
            frame.Padding = small ? new Thickness(20, 16, 20, 4) : new Thickness(32, 28, 32, 18);
            frame.HorizontalAlignment = small ? HorizontalAlignment.Right : HorizontalAlignment.Center;
            frame.VerticalAlignment = small ? VerticalAlignment.Bottom : VerticalAlignment.Center;
            frame.Margin = small ? new Thickness(0, 0, 24, 24) : default;
        };
        // Left with Esc: the microphone and the work stop too
        frame.DetachedFromVisualTree += (_, _) =>
        {
            cancel.Cancel();
            counting = false;   // a count going on stops: no take starts in a box that is gone
            timer.Stop();
            if (musicEnded != null) { _player.Stopped -= musicEnded; musicEnded = null; }
            if (running != null) StopPlaying();
            dictation.Dispose();
        };
        return frame;
    }
}
