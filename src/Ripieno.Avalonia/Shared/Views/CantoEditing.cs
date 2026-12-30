using System.IO;
using Ripieno.Player.Engine.Liturgy;
using Ripieno.Player.Engine.Midi;
using Ripieno.Player.Engine.Score;
using Ripieno.Player.Engine.Score.Omr;
using Ripieno.Player.Services;

namespace Ripieno.Player.Views;

/// <summary>
/// The boxes the canto editor asks with: each program shows them its own way (WPF waits on its windows, Avalonia awaits
/// its layers). Every answer counts from 0; a box left without answering is -1 / null.
/// </summary>
public interface ICantoBoxes
{
    Task<int> Ask(string title, string text, params string[] answers);
    Task<string?> AskText(string title, string text, string initial);
    /// <summary>The stanzas (1-based) left out, null = cancelled (the StanzaChooser of each program).</summary>
    Task<List<int>?> AskStanzas(string title, IReadOnlyList<string> stanzas, IReadOnlyCollection<int> skipped);
}

/// <summary>What changed in the canto editor, so a program redraws only that.</summary>
[Flags]
public enum CantoChange
{
    None = 0,
    /// <summary>Sections, order, sound, breaths, speed: the colours on the score and every label.</summary>
    Canto = 1,
    /// <summary>The music itself (notes, words, bars): the score and the tiles are shown again.</summary>
    Music = 2,
    /// <summary>The line under the title or the one beside the note tools.</summary>
    Hint = 4,
    /// <summary>The bars chosen.</summary>
    Selection = 8,
    /// <summary>The note picked for the note tools.</summary>
    Pick = 16,
    /// <summary>The syllables shown under the note tools.</summary>
    Words = 32,
    /// <summary>The bars with a «?» from the scan check.</summary>
    Doubts = 64,
    /// <summary>The name of the canto.</summary>
    Title = 128,
}

/// <summary>
/// The canto editor without its screen (19 Nov 2026, Avalonia port): what the organist marks, listens to, saves and fixes
/// on a canto - sections and order, speed, breaths, sound, pedal, attack, stops, stanzas, name, notes and words - and
/// every text the editor shows. The WPF <see cref="CantoEditor"/> and the Avalonia page are only the buttons around it
/// (rule SSOT: one owner for each rule). Questions go through <see cref="ICantoBoxes"/>; what changed is told by
/// <see cref="Updated"/>.
/// </summary>
public sealed partial class CantoEditing
{
    private readonly Counted _boxes;
    private int _anchor;              // first bar touched, waiting for the last one (0 = none)
    private int _rangeStart;          // the last first bar touched: Shift + click selects from it
    private DateTime _trialStarted;
    private HymnPlayer? _planned;     // the canto laid out for its length; null = to lay out again (the canto changed)

    public OrganSession Session { get; }
    public RepertoireItem Item { get; }

    /// <summary>The canto's file: becomes the .cantoRipieno when a loose file is saved.</summary>
    public string Path { get; private set; }
    public MidiSong Song { get; private set; }
    public BarMap Bars { get; private set; }
    public Canto Canto { get; }
    public bool Dirty { get; private set; }

    /// <summary>The canto's speed: saved in it, used by «Ascolta» and «Prova il canto».</summary>
    public double Speed { get; private set; }

    /// <summary>Quarter notes per minute written in the file.</summary>
    public double WrittenBpm { get; }

    /// <summary>The bars chosen (1-based, From &lt;= To; 0 = none).</summary>
    public int From { get; private set; }
    public int To { get; private set; }

    /// <summary>Bar the preview on the stand starts from (0 = the whole canto is being tried).</summary>
    public int PreviewFrom { get; private set; }

    /// <summary>The scanned page the score was read from (shown beside it), every page in order, the bar each begins with.</summary>
    public string? ScanPath { get; private set; }
    public IReadOnlyList<string> ScanPages { get; private set; } = [];
    public IReadOnlyList<int> PageStarts { get; } = [1];

    /// <summary>Bars the scan check could not make add up, and the words that say why.</summary>
    public HashSet<int> DoubtfulBars { get; private set; }
    public IReadOnlyList<string> Doubts { get; private set; }

    /// <summary>The name chosen for a loose file, used when it is saved as a canto.</summary>
    public string? NewName { get; private set; }

    /// <summary>Where «Salva» puts the canto made from a loose file: the moment's folder of the archive (from «Canti»); null = beside the music.</summary>
    public string? SaveFolder { get; set; }

    /// <summary>The line under the title.</summary>
    public string Hint { get; private set; }

    /// <summary>The line beside the note tools.</summary>
    public string NoteHint { get; private set; } = "";

    public event Action<CantoChange>? Updated;

    public CantoEditing(OrganSession session, RepertoireItem item, ICantoBoxes boxes)
    {
        Session = session;
        Item = item;
        _boxes = new Counted(boxes);
        Path = item.Path!;
        Song = MusicXmlSong.LoadAny(Path);
        // A package that cannot be opened stops here with its error, as the music's would; a canto.json that cannot be
        // understood opens as a draft, and «Salva» asks before writing over it (19 Dec 2026: it was taken for «no canto yet»)
        Canto? saved;
        try { saved = CantoPackage.IsPackage(Path) ? CantoPackage.ReadCanto(Path) : Canto.Beside(Path); }
        catch (InvalidDataException ex)
        {
            saved = null;
            _unread = ex.Message;
            AudioLoadLog.AppendError("canto non letto, aperto come bozza", ex);
        }
        Song = Prepared(Song, saved?.MusicOnly == true);
        Bars = new BarMap(Song);
        Canto = saved ?? CantoEdit.Guess(Song, System.IO.Path.GetFileName(Path));
        Dirty = saved == null;
        if (Canto.MusicOnly) item.Strophic = false;   // an organ piece is played once whatever the moment
        Speed = Canto.Speed ?? item.Speed;
        item.SkipStanzas = new List<int>(Canto.SkipStanzas);   // «Prova il canto» plays the stanzas saved in the canto
        WrittenBpm = Song.Tempos.Count > 0 && Song.Tempos[0].MicrosPerQuarter > 0 ? 60_000_000.0 / Song.Tempos[0].MicrosPerQuarter : 120;

        // The pages, doubts and title still loose beside the canto go inside it (3 Dec 2026, user: everything inside the canto)
        try { OmrSidecar.Absorb(Path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException) { AudioLoadLog.AppendError("file del canto non messi dentro il canto", ex); }
        var (doubtfulBars, doubts) = OmrSidecar.LoadDoubts(Path);
        DoubtfulBars = doubtfulBars.ToHashSet();
        Doubts = doubts;
        ScanPath = OmrSidecar.FindScan(Path);
        ScanPages = OmrSidecar.FindScans(Path);
        if (ScanPages.Count > 1)
        {
            try { PageStarts = OmrSidecar.PageStartBars(StanzaWords.LoadMusic(Path)); }
            catch (Exception ex) when (ex is IOException or InvalidDataException or System.Xml.XmlException) { AudioLoadLog.AppendError("pagine della scansione", ex); }
        }
        Hint = _unread == null ? FirstHint(saved == null)
            : L.F("{0} Quello che vedi è una bozza fatta da Ripieno: se salvi, prende il posto del canto di prima.", _unread);
        From = To = 1;
    }

    /// <summary>Why the canto saved in the package was not read (null = read, or none there): «Salva» asks before replacing it.</summary>
    private string? _unread;

    private void Raise(CantoChange change) => Updated?.Invoke(change);

    /// <summary>
    /// The song as the editor shows and plays it, the ONE place that says so: an organ piece as written for the organ
    /// (manuals and pedal, without the file's octave copies), an arrangement reduced to the hands.
    /// </summary>
    private MidiSong Prepared(MidiSong song, bool organPiece) =>
        organPiece ? OrganPiece.Clean(song)
        : Item.Reduce ?? OrganReduction.LooksLikeArrangement(song) ? OrganReduction.Reduce(song) : song;

    /// <summary>The canto became an organ piece, or a hymn again: its staves are counted the other way, so the song is read again.</summary>
    private void PrepareAgain()
    {
        try
        {
            Song = Prepared(MusicXmlSong.LoadAny(Path), Canto.MusicOnly);
            Bars = new BarMap(Song);
            Raise(CantoChange.Music);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or System.Xml.XmlException)
        {
            AudioLoadLog.AppendError("canto non riletto dopo il cambio fra brano e canto", ex);
        }
    }

    /// <summary>The boxes of the program, counted while one is open: a key of the organ must not write into the canto under a question.</summary>
    private sealed class Counted(ICantoBoxes boxes) : ICantoBoxes
    {
        public int Open { get; private set; }

        public async Task<int> Ask(string title, string text, params string[] answers)
        {
            Open++;
            try { return await boxes.Ask(title, text, answers); } finally { Open--; }
        }

        public async Task<string?> AskText(string title, string text, string initial)
        {
            Open++;
            try { return await boxes.AskText(title, text, initial); } finally { Open--; }
        }

        public async Task<List<int>?> AskStanzas(string title, IReadOnlyList<string> stanzas, IReadOnlyCollection<int> skipped)
        {
            Open++;
            try { return await boxes.AskStanzas(title, stanzas, skipped); } finally { Open--; }
        }
    }

    /// <summary>A question of the editor is on the screen.</summary>
    public bool Asking => _boxes.Open > 0;

    /// <summary>
    /// The music has just been written with bars moved: the canto follows it on the disk at once, without a question (19 Dec
    /// 2026: «Salva» could ask, be refused or fail, and the file kept the new music under the old sections). A loose file
    /// has no canto of its own yet and goes through «Salva». When the canto cannot follow, <paramref name="old"/> goes back.
    /// </summary>
    private async Task<bool> SaveWithMusic(byte[] old)
    {
        bool saved;
        if (!CantoPackage.IsPackage(Path)) saved = await Save();
        else
        {
            try
            {
                Canto.Save(Path);
                _unread = null;
                Dirty = false;
                saved = true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                AudioLoadLog.AppendError("canto non salvato insieme alla musica", ex);
                saved = false;
            }
        }
        if (!saved) WriteMusic(old);
        return saved;
    }

    /// <summary>Shows a line under the title (what was done around the canto: the Editor partiture, the choir...).</summary>
    public void ShowHint(string text)
    {
        Hint = text;
        Raise(CantoChange.Hint);
    }

    private void SetNoteHint(string text)
    {
        NoteHint = text;
        Raise(CantoChange.Hint);
    }

    /// <summary>The canto changed (sections, order, sound...): unsaved, labels and colours again.</summary>
    /// <param name="layout">False when only the speed changed: the canto's length is recalculated without laying it out again.</param>
    public void Changed(bool layout = true)
    {
        if (layout) _planned = null;
        Dirty = true;
        Hint = SavedHint;
        Raise(CantoChange.Canto | CantoChange.Hint);
    }

    // ------------------------------------------------------------------ texts

    public string Title => L.F("Canto · {0}", NewName ?? Item.Title);

    /// <summary>The name shown in the boxes: the one chosen, else the file's.</summary>
    public string Name => NewName ?? Item.Title;

    public static string SavedHint => L.T("Tocca la prima e l'ultima battuta di una parte, poi dille cos'è. Le battute senza colore non si suonano.");

    private string FirstHint(bool draft)
    {
        string hint = draft
            ? L.T("Prima bozza: le strofe che Ripieno trova nel file. Tocca la prima e l'ultima battuta di una parte, poi dille cos'è.")
            : SavedHint;
        if (Doubts.Count > 0) hint = L.F("Letta dalla scansione, da controllare con la pagina (battute col «?»): {0}", string.Join(" ", Doubts));
        else if (ScanPath != null && draft) hint = L.F("Letta dalla scansione: le battute tornano, confronta parole e note con la pagina a fianco. {0}", hint);
        return hint;
    }

    /// <summary>"Battuta 3 di 20", "Battute 3–5 di 20", or the invitation to touch the last bar.</summary>
    public string SelectionText => From <= 0 ? "" : _anchor != 0 ? L.F("Battuta {0}: tocca l'ultima battuta della parte", From)
        : From == To ? L.F("Battuta {0} di {1}", From, Bars.Count) : L.F("Battute {0}–{1} di {2}", From, To, Bars.Count);

    public string ListenText => L.F("▶  Ascolta dalla battuta {0}", Math.Max(1, From));

    /// <summary>The section chosen: "Strofa 1: da battuta 3 («Mira…») a fine della battuta 10"; empty when none.</summary>
    public string SectionText
    {
        get
        {
            if (SelectedSection() is not { } s) return "";
            string start = s.FromBeat > 1 ? L.F("battuta {0}, {1}° tempo", s.FromBar, s.FromBeat) : L.F("battuta {0}", s.FromBar);
            string end = s.ToBeat > 0 ? L.F("battuta {0}, prima del {1}° tempo", s.ToBar, s.ToBeat) : L.F("fine della battuta {0}", s.ToBar);
            if (CantoEdit.FirstWord(Song, Bars, s) is { } word) start = L.F("{0} («{1}…»)", start, word);
            return L.F("{0}: da {1} a {2}", L.Numbered(s.Name), start, end);
        }
    }

    public bool HasSection => SelectedSection() != null;
    public bool HasRefrain => Canto.Sections.Any(x => x.Kind == CantoSectionKind.Ritornello);
    public bool HasInterlude => Canto.Sections.Any(x => x.Kind == CantoSectionKind.Interludio);
    public bool RefrainFirst => CantoEdit.RefrainFirst(Canto);
    public bool RefrainEach => CantoEdit.RefrainAfterEachStanza(Canto);
    public bool InterludeBetween => CantoEdit.InterludeBetweenStanzas(Canto);
    public string OrderText => CantoEdit.Describe(Canto, SungStanzas());

    public static string KindTip(CantoSectionKind kind) => kind switch
    {
        CantoSectionKind.Introduzione => L.T("L'organo da solo prima del coro: è quello che suona «Intona e avvia»"),
        CantoSectionKind.Strofa => L.T("La strofa: se ne segni più di una (scritte per esteso) si cantano una dopo l'altra"),
        CantoSectionKind.Ritornello => L.T("Il ritornello: dopo ogni strofa, e se vuoi anche all'inizio"),
        CantoSectionKind.Interludio => L.T("L'organo da solo tra una strofa e l'altra"),
        _ => L.T("Il finale dopo l'ultima strofa: il canto chiude qui, rallentando"),
    };

    public static string Beats(double b) => b switch
    {
        <= 0 => L.T("nessuna"),
        0.5 => L.T("½ tempo"),
        1 => L.T("1 tempo"),
        _ => L.F("{0} tempi", b % 1 == 0 ? $"{b:0}" : $"{Math.Floor(b):0}½"),
    };

    public static string Clock(double seconds) => OrganistStand.Clock(seconds);

    // ------------------------------------------------------------------ bars chosen

    /// <summary>
    /// A bar touched: the first touch chooses it and waits for the last one, the second closes the range. With
    /// <paramref name="extend"/> (Shift) always from the first bar touched to this one, however the score was moved in
    /// between (6 Nov 2026, user: after scrolling the score the first bar was forgotten).
    /// </summary>
    public void TapBar(int bar, bool extend)
    {
        if (_rangeStart > 0 && extend)
        {
            SetSelection(_rangeStart, bar);
            _anchor = 0;
        }
        else if (_anchor == 0)
        {
            _anchor = _rangeStart = bar;
            SetSelection(bar, bar);
        }
        else
        {
            SetSelection(_anchor, bar);
            _anchor = 0;
        }
        if (Session.Hymn is not { Playing: true }) Preview(From);
        Raise(CantoChange.Selection);
    }

    /// <summary>Chooses bars without touching them (the program's own moves); kept inside the score.</summary>
    public void Select(int from, int to)
    {
        SetSelection(from, to);
        Raise(CantoChange.Selection);
    }

    private void SetSelection(int from, int to)
    {
        From = Math.Min(from, to);
        To = Math.Max(from, to);
    }

    /// <summary>The section that starts in (or covers) the first bar chosen.</summary>
    public CantoSection? SelectedSection()
    {
        int bar = From;
        if (bar <= 0) return null;
        long start = Bars.TickAt(bar), end = Bars.TickAt(bar + 1);
        return Canto.Sections.FirstOrDefault(s => CantoEdit.Span(s, Bars) is var (a, _) && a >= start && a < end)
               ?? CantoEdit.SectionAt(Canto, Bars, start);
    }

    // ------------------------------------------------------------------ sections and order

    public void Mark(CantoSectionKind kind)
    {
        if (From <= 0) return;
        CantoEdit.Mark(Canto, Bars, From, To, kind);
        if (Canto.MusicOnly) { Canto.MusicOnly = false; Item.Strophic = null; PrepareAgain(); }   // sections marked by hand: a hymn again
        _anchor = 0;
        Changed();
    }

    public void ClearSelection()
    {
        if (From <= 0) return;
        CantoEdit.Clear(Canto, Bars, From, To);
        _anchor = 0;
        Changed();
    }

    /// <summary>The section chosen starts a beat earlier (upbeat) or later.</summary>
    public void Shift(int beats)
    {
        if (SelectedSection() is not { } section) return;
        if (!CantoEdit.ShiftStart(Canto, Bars, section, beats)) return;
        Changed();
    }

    public void SetRefrainFirst(bool on) { CantoEdit.SetRefrainFirst(Canto, on); Changed(); }
    public void SetRefrainEach(bool on) { CantoEdit.SetRefrainAfterEachStanza(Canto, on); Changed(); }
    public void SetInterlude(bool on) { CantoEdit.SetInterludeBetweenStanzas(Canto, on); Changed(); }

    /// <summary>Everything chosen goes (5 Nov 2026, user: no way to start again): an empty canto, or Ripieno's first draft once more.</summary>
    public async Task Restart()
    {
        int answer = await _boxes.Ask(L.T("Ricominciare da capo?"),
            L.T("Tutte le sezioni segnate e l'ordine vengono cancellati. Il file musicale non si tocca; il canto salvato cambia solo se poi premi «Salva»."),
            L.T("Tutto vuoto"), L.T("Bozza di Ripieno"), L.T("Brano intero"), L.T("Annulla"));
        if (answer == 2) { WholePiece(); return; }
        if (answer is not (0 or 1)) return;
        var fresh = answer == 1 ? CantoEdit.Guess(Song, System.IO.Path.GetFileName(Path)) : new Canto { File = Canto.File };
        Canto.Sections = fresh.Sections;
        Canto.Intro = fresh.Intro;
        Canto.Before = fresh.Before;
        Canto.Round = fresh.Round;
        Canto.After = fresh.After;
        Canto.PedalTrack = fresh.PedalTrack;
        Canto.MusicOnly = false;
        _anchor = 0;
        Changed();
    }

    /// <summary>
    /// An organ piece, not a hymn (7 Nov 2026, user: Bach at the Uscita): one section from the first to the last bar,
    /// played once, with no introduction, interlude or coda.
    /// </summary>
    public void WholePiece()
    {
        var whole = Canto.WholePiece(Canto.File, Bars.Count);
        Canto.Sections = whole.Sections;
        Canto.Intro = null;
        Canto.Before = [];
        Canto.Round = whole.Round;
        Canto.After = [];
        bool was = Canto.MusicOnly;
        Canto.MusicOnly = true;
        Item.Strophic = false;
        if (!was) PrepareAgain();
        _anchor = 0;
        Changed();
    }

    // ------------------------------------------------------------------ speed, breaths, key, sound

    /// <summary>"100%  ·  ♩ 92  ·  2:40": the speed, and the canto's length at it once it is laid out.</summary>
    public string SpeedText
    {
        get
        {
            string text = string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{Math.Round(Speed * 100)}%  ·  ♩ {Math.Round(WrittenBpm * Speed)}");
            if (_planned is not { } plan) return text;
            plan.Speed = Speed;
            return text + "  ·  " + Clock(plan.PlannedSeconds);
        }
    }

    public static string SpeedTip => L.T("Velocità del canto e quanto dura così, con le strofe che si cantano. Tocca per tornare alla velocità scritta.");

    /// <summary>The canto is not laid out for its length yet: a program calls <see cref="LayOut"/> when it is idle.</summary>
    public bool NeedsLayout => _planned == null;

    /// <summary>Lays the canto out to know how long it lasts at this speed with the stanzas it will sing (10 Nov 2026, user).</summary>
    public void LayOut() => _planned = OrganSession.PlanHymn(Path, TrialVerses(), Item.Reduce, Speed, Canto, Item.SkipStanzas);

    /// <summary>"Velocità − 100% · ♩ 92 +" (5 Nov 2026, user: set the speed in the canto sheet): saved in the canto, heard at once.</summary>
    public void SetSpeed(double value)
    {
        value = Math.Round(Math.Clamp(value, 0.5, 1.5), 2);
        if (Math.Abs(value - Speed) < 0.001 && Canto.Speed != null) return;
        Speed = value;
        Canto.Speed = value;
        Item.Speed = value;   // the stand in Liturgia shows the same
        Session.HymnSpeed = value;   // heard at once if it is playing
        Changed(layout: false);
    }

    public double PhraseBreath => Canto.PhraseBreathSeconds ?? MidiSongPlayer.DefaultHeldBreathSeconds;
    public string PhraseBreathText => Canto.PhraseBreathSeconds is { } s ? $"{s:0.0} s" : L.T("normale");

    /// <summary>The breath at the rests of every voice at the end of a phrase, in seconds (11 Nov 2026); null = the usual one.</summary>
    public void SetPhraseBreath(double? seconds)
    {
        Canto.PhraseBreathSeconds = seconds is { } s ? Math.Round(Math.Clamp(s, 0, 2), 1) : null;
        Changed();
    }

    public string RefrainBreathText => Canto.BreathBeforeRefrain > 0 ? Beats(Canto.BreathBeforeRefrain) : L.T("normale");
    public string StanzaBreathText => Canto.BreathBeforeStanza is { } b ? Beats(b) : L.T("normale");

    public void SetRefrainBreath(double beats)
    {
        Canto.BreathBeforeRefrain = Math.Clamp(beats, 0, 8);
        Changed();
    }

    public void SetStanzaBreath(double? beats)
    {
        Canto.BreathBeforeStanza = beats is { } b ? Math.Clamp(b, 0, 8) : null;
        Changed();
    }

    public void StepRefrainBreath(double beats) => SetRefrainBreath(Canto.BreathBeforeRefrain + beats);
    public void StepStanzaBreath(double beats) => SetStanzaBreath((Canto.BreathBeforeStanza ?? CantoRender.UsualStanzaBreath) + beats);

    /// <summary>The key the organ plays the canto in: the score stays as written (11 Nov 2026).</summary>
    public string TransposeText
    {
        get
        {
            var key = Song.KeySignatures.Count > 0 ? Song.KeySignatures[0] : new MidiKeySignature(0, 0, false);
            string name = Canto.KeyName(key.Fifths, key.Minor, Canto.Transpose);
            return Canto.Transpose == 0 ? L.F("{0} (scritta)", name) : $"{name} ({Canto.Transpose:+0;-0})";
        }
    }

    public void SetTranspose(int semitones)
    {
        semitones = Math.Clamp(semitones, -Canto.MaxTranspose, Canto.MaxTranspose);
        if (semitones == Canto.Transpose) return;
        Canto.Transpose = semitones;
        Changed(layout: false);
    }

    /// <summary>The sounds offered for any organ (the stops memorised on an organ win over them).</summary>
    public static readonly (HymnSound? Sound, string Text, string Tip)[] Sounds =
    [
        (null, "Automatico", "Principale 8' e Ottava 4', ma solo se all'organo non hai acceso niente"),
        (HymnSound.Dolce, "Dolce", "Un flauto o bordone 8'"),
        (HymnSound.Flauti, "Flauti 8' 4'", "Flauto 8' e flauto 4'"),
        (HymnSound.Principale, "Principale 8'", "Il principale 8' da solo"),
        (HymnSound.PrincipaleOttava, "Principale 8' 4'", "Principale 8' e Ottava 4'"),
        (HymnSound.Ripieno, "Ripieno", "Principali 8' 4' 2' e ripieno/mixtur; pedale 16' 8' 4'"),
    ];

    /// <summary>The sound <paramref name="index"/> of <see cref="Sounds"/> is the canto's (none while stops are memorised for this organ).</summary>
    public bool SoundChosen(int index) => !RegistrationSaved && Sounds[index].Sound == Canto.Sound;

    public void SetSound(HymnSound? sound)
    {
        Canto.Sound = sound;
        // A sound chosen here replaces the stops memorised for this organ, or they would keep winning
        if (Session.OrganName.Length > 0) Canto.Registrations.Remove(Session.OrganName);
        Item.Registrations.Remove(Session.OrganKey);
        Changed();
    }

    // ------------------------------------------------------------------ stops of this organ

    public bool RegistrationSaved => Canto.RegistrationFor(Session.OrganName) != null;
    public string RegistrationLabel => RegistrationSaved ? L.T("✓  Registri memorizzati") : L.T("Memorizza registri");

    public string RegistrationTip
    {
        get
        {
            var organs = Canto.Registrations.Keys.Order(StringComparer.CurrentCultureIgnoreCase).ToList();
            return (RegistrationSaved ? L.F("Registri del canto per «{0}». Per cambiarli accendi altri registri all'organo e premi di nuovo. ", Session.OrganName) : "")
                   + L.T("Si salvano subito nel canto, solo per questo organo: quelli degli altri organi restano; su un organo senza registri Ripieno sceglie da solo.")
                   + (organs.Count > 0 ? "\n\n" + L.T("Organi con i registri salvati:") + "\n" + string.Join("\n", organs.Select(o => "• " + o)) : "");
        }
    }

    /// <summary>The stops drawn now become this canto's registration on this organ (5 Nov 2026, user: memorise them from here too).</summary>
    public async Task MemorizeRegistration()
    {
        if (Session.OrganName.Length == 0) return;
        var drawn = Session.CaptureRegistration();
        if (drawn.Count(e => !e.StartsWith("@", StringComparison.Ordinal)) == 0)
        {
            await _boxes.Ask(L.T("Nessun registro acceso"), L.T("Torna all'organo, accendi i registri che vuoi per questo canto (tastiera e pedaliera) e poi premi di nuovo «Memorizza registri»."), L.T("Va bene"));
            return;
        }
        Canto.Registrations[Session.OrganName] = drawn;
        Item.Registrations[Session.OrganKey] = drawn;   // the Liturgia stand shows the same
        // Written into the canto at once, for this organ only (14 Nov 2026, user: «quando si salvano i registri da canto siano
        // salvati nel canto ... per ogni organo»): the other organs' stops and the edits not saved yet stay as they are
        if (WriteRegistration(Session.OrganName, drawn))
        {
            Hint = L.F("Registri salvati nel canto per «{0}» alle {1:HH:mm}.", Session.OrganName, DateTime.Now);
            Raise(CantoChange.Canto | CantoChange.Hint);
        }
        else Changed();
    }

    /// <summary>
    /// Puts <paramref name="stops"/> for <paramref name="organ"/> into the canto as saved on disk, leaving everything else in it
    /// untouched; false when the canto has no file of its own yet (a loose MIDI/MusicXML: saved with «Salva»).
    /// </summary>
    private bool WriteRegistration(string organ, string[] stops)
    {
        if (!CantoPackage.IsPackage(Path) || !File.Exists(Path)) return false;
        try { return CantoPackage.SaveRegistration(Path, organ, stops); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            AudioLoadLog.AppendError("registri del canto non salvati", ex);
            return false;
        }
    }

    // ------------------------------------------------------------------ stanzas

    /// <summary>The stanzas with words in the file (chord lines left out), null when it has no words or cannot be read.</summary>
    public int? SungStanzas()
    {
        try
        {
            // Asked at every refresh of the page: the package is opened and its score read only when the file has changed
            var written = File.GetLastWriteTimeUtc(Path);
            if (_sungOf != Path || _sungWritten != written)
            {
                _sung = StanzaWords.Sung(Path).Count is > 0 and var n ? n : null;
                (_sungOf, _sungWritten) = (Path, written);
            }
            return _sung;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or System.Xml.XmlException or ArgumentException or InvalidOperationException) { return null; }
    }

    private string? _sungOf;
    private DateTime _sungWritten;
    private int? _sung;

    /// <summary>The stanzas sung by default, saved in the canto (14 Nov 2026): the same form as the Liturgia's.</summary>
    public async Task ChooseStanzas()
    {
        IReadOnlyList<string>? texts = null;
        try { texts = StanzaWords.Sung(Path); }
        catch (Exception ex) when (ex is IOException or InvalidDataException or System.Xml.XmlException or ArgumentException or InvalidOperationException) { }
        if (texts == null || texts.Count < 2)
        {
            await _boxes.Ask(L.T("Strofe"), L.T("Questo canto non ha più strofe con le parole: salvalo con le parole delle strofe («Parole») e poi sceglile qui."), L.T("Va bene"));
            return;
        }
        var skipped = await _boxes.AskStanzas(System.IO.Path.GetFileNameWithoutExtension(Path), texts, Canto.SkipStanzas);
        if (skipped == null) return;
        Canto.SkipStanzas = skipped;
        Item.SkipStanzas = new List<int>(skipped);
        Item.Verses = Item.ChosenStanzas(texts.Count);
        Changed();
    }

    /// <summary>
    /// The stanzas «Prova il canto» plays: as many as the words write under the notes (the ones not left out), like the
    /// Liturgia stand. 9 Nov 2026, user: two stanzas written one above the other, the trial went on to a third (the
    /// repertoire's default of 3 verses). Without words, the repertoire's verses; sung once, every stanza written out.
    /// </summary>
    public int TrialVerses()
    {
        if (!Item.HasVerses) return Canto.WrittenStanzas;
        if (Canto.WrittenStanzas == 1)
            try
            {
                int withWords = StanzaWords.Sung(Path).Count;
                if (withWords >= 1) return Item.ChosenStanzas(withWords);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or System.Xml.XmlException or ArgumentException or InvalidOperationException) { }
        return Item.EffectiveVerses;
    }

    // ------------------------------------------------------------------ listening

    /// <summary>The music from a bar to the end, on the stand and paused: the score shows that bar. False when it cannot be read.</summary>
    public bool Preview(int bar)
    {
        var from = new Canto
        {
            // Sung once before the stanzas, with no stanza after it: one pass, so the clock shows the real length
            Sections = [new CantoSection { Name = "Da qui", FromBar = bar, ToBar = Bars.Count }],
            Before = ["Da qui"],
            Round = [],
            // An organ piece is heard on its manuals and pedal also from a bar
            MusicOnly = Canto.MusicOnly, PedalTrack = Canto.PedalTrack, SecondManualTrack = Canto.SecondManualTrack, Transpose = Canto.Transpose,
            // The breath at phrase-end rests chosen in the editor is heard from a bar too (12 Nov 2026: 0.9 s set, 0.4 s heard)
            PhraseBreathSeconds = Canto.PhraseBreathSeconds,
        };
        if (!Load(from, 1)) return false;
        PreviewFrom = bar;
        return true;
    }

    /// <summary>«Ascolta dalla battuta»: from the first bar chosen to the end of the file, without stanzas.</summary>
    public bool Listen()
    {
        Session.StopHymnNow();
        if (!Preview(Math.Max(1, From))) return false;
        Session.PlayHymn();
        return true;
    }

    /// <summary>«Prova il canto»: the whole canto with its repeats, as the Mass will hear it.</summary>
    public bool Trial()
    {
        if (!Load(Canto, TrialVerses())) return false;
        PreviewFrom = 0;
        _trialStarted = DateTime.UtcNow;
        Session.IntoneHymn();
        return true;
    }

    /// <summary>The whole canto was tried and has stopped or ended: the score that can be moved comes back.</summary>
    public bool TrialOver => PreviewFrom == 0 && (DateTime.UtcNow - _trialStarted).TotalSeconds > 1 && Session.Hymn is not { Playing: true };

    private bool Load(Canto canto, int verses)
    {
        try
        {
            Session.LoadHymn(Path, verses, Item.Reduce, Item.RegistrationFor(Session.OrganKey), Speed, canto, origin: HymnOrigin.Canti);
            if (OrganPieceNotice.Text(Session, System.IO.Path.GetFileNameWithoutExtension(Path), Path) is { } notice)
                _ = _boxes.Ask(notice.Title, notice.Text, L.T("Va bene"));
            return true;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            AudioLoadLog.AppendError("canto non letto", ex);
            _ = _boxes.Ask(L.T("Non riesco a leggere il brano"), ex.Message, L.T("Va bene"));
            return false;
        }
    }

    /// <summary>The tick of the editor's song playing now while a bar is listened to, -1 otherwise.</summary>
    public long PlayingTick() => PlayingNow() is { } now ? TickAt(now.Player, now.Player.Position) : -1;

    /// <summary>The player of the bars listened to, while they play; null otherwise (its position glides on the score, see PlayGlide).</summary>
    public (MidiSongPlayer Player, double Speed)? PlayingNow()
    {
        var hymn = Session.Hymn;
        if (hymn == null || !hymn.Playing || PreviewFrom <= 0 || hymn.Inner.Song.Events.Count == 0) return null;
        return (hymn.Inner, hymn.Inner.Speed);
    }

    /// <summary>The tick of the editor's song at <paramref name="at"/> seconds of <paramref name="played"/>.</summary>
    public long TickAt(MidiSongPlayer played, double at)
    {
        var events = played.Song.Events;
        if (events.Count == 0) return -1;
        if (events[0].Seconds > at) return Bars.TickAt(PreviewFrom);
        int lo = 0, hi = events.Count - 1;
        while (hi - lo > 1)
        {
            int mid = (lo + hi) >>> 1;
            if (events[mid].Seconds <= at) lo = mid; else hi = mid;
        }
        // Between two events the ticks move evenly with time
        var a = events[lo];
        var b = events[hi];
        double tick = b.Seconds > a.Seconds && at > a.Seconds ? a.Tick + (b.Tick - a.Tick) * Math.Min(1, (at - a.Seconds) / (b.Seconds - a.Seconds)) : a.Tick;
        return Bars.TickAt(PreviewFrom) + (long)tick;
    }

    /// <summary>The bar playing while listening from a bar, 0 when nothing of the editor plays.</summary>
    public int PlayingBar()
    {
        long tick = PlayingTick();
        return tick < 0 ? 0 : Bars.At(tick).Bar;
    }

    // ------------------------------------------------------------------ save, name, close

    /// <summary>Saves the canto (a loose file becomes a .cantoRipieno); false when it was not saved.</summary>
    public async Task<bool> Save()
    {
        if (!Canto.Sections.Any(s => s.Kind == CantoSectionKind.Strofa))
        {
            // 7 Nov 2026, user: not everything is a hymn (Bach at the Uscita): no stanzas, it goes from start to end
            if (await _boxes.Ask(L.T("Manca la strofa"),
                    L.T("Se è un canto, segna almeno una strofa: è la parte che il coro canta a ogni giro.\n\nSe è un brano d'organo (per esempio Bach all'uscita), scegli «Brano intero»: si suona una volta, dalla prima all'ultima battuta."),
                    L.T("Brano intero"), L.T("Segno la strofa")) != 0) return false;
            WholePiece();
        }
        if (_unread != null)
        {
            if (await _boxes.Ask(L.T("Il canto di prima non si legge"),
                    L.F("{0}\n\nSe salvi, quello che vedi adesso (una bozza fatta da Ripieno, con le tue modifiche) prende il posto delle parti, dell'ordine, dei registri e delle strofe salvati prima.", _unread),
                    L.T("Annulla"), L.T("Sostituisci")) != 1) return false;
            _unread = null;
        }
        try
        {
            if (CantoPackage.IsPackage(Path))
            {
                // The stops other organs' PCs have written since this one opened it stay (30 Dec 2026: the last «Salva» took them away)
                if (CantoPackage.ReadCanto(Path) is { } stored)
                    foreach (var (organ, stops) in stored.Registrations)
                        if (!string.Equals(organ, Session.OrganName, StringComparison.OrdinalIgnoreCase)) Canto.Registrations[organ] = stops;
                Canto.Save(Path);
            }
            else
            {
                // A loose MIDI/MusicXML becomes one file with its music and this canto (the PDF stays beside it); the loose
                // files stay as they are, the repertoire row moves to the package. From «Canti» the package goes into the
                // moment's folder of the archive when the music came from elsewhere (6 Nov 2026: confirmed = in the archive).
                bool elsewhere = SaveFolder != null && !CantoLibrary.IsInside(Path, SaveFolder);
                // (always worked out, also for the canto that goes beside its music: a canto already saved under that name
                // was replaced without a word, 7 Dec 2026)
                string target = System.IO.Path.Combine(elsewhere ? SaveFolder! : System.IO.Path.GetDirectoryName(Path)!, (NewName ?? System.IO.Path.GetFileNameWithoutExtension(Path)) + CantoPackage.Extension);
                if (File.Exists(target)
                    && await _boxes.Ask(L.T("C'è già un canto con questo nome"), L.F("«{0}» è già in {1}. Lo sostituisco?", System.IO.Path.GetFileName(target), System.IO.Path.GetDirectoryName(target)), L.T("Sostituisci"), L.T("Annulla")) != 0)
                    return false;
                string music = Path;
                Path = CantoPackage.FromLooseFile(Path, Canto, target);
                CopySidecars(music, Path);
                Item.Path = Path;
                FollowName(music, Path);
            }
            Dirty = false;
            // Seen at once (5 Nov 2026, user: after «Salva» nothing told it had saved)
            Hint = L.F("Salvato alle {0:HH:mm} come canto confermato ({1}): in Liturgia lo trovi in «Scegli canto…».", DateTime.Now, System.IO.Path.GetFileName(Path));
            Raise(CantoChange.Hint | CantoChange.Title);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            AudioLoadLog.AppendError("canto non salvato", ex);
            await _boxes.Ask(L.T("Non riesco a salvare il canto"), ex.Message + L.T("\n\nIl canto si salva nella cartella del file musicale: deve essere scrivibile."), L.T("Va bene"));
            return false;
        }
    }

    /// <summary>
    /// A loose file of the archive saved as a canto under another name takes that name too, with the files that go with it
    /// (19 Dec 2026: «scan_0012.mxl» saved as «Pange lingua» stayed in «Da sistemare», and opened again made a second canto).
    /// </summary>
    private static void FollowName(string music, string package)
    {
        string name = System.IO.Path.GetFileNameWithoutExtension(package), was = System.IO.Path.GetFileNameWithoutExtension(music);
        string? folder = System.IO.Path.GetDirectoryName(package);
        if (folder == null || string.Equals(name, was, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(music)), System.IO.Path.GetFullPath(folder), StringComparison.OrdinalIgnoreCase)) return;
        try
        {
            foreach (string file in CantoLibrary.FilesOf(music))
            {
                string to = System.IO.Path.Combine(folder, name + System.IO.Path.GetFileName(file)[was.Length..]);
                if (!File.Exists(to)) File.Move(file, to);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { AudioLoadLog.AppendError("file del canto non rinominato", ex); }
    }

    /// <summary>The label of «Salva»: «Salvato ✓» right after a save, until something changes.</summary>
    public string SaveLabel => Dirty ? L.T("Salva") : L.T("Salvato ✓");

    /// <summary>The scanned pages, the doubts and the title go inside the package (3 Dec 2026: everything inside the canto).</summary>
    private static void CopySidecars(string music, string package)
    {
        try
        {
            OmrSidecar.CopyInto(music, package);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            AudioLoadLog.AppendError("pagina della scansione non copiata", ex);
        }
    }

    /// <summary>
    /// «Nome…» (8 Nov 2026, the user: «devo poter rinominare il canto o leggere il testo iniziale»): the title read on the scanned
    /// page is offered, else the present name. A confirmed canto is renamed at once with the files that go with it; a loose file
    /// takes the name when it is saved. An existing canto is never replaced without asking.
    /// </summary>
    public async Task Rename()
    {
        string current = Name;
        string? read = OmrSidecar.LoadTitle(Path);
        string initial = !string.IsNullOrWhiteSpace(read) && !string.Equals(read.Trim(), current, StringComparison.OrdinalIgnoreCase) && LooksLikeFileName(current)
            ? read.Trim() : current;
        string? typed = await _boxes.AskText(L.T("Nome del canto"), L.T("Come si chiama questo canto? È il nome che vedi in «Canti» e in Liturgia."), initial);
        if (typed == null) return;
        string name = string.Join(" ", typed.Split(Ripieno.Core.Io.FileNames.Invalid, StringSplitOptions.RemoveEmptyEntries)).Trim().TrimEnd('.');
        if (name.Length == 0 || name == current) return;

        if (!CantoPackage.IsPackage(Path))
        {
            NewName = name;
            Dirty = true;
            Hint = L.F("Il canto si chiamerà «{0}» quando premi «Salva».", name);
            Raise(CantoChange.Title | CantoChange.Hint);
            return;
        }

        string target = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(Path)!, name + CantoPackage.Extension);
        if (File.Exists(target) && !string.Equals(target, Path, StringComparison.OrdinalIgnoreCase))
        {
            await _boxes.Ask(L.T("C'è già un canto con questo nome"), L.F("«{0}» c'è già in questa cartella: scegli un altro nome.", System.IO.Path.GetFileName(target)), L.T("Va bene"));
            return;
        }
        try
        {
            Session.StopHymnNow();
            string old = Path;
            File.Move(old, target);
            // From here the canto IS at the new place: whatever fails below, the editor writes there
            Path = target;
            Item.Path = target;
            foreach (var (from, to) in OmrSidecar.Sidecars(old, target).ToList())
            {
                // The canto is already renamed: a page that cannot follow is only logged, never undoes it
                try { if (File.Exists(from) && !File.Exists(to)) File.Move(from, to); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { AudioLoadLog.AppendError("file del canto non rinominato", ex); }
            }
            if (ScanPath != null)
            {
                ScanPages = OmrSidecar.FindScans(target);
                ScanPath = ScanPages.FirstOrDefault();
            }
            // The star of a favourite canto goes with its new name (FavouriteCanti, the owner)
            // and the Liturgia's repertoires, which know it by its old file name, find it again (CantoLibrary, the owner)
            bool starred = FavouriteCanti.FollowRename(Session.Settings, old, target);
            if (CantoLibrary.NoteRename(Session.Settings, old, target) || starred) Session.Settings.Save();
            Hint = L.F("Rinominato «{0}».", name);
            Raise(CantoChange.Title | CantoChange.Hint);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AudioLoadLog.AppendError("canto non rinominato", ex);
            await _boxes.Ask(L.T("Non riesco a rinominare il canto"), ex.Message, L.T("Va bene"));
        }
    }

    /// <summary>A name that is a file's, not a hymn's: no spaces with letters on both sides, or digits in it («zx-80», «scan_0012»).</summary>
    private static bool LooksLikeFileName(string name) => name.Any(char.IsDigit) || !name.Contains(' ');

    /// <summary>«Chiudi»: asks about what was not saved; true when the editor may close (the music on the stand has stopped).</summary>
    public async Task<bool> Close()
    {
        if (Dirty)
        {
            int answer = await _boxes.Ask(L.T("Salvare il canto?"), L.T("Hai cambiato le sezioni, l'ordine, la velocità o i registri di questo canto."), L.T("Salva"), L.T("Non salvare"), L.T("Annulla"));
            if (answer == 2 || answer < 0) return false;
            if (answer == 0 && !await Save()) return false;
        }
        Session.StopHymn();
        return true;
    }
}
