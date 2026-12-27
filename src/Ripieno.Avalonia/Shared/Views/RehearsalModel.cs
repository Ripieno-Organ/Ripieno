using System.Globalization;
using System.IO;
using Ripieno.Player.Engine.Liturgy;
using Ripieno.Player.Engine.Midi;
using Ripieno.Player.Engine.Score;
using Ripieno.Player.Services;

namespace Ripieno.Player.Views;

/// <summary>
/// What «Prove» (the choir rehearsal, 17 Nov 2026) knows and decides, without drawing (19 Nov 2026, port to Avalonia):
/// the canto on the page, its parts, which parts sound and where, the organ, speed, bars, «Ripeti». ONE source for the
/// WPF <c>RehearsalPage</c> and the Avalonia one; the pages only lay it out and show the score.
/// </summary>
internal sealed class RehearsalModel
{
    public static readonly ChoirVoice[] Voices = Enum.GetValues<ChoirVoice>();

    private readonly OrganSession _session;

    // The canto on the page
    private Canto? _canto;
    private MidiSong? _song;
    private IReadOnlyList<ChoirLine> _lines = [];
    private Dictionary<ChoirVoice, string> _parts = new();
    private bool _started;          // «Suona» was touched and the piece was not stopped: «Ripeti» starts it again at its end
    private MidiSong? _played;      // what sounds now (the bars, the parts, the organ): the starting chord is taken from it
    private bool _partsFromCanto;   // the parts are the ones chosen in «Canti», not the guess
    private bool _barsPending;      // the bars were moved and the stand does not have them yet (ApplyBars)
    private (int From, int To) _beats = WholeBars;   // where in the first and the last bar the part chosen in «Parte…» begins and ends
    private bool _whole;            // «Il canto intero»: laid out as in the Liturgia, not an excerpt by bars

    /// <summary>From the first beat of the first bar to the end of the last: what the bars moved by hand give.</summary>
    private static readonly (int From, int To) WholeBars = (1, 0);

    // Kept for the whole run of the program: the same choir rehearses several cantos in an evening
    private static readonly HashSet<ChoirVoice> s_on = [ChoirVoice.Soprano];
    private static bool s_organ = true, s_loop, s_attack = true;
    private static readonly Dictionary<ChoirVoice, int> s_keyboards = new();

    public RehearsalModel(OrganSession session) => _session = session;

    public OrganSession Session => _session;

    /// <summary>The canto file on the page, null before one is chosen.</summary>
    public string? Path { get; private set; }

    public bool HasCanto => _song != null;
    public int BarCount { get; private set; } = 1;
    public int From { get; private set; } = 1;
    public int To { get; private set; } = 1;

    /// <summary>Factor over the canto's own speed.</summary>
    public double Speed { get; private set; } = 1;

    public bool Organ => s_organ;
    public bool Loop { get => s_loop; set => s_loop = value; }

    /// <summary>«Attacco»: before the music the organ gives the first notes, then a beat of silence; the choir comes in with the music.</summary>
    public bool Attack { get => s_attack; set => s_attack = value; }

    /// <summary>The rehearsal is sounding (its starting chord too).</summary>
    public bool Playing => _session.Hymn is { Playing: true } && _session.HymnOrigin == HymnOrigin.Rehearsal;

    /// <summary>Paused half way: «Riprendi» goes on from there, «Ferma» goes back to the first bar.</summary>
    public bool Paused => _session.RehearsalPaused;
    public bool IsOn(ChoirVoice voice) => s_on.Contains(voice);

    // ------------------------------------------------------------------ texts

    public static string Title(string? path) => path == null ? L.T("Prove") : L.F("Prove · {0}", CantoLibrary.TitleOf(path));
    public string Hint => !HasCanto ? ""
        : _partsFromCanto ? L.T("Le parti sono quelle scelte in «Canti» (Coro…).")
        : L.T("Le parti le ha riconosciute Ripieno: se una è sbagliata, sistemala in «Canti» con «Coro…».");
    public static string EmptyText => L.T("Scegli il canto da provare: poi accendi le voci che devono suonare (soprano, contralto, tenore, basso), con l'organo o senza, e dove suona ciascuna.");
    public static string ChooseText => L.T("Scegli canto…");
    public static string ChooseTip => L.T("Uno dei canti confermati in «Canti»");
    public static string OrganText => L.T("Organo");
    public static string OrganDetail => L.T("accompagnamento");
    public static string OrganTip => L.T("L'accompagnamento come in Liturgia (l'accordo tenuto sulle pause di fine frase, con il respiro), sulla tastiera di sempre");
    public static string LoopText => L.T("Ripeti");
    public static string LoopTip => L.T("Arrivato all'ultima battuta ricomincia da capo, finché non tocchi «Ferma»");
    public static string AttackText => L.T("Attacco");
    public static string AttackTip => L.T("Prima della musica l'organo dà le note d'attacco, poi un tempo di silenzio: il coro entra con la musica");
    public static string WordsText => L.T("Parole…");
    public static string WordsTip => L.T("Le parole di tutte le strofe del canto");
    public static string SectionText => L.T("Parte…");
    public static string SectionTip => L.T("Le battute di una parte del canto (ritornello, strofa…), come segnate in «Canti», oppure il canto intero come in Liturgia");
    public static string SectionTitle => L.T("Quale parte del canto?");
    public static string SectionMessage => L.T("Le battute da provare diventano quelle della parte scelta. «Il canto intero» suona ritornello e strofe in fila, con i respiri, come in Liturgia.");
    public static string PlayText => L.T("▶  Suona");
    public static string PauseText => L.T("❚❚  Pausa");
    public static string ResumeText => L.T("▶  Riprendi");

    /// <summary>What the first button does now: «Suona», «Pausa» while it sounds, «Riprendi» after a pause.</summary>
    public string PlayLabel => Playing ? PauseText : Paused ? ResumeText : PlayText;
    public static string StopText => L.T("■  Ferma");
    public static string SpeedLabel => L.T("Velocità");
    public static string FromLabel => L.T("Dalla battuta");
    public static string ToLabel => L.T("Alla battuta");
    public static string KeyboardTip => L.T("La tastiera su cui suona questa voce: la stessa dell'organo, o un'altra perché si senta di più");
    public static string NoArchiveTitle => L.T("Manca l'archivio dei canti");
    public static string NoArchiveMessage => L.T("I canti confermati stanno nella cartella dei canti (Impostazioni › Cartelle › Canti). Preparali in «Canti»: poi li trovi qui.");
    public static string NothingOn => L.T("Accendi almeno una voce o l'organo.");
    public static string ReadError(Exception ex) => L.F("Non riesco a leggere il canto: {0}", ex.Message);
    public static string VoiceName(ChoirVoice voice) => L.T(voice.ToString());
    public static string KeyboardTitle(ChoirVoice voice) => L.F("Tastiera del {0}", VoiceName(voice).ToLowerInvariant());
    public static string KeyboardMessage => L.T("Sulla stessa tastiera dell'organo la voce si confonde con l'accompagnamento; su un'altra tastiera, con i suoi registri, si sente da sola.");
    public string SpeedText => string.Create(CultureInfo.InvariantCulture, $"{Math.Round(Speed * 100):0}%");
    public string SpeedTip => L.F("{0:0}% della velocità del canto", Speed * 100);
    public string FromText => _whole ? "–" : From.ToString(CultureInfo.CurrentCulture);
    public string ToText => _whole ? "–" : To.ToString(CultureInfo.CurrentCulture);

    /// <summary>«Il canto intero» is on the stand: ritornello and stanzas one after the other as in the Liturgia; moving a bar or choosing a part goes back to the bars.</summary>
    public bool Whole => _whole;

    private static readonly string[] Names = ["Do", "Do#", "Re", "Mib", "Mi", "Fa", "Fa#", "Sol", "Sol#", "La", "Sib", "Si"];

    /// <summary>A pitch as an Italian choir names it: the middle C is «Do3» (19 Dec 2026, user: «all'italiana»); elsewhere C4 («@middleC» of the language's file).</summary>
    internal static string PitchName(int midi) => L.T(Names[midi % 12]) + (midi / 12 - 5 + L.Current.MiddleC).ToString(CultureInfo.InvariantCulture);

    internal static string LineText(ChoirLine line) =>
        L.F("{0} · {1}–{2} · {3} note", line.Name, PitchName(line.Lowest), PitchName(line.Highest), line.Notes.Count);

    /// <summary>What a part's card says: whether the score has it, its range, its tip, and whether its keyboard can be changed.</summary>
    public readonly record struct PartLook(bool Has, string Detail, string? Tip, bool KeyboardCanChange, string Keyboard);

    public PartLook Part(ChoirVoice voice)
    {
        var line = _parts.TryGetValue(voice, out var key) ? _lines.FirstOrDefault(l => l.Key == key) : null;
        return line == null
            ? new PartLook(false, L.T("non c'è nella partitura"), null, false, KeyboardName(voice))
            // As it sounds: with the canto's own transposition (the choir sings what the organ plays)
            : new PartLook(true, L.F("{0}–{1}", PitchName(line.Lowest + Transpose), PitchName(line.Highest + Transpose)), L.F("{0}: {1}", VoiceName(voice), LineText(line)),
                _session.RehearsalKeyboards.Count > 1, KeyboardName(voice));
    }

    // ------------------------------------------------------------------ the canto

    /// <summary>The confirmed cantos to choose among; null when there is no archive of cantos.</summary>
    public IReadOnlyList<CantoEntry>? Cantos() => CantoLibrary.Whole(_session.Settings);

    /// <summary>A canto read from its file, not yet on the page: what <see cref="Read"/> gives to <see cref="Open(string, CantoRead)"/>; Error = the text to tell.</summary>
    public sealed record CantoRead(MidiSong? Song, Canto? Canto, IReadOnlyList<ChoirLine> Lines, Dictionary<ChoirVoice, string> Parts, int Bars, string? Error);

    /// <summary>
    /// Reads a confirmed canto (music, canto, lines, parts) without touching the page or the stand, so it can run off the
    /// screen's thread inside the busy box (21 Dec 2026, user: a wait never with a still screen).
    /// </summary>
    public static CantoRead Read(string path)
    {
        try
        {
            var (music, ext) = CantoPackage.IsPackage(path) ? CantoPackage.Music(path) : (File.ReadAllBytes(path), System.IO.Path.GetExtension(path).ToLowerInvariant());
            bool xml = ext is ".mxl" or ".musicxml" or ".xml";
            var song = xml ? MusicXmlSong.Read(music) : MidiSong.Read(music);
            var canto = CantoPackage.IsPackage(path) ? CantoPackage.LoadCanto(path) : Canto.Beside(path);
            var lines = ChoirParts.Lines(song, xml ? music : null);
            return new CantoRead(song, canto, lines, ChoirParts.Of(canto, lines), Math.Max(1, new BarMap(song).Count), null);
        }
        // The same faults OrganSession.PlanHymn expects of a file that cannot be read
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or System.Xml.XmlException or FormatException
                                       or ArgumentException or InvalidOperationException or System.Text.Json.JsonException)
        {
            AudioLoadLog.AppendError("canto per le prove non letto", ex);
            return new CantoRead(null, null, [], new(), 0, ReadError(ex));
        }
    }

    /// <summary>Puts a confirmed canto on the page (its lines, its parts, all its bars) and on the stand; the error text when it cannot be read.</summary>
    public string? Open(string path) => Open(path, Read(path));

    /// <summary>The same with the canto already read by <see cref="Read"/>.</summary>
    public string? Open(string path, CantoRead read)
    {
        Stop();
        // A canto that cannot be read leaves the old one whole
        if (read.Error != null || read.Song == null) return read.Error;
        if (path != Path) Speed = 1;   // the speed was chosen for the other canto
        (_canto, _lines, _parts, _song, Path, BarCount) = (read.Canto, read.Lines, read.Parts, read.Song, path, read.Bars);
        _partsFromCanto = ChoirParts.SetInCanto(read.Canto, read.Lines);
        (From, To, _beats, _barsPending, _whole) = (1, BarCount, WholeBars, false, false);
        LoadOnStand();
        return null;
    }

    // ------------------------------------------------------------------ choices

    /// <summary>
    /// The keyboard a part sounds on: the organist's choice, else another manual than the accompaniment's when the organ
    /// has one (19 Dec 2026: on the organ's own keyboard a part switched on changed nothing to the ear), else that one.
    /// </summary>
    private int KeyboardOf(ChoirVoice voice)
    {
        var keyboards = _session.RehearsalKeyboards;
        if (s_keyboards.TryGetValue(voice, out int m) && keyboards.Any(k => k.Index == m)) return m;
        int main = _session.RehearsalMainKeyboard(_canto);
        foreach (var k in keyboards) if (k.Index != main) return k.Index;
        return main;
    }

    /// <summary>Semitones the canto is played higher or lower than written.</summary>
    private int Transpose => Math.Clamp(_canto?.Transpose ?? 0, -Canto.MaxTranspose, Canto.MaxTranspose);

    private string KeyboardName(ChoirVoice voice)
    {
        int m = KeyboardOf(voice);
        var found = _session.RehearsalKeyboards.FirstOrDefault(k => k.Index == m);
        return found.Name is { Length: > 0 } name ? name : L.T("tastiera dell'organo");
    }

    /// <summary>The answers of «Tastiera del …»: the manuals, then «Annulla».</summary>
    public string[] KeyboardAnswers() => _session.RehearsalKeyboards.Select(k => k.Name).Append(L.T("Annulla")).ToArray();

    /// <summary>The answer to «Tastiera del …» (an index of <see cref="KeyboardAnswers"/>): false when nothing changed.</summary>
    public bool ChooseKeyboard(ChoirVoice voice, int answer)
    {
        var keyboards = _session.RehearsalKeyboards;
        if (answer < 0 || answer >= keyboards.Count) return false;
        s_keyboards[voice] = keyboards[answer].Index;
        Changed();
        return true;
    }

    public void SetOn(ChoirVoice voice, bool on)
    {
        if (on) s_on.Add(voice); else s_on.Remove(voice);
        Changed();
    }

    public void SetOrgan(bool on)
    {
        s_organ = on;
        Changed();
    }

    /// <summary>Speed by a step (0.05 = 5 %), between 50 % and 120 %; a piece playing follows at once.</summary>
    public void StepSpeed(double step)
    {
        Speed = Math.Clamp(Math.Round((Speed + step) * 20) / 20, 0.5, 1.2);
        if (_session.Hymn is { } hymn && _session.HymnOrigin == HymnOrigin.Rehearsal) hymn.Speed = (_canto?.Speed ?? 1) * Speed;
    }

    public void ResetSpeed() => StepSpeed(1 - Speed);

    /// <summary>
    /// The bars played; the one being moved pushes the other along (first never after last). With <paramref name="apply"/>
    /// false the stand waits for <see cref="ApplyBars"/>: a row of touches on − and + builds the music once, not at every
    /// touch (19 Dec 2026).
    /// </summary>
    public void Bars(int from, int to, bool apply = true)
    {
        from = Math.Clamp(from, 1, BarCount);
        to = Math.Clamp(to, 1, BarCount);
        if (to < from) { if (from != From) to = from; else from = to; }
        if ((from, to, _beats) == (From, To, WholeBars)) return;
        (From, To, _beats, _barsPending, _whole) = (from, to, WholeBars, true, false);
        if (apply) ApplyBars();
    }

    /// <summary>The bars moved since the last time go on the stand; playing, the music starts again from the first of them.</summary>
    public void ApplyBars()
    {
        if (!_barsPending) return;
        _barsPending = false;
        Changed(keepPlace: false);
    }

    /// <summary>
    /// The words of every stanza, for «Parole…» (19 Dec 2026, user: «un bottone per vederle»): the score under the notes
    /// shows only what is written there. Read by <see cref="Engine.Score.StanzaWords.Sung"/>, the owner the Liturgia and
    /// the Canti read too; empty when the canto has no words.
    /// </summary>
    public string Words()
    {
        if (Path == null) return "";
        try
        {
            var stanzas = Engine.Score.StanzaWords.Sung(Path).Select(s => s.Trim()).Where(s => s.Length > 0).ToList();
            return string.Join("\n\n", stanzas.Select((s, i) => char.IsDigit(s[0]) || stanzas.Count == 1 ? s : $"{i + 1}. {s}"));
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or System.Xml.XmlException or FormatException)
        {
            AudioLoadLog.AppendError("parole del canto non lette", ex);
            return "";
        }
    }

    /// <summary>The parts of the canto a touch on «Parte…» offers: its sections as marked in «Canti», by their bars.</summary>
    private IReadOnlyList<CantoSection> Sections => _canto?.Sections.Where(s => s.FromBar <= BarCount && s.ToBar >= s.FromBar).ToList() ?? [];

    public bool HasSections => Sections.Count > 0;

    /// <summary>The answers of «Parte…»: every bar, the canto's sections, the whole canto as in the Liturgia, «Annulla».</summary>
    public string[] SectionAnswers() =>
        Sections.Select(s => L.F("{0} (battute {1}–{2})", L.Numbered(s.Name), s.FromBar, Math.Min(s.ToBar, BarCount))).Prepend(L.T("Tutte le battute"))
            .Append(L.T("Il canto intero, come in Liturgia")).Append(L.T("Annulla")).ToArray();

    /// <summary>The answer to «Parte…» (an index of <see cref="SectionAnswers"/>): false when nothing changed.</summary>
    public bool ChooseSection(int answer)
    {
        var sections = Sections;
        if (answer < 0 || answer > sections.Count + 1) return false;
        if (answer == sections.Count + 1)
        {
            // «Il canto intero»: the bars stay as they were for when the organist goes back to them
            if (_whole) return true;
            (_whole, _barsPending) = (true, true);
            ApplyBars();
            return true;
        }
        // A part begins and ends where «Canti» marks it, also on a beat within a bar: the refrain of «Adeste fideles» on the
        // last beat of the stanza's bar, not on the stanza's last syllables (24 Dec 2026, user)
        var part = answer == 0 ? new CantoSection { FromBar = 1, ToBar = BarCount } : sections[answer - 1];
        var (from, to) = (Math.Clamp(part.FromBar, 1, BarCount), Math.Clamp(part.ToBar, 1, BarCount));
        var beats = (part.FromBeat, to < part.ToBar ? 0 : part.ToBeat);
        if ((from, to, beats) == (From, To, _beats) && !_whole) return true;
        (From, To, _beats, _barsPending, _whole) = (from, to, beats, true, false);
        ApplyBars();
        return true;
    }

    /// <summary>
    /// A part, the organ, a keyboard or the bars changed: the stand gets the new music. Playing, it goes on from where it
    /// was when the bars are the same (<paramref name="keepPlace"/>: a part switched off must not send the choir back to
    /// the first bar), else it starts again.
    /// </summary>
    private void Changed(bool keepPlace = true)
    {
        bool playing = Playing;
        double at = keepPlace && _session.Hymn is { Phase: HymnPhase.Verse } h ? h.Inner.Position : 0;
        LoadOnStand();
        if (playing) _session.PlayRehearsal(at > 0 ? null : StartLead(), at);
    }

    /// <summary>What comes before the music at a start from the first bar: the starting chord with «Attacco», else nothing.</summary>
    private MidiSong? StartLead() => s_attack && _played is { } played ? ChoirParts.Lead(played, chord: true) : null;

    // ------------------------------------------------------------------ playing

    /// <summary>Raised when new music was put on the stand: the page shows the score again.</summary>
    public event Action? Loaded;

    private void LoadOnStand()
    {
        if (_song == null || Path == null) return;
        var on = Voices.Where(v => s_on.Contains(v) && _parts.ContainsKey(v)).ToList();
        // The organ accompanies as in the Liturgia (19 Dec 2026): the same music (CantoRender.ForOrgan), the chord held
        // over a phrase-end rest but for the breath. The parts stay as written: the choir breathes there
        var (organ, reduced) = CantoRender.ForOrgan(_song, _canto);
        MidiSong played, shown;
        if (_whole && _canto != null)
        {
            // Every written stanza once, in the canto's order: what OrganSession.BuildHymn lays out for the read-along score
            int stanzas = CantoRender.StanzaTexts(organ, _canto).Count;
            var order = _canto.MusicOnly ? [1] : RepertoireItem.StanzaOrder(stanzas, Math.Max(1, stanzas), []);
            played = ChoirParts.Sounding(CantoRender.Render(ChoirParts.WithVoices(organ, _lines, _parts, on), _canto, order).Song, s_organ);
            shown = CantoRender.Render(organ, _canto, order).Song;
        }
        else
        {
            played = ChoirParts.Rehearsal(CantoRender.Written(organ, _canto), _lines, _parts, on, s_organ, From, To, _beats.From, _beats.To);
            // The score as written; of a reduced arrangement, the reduction (the lines of the band are not for the stand)
            shown = ChoirParts.Cut(reduced ? organ : _song, From, To, _beats.From, _beats.To);
        }
        played = played.Transposed(Transpose);
        _played = played;
        _barsPending = false;
        var keyboards = new Dictionary<int, int>();
        foreach (var voice in on)
        {
            int track = played.TrackNames.ToList().IndexOf(ChoirParts.TrackName(voice));
            if (track >= 0) keyboards[track] = KeyboardOf(voice);
        }
        _session.LoadRehearsal(played, shown, CantoLibrary.TitleOf(Path), _canto, keyboards, (_canto?.Speed ?? 1) * Speed, s_organ, wholeCanto: _whole && _canto != null);
        Loaded?.Invoke();
    }

    /// <summary>What «Suona» did.</summary>
    public enum PlayResult { Played, NoCanto, NothingOn }

    public PlayResult Play()
    {
        if (_song == null) return PlayResult.NoCanto;
        if (!Voices.Any(v => s_on.Contains(v) && _parts.ContainsKey(v)) && !s_organ) return PlayResult.NothingOn;
        _started = true;
        if (_barsPending || _session.HymnOrigin != HymnOrigin.Rehearsal || _session.Hymn == null) LoadOnStand();
        else if (Paused) { _session.PlayRehearsal(); return PlayResult.Played; }   // «Riprendi»: from where it was
        else _session.StopHymnNow();
        _session.PlayRehearsal(StartLead());
        return PlayResult.Played;
    }

    /// <summary>«Pausa»: keys up, the place is kept; «Riprendi» (<see cref="Play"/>) goes on from there.</summary>
    public void Pause()
    {
        if (Playing) _session.PauseHymn();
    }

    public void Stop()
    {
        _started = false;
        if (_session.HymnOrigin == HymnOrigin.Rehearsal) _session.StopHymnNow();
    }

    /// <summary>
    /// «Chiudi il canto»: the music stops, the canto leaves the page and the stand (the parked bar piece comes back), and
    /// the other pages can be opened again (6 Dec 2026: before, merely leaving the page did this - going to the organ to
    /// draw a stop stopped the rehearsal and forgot the canto).
    /// </summary>
    public void Close()
    {
        _started = false;
        _session.StopRehearsal();
        (_canto, _song, _played, Path, _lines, _parts) = (null, null, null, null, [], new());
        (BarCount, From, To, _barsPending, _partsFromCanto, _whole, _beats) = (1, 1, 1, false, false, false, WholeBars);
    }

    /// <summary>
    /// «Ripeti»: at the end of the bars the same music starts again, after the starting chord («Attacco») or a beat of
    /// silence - the choir breathes between two rounds. Called on the page's thread when the hymn changed.
    /// </summary>
    public void HymnChanged()
    {
        if (!_started || !s_loop || _session.HymnOrigin != HymnOrigin.Rehearsal || _session.Hymn is not { Finished: true }) return;
        _session.StopHymnNow();
        _session.PlayRehearsal(_played is { } played ? ChoirParts.Lead(played, s_attack) : null);
    }
}
