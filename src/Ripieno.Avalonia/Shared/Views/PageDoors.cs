using Ripieno.Player.Services;

namespace Ripieno.Player.Views;

/// <summary>The pages of the organ that a button of the window opens.</summary>
/// <remarks>BarMusic: «Suona MIDI…» and ▶ of the console's bar loading or starting a file of their own (6 Dec 2026).</remarks>
/// <remarks>Home: «Pagina iniziale», where another organ is chosen and the one loaded is closed (19 Dec 2026).</remarks>
public enum Door { Console, Canti, Liturgy, Rehearsal, Editor, ReadAlong, BarMusic, Home }

/// <summary>
/// The work left open, which holds the organist to its page: a canto in the Canti editor; the Editor partiture opened by
/// the Canti (a new piece, or a canto's music) with changes not saved, or saved; a score of the console's editor with
/// changes not saved; a canto open in «Prove» (6 Dec 2026).
/// </summary>
public enum OpenWork { None, Canto, CantiScore, CantiScoreSaved, Score, Rehearsal }

/// <summary>What the window knows when a page is asked: the work open and the piece on the stand.</summary>
public sealed record DoorState(OpenWork Work, bool MusicStarted, HymnOrigin Origin, bool StandHasPiece, bool BarMusicPlaying = false);

/// <summary>Open the page; reopen the Editor partiture where the work was left; refuse.</summary>
public enum Verdict { Open, ResumeEditor, Refuse }

/// <summary>
/// The answer for a page: <see cref="DropEditor"/> = the Canti's editor, saved, is put away first (its music is in the
/// canto or in the moment's folder); <see cref="GoTo"/> = the page that holds the organist, offered with the refusal (null = the organist is already there: the refusal is only told).
/// </summary>
public sealed record DoorAnswer(Verdict Verdict, string Title = "", string Text = "", Door? GoTo = null, bool DropEditor = false);

/// <summary>
/// THE rules of moving between the organ's pages (5 Dec 2026, user: «vedi se la navigazione può essere ssot, unico posto
/// per non fare confusione»). Before, each button had its own checks and they disagreed: the console's «Editor partiture»
/// opened over a canto in progress, music of the Canti stopped Prove but blocked the Liturgia, a saved score of a canto
/// still sent the organist through the editor to get back to the canto. Every button of MainWindow asks here
/// (MainWindow.Navigation.cs MayOpen) and nowhere else.
/// <list type="number">
/// <item>The organ (console) is always free: the work and the music stay as they are.</item>
/// <item>A work open holds the organist to its page (user: «sono nei canti, vado all'organo, posso tornare solo ai canti
/// fino a che non ho chiuso il canto»); the other pages are refused with a button to go back to it. The Canti's editor is
/// part of the Canti's work: «Canti» brings back to it while it has changes, straight to the canto once it is saved.</item>
/// <item>Music started in the Canti holds the organist to the Canti the same way.</item>
/// <item>Music of the Liturgia holds the organist to the Liturgia like the others, and more so: the assembly is there
/// (19 Dec 2026, user: «da liturgia … non si possa passare ad altre schede, meglio che dica torna in liturgia ed
/// interrompila»). Before, Canti and Prove asked «Fermare la Liturgia?» with «Sì, ferma» first and focused.</item>
/// <item>Any piece on the stand, started or not, keeps the editor and the score to read closed (2 Dec 2026).</item>
/// <item>A canto open in «Prove» holds the organist to Prove like a canto of the Canti (6 Dec 2026, user: «se vado in organo
/// posso attivare dei registri e poi ritornare nel canto … da lì posso chiudere … solo allora si può ritenere chiusa»):
/// the organ stays free and the music goes on there; the other pages wait until the canto is closed in Prove.</item>
/// <item>The console bar's own music («Suona MIDI…», ▶) is a door too (6 Dec 2026, user: a canto open in the Canti and a
/// MIDI loaded from the console's bar «non lo devi permettere»): refused while a work is open or any piece is on the stand.</item>
/// <item>The console bar's music playing holds the organist to the console (8 Dec 2026, user: «prima devi
/// interromperla con lo stop o la pausa»): every other page is refused until it is stopped or paused from the bar.</item>
/// </list>
/// </summary>
public static class PageDoors
{
    public static DoorAnswer Decide(DoorState s, Door to)
    {
        if (to == Door.Console) return new(Verdict.Open);
        // «Pagina iniziale»: from there a touch on an organ closes the one playing. Not while the Liturgia has a canto under
        // way (19 Dec 2026, review #8); every other work is left as it was, the organ asks before it is closed
        if (to == Door.Home)
            return s.MusicStarted && s.Origin == HymnOrigin.Liturgy ? Refuse(LiturgyMusicTitle, LiturgyMusicText, Door.Liturgy) : new(Verdict.Open);
        // No page to offer: the bar is on the console, where the organist already is (19 Dec 2026, user: «Vai a Console» and
        // «Resta qui» both stayed there, «fa solo un pulsante ok»)
        if (s.BarMusicPlaying && to != Door.BarMusic) return Refuse(BarMusicTitle, BarMusicText, null);
        switch (s.Work)
        {
            case OpenWork.CantiScore:
                return to is Door.Canti or Door.Editor ? new(Verdict.ResumeEditor) : Refuse(CantiWorkTitle, CantiScoreText, Door.Canti);
            case OpenWork.CantiScoreSaved:
                return to switch
                {
                    Door.Canti => new(Verdict.Open, DropEditor: true),
                    Door.Editor => new(Verdict.ResumeEditor),
                    _ => Refuse(CantiWorkTitle, CantiSavedText, Door.Canti),
                };
            case OpenWork.Canto:
                return to == Door.Canti ? new(Verdict.Open) : Refuse(CantiWorkTitle, CantoText, Door.Canti);
            case OpenWork.Score:
                return to == Door.Editor ? new(Verdict.ResumeEditor) : Refuse(ScoreTitle, ScoreText, Door.Editor);
            case OpenWork.Rehearsal:
                return to == Door.Rehearsal ? new(Verdict.Open) : Refuse(RehearsalTitle, RehearsalText, Door.Rehearsal);
        }
        if (s.MusicStarted && s.Origin == HymnOrigin.Canti)
            return to == Door.Canti ? new(Verdict.Open) : Refuse(CantiMusicTitle, CantiMusicText, Door.Canti);
        if (s.MusicStarted && s.Origin == HymnOrigin.Liturgy)
            return to == Door.Liturgy ? new(Verdict.Open) : Refuse(LiturgyMusicTitle, LiturgyMusicText, Door.Liturgy);
        if (s.StandHasPiece && to == Door.BarMusic)
        {
            var where = PageOf(s.Origin);
            return Refuse(StandTitle, L.F("Hai un brano aperto in {0}. Torna lì e fermalo o chiudilo: poi potrai suonare un file dalla barra.", Name(where)), where);
        }
        if (s.StandHasPiece && to is Door.Editor or Door.ReadAlong)
        {
            var where = PageOf(s.Origin);
            return Refuse(StandTitle, L.F("Hai un brano aperto in {0}. Torna lì e fermalo o chiudilo: poi potrai aprire una partitura.", Name(where)), where);
        }
        return new(Verdict.Open);
    }

    /// <summary>The page a piece of the stand comes from.</summary>
    public static Door PageOf(HymnOrigin origin) => origin switch
    {
        HymnOrigin.Liturgy => Door.Liturgy,
        HymnOrigin.Rehearsal => Door.Rehearsal,
        _ => Door.Canti,
    };

    /// <summary>A page's name as on its button.</summary>
    public static string Name(Door door) => door switch
    {
        Door.Canti => L.T("Canti"),
        Door.Liturgy => L.T("Liturgia"),
        Door.Rehearsal => L.T("Prove"),
        Door.Editor => L.T("Editor partiture"),
        Door.ReadAlong => L.T("Partitura"),
        Door.BarMusic => L.T("Suona MIDI…"),
        Door.Home => L.T("Pagina iniziale"),
        _ => L.T("Console"),
    };

    /// <summary>The refusal's buttons: go to the page that holds the organist, or stay.</summary>
    public static string[] RefuseAnswers(Door goTo) => [L.F("Vai a {0}", Name(goTo)), L.T("Resta qui")];

    /// <summary>A refusal; without <paramref name="goTo"/> it is only told, with one «Va bene».</summary>
    private static DoorAnswer Refuse(string title, string text, Door? goTo) => new(Verdict.Refuse, title, text, goTo);

    private static string CantiWorkTitle => L.T("Lavoro in Canti aperto");
    private static string CantoText => L.T("Hai un canto aperto in Canti. Torna in Canti e salvalo o chiudilo: poi potrai aprire un'altra videata.");
    private static string CantiScoreText => L.T("Hai un brano dei Canti aperto nell'Editor partiture, con modifiche non salvate. Torna lì e salvalo o premi «Fatto»: poi potrai aprire un'altra videata.");
    private static string CantiSavedText => L.T("Hai un lavoro aperto in Canti (un canto, o un brano nell'Editor partiture). Torna in Canti e finiscilo o chiudilo: poi potrai aprire un'altra videata.");
    private static string ScoreTitle => L.T("Partitura aperta");
    private static string ScoreText => L.T("Hai una partitura in modifica. Torna in Partitura e salvala o chiudila (File › Chiudi partitura): poi potrai aprire un'altra videata. Nell'organo puoi intanto scegliere i registri.");
    private static string CantiMusicTitle => L.T("C'è musica da Canti");
    private static string CantiMusicText => L.T("Un canto di Canti sta suonando (o è in pausa). Torna in Canti e fermalo: poi potrai aprire un'altra videata.");
    private static string LiturgyMusicTitle => L.T("C'è un canto della Liturgia");
    private static string LiturgyMusicText => L.T("Un canto della Liturgia è in corso. Torna in Liturgia e chiudilo: poi potrai aprire un'altra videata.");
    private static string BarMusicTitle => L.T("C'è musica dall'organo");
    private static string BarMusicText => L.T("Un brano avviato dalla barra dell'organo sta suonando. Fermalo o mettilo in pausa dalla barra: poi potrai aprire un'altra videata.");
    private static string StandTitle => L.T("Brano aperto");
    private static string RehearsalTitle => L.T("Prova aperta");
    private static string RehearsalText => L.T("Hai un canto aperto in Prove. Torna in Prove e chiudilo con «Chiudi il canto»: poi potrai aprire un'altra videata. Nell'organo puoi intanto scegliere i registri.");
}
