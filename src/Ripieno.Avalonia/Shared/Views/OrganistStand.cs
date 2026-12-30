using System.Globalization;
using System.IO;
using Ripieno.Player.Engine.Liturgy;
using Ripieno.Player.Services;

namespace Ripieno.Player.Views;

/// <summary>
/// What the Liturgia page knows and decides, without drawing (19 Nov 2026, port to Avalonia): the repertoire open, the
/// piece on the stand, what each row and the stand say, which buttons may be touched, and what a touch changes. ONE
/// source for the WPF <c>OrganistPage</c> and the Avalonia <c>LiturgyPage</c>; the pages only lay it out.
/// </summary>
internal sealed class OrganistStand
{
    private readonly OrganSession _session;
    private readonly bool _keeps;
    private RepertoireItem? _running;   // the piece on the stand that has started and not yet finished: counted when it ends
    private int _passes;                // the times a piece «a risposta» has been played to its end
    private bool _passEnded;            // the end of the pass now waiting is counted in _passes
    private double? _tempo;             // the speed chosen on the stand for this performance of the piece on it: never saved

    /// <param name="sample">A repertoire to show without reading or writing any file (the shots of the pages).</param>
    public OrganistStand(OrganSession session, Repertoire? sample = null)
    {
        _session = session;
        _keeps = sample == null;
        Repertoire = sample ?? Repertoire.New(L.T("Domenica"));
    }

    public OrganSession Session => _session;

    /// <summary>The repertoire open.</summary>
    public Repertoire Repertoire { get; private set; }

    /// <summary>The piece on the stand, null when none.</summary>
    public RepertoireItem? OnStand { get; private set; }

    /// <summary>The day of a celebration: it turns at four in the morning, so the Mass of Christmas night keeps its ticks past midnight.</summary>
    private static DateTime Today => DateTime.Now.AddHours(-4).Date;

    // ------------------------------------------------------------------ repertoires

    /// <summary>The names to choose among (one «Domenica» made when there is none) and the one opened: <paramref name="select"/> when it exists.</summary>
    public (IReadOnlyList<string> Names, string Chosen) Fill(string? select)
    {
        if (!_keeps) return ([Repertoire.Name], Repertoire.Name);
        var names = RepertoireStore.Names();
        if (names.Count == 0)
        {
            RepertoireStore.Save(Repertoire.New(L.T("Domenica")));
            names = RepertoireStore.Names();
        }
        string chosen = select != null && names.Contains(select) ? select : names[0];
        Open(chosen);
        return (names, chosen);
    }

    /// <summary>
    /// The repertoire is held while the canto on the stand plays or waits «a risposta»: opening, making, renaming or
    /// deleting one empties the stand and left the music going with no «Ferma ora» (19 Dec 2026, Liturgia review #2, user:
    /// «va bene il blocco»). The page refuses those while this is true and says why.
    /// </summary>
    public bool Holding => _session.HymnUnderway || Answering;

    public static string HeldTitle => L.T("C'è un canto in corso");
    public static string HeldMessage => L.T("Il repertorio non si cambia mentre il canto suona: prima «Ferma ora», o aspetta che finisca.");
    public static string HeldHint => L.T("Il repertorio resta questo finché il canto è in corso");
    public static string HeldCantoMessage => L.T("Questo è il canto in corso: si cambia dopo «Ferma ora», o quando è finito.");
    public static string HeldMomentMessage => L.T("In questo momento c'è il canto che sta suonando: si toglie dopo «Ferma ora», o quando è finito.");

    /// <summary>Opens a repertoire by name (and remembers it as the last one); the stand is emptied.</summary>
    public void Open(string name)
    {
        OnStand = null;
        if (!_keeps) return;
        Repertoire = RepertoireStore.Load(name, out _unread) ?? Repertoire.New(name);
        _session.Settings.LastRepertoire = name;
        _session.Settings.Save();
    }

    public void Save()
    {
        if (_keeps && _unread == null) RepertoireStore.Save(Repertoire);
    }

    // Why the repertoire open could not be read: what is shown is an empty list, never written over the real one
    private string? _unread;

    /// <summary>What to tell when the repertoire open could not be read, null = it was.</summary>
    public string? UnreadMessage => _unread == null ? null
        : L.F("Il repertorio «{0}» c'è ma adesso non si legge: {1}\n\nLa lista che vedi è vuota e non viene salvata al suo posto. Riaprilo fra un momento; se non torna, il file è in {2}.", Repertoire.Name, _unread, RepertoireStore.Folder);

    /// <summary>A new or changed name that another repertoire has: said, never put in its place (30 Dec 2026: the other was lost).</summary>
    public static string? TakenMessage(string? typed, string? except = null) => typed != null && RepertoireStore.Taken(typed, except)
        ? L.F("C'è già un repertorio «{0}». Scegli un altro nome.", RepertoireStore.SafeName(typed)) : null;

    /// <summary>The last repertoire used (opened first).</summary>
    public string? Last => _session.Settings.LastRepertoire;

    public string ManageMessage => L.F("«{0}»", Repertoire.Name);
    public static string[] ManageAnswers => [L.T("Nuovo"), L.T("Rinomina"), L.T("Elimina"), L.T("Annulla")];

    /// <summary>The name offered for a new repertoire of <paramref name="celebration"/>: its name, numbered when taken.</summary>
    public static string Suggested(Celebration celebration)
    {
        var taken = RepertoireStore.Names();
        string suggested = L.T(celebration.Name);
        for (int n = 2; taken.Contains(suggested, StringComparer.CurrentCultureIgnoreCase); n++) suggested = $"{L.T(celebration.Name)} {n}";
        return suggested;
    }

    public static string NewTitle => L.T("Nuovo repertorio");
    public static string NewMessage(Celebration celebration) => L.F("Il nome (per esempio «{0} 24 dicembre»)", L.T(celebration.Name));

    /// <summary>Makes the new repertoire with the moments of <paramref name="celebration"/>; its name, null when nothing usable was typed.</summary>
    public string? Create(string? typed, Celebration celebration)
    {
        string name = typed == null ? "" : RepertoireStore.SafeName(typed);
        if (name.Length == 0 || (_keeps && RepertoireStore.Taken(name))) return null;
        if (_keeps) RepertoireStore.Save(Celebrations.NewRepertoire(name, celebration));
        return name;
    }

    public static string RenameTitle => L.T("Rinomina repertorio");
    public static string RenameMessage => L.T("Il nuovo nome");

    /// <summary>Renames the repertoire open; the new name, null when nothing changed.</summary>
    public string? Rename(string? typed)
    {
        string name = typed == null ? "" : RepertoireStore.SafeName(typed);
        if (name.Length == 0 || name == Repertoire.Name) return null;
        if (_keeps && _unread != null) return null;
        if (!_keeps) Repertoire.Name = name;
        else if (!RepertoireStore.Rename(Repertoire, name)) return null;
        return name;
    }

    public static string DeleteTitle => L.T("Eliminare il repertorio?");
    public string DeleteMessage => L.F("«{0}» viene tolto; i file MIDI restano dove sono.", Repertoire.Name);
    /// <summary>The harmless answer first: it is the one lit and focused (review #4).</summary>
    public static string[] DeleteAnswers => [L.T("Annulla"), L.T("Elimina")];
    public const int DeleteYes = 1;

    /// <summary>Deletes the repertoire open and stops its piece; nothing while <see cref="Holding"/>.</summary>
    public void Delete()
    {
        if (Holding) return;
        if (_keeps) RepertoireStore.Delete(Repertoire.Name);
        _session.StopHymn();
    }

    /// <summary>After «Momenti…» changed the list: a piece no longer in it leaves the stand. True when the stand was emptied.</summary>
    public bool MomentsChanged()
    {
        Save();
        if (OnStand == null || Repertoire.Items.Contains(OnStand) || Holding) return false;
        _session.StopHymn();
        OnStand = null;
        return true;
    }

    // ------------------------------------------------------------------ rows

    /// <summary>
    /// What a row of the repertoire says: the moment, the canto, what is set (stanzas, how many times) and whether it is
    /// played already today (tick: empty = still to play, «1/2» = played once of two, ✓ = done).
    /// </summary>
    public sealed record RowLook(bool Has, string Moment, string Title, string TitleTip, string Info, bool InfoWarns, string InfoTip,
        string Choose, bool Done, string Tick, string TickTip);

    public RowLook Row(RepertoireItem item)
    {
        bool has = !string.IsNullOrEmpty(item.Path);
        string info = "", infoTip = "";
        bool warns = false;
        if (has)
        {
            bool musicOnly = IsMusicOnly(item);
            bool package = CantoPackage.IsPackage(item.Path!);
            info = musicOnly ? L.T("Solo musica")
                : !package ? L.T("da sistemare in «Canti»")
                : StanzasOf(item.Path!) is { Count: >= 2 } texts ? L.F("{0} di {1}", item.ChosenStanzas(texts.Count), texts.Count)
                : item.HasVerses ? L.F("{0} strofe", item.EffectiveVerses) : L.T("Una volta");
            if (item.EffectiveRepeats > 1) info += " · " + L.F("{0} volte", item.EffectiveRepeats);
            warns = !(package || musicOnly);
            infoTip = !warns
                ? L.T("Strofe che il coro canta e quante volte si suona: si cambiano sul leggio, toccando la riga")
                : L.T("Questo brano non è un canto confermato: importalo in «Canti», segna strofe e ritornello e salva; poi sceglilo con «Cambia…».");
        }
        int played = item.PlayedToday(Today), wanted = item.EffectiveRepeats;
        bool done = has && item.Done(Today);
        return new RowLook(has, L.T(item.Moment), has ? item.Title : "—", item.Path ?? "", info, warns, infoTip,
            has ? L.T("Cambia…") : L.T("Scegli canto…"), done,
            done ? "✓" : played > 0 ? string.Create(CultureInfo.InvariantCulture, $"{played}/{wanted}") : "",
            done ? L.T("Già suonato: tocca per togliere la spunta e poterlo suonare di nuovo")
                 : played > 0 ? L.F("Suonato {0} volta di {1}: manca ancora {2}. Tocca per segnarlo come finito", played, wanted, wanted - played)
                              : L.T("Da suonare. Tocca per segnarlo come già suonato"));
    }

    public static string ChooseTip => L.T("Scegli tra i canti confermati di questo momento (si preparano in «Canti»)");
    public static string LengthTip => L.T("Quanto dura, con le strofe scelte e la velocità salvata");
    public static string ListTip => L.T("Tocca un canto per metterlo sul leggio. Con «Scegli canto…» prendi un canto confermato; i brani nuovi (PDF, scansioni, MIDI) si importano e si sistemano in «Canti».");

    /// <summary>The tick touched: from done to nothing (to play it again), from anything to done (played without Ripieno).</summary>
    public void ToggleDone(RepertoireItem item)
    {
        item.SetDone(!item.Done(Today), Today);
        Save();
    }

    /// <summary>An organ piece (7 Nov 2026): no stanzas, it plays once, start to end.</summary>
    public bool IsMusicOnly(RepertoireItem item)
    {
        bool musicOnly = !string.IsNullOrEmpty(item.Path) && FactsOf(item.Path!).MusicOnly;
        if (musicOnly && item.Strophic != false) { item.Strophic = false; Save(); }
        return musicOnly;
    }

    /// <summary>The stanzas with words of a confirmed canto (the .cantoRipieno saved in «Canti»), null for anything else.</summary>
    public static IReadOnlyList<string>? StanzasOf(string path)
    {
        return FactsOf(path).Stanzas;
    }

    /// <summary>
    /// What the rows read from each canto (music only? its stanzas), read once per file version and kept (6 Dec 2026, user:
    /// «Liturgia» took a while to open: every row read its canto from the server on the screen's thread). Thread-safe.
    /// </summary>
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, (DateTime When, bool MusicOnly, IReadOnlyList<string>? Stanzas)> Facts = new(StringComparer.OrdinalIgnoreCase);

    private static (bool MusicOnly, IReadOnlyList<string>? Stanzas) FactsOf(string path)
    {
        if (!CantoPackage.IsPackage(path)) return (false, null);
        DateTime when;
        try { when = File.Exists(path) ? File.GetLastWriteTimeUtc(path) : default; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { when = default; }
        if (Facts.TryGetValue(path, out var known) && known.When == when) return (known.MusicOnly, known.Stanzas);
        bool musicOnly = false;
        IReadOnlyList<string>? stanzas = null;
        if (when != default)
            try
            {
                musicOnly = CantoPackage.LoadCanto(path) is { MusicOnly: true };
                stanzas = Engine.Score.StanzaWords.Sung(path);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or System.Xml.XmlException or ArgumentException or InvalidOperationException or UnauthorizedAccessException) { }
        Facts[path] = (when, musicOnly, stanzas);
        return (musicOnly, stanzas);
    }

    /// <summary>Reads ahead, off the screen's thread, what the rows of the repertoire that opens first need (the page then opens at once).</summary>
    public static void Prepare(PlayerSettings settings)
    {
        var names = RepertoireStore.Names();
        string? name = settings.LastRepertoire is { } last && names.Contains(last) ? last : names.FirstOrDefault();
        if (name == null || RepertoireStore.Load(name) is not { } repertoire) return;
        Parallel.ForEach(repertoire.Items.Where(i => !string.IsNullOrEmpty(i.Path)).Select(i => i.Path!).Distinct(), new ParallelOptions { MaxDegreeOfParallelism = 4 }, path => FactsOf(path));
    }

    /// <summary>The verses asked for; a song sung once plays every stanza its canto writes out (Santo, then Benedetto).</summary>
    public static int VersesFor(RepertoireItem item) =>
        item.HasVerses || string.IsNullOrEmpty(item.Path) ? item.EffectiveVerses : Canto.Beside(item.Path)?.WrittenStanzas ?? 1;

    private static readonly Dictionary<string, Task<HymnPlayer?>> LaidOut = new();   // the pieces laid out, by file, date and stanzas

    /// <summary>
    /// How long the row's piece lasts («3:42»), "" when unknown (10 Nov 2026, user: the real time, stanzas chosen and
    /// speed saved). The file is laid out once per file, date and stanzas, off the UI thread; the speed only rescales it.
    /// </summary>
    public static async Task<string> LengthOf(RepertoireItem item)
    {
        if (string.IsNullOrEmpty(item.Path)) return "";
        string path = item.Path!;
        int verses = VersesFor(item);
        var skip = item.SkipStanzas?.ToArray() ?? [];
        DateTime written;
        try { written = File.GetLastWriteTimeUtc(path); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { return ""; }
        string key = string.Join("|", path, written.Ticks, verses, item.Reduce, string.Join(",", skip));
        Task<HymnPlayer?> task;
        lock (LaidOut)
            if (!LaidOut.TryGetValue(key, out task!))
                LaidOut[key] = task = Task.Run(() => OrganSession.PlanHymn(path, verses, item.Reduce, 1, skipStanzas: skip));
        var plan = await task;
        if (plan == null) return "";
        // The canto's own speed wins over the repertoire's, as on the stand
        plan.Speed = Canto.Beside(path)?.Speed ?? item.Speed;
        return Clock(plan.PlannedSeconds);
    }

    /// <summary>Minutes and seconds, «3:05».</summary>
    public static string Clock(double seconds)
    {
        int s = (int)Math.Round(seconds);
        return string.Create(CultureInfo.InvariantCulture, $"{s / 60}:{s % 60:00}");
    }

    // ------------------------------------------------------------------ what is set for the piece on the stand

    /// <summary>
    /// What is set for the piece on the stand, under its title: the stanzas sung (a confirmed canto chooses among those
    /// written in «Canti»: <paramref name="Stanzas"/>; an old file has the «Strofe» switch and a count), the reduction
    /// for organ, how many times it is played. Reading it puts the item in step with its canto (saved when it changed).
    /// </summary>
    public sealed record BarLook(bool Has, bool MusicOnly, IReadOnlyList<string>? Stanzas, bool Reduce, string Repeats);

    public BarLook Bar(RepertoireItem item)
    {
        if (string.IsNullOrEmpty(item.Path)) return new BarLook(false, false, null, false, "");
        bool musicOnly = IsMusicOnly(item);
        IReadOnlyList<string>? texts = musicOnly ? null : StanzasOf(item.Path!);
        if (texts != null)
        {
            // 8 Nov 2026, user: the stanzas are what the canto was saved with in «Canti»; here only which of them are sung
            bool many = texts.Count >= 2;
            if (item.Strophic != many) { item.Strophic = many; Save(); }
            if (many && item.Verses != item.ChosenStanzas(texts.Count)) { item.Verses = item.ChosenStanzas(texts.Count); Save(); }
        }
        bool reduce = item.Reduce ?? (ReferenceEquals(item, OnStand) && _session.HymnReduced);
        return new BarLook(true, musicOnly, texts, reduce, RepeatsText(item));
    }

    public static string StanzasButton(RepertoireItem item, IReadOnlyList<string> texts) =>
        texts.Count >= 2 ? L.F("Strofe: {0} di {1}…", item.ChosenStanzas(texts.Count), texts.Count) : L.T("Una strofa sola");

    public static string StanzasTip(IReadOnlyList<string> texts) => texts.Count >= 2
        ? L.T("Scegli quali strofe cantare: ne resta sempre almeno una")
        : L.T("Questo canto ha una sola strofa. Per aggiungerne scrivi le parole nel canto, in «Canti».");

    public static string StrophicText => L.T("Strofe");
    public static string StrophicTip => L.T("Acceso: il canto ha le strofe e il coro ne canta il numero scelto. Spento (Santo, Alleluia): si suona una volta sola.");
    public static string ReduceText => L.T("Riduzione");
    public static string ReduceTip => L.T("Riduzione per organo: da un arrangiamento da tastiera (batteria, basso, pad) l'organista tiene la melodia, legge gli accordi e scrive quattro voci con il basso al pedale. Acceso da solo quando il file sembra un arrangiamento.");
    public static string RepeatsTip => L.T("Quante volte si suona nella celebrazione (l'Alleluia prima e dopo il versetto; 3 se si ripete dopo il Vangelo). Tocca per cambiare: 1, 2, 3, 4");
    public static string StanzaChipTip(int stanza, string text) => L.F("Strofa {0}: {1}", stanza, text);
    public static string StanzaChipsTip => L.T("Accesa = si canta. Tocca una strofa per toglierla o rimetterla: ne resta sempre almeno una; quelle tolte restano per «Ancora una strofa».");

    public static string RepeatsText(RepertoireItem item) => item.EffectiveRepeats == 1 ? L.T("1 volta") : L.F("{0} volte", item.EffectiveRepeats);

    /// <summary>«1 volta» → «2 volte» → … → 4 → 1; the moment's usual count is kept as «not set».</summary>
    public void NextRepeats(RepertoireItem item)
    {
        int next = item.EffectiveRepeats % RepertoireItem.MaxRepeats + 1;
        item.Repeats = next == RepertoireItem.DefaultRepeats(item.Moment) ? null : next;
        Save();
    }

    public void SetStrophic(RepertoireItem item, bool on) { item.Strophic = on; Save(); }

    /// <summary>One stanza more or less (old files without written stanzas): 1 to 12.</summary>
    public void StepVerses(RepertoireItem item, int delta) { item.Verses = Math.Clamp(item.Verses + delta, 1, 12); Save(); }

    public void SetReduce(RepertoireItem item, bool on) { item.Reduce = on; Save(); }

    /// <summary>The stanzas left out (1-based) out of <paramref name="written"/>; at least the first stays sung.</summary>
    public void SetSkipped(RepertoireItem item, List<int> skipped, int written)
    {
        if (skipped.Count >= written && written > 0) skipped.Remove(1);
        item.SkipStanzas = skipped;
        item.Verses = item.ChosenStanzas(written);
        Save();
    }

    /// <summary>A stanza touched: left out or sung again; the last one sung cannot be left out. False when nothing changed.</summary>
    public bool ToggleStanza(RepertoireItem item, int stanza, int written)
    {
        var skipped = new List<int>(item.SkipStanzas);
        if (!skipped.Remove(stanza))
        {
            if (item.ChosenStanzas(written) <= 1) return false;
            skipped.Add(stanza);
            skipped.Sort();
        }
        SetSkipped(item, skipped, written);
        return true;
    }

    // ------------------------------------------------------------------ choosing a canto

    /// <summary>The archive of the cantos is set and reachable.</summary>
    public bool HasArchive => CantoLibrary.Root(_session.Settings) != null;

    public static string NoArchiveTitle => L.T("Manca l'archivio dei canti");
    public static string NoArchiveMessage => L.T("I canti confermati stanno nella cartella dei canti (Impostazioni › Cartelle › Canti), divisi per momento. Apri «Canti» per sceglierla e preparare i brani.");
    public static string[] NoArchiveAnswers => [L.T("Apri «Canti»"), L.T("Annulla")];

    /// <summary>The confirmed cantos of the item's moment.</summary>
    public IReadOnlyList<CantoEntry> CantosFor(RepertoireItem item) => CantoLibrary.For(_session.Settings, item.Moment);

    /// <summary>
    /// «Scegli canto…» gave <paramref name="chosen"/> (6 Nov 2026, user decision: only confirmed cantos). True when the
    /// item is the one on the stand, which must then be put on it again (or Play would still play the old file).
    /// </summary>
    public bool Chose(RepertoireItem item, string chosen)
    {
        item.Path = chosen;
        item.Reduce = null; // the reduction choice belonged to the old file: decide again from the new one
        // 14 Nov 2026: the stanzas saved in the canto are where the moment starts; here they can be lit again
        item.SkipStanzas = new List<int>(Canto.Beside(chosen)?.SkipStanzas ?? []);
        if (StanzasOf(chosen) is { Count: > 1 } texts) item.Verses = item.ChosenStanzas(texts.Count);
        if (Canto.Beside(chosen) is { MusicOnly: true }) item.Strophic = false;   // «Solo musica»: once, start to end
        Save();
        return ReferenceEquals(item, OnStand);
    }

    // ------------------------------------------------------------------ the stand

    /// <summary>Puts the piece on the stand (its file read, its stops and speed); null when done, else why it could not be read.</summary>
    public string? PutOnStand(RepertoireItem item) => string.IsNullOrEmpty(item.Path) ? null : PutOnStand(item, Read(item));

    /// <summary>What <see cref="Read"/> brought from the item's file: where it is now, how it is played, the hymn laid out; or why not.</summary>
    public sealed record StandRead(string Path, int Verses, bool Answers, OrganSession.BuiltHymn? Built, string? Error);

    /// <summary>
    /// Reads the item's file and lays it out, touching nothing: for any thread (19 Dec 2026, review #14: the page does it off
    /// the screen's thread with «Sto leggendo il canto», a slow server no longer freezes it). Then <see cref="PutOnStand(RepertoireItem, StandRead)"/>.
    /// </summary>
    public StandRead Read(RepertoireItem item)
    {
        string path = item.Path!;
        try
        {
            // 7 Nov 2026: a canto moved to another moment with «Sposta…» left the repertoire pointing at its old folder
            if (!File.Exists(path) && CantoLibrary.Find(_session.Settings, Ripieno.Core.Io.OrganPath.FileName(path)) is { } moved) path = moved;
            // ReadCanto: a canto that cannot be read is said («canto non letto»), never played with guessed stanzas (19 Dec 2026)
            var canto = CantoPackage.IsPackage(path) ? CantoPackage.ReadCanto(path) : Canto.Beside(path);
            int verses = item.HasVerses ? item.EffectiveVerses : canto?.WrittenStanzas ?? 1;   // as VersesFor
            var built = OrganSession.ReadHymn(path, verses, item.Reduce, item.Speed, canto, item.SkipStanzas?.ToArray() ?? []);
            return new StandRead(path, verses, Canto.Answers(canto, item.Moment), built, null);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or FormatException or System.Xml.XmlException or ArgumentException or InvalidOperationException)
        {
            AudioLoadLog.AppendError("canto non letto", ex);
            return new StandRead(path, 0, false, null, ex.Message);
        }
    }

    /// <summary>Puts on the stand what <see cref="Read"/> brought (the screen's thread); null when done, else why it could not be read.</summary>
    public string? PutOnStand(RepertoireItem item, StandRead read)
    {
        if (read.Error != null) return read.Error;
        if (read.Path != item.Path)
        {
            item.Path = read.Path;
            Save();
        }
        if (!ReferenceEquals(item, OnStand)) _tempo = null;   // another piece: its own speed again
        Load(item, item.RegistrationFor(_session.OrganKey), read);
        if (_session.HymnSavedStops is { } stops) item.Registrations[_session.OrganKey] = stops;   // and its stops
        _running = null;
        _passes = 0;
        OnStand = item;
        return null;
    }

    /// <summary>The item's file laid out on the session's stand, with what the item and its moment say («a risposta» too).</summary>
    private void Load(RepertoireItem item, string[]? stops, StandRead? read = null)
    {
        _session.LoadHymn(item.Path!, read?.Verses ?? VersesFor(item), item.Reduce, stops, item.Speed, skipStanzas: item.SkipStanzas,
            answers: read?.Answers ?? Canto.Answers(Canto.Beside(item.Path!), item.Moment), read: read?.Built);
        item.Speed = _session.HymnSpeed;   // the canto's own speed, when it has one, is the saved one
        if (_tempo is { } tempo) _session.HymnSpeed = tempo;   // laid out again (stanzas, stops): today's speed stays
    }

    /// <summary>
    /// A piece «a risposta» played to its end and waiting for the next reading (19 Dec 2026, user: «il prosegui la deve rifare
    /// da capo fino a che non si fa ferma ora»): not counted yet, «Di nuovo» plays it again, «Ferma ora» ends it.
    /// </summary>
    public bool Answering => OnStand != null && _session.HymnAwaitsAnswer;

    /// <summary>The first big button: the introduction and the canto; while a piece «a risposta» waits, the canto again without it.</summary>
    public void Intone()
    {
        if (Answering) _session.PlayHymn(); else _session.IntoneHymn();
    }

    /// <summary>«Ferma ora»: keys up at once; a piece «a risposta» that waits is ended there (nothing sounds to cut).</summary>
    public void StopNow() => _session.StopHymnNow();

    public static string NotReadTitle => L.T("Non riesco a leggere il MIDI");

    /// <summary>The notice of an organ piece without its stops (once per organ and piece), null when none.</summary>
    public (string Title, string Text)? PieceNotice(RepertoireItem item) =>
        string.IsNullOrEmpty(item.Path) ? null : OrganPieceNotice.Text(_session, item.Title, item.Path!);

    /// <summary>A piece of this repertoire is on the stand now.</summary>
    public bool StandReady => _session.Hymn != null && !_session.HymnFromBar && OnStand != null;

    /// <summary>What «Avvia» puts on an empty stand: the first piece still to play, else the first with a file.</summary>
    public RepertoireItem? FirstToPlay() =>
        Repertoire.Items.FirstOrDefault(i => !string.IsNullOrEmpty(i.Path) && !i.Done(Today))
        ?? Repertoire.Items.FirstOrDefault(i => !string.IsNullOrEmpty(i.Path));

    /// <summary>
    /// The second button: starts without the introduction, or from the top once finished. Never a pause (19 Dec 2026, user:
    /// «togliamo la pausa»): a canto of the Mass is closed or stopped, not held half way; a paused canto also let «Avvia»
    /// start it again from the first stanza while the choir was at the third.
    /// </summary>
    public void StartWithoutIntro()
    {
        if (_session.Hymn is { Playing: false }) _session.PlayHymn();
    }

    /// <summary>
    /// "Velocità - 100% +": the tempo of this performance, at once while it plays. Never saved (19 Dec 2026, review #7, user:
    /// «la velocità di un canto si può cambiare intesa salvata solo da canti … quella fatta in liturgia è per quell'esibizione»):
    /// before, every touch rewrote the canto's file on the server and «slower today» stayed for ever.
    /// </summary>
    public void ChangeSpeed(double delta)
    {
        if (OnStand == null) return;
        _tempo = Math.Round(Math.Clamp(_session.HymnSpeed + delta, 0.5, 1.5), 2);
        _session.HymnSpeed = _tempo.Value;
    }

    /// <summary>Back to the speed written in the file; not while the canto is under way: a slip on the number jumped the tempo mid stanza (review #6).</summary>
    public void ResetSpeed()
    {
        if (!_session.HymnUnderway) ChangeSpeed(1 - _session.HymnSpeed);
    }

    public static string SpeedLabel => L.T("Velocità");
    public static string SlowerTip => L.T("Più lento (5%)");
    public static string FasterTip => L.T("Più veloce (5%)");
    public static string SpeedTip => L.T("La velocità di oggi: non si salva (quella del canto si sceglie in «Canti»). A canto fermo, tocca per tornare a quella scritta nel file (100%)");

    /// <summary>
    /// «Memorizza registri»: the stops drawn now kept for this piece on this organ (and in its canto); false when no stop
    /// is drawn (then nothing changes).
    /// </summary>
    public bool Memorize()
    {
        MemorizeProblem = null;
        var item = OnStand;
        if (item == null) return true;
        // The refrain or the last round is sounding with stops of its own: they are not the canto's (30 Dec 2026)
        if (_session.HymnPartDrawn != null)
        {
            MemorizeProblem = L.T("Adesso suonano i registri scelti solo per questa parte del canto. Premi «Memorizza registri» quando è finita, o a canto fermo.");
            return true;
        }
        var drawn = _session.CaptureRegistration();
        if (drawn.Count(e => !e.StartsWith("@", StringComparison.Ordinal)) == 0) return false;
        item.Registrations[_session.OrganKey] = drawn;
        Save();
        // Into the canto too, when the song has one: it would bring back its own stops at the next load
        try
        {
            if (CantoPackage.IsPackage(item.Path!)) CantoPackage.SaveRegistration(item.Path!, _session.OrganName, drawn);
            else if (Canto.Beside(item.Path!) is { } canto)
            {
                canto.Registrations[_session.OrganName] = drawn;
                canto.Save(item.Path!);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            AudioLoadLog.AppendError("registri del canto non salvati", ex);
            MemorizeProblem = L.F("I registri valgono per oggi, ma non sono stati scritti nel canto: {0}\n\nLa prossima volta tornano quelli di prima: memorizzali di nuovo quando il file si può scrivere.", ex.Message);
        }
        _session.RememberHymnStops(drawn);   // the canto starting again (a second Alleluia, a psalm's next answer) draws these
        // the stops are on the console already: reloading would cut the canto under way (28 Nov 2026, user)
        // nor a piece «a risposta» waiting for the next reading: it would start again with its introduction
        if (!_session.HymnUnderway && !Answering) Load(item, drawn);
        return true;
    }

    /// <summary>Why the last <see cref="Memorize"/> did not keep the stops, or not in the canto; null = all well.</summary>
    public string? MemorizeProblem { get; private set; }

    public static string NoStopsTitle => L.T("Nessun registro acceso");
    public static string NoStopsMessage => L.T("Torna all'organo, accendi i registri che vuoi per questo canto (tastiera e pedaliera) e poi premi di nuovo «Memorizza registri».");

    // ------------------------------------------------------------------ the big buttons

    public static (string Text, string Tip) IntoneButton => (L.T("▶  Avvia"), L.T("Suona l'attacco scelto nel canto (introduzione, prime battute o intonazione), poi la prima strofa; senza attacco parte subito la prima strofa"));
    public static (string Text, string Tip) StartButton => (L.T("▶  Avvia"), L.T("Comincia il canto senza l'introduzione"));
    public static (string Text, string Tip) MoreButton => (L.T("＋  Ancora una strofa"), L.T("Il coro canta una strofa in più di quelle previste"));
    public static (string Text, string Tip) LastButton => (L.T("Ultima strofa"), L.T("Questa è l'ultima: il canto finisce alla sua chiusura naturale"));
    public static (string Text, string Tip) ContinueButton => (L.T("Continua a suonare"), L.T("Finite le strofe l'organista continua, improvvisando sul canto, finché non chiudi"));
    public static (string Text, string Tip) CloseButton => (L.T("Chiudi con cadenza"), L.T("Alla fine della frase in corso chiude con una cadenza nella tonalità del canto"));
    public static (string Text, string Tip) StopButton => (L.T("■  Ferma ora"), L.T("Alza subito le mani dalla tastiera: solo all'inizio (canto sbagliato), durante l'introduzione e i primi secondi della prima strofa; dopo si chiude con la cadenza. Un canto «a risposta» che aspetta si chiude da qui."));

    /// <summary>
    /// The alarm (19 Dec 2026, user: «un pulsante di allarme» in the top right): the only way to stop the organ dead once
    /// «Ferma ora» is off and no other page may stop the Liturgia. Away from every other button, and it asks, «No» first.
    /// </summary>
    public bool CanAlarm => OnStand != null && !_session.HymnFromBar && _session.Hymn is { Playing: true };

    public static (string Text, string Tip) AlarmButton => (L.T("⚠  Arresto"), L.T("Emergenza: ferma l'organo di colpo, a metà canto. Chiede conferma. Per finire bene c'è «Chiudi con cadenza»."));
    public static string AlarmTitle => L.T("Fermare subito l'organo?");
    public static string AlarmMessage => L.T("Il canto si interrompe di colpo, a metà: lo sentono tutti. Per finire bene usa «Chiudi con cadenza».");
    public static string[] AlarmAnswers => [L.T("No, continua"), L.T("Sì, ferma subito")];

    /// <summary>The seconds of the first stanza in which «Ferma ora» still stops the canto dead.</summary>
    public const double StopSeconds = 8;
    public static (string Text, string Tip) RegistersButton => (L.T("Memorizza registri"), L.T("Salva i registri accesi ora sulla console (tastiera e pedaliera) per questo canto su questo organo: da quel momento si accendono sempre da soli"));

    // ------------------------------------------------------------------ what the stand shows

    /// <summary>
    /// The stand now: the lines over the buttons, the progress, the words of the stanza sung, and which buttons may be
    /// touched. <paramref name="RowsChanged"/> = a piece came to its end and was counted (the rows show a new tick);
    /// <paramref name="Dropped"/> = the stand lost its piece (stopped in the Canti, or taken by the organ page's bar).
    /// </summary>
    public sealed record StandLook(bool Empty, string Moment, string Title, string Verse, string State, double Progress, string Words,
        string Intone, bool IntoneOn, string Start, bool StartShown, bool StartOn, bool MoreOn, bool LastOn, bool ContinueOn,
        bool CloseOn, bool StopOn, string Speed, string Registers, bool RowsChanged, bool Dropped);

    public StandLook Look()
    {
        var hymn = _session.Hymn;
        bool dropped = false;
        if ((hymn == null || _session.HymnFromBar) && OnStand != null)
        {
            OnStand = null;
            dropped = true;
        }
        var item = OnStand;
        if (hymn == null || item == null)
        {
            // «Continua a suonare» is off on an empty stand (19 Dec 2026, review #13): it took the first canto and improvised on it unasked
            bool any = Repertoire.Items.Any(i => !string.IsNullOrEmpty(i.Path));
            return new StandLook(true, L.T("Leggio"), L.T("Tocca un canto del repertorio"), "",
                any ? "" : L.T("Scegli i canti con «Scegli canto…»"), 0, "",
                L.T("▶  Avvia"), any, L.T("▶  Avvia"), false, any, false, false, false, false, false, "", RegistersButton.Text, false, dropped);
        }
        // A piece that started and came to its end (or was stopped) counts as played once: the row gets «1/2» or ✓
        // A piece «a risposta» that came to its end waits instead: counted only at «Ferma ora»
        bool rowsChanged = false;
        if (hymn.Phase is not (HymnPhase.Ready or HymnPhase.Finished)) { _running = item; _passEnded = false; }
        else if (hymn.Phase == HymnPhase.Finished && ReferenceEquals(_running, item))
        {
            if (Answering)
            {
                if (!_passEnded) { _passes++; _passEnded = true; }
            }
            else
            {
                _running = null;
                // «Ferma ora» is only there at the very start (a wrong canto): not played, it can start again at once
                // (19 Dec 2026, review #3). A piece «a risposta» stopped after a pass was played
                if (!_session.HymnStoppedNow || _passes > 0)
                {
                    item.MarkPlayed(Today);
                    Save();
                    rowsChanged = true;
                }
                _passes = 0;
            }
        }
        bool answering = Answering;
        bool done = item.Done(Today);
        int played = item.PlayedToday(Today), wanted = item.EffectiveRepeats;
        string moment = $"{L.T(item.Moment)} · {hymn.Key}" + (_session.HymnReduced ? " · " + L.T("riduzione per organo") : "");
        string speed = string.Create(CultureInfo.InvariantCulture, $"{Math.Round(hymn.Speed * 100)}%");
        string registers = item.RegistrationFor(_session.OrganKey) != null ? L.T("✓  Registri memorizzati") : RegistersButton.Text;
        int verse = Math.Min(hymn.Verse, hymn.VersesWanted);
        string verseLine = hymn.Phase switch
        {
            HymnPhase.Intoning => L.Pick("Intonazione", "Intonation"),
            HymnPhase.Continuing => L.T("Continuazione"),
            HymnPhase.Cadence => L.T("Cadenza"),
            _ => item.HasVerses ? VerseLine(verse, hymn.VersesWanted) : L.T("Una volta"),
        };
        string state = hymn.Phase switch
        {
            HymnPhase.Ready => L.T("pronto"),
            HymnPhase.Intoning => L.T("introduzione, poi il coro"),
            HymnPhase.Breath => L.T("respiro…"),
            HymnPhase.Verse => (hymn.ClosePending ? L.T("chiude alla fine della frase") : hymn.ContinuePending ? L.T("poi continua a suonare") : hymn.VersesInFile > 1 ? L.T("strofe scritte nel file") : L.T("in corso")),
            HymnPhase.Continuing => hymn.ClosePending ? L.T("chiude alla fine della frase") : L.T("improvvisa sul canto"),
            HymnPhase.Cadence => L.T("chiusura"),
            HymnPhase.Finished => L.T("finito"),
            _ => "",
        };
        bool waiting = hymn.Phase is HymnPhase.Ready or HymnPhase.Finished;
        if (hymn.Finished && _session.HymnStoppedNow) state = L.T("fermato");
        if (waiting && done) state = L.T("già suonato ✓ · togli la spunta a sinistra per suonarlo di nuovo");
        else if (waiting && played > 0) state = L.F("suonato {0} volta di {1} · pronto per la ripetizione {2}", played, wanted, played + 1);
        var stanzas = _session.HymnStanzas;
        int sung = StanzaAt(verse);
        string words = sung >= 1 && sung <= stanzas.Count ? stanzas[sung - 1] : "";
        double length = Math.Max(0.001, hymn.PlannedEndSeconds);
        double progress = hymn.Phase is HymnPhase.Verse or HymnPhase.Breath ? Math.Clamp(hymn.Inner.Position / length, 0, 1) : 0;
        // 7 Nov 2026, user: two «Avvia» side by side made no sense. The second button starts without the introduction
        // (only when the canto has one) or from the top once finished; no pause while it plays (19 Dec 2026)
        string start = hymn.Finished ? L.T("▶  Da capo") : L.T("▶  Senza introduzione");
        bool live = hymn.Playing;
        bool intoneOn = hymn.Phase is HymnPhase.Ready or HymnPhase.Finished;
        // The canto says how it starts: without an introduction the first button only says «Avvia» and the second one
        // stays hidden; while the canto plays it is hidden too (nothing to pause), at the end it offers «Da capo»
        string intone = hymn.HasAttack ? L.T("Introduzione e avvia") : L.T("▶  Avvia");
        bool startShown = !live && (hymn.HasAttack || hymn.Finished);
        bool startOn = true;
        // Played as many times as wanted: it does not start again until the tick is taken off (pausing a live one still works)
        if (done && waiting) intoneOn = startOn = false;
        // not before the start (19 Dec 2026, review #10): a slip on «Ultima strofa» made a canto of three stanzas end after
        // the first, with nothing to say so; before the start the stanzas are chosen above, where the choice is seen
        bool moreOn = item.HasVerses && hymn.Phase is HymnPhase.Verse or HymnPhase.Breath;
        bool continueOn = !hymn.ContinuePending && hymn.Phase is not (HymnPhase.Continuing or HymnPhase.Cadence);
        // 19 Dec 2026, review #3 (user: after a while stopping dead is something everybody hears): «Ferma ora» only during the
        // introduction and the first seconds of the first stanza; after that the canto is closed with a cadence
        bool stopOn = hymn.JustStarted(StopSeconds);
        if (live && !stopOn && !hymn.ClosePending && hymn.Phase is not HymnPhase.Cadence) state += " · " + L.T("per finire: «Chiudi con cadenza»");
        if (answering)
        {
            // Waiting for the reading: one button plays the canto again from the top, «Ferma ora» ends it
            verseLine = L.F("Risposta {0}", _passes);
            state = L.T("aspetta la lettura · «Di nuovo» per la risposta, «Ferma ora» per finire");
            intone = L.T("▶  Di nuovo");
            intoneOn = true;
            startShown = continueOn = moreOn = false;
            stopOn = true;
        }
        else if (_session.HymnAnswers && hymn.Phase is not (HymnPhase.Ready or HymnPhase.Finished)) verseLine = L.F("Risposta {0}", _passes + 1);
        return new StandLook(false, moment, item.Title, verseLine, state, progress, words, intone, intoneOn, start, startShown, startOn,
            moreOn, moreOn, continueOn, live && !hymn.ClosePending, stopOn, speed, registers, rowsChanged, dropped);
    }

    /// <summary>The stanza (1-based) sung in round <paramref name="verse"/>: a stanza left out moves the next ones up.</summary>
    private int StanzaAt(int verse)
    {
        var order = _session.HymnStanzaOrder;
        return verse >= 1 && verse <= order.Count ? order[verse - 1] : verse;
    }

    private string VerseLine(int verse, int wanted)
    {
        int sung = StanzaAt(verse);
        return sung == verse
            ? L.F("Strofa {0} di {1}", verse, wanted)
            : L.F("Strofa {0} · la {1}ª di {2}", sung, verse, wanted);
    }
}
