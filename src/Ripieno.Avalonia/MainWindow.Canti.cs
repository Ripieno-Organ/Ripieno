using Avalonia.Controls;
using Ripieno.Avalonia.Pages;
using Ripieno.Player;
using Ripieno.Player.Services;

namespace Ripieno.Avalonia;

/// <summary>«Canti» (agente canti, 19 Nov 2026): the page where hymns are set up and confirmed, opened from the console.</summary>
public sealed partial class MainWindow
{
    private CantiPage? _canti;
    private object? _cantiOrgan;
    private Button? _cantiButton;

    /// <summary>
    /// The «Canti» page on <paramref name="moment"/> (null = where it was left); its «‹ Torna all'organo» and Esc go back
    /// to the console. 20 Nov 2026, user: opened a canto, went to the organ, «Canti» came back on the first moment and
    /// the canto was gone: the page is kept while the same organ is loaded (as the Liturgia), the canto open in it.
    /// <paramref name="backToLiturgy"/> = its «‹ Liturgia» button (opened from the Liturgia), null = none.
    /// <paramref name="then"/> = what to do on the page once it is shown (the Partitura's «Apri da leggere…», «Nuova partitura…»).
    /// </summary>
    internal CantiPage ShowCanti(OrganSession session, string? moment = null, Action? backToLiturgy = null, Action<CantiPage>? then = null)
    {
        _organChanged = null;
        if (_canti != null && ReferenceEquals(_cantiOrgan, session.Organ)) _canti.BackToLiturgy = backToLiturgy;
        if (_canti == null || !ReferenceEquals(_cantiOrgan, session.Organ))
        {
            // 24 Nov 2026, user: «Canti» pressed several times after loading an organ, nothing happened for a while: the page
            // read the archive on the server with the window waiting. The archive is read in the background first, the page
            // shows at once with a word and is made when the reading is done.
            _canti = new CantiPage(session, () => ShowConsole(session)) { BackToLiturgy = backToLiturgy, WriteNew = (folder, written) => ShowScoreWriter(session, folder, written),
                                                                       EditInScrivi = (file, back) => ShowScoreWriterOnCanto(session, file, back) };
            _cantiOrgan = session.Organ;
            var made = _canti;
            var wait = new Border
            {
                Child = new TextBlock { Text = Ripieno.Player.Views.WaitTexts.Line(Ripieno.Player.Views.WaitTexts.ReadingArchive), FontSize = 22, Foreground = Look.Ink, HorizontalAlignment = global::Avalonia.Layout.HorizontalAlignment.Center, VerticalAlignment = global::Avalonia.Layout.VerticalAlignment.Center },
            };
            ShowOverlay(session, L.T("Canti – importa, sistema e conferma i brani"), wait);
            string? root = CantoLibrary.Root(session.Settings);
            _ = (root == null ? Task.CompletedTask : CantoLibrary.Walk(root)).ContinueWith(_ => global::Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                if (!ReferenceEquals(_canti, made)) return;
                made.StopPicking();
                made.Show(moment);
                ShowOverlay(session, L.T("Canti – importa, sistema e conferma i brani"), made.View);
                then?.Invoke(made);
            }));
            return made;
        }
        _canti.StopPicking();
        if (moment != null) _canti.Show(moment);
        ShowOverlay(session, L.T("Canti – importa, sistema e conferma i brani"), _canti.View);
        then?.Invoke(_canti);
        return _canti;
    }

    /// <summary>
    /// «Canti» as the organist opens it (the console's buttons, «Prepara un canto in «Canti»…» of the Liturgia), as the
    /// WPF MainWindow.OpenCanti; whether it may open is MayOpen's (PageDoors: a Liturgia canto that has started is stopped
    /// after the organist agrees, the Canti's editor comes back first while it has changes). From the Liturgia it opens
    /// on that moment and «‹ Liturgia» goes back.
    /// </summary>
    internal async void OpenCanti(OrganSession session, string? moment = null, bool fromLiturgy = false)
    {
        if (!await MayOpen(session, Ripieno.Player.Views.Door.Canti)) return;
        session.SilenceBarPiece();
        ShowCanti(session, moment, fromLiturgy ? () => ShowLiturgy(session) : null);
    }

    private Button? _liturgyButton, _rehearsalButton;
    private readonly Dictionary<global::Avalonia.Controls.Primitives.TemplatedControl, global::Avalonia.Media.IBrush?> _unlit = [];

    /// <summary>
    /// «Canti» and «Liturgia» of the bar lit red while a piece started from that page is playing (20 Nov 2026, user:
    /// «canto e liturgia devono avere il pulsante rosso quando è attiva e vai all'organo»), as in the WPF program.
    /// </summary>
    private void ShowCantiPlaying(OrganSession session)
    {
        Light(_cantiButton, CurrentWork is Ripieno.Player.Views.OpenWork.Canto or Ripieno.Player.Views.OpenWork.CantiScore or Ripieno.Player.Views.OpenWork.CantiScoreSaved
                            || (session.StandPieceStarted && session.HymnOrigin == HymnOrigin.Canti));
        Light(_liturgyButton, session.StandPieceStarted && session.HymnOrigin == HymnOrigin.Liturgy);
        Light(_rehearsalButton, CurrentWork == Ripieno.Player.Views.OpenWork.Rehearsal);   // a canto open in Prove (6 Dec 2026)
        Light(_scoreTab, OpenScoreWork != null);   // the Partitura tab red while a score is being written
        Light(_songBar?.OpenButton, session.BarMusicPlaying);   // «Suona MIDI…» red while its music plays (8 Dec 2026, user)
    }

    private static readonly global::Avalonia.Media.IBrush LitRed = Look.Brush("#B83A32");

    private void Light(global::Avalonia.Controls.Primitives.TemplatedControl? button, bool on)
    {
        if (button == null) return;
        // A tab repaints its own ground when it is chosen or left (5 Dec 2026: the Partitura tab lost its red going back to
        // the console with a score open): the red is gone then, and that new ground is what comes back after the red
        if (_unlit.ContainsKey(button) && !ReferenceEquals(button.Background, LitRed)) _unlit.Remove(button);
        bool lit = _unlit.ContainsKey(button);
        if (on == lit) return;
        if (on) { _unlit[button] = button.Background; button.Background = LitRed; }
        else { button.Background = _unlit[button]; _unlit.Remove(button); }
    }
}
public sealed partial class MainWindow
{
    private readonly HashSet<string> _keysLogged = [];

    /// <summary>One audio-log line per reason a computer key was not played (21 Nov 2026: the keyboard did not answer, the log says why).</summary>
    private void LogComputerKey(string text)
    {
        string reason = text;
        if (_keysLogged.Count < 40 && _keysLogged.Add(reason)) AudioLoadLog.AppendError("tastiera del computer", text);
    }
}
