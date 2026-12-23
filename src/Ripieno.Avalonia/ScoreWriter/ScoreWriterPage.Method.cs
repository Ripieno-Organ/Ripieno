using Avalonia.Controls;
using Ripieno.Avalonia.Pages;
using Ripieno.Player;

namespace Ripieno.Avalonia.ScoreWriter;

/// <summary>
/// The way notes are written, chosen with one button that says it and a box that explains the three (1 Dec 2026, user:
/// «mi sono trovato in difficoltà a capire quali bottoni facessero questa cosa … bottone metodo scrittura e poi appare il
/// menù: classico (come MuseScore), a tempo, con tastiera rapida»). The owner of the choice: <see cref="SetMethod"/>;
/// the menu Strumenti and the button both go through it.
/// </summary>
internal sealed partial class ScoreWriterPage
{
    private enum WriteMethod { Classic, Timed, Quick }

    private Button? _methodButton;

    private WriteMethod Method => _timedOn ? WriteMethod.Timed : _commandsOn ? WriteMethod.Quick : WriteMethod.Classic;

    private static string MethodName(WriteMethod m) => m switch
    {
        WriteMethod.Timed => L.T("A tempo"),
        WriteMethod.Quick => L.T("Tastiera rapida"),
        _ => L.T("Classico"),
    };

    /// <summary>What each way does, said once: the box of the button and the menu read it here.</summary>
    private static string MethodHow(WriteMethod m) => m switch
    {
        WriteMethod.Timed => L.T("A tempo: tieni premuto il tasto e la barra colorata sale croma, semiminima, minima, semibreve; lascia quando è sul valore che vuoi. Ripremi subito lo stesso tasto = punto. Tasto pausa (0 o quello imparato) tenuto = pausa."),
        WriteMethod.Quick => L.T("Tastiera rapida: i primi 9 tasti in basso della tastiera superiore dicono cosa scrivere (pausa, punto, legatura, valori); le altre tastiere suonano le note."),
        _ => L.T("Classico (come MuseScore): scegli il valore coi pulsanti o coi numeri 2-7, poi suona la nota sull'organo o premi la lettera."),
    };

    private Button MethodButton()
    {
        _methodButton = Tool("", L.T("Come scrivere le note: classico, a tempo o con la tastiera rapida"), () => _ = ChooseMethod(), wide: true);
        _methodButton.FontSize = 14;
        return _methodButton;
    }

    private void UpdateMethodButton()
    {
        if (_methodButton != null) _methodButton.Content = L.F("✎ Metodo: {0} ▾", MethodName(Method));
    }

    private async Task ChooseMethod()
    {
        WriteMethod[] all = [WriteMethod.Classic, WriteMethod.Timed, WriteMethod.Quick];
        int i = await TouchChoice.Ask(Owner, L.T("Metodo di scrittura"), L.F("Adesso: {0}. Tocca il modo in cui vuoi scrivere.", MethodName(Method)),
            all.Select(MethodHow).ToArray());
        if (i >= 0) SetMethod(all[i]);
    }

    /// <summary>The page shots: writing «a tempo» soprano and contralto together, a key held for <paramref name="beats"/> beats.</summary>
    internal void ShowHeldForShot(double beats)
    {
        SetMethod(WriteMethod.Timed);
        TouchPart(0);
        TouchPart(1);
        double now = _clock.Elapsed.TotalMilliseconds;
        _partsEntry!.KeyDown(72, false, now - beats * _timed.QuarterMs);
        _partsEntry.Tick(now);
        UpdateProgress(force: true);
    }

    /// <summary>The one place the way of writing changes.</summary>
    private void SetMethod(WriteMethod m)
    {
        if (m == Method) return;
        if (_timedOn) ToggleTimed();
        if (_commandsOn) ToggleCommands();
        if (m == WriteMethod.Timed) ToggleTimed();
        else if (m == WriteMethod.Quick) ToggleCommands();
        UpdateChrome();
    }
}
