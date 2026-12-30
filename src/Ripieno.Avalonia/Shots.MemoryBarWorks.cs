using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Ripieno.Player.Engine.Model;
using Ripieno.Player.Services;

namespace Ripieno.Avalonia;

/// <summary>
/// The registration bar under the console worked as the organist works it (6 Dec 2026, user: «dovresti testare nella
/// console tutta la barra in basso»): the real <see cref="Controls.MemoryBar"/> on a silent organ, every button pressed
/// (its Click raised, the same handler a finger runs) and the stops read after each press. <c>Ripieno.exe --prova-barra</c>
/// prints one line per check and ends with the number of wrong ones.
/// </summary>
internal static partial class Shots
{
    private static int _barWrong;

    private static void Check(string what, bool ok, string detail = "")
    {
        if (!ok) _barWrong++;
        Console.WriteLine($"barra memorie - {what}{(detail.Length > 0 ? ": " + detail : "")}: {(ok ? "ok" : "SBAGLIATO")}");
    }

    public static async Task<int> MemoryBarWorks()
    {
        _barWrong = 0;
        using var session = LiturgyShots.SilentSession();
        var bar = new Controls.MemoryBar(session);
        var buttons = bar.GetLogicalDescendants().Concat(bar.Extra.GetLogicalDescendants()).OfType<Button>().ToList();
        Button Find(string text, int nth = 0) => buttons.Where(b => (b.Content as string)?.Trim() == text).ElementAt(nth);
        void Press(Button b) => b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        void Press1(string text, int nth = 0) => Press(Find(text, nth));

        T Read<T>(Func<OrganController, T> read) { T value = default!; session.Do(o => value = read(o)); return value; }
        string On() => Read(o => string.Join(", ", o.Manuals.SelectMany(m => m.Stops).Where(s => s.IsEngaged).Select(s => s.Name)));
        void Pull(int manual, int index, bool on) => session.Do(o => o.Manuals[manual].Stops[index].Set(on));
        void Clear() => session.Do(o => { foreach (var s in o.Manuals.SelectMany(m => m.Stops)) s.Set(false); });

        // The sequence arrows are the first ‹ › (on the bar), the banks the second (in «Altro…»)
        var memory1 = Find("1");
        var memory2 = Find("2");
        Check("pulsanti presenti", buttons.Count >= 25, $"{buttons.Count} pulsanti");

        // ---- Set + memory: stores, Set goes off
        Pull(1, 0, true); Pull(1, 1, true);   // Principale 8 + Ottava 4
        Press1("Set");
        Check("Set si accende", Read(o => o.SetMode));
        Press(memory1);
        Check("Set + 1 memorizza e Set si spegne", !Read(o => o.SetMode) && !Read(o => o.SetterGenerals.IsEmpty(1)), On());

        // ---- Annulla gen.: every stop in
        Press1("Annulla gen.");
        Check("Annulla gen. ritira tutti i registri", On() == "", On());

        // ---- 1 recalls
        Press(memory1);
        Check("1 richiama Principale 8 + Ottava 4", On() == "Principale 8, Ottava 4", On());

        // ---- Undo / Redo of the recall
        Press1("Annulla gen.");
        Press(Find("↶ Annulla"));
        Check("↶ Annulla rimette i registri di prima di Annulla gen.", On() == "Principale 8, Ottava 4", On());
        Press(Find("↷ Ripeti"));
        Check("↷ Ripeti rifà Annulla gen.", On() == "", On());

        // ---- Tutti on top of the registration, then back
        Pull(2, 0, true);   // Bordone 8
        Press1("Tutti");
        int all = Read(o => o.Manuals.Sum(m => m.Stops.Count));
        int sounding = Read(o => o.Manuals.SelectMany(m => m.Stops).Count(s => s.IsEngaged));
        Check("Tutti inserisce tutti i registri", sounding == all, $"{sounding} di {all}");
        Press1("Tutti");
        Check("Tutti spento rimette la registrazione di prima", On() == "Bordone 8", On());

        // ---- Blocca: Set refused, memories only recall
        Press1("Blocca");
        Press1("Set");
        Check("Blocca: Set non si accende", Read(o => o.CombinationsLocked) && !Read(o => o.SetMode));
        Press(memory2);
        Check("Blocca: 2 (vuota) non memorizza", Read(o => o.SetterGenerals.IsEmpty(2)));
        Press1("Blocca");
        Check("Blocca tolto", !Read(o => o.CombinationsLocked));

        // ---- Banks: › to B, memory 1 of B is empty, ‹ back to A and its 1
        Press1("›", 1);   // «Altro…»: its ‹ › come after the bar's
        Check("› passa al banco B", Read(o => o.SetterGenerals.BankLetter) == "B", Read(o => o.SetterGenerals.BankLetter));
        Check("la 1 del banco B è vuota (diversa da quella di A)", Read(o => o.SetterGenerals.IsEmpty(1)));
        Press1("‹", 1);
        Clear();
        Press(memory1);
        Check("‹ torna al banco A e la sua 1", Read(o => o.SetterGenerals.BankLetter) == "A" && On() == "Principale 8, Ottava 4", On());

        // Set is pressed only when it is not on already (a store turns it off by itself: one memory per Set, 8 Nov 2026)
        void SetOn() { if (!Read(o => o.SetMode)) Press1("Set"); }
        void SetOff() { if (Read(o => o.SetMode)) Press1("Set"); }

        // ---- Sequence: Set + › stores into 001 and Set goes off, as with the memories; then ‹ › walk it
        Clear(); Pull(2, 1, true);   // Oboe 8
        SetOn(); Press1("›", 0);
        Check("sequenza: Set + › memorizza nel passo 001", Read(o => o.Sequencer.Position) == 1 && !Read(o => o.Sequencer.IsEmpty(1)), Read(o => o.Sequencer.DisplayText));
        Check("sequenza: dopo aver memorizzato Set si spegne da solo", !Read(o => o.SetMode));
        Clear(); Pull(1, 0, true);   // Principale 8
        SetOn(); Press1("›", 0);     // 002
        Clear();
        Press1("‹", 0);
        Check("sequenza: ‹ richiama il passo 001", Read(o => o.Sequencer.DisplayText) == "001" && On() == "Oboe 8", $"{Read(o => o.Sequencer.DisplayText)}: {On()}");
        Press1("›", 0);
        Check("sequenza: › richiama il passo 002", Read(o => o.Sequencer.DisplayText) == "002" && On() == "Principale 8", $"{Read(o => o.Sequencer.DisplayText)}: {On()}");

        // ---- Inserisci (as GrandOrgue): from 002 on everything moves one up, 002 keeps a copy to overwrite with Set
        Press1("Inserisci");
        Check("Inserisci: 002 copiato in 003, 002 pronto da riscrivere", !Read(o => o.Sequencer.IsEmpty(2)) && !Read(o => o.Sequencer.IsEmpty(3)) && Read(o => o.Sequencer.IsEmpty(4)));
        Press1("Elimina");
        Check("Elimina: il passo 002 tolto, quelli dopo scalano indietro", !Read(o => o.Sequencer.IsEmpty(2)) && Read(o => o.Sequencer.IsEmpty(3)));
        SetOff();

        // ---- Crescendo: empty when nothing was stored; with Set each step is stored, then the slider recalls it
        var slider = bar.Extra.GetLogicalDescendants().OfType<Slider>().First();
        Clear();
        slider.Value = 5;
        Check("crescendo vuoto: lo slider non inserisce niente", On() == "" && Read(o => o.Crescendo.Step) == 5, On());
        slider.Value = 0;
        Pull(1, 0, true);
        SetOn(); slider.Value = 1;
        Check("crescendo: con Set il passo 1 si memorizza", !Read(o => o.Crescendo.IsEmpty(1)));
        Pull(1, 1, true);
        SetOn(); slider.Value = 2; SetOff();
        slider.Value = 0; Clear();
        slider.Value = 1;
        Check("crescendo passo 1 = Principale 8", On() == "Principale 8", On());
        slider.Value = 2;
        Check("crescendo passo 2 = Principale 8 + Ottava 4", On() == "Principale 8, Ottava 4", On());
        Press1("B");
        Check("crescendo B è un altro crescendo (il suo passo 2 è vuoto e non cambia i registri)", Read(o => o.Crescendo.BankLetter) == "B" && Read(o => o.Crescendo.IsEmpty(2)) && On() == "Principale 8, Ottava 4", On());
        Press1("A");

        // ---- «Registrazioni pronte»: memory 1 of group A and the crescendo A hold what was stored above, 2-5 are empty
        Check("registrazioni pronte: il pulsante c'è in «Altro…»", buttons.Any(b => (b.Content as string) == "Registrazioni pronte"));
        Clear();
        string said = bar.FillReadyMade();
        Check("registrazioni pronte: riempie solo le memorie vuote 2-5 e lascia il crescendo già fatto", said.Contains("2, 3, 4, 5") && !said.Contains("Crescendo"), said);
        Press(memory1);
        Check("registrazioni pronte: la memoria 1 è rimasta quella dell'organista", On() == "Principale 8, Ottava 4", On());
        Press1("2");
        Check("registrazioni pronte: la 2 è la più dolce delle nuove (flauti)", On() == "Subbasso 16, Principale 8, Bordone 8", On());
        Press1("5");
        Check("registrazioni pronte: la 5 è il ripieno", On() == "Subbasso 16, Principale 8, Ottava 4, Bordone 8", On());
        Check("registrazioni pronte: premuto di nuovo non c'è niente da riempire", bar.FillReadyMade().StartsWith("Niente da riempire"));
        Clear();

        // ---- «Una tastiera»: each button of its box pressed, the choice read back and what the router would be told
        var helps = new Controls.OneKeyboardButton(session);
        Button Help(string text) => helps.Lines.GetLogicalDescendants().OfType<Button>().First(b => (b.Content as string) == text);
        var keyboards = session.OneKeyboardManuals;
        Check("una tastiera: le mani sul Grand'organo, i piedi sul Pedale, l'altra tastiera l'Espressivo", keyboards == new Ripieno.Player.Engine.Midi.OneKeyboard.Manuals(1, 0, 2), keyboards.ToString());
        Check("una tastiera: all'inizio nessun aiuto", !session.OneKeyboardOn);
        Press(Help("Basso ai piedi"));
        Check("una tastiera: «Basso ai piedi» si accende", session.OneKeyboard.Bass && session.OneKeyboardOn);
        Press(Help("Melodia in evidenza"));
        Check("una tastiera: «Melodia in evidenza» scelta, il basso resta", session.OneKeyboard is { Bass: true, Right: Ripieno.Player.Engine.Midi.RightHand.Melody });
        Press(Help("Tastiera divisa"));
        Check("una tastiera: «Tastiera divisa» prende il posto della melodia", session.OneKeyboard.Right == Ripieno.Player.Engine.Midi.RightHand.Split);
        Press(Help("−"));
        Press(Help("−"));
        Check("una tastiera: − due volte porta il primo tasto della destra a 58", session.OneKeyboard.Point == 58, session.OneKeyboard.Point.ToString());
        Press(Help("+"));
        Check("una tastiera: + lo riporta a 59", session.OneKeyboard.Point == 59, session.OneKeyboard.Point.ToString());

        await CouplerBarWorks(session, Press);

        // The row as the organ page shows it, «Altro…» and «Una tastiera», drawn where RIPIENO_SCATTI_BARRA says (or the temporary folder)
        string shots = Environment.GetEnvironmentVariable("RIPIENO_SCATTI_BARRA") is { Length: > 0 } s ? s : Path.Combine(Path.GetTempPath(), "ripieno-barra");
        Directory.CreateDirectory(shots);
        foreach (int width in new[] { 1280, 1920 })
        {
            var song = new Controls.SongBar(session);
            var row = MainWindow.BottomRow(song, new Controls.MemoryBar(session), new Controls.OneKeyboardButton(session));
            await Shot(new Border { Padding = new global::Avalonia.Thickness(10, 6), VerticalAlignment = global::Avalonia.Layout.VerticalAlignment.Top, Child = row }, width, 60, Path.Combine(shots, $"barra {width}.png"));
        }
        var more = new Controls.MemoryBar(session);
        await Shot(new StackPanel { Children = { more.Extra } }, 900, 520, Path.Combine(shots, "altro.png"));
        await Shot(new Border { Padding = new global::Avalonia.Thickness(32, 20), Child = helps.Lines }, 940, 240, Path.Combine(shots, "una tastiera.png"));
        Press(Help("Mani insieme"));
        Press(Help("Basso ai piedi"));
        Check("una tastiera: tutto spento di nuovo", !session.OneKeyboardOn);
        await Shot(new Border { Padding = new global::Avalonia.Thickness(32, 20), Child = helps.Lines }, 940, 240, Path.Combine(shots, "una tastiera spenta.png"));
        Console.WriteLine(shots);
        Console.WriteLine($"barra memorie: {(_barWrong == 0 ? "tutto ok" : _barWrong + " controlli SBAGLIATI")}");
        return _barWrong;
    }
}
