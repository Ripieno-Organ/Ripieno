namespace Ripieno.Player.Views;

/// <summary>
/// The ONE list of what Ripieno says while the user waits (21 Dec 2026, user: «non puoi lasciare l'utente pensare che si
/// sia inchiodato tutto … un punto unico per i fermi e i messaggi di attesa»). Every wait goes through
/// Pages/TouchChoice.WhileBusy (work off the screen's thread, box with the bar past a quarter of a second) with one of
/// these titles; a page that says it in its own list (Canti while its index is built) reads the same text from here.
/// A new kind of wait gets its text here, never a literal at the caller. Without the final «…»: WhileBusy adds it.
/// </summary>
public static class WaitTexts
{
    /// <summary>The archive of the cantos walked (the server too): «Suona MIDI…», Canti, «Scegli canto…» of Liturgia and Prove.</summary>
    public static string ReadingArchive => L.T("Leggo l'archivio dei canti");

    /// <summary>A canto or a piece read and laid out before it goes on the stand or the bar.</summary>
    public static string ReadingPiece => L.T("Sto leggendo il brano");

    /// <summary>The canto of a Liturgia row read before it goes on the stand.</summary>
    public static string ReadingCanto => L.T("Sto leggendo il canto");

    /// <summary>The Liturgia opened: its cantos read ahead.</summary>
    public static string OpeningLiturgy => L.T("Sto aprendo la Liturgia");

    /// <summary>The work folder on its way to another disk, at the start (App.cs).</summary>
    public static string MovingWorkFolder => L.T("Sposto la cartella di lavoro sul disco scelto");

    /// <summary>The backgrounds of the themes generated (woods, marbles).</summary>
    public static string LoadingGrounds => L.T("Sto caricando gli sfondi");

    /// <summary>The same text as a line of a page (with its «…»), where no box is shown.</summary>
    public static string Line(string text) => text + "…";
}
