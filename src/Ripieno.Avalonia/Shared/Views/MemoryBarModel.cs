using System.IO;
using Ripieno.Player.Engine.Model;

namespace Ripieno.Player.Views;

/// <summary>
/// What the registration bar of the play page shows and says, without drawing it: one source for the WPF bar
/// (Views/MemoryBar.cs) and the Avalonia one (Controls/MemoryBar.cs). Read under the organ's lock with <see cref="Read"/>.
/// </summary>
internal sealed record MemoryBarState(
    bool Set, bool Locked, bool Tutti, bool CanUndo, bool CanRedo, string Bank, string Display,
    bool[] Lit, bool[] Empty, int CrescendoBank, int CrescendoStep, int Swell)
{
    /// <summary>Memory buttons per bank.</summary>
    public const int MemoryButtons = 10;

    public static MemoryBarState Read(OrganController o)
    {
        var lit = new bool[MemoryButtons];
        var empty = new bool[MemoryButtons];
        for (int i = 0; i < MemoryButtons; i++) { lit[i] = o.SetterGenerals.IsLit(i + 1); empty[i] = o.SetterGenerals.IsEmpty(i + 1); }
        int swell = 0;
        for (int i = 0; i < o.EnclosureCount; i++) swell = Math.Max(swell, o.GetEnclosure(i));
        return new MemoryBarState(o.SetMode, o.CombinationsLocked, o.Tutti, o.CanUndo, o.CanRedo, o.SetterGenerals.BankLetter,
            o.Sequencer.DisplayText, lit, empty, o.Crescendo.Bank, o.Crescendo.Step, swell);
    }

    /// <summary>The empty state, before the first read.</summary>
    public static MemoryBarState None { get; } = new(false, false, false, false, false, "A", "000", new bool[MemoryButtons], new bool[MemoryButtons], 0, 0, 0);
}

/// <summary>Every word of the registration bar (buttons and what they do).</summary>
internal static class MemoryBarText
{
    public static string SetTip => L.T("Memorizza: premi Set (diventa rosso), poi UNA memoria: ci registra i registri attuali e Set si spegne");
    public static string Cancel => L.T("Annulla gen.");
    public static string CancelTip => L.T("Ritira tutti i registri (General Cancel; tasto destro: collega al MIDI)");
    public static string Lock => L.T("Blocca");
    public static string LockTip => L.T("Blocca le memorie: i pulsanti richiamano soltanto");
    public static string PreviousBank => L.T("Banco precedente");
    public static string NextBank => L.T("Banco successivo");
    public static string MemoryTip(int n) => L.F("Memoria {0} del banco: la richiama; con Set rosso ci registra i registri attuali (poi Set si spegne)", n);
    public static string PreviousStep => L.T("Combinazione precedente della sequenza (tasto destro: collega al MIDI)");
    public static string NextStep => L.T("Combinazione successiva della sequenza (tasto destro: collega al MIDI)");
    public static string StepTip => L.T("Posizione nella sequenza (000-999). Clic: digita il numero con la tastiera (Invio conferma, Esc annulla)");
    public static string Insert => L.T("Inserisci");
    public static string InsertTip => L.T("Inserisce una combinazione nella sequenza (le seguenti scalano)");
    public static string Delete => L.T("Elimina");
    public static string DeleteTip => L.T("Elimina la combinazione corrente della sequenza");
    public static string Undo => L.T("↶ Annulla");
    public static string UndoTip => L.T("Torna ai registri di prima dell'ultimo richiamo");
    public static string Redo => L.T("↷ Ripeti");
    public static string RedoTip => L.T("Rifà ciò che hai annullato");
    public static string Tutti => L.T("Tutti");
    public static string TuttiTip => L.T("Tutti i registri e gli accoppiamenti insieme");
    public static string Memories => L.T("Memorie…");
    public static string MemoriesTip => L.T("Prende le combinazioni salvate da GrandOrgue (.cmb) o le salva per GrandOrgue");
    public static string CrescendoTip => L.T("Crescendo: 0 = chiuso, poi ogni passo aggiunge registri. Con Set rosso porta lo slider su un passo: ci memorizza i registri attuali");
    public static string BankTip => L.T("Gruppo di memorie in uso: ogni lettera ha le sue 10 memorie (si cambia in «Altro…»)");
    public static string More => L.T("Altro…");
    public static string MoreTip => L.T("Gruppi di memorie, Inserisci/Elimina della sequenza, Ripeti, Blocca, Crescendo e le memorie di GrandOrgue");
    public static string MoreTitle => L.T("Altri comandi delle memorie");
    public static string BanksExplained => L.T("Gruppi di memorie: con ‹ › passi da A a B, C… e ogni lettera ha altre 10 memorie, da 1 a 10 sulla barra");
    public static string StepsExplained => L.T("Sequenza: Inserisci aggiunge un passo dove sei (quelli dopo scalano di uno), Elimina toglie il passo dove sei");
    public static string Swell => L.T("Cassa gen.");
    public static string SwellTip => L.T("Muove insieme tutte le casse espressive");

    // ---- «Registrazioni pronte» (25 Dec 2026): OrganController.FillReadyMade, only on the organist's press
    public static string Ready => L.T("Registrazioni pronte");
    public static string ReadyTip => L.T("Riempie le memorie 1-5 vuote di questo gruppo, dalla più dolce al ripieno, e il crescendo se è vuoto, scegliendo i registri dai loro nomi. Quello che hai memorizzato tu non viene toccato");

    /// <summary>What the press did, said to the organist: which memories, the crescendo, or why nothing.</summary>
    public static string ReadyDone(ReadyMade done, string bank, string crescendo)
    {
        if (done.Locked) return L.T("Le memorie sono bloccate: togli «Blocca» e riprova.");
        if (done.NothingRecognised) return L.T("Su questo organo non riconosco i registri dai nomi: le memorie si riempiono con Set.");
        if (!done.Anything) return L.T("Niente da riempire: le memorie 1-5 di questo gruppo e il crescendo hanno già qualcosa.");
        var said = new List<string>();
        if (done.Generals.Count > 0)
            said.Add(L.F("Memorie riempite nel gruppo {0}: {1}. Vanno dalla più dolce (la 1) al ripieno (la 5).", bank, string.Join(", ", done.Generals)));
        if (done.Crescendo)
            said.Add(L.F("Crescendo {0} preparato: aggiunge un registro alla volta sopra quelli che hai tirato, e li toglie quando lo chiudi.", crescendo));
        return string.Join("\n", said);
    }

    // ---- GrandOrgue's .cmb files (8 Nov 2026, «arrivare a Hauptwerk»: the memories already set up in GrandOrgue come along)
    public static string GrandOrgueTitle => L.T("Memorie e GrandOrgue");
    public static string GrandOrgueQuestion => L.T("Le combinazioni (generali, divisionali, sequenza, crescendo) si possono prendere da un file di GrandOrgue (.cmb) "
        + "dello stesso organo, oppure salvare in un .cmb che GrandOrgue apre con «Carica combinazioni».");
    public static string FromGrandOrgue => L.T("Prendi da GrandOrgue…");
    public static string ToGrandOrgue => L.T("Salva per GrandOrgue…");
    public static string OpenTitle => L.T("Combinazioni di GrandOrgue");
    public static string SaveTitle => L.T("Salva le combinazioni per GrandOrgue");
    public static string Taken => L.T("Combinazioni prese da GrandOrgue: le memorie che il file non ha sono rimaste vuote, quelle dell'organo protette sono rimaste com'erano.");
    public static string Take => L.T("Prendilo");
    public static string NotRead(string error) => L.F("Non riesco a leggere il file di GrandOrgue: {0}", error);
    public static string NotSaved(string error) => L.F("Non riesco a salvare il file: {0}", error);

    /// <summary>The question when the .cmb was saved for another organ; null when it is the same one (or the file does not say).</summary>
    public static string? OtherOrgan(string? savedFor, string church) =>
        !string.IsNullOrWhiteSpace(savedFor) && !string.Equals(savedFor.Trim(), church.Trim(), StringComparison.OrdinalIgnoreCase)
            ? L.F("Questo file è di «{0}», l'organo aperto è «{1}»: i registri potrebbero non corrispondere. Lo prendo lo stesso?", savedFor, church)
            : null;

    /// <summary>The name proposed when saving: the organ's file name.</summary>
    public static string SaveName(string organPath) =>
        (organPath.Length > 0 ? Path.GetFileNameWithoutExtension(organPath) : "Combinazioni") + CombinationFile.Extension;

    /// <summary>Where GrandOrgue keeps its files, when it is installed: the place to start looking.</summary>
    public static string? GrandOrgueFolder()
    {
        string documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        return new[] { Path.Combine(documents, "GrandOrgue", "Data"), Path.Combine(documents, "GrandOrgue") }.FirstOrDefault(Directory.Exists);
    }
}
