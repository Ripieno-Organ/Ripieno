using Ripieno.Core.Models.Go;
using Ripieno.Core.Synthesis;
using Ripieno.Player.Engine.Model;
using Ripieno.Player.Services;

namespace Ripieno.Player.Views;

/// <summary>
/// Impostazioni organo -> Intonazione without drawing anything (8 Nov 2026, Hauptwerk's voicing; shared by the WPF
/// VoicingPanel and the Avalonia page since 18 Nov 2026): the stops that can be voiced, the notes of the one picked, the
/// loudness and tuning of the whole stop and of each note, and «Ascolta», the note sounding while the values move.
/// Every change is heard at once and saved for the organ by the session.
/// </summary>
internal sealed class VoicingModel
{
    private static readonly string[] NoteNames = ["Do", "Do#", "Re", "Re#", "Mi", "Fa", "Fa#", "Sol", "Sol#", "La", "La#", "Si"];

    /// <summary>A stop that can be voiced, with its keyboard.</summary>
    public sealed record StopItem(GoManual Manual, GoStop Stop)
    {
        public string Title => $"{Manual.Name} · {Stop.Name}";
    }

    /// <summary>A note of the stop picked: its key (1 = the first pipe), MIDI number and name; no pipe = not voiceable.</summary>
    public sealed record NoteItem(int Key, int Midi, string Name, bool HasPipe);

    private readonly OrganSession _session;
    private readonly OrganRanks _ranks;
    private List<(int Rank, int Pipe)> _sounding = [];

    public VoicingModel(OrganSession session)
    {
        _session = session;
        _ranks = session.VoicingRanks ?? throw new InvalidOperationException("Voicing needs a loaded organ");
        Stops = session.Loaded!.Odf.Manuals
            .SelectMany(manual => manual.Stops.Where(stop => stop.NoiseKind == GoNoiseKind.None && _ranks.LinksOf(stop).Any())
                .Select(stop => new StopItem(manual, stop)))
            .ToList();
    }

    public IReadOnlyList<StopItem> Stops { get; }

    /// <summary>The stop picked (-1: none) and its note picked (-1: none).</summary>
    public int Stop { get; private set; } = -1;
    public int Key { get; private set; } = -1;

    /// <summary>The note picked sounds («Ascolta»).</summary>
    public bool Listening { get; private set; }

    public static double MinDb => PipeVoicing.MinDb;
    public static double MaxDb => PipeVoicing.MaxDb;
    public static double MaxCents => PipeVoicing.MaxCents;

    public static string Db(double v) => $"{v:+0.0;-0.0;0} dB";
    public static string Cents(double v) => $"{v:+0;-0;0} cent";
    public static string NoteName(int midi) => $"{L.T(NoteNames[((midi % 12) + 12) % 12])}{midi / 12 - 2}";

    private IEnumerable<int> RanksOfStop => Stop < 0 ? [] : _ranks.LinksOf(Stops[Stop].Stop).Select(l => l.RankIndex).Distinct();

    private List<(int Rank, int Pipe)> PipesOfKey(int key) => Stop < 0 || key < 1 ? [] : PipeVoicing.PipesOfKey(_ranks, Stops[Stop].Stop, key).ToList();

    /// <summary>Picks a stop: nothing sounds, no note picked.</summary>
    public void PickStop(int index)
    {
        Listen(false);
        Stop = index;
        Key = -1;
    }

    /// <summary>Loudness and tuning of the whole stop (its first rank's, all ranks of a stop are set together).</summary>
    public PipeVoicing.Adjust StopAdjust =>
        RanksOfStop.Select(r => _session.Voicing.RankOf(r)).FirstOrDefault() ?? new PipeVoicing.Adjust();

    /// <summary>Loudness and tuning of the note picked, added to the stop's.</summary>
    public PipeVoicing.Adjust NoteAdjust =>
        PipesOfKey(Key).Select(p => _session.Voicing.PipeOf(p.Rank, p.Pipe)).FirstOrDefault() ?? new PipeVoicing.Adjust();

    /// <summary>The notes of the stop picked, from its first accessible pipe.</summary>
    public IReadOnlyList<NoteItem> Notes()
    {
        if (Stop < 0) return [];
        var (manual, stop) = (Stops[Stop].Manual, Stops[Stop].Stop);
        int firstLogicalMidi = manual.FirstAccessibleKeyMIDINoteNumber - manual.FirstAccessibleKeyLogicalKeyNumber + 1;
        var notes = new List<NoteItem>();
        for (int key = 1; key <= stop.NumberOfAccessiblePipes; key++)
        {
            int midi = firstLogicalMidi + stop.FirstAccessiblePipeLogicalKeyNumber + key - 2;
            notes.Add(new NoteItem(key, midi, NoteName(midi), PipeVoicing.PipesOfKey(_ranks, stop, key).Any()));
        }
        return notes;
    }

    /// <summary>The note has a voicing of its own (shown in bold).</summary>
    public bool IsVoiced(int key) => PipesOfKey(key).Any(p => !_session.Voicing.PipeOf(p.Rank, p.Pipe).IsNone);

    /// <summary>Picks a note; a note being listened to gives way to the new one.</summary>
    public void PickNote(int key)
    {
        bool listening = Listening;
        Listen(false);
        Key = key;
        if (listening) Listen(true);
    }

    /// <summary>The whole stop; a new tuning is heard from the note started again.</summary>
    public void SetStop(double gainDb, double cents, bool retune)
    {
        if (Stop < 0) return;
        foreach (int rank in RanksOfStop) _session.SetRankVoicing(rank, (float)gainDb, (float)cents);
        if (retune) Retrigger();
    }

    /// <summary>The note picked, added to the stop.</summary>
    public void SetNote(double gainDb, double cents, bool retune)
    {
        if (Key < 1) return;
        foreach (var (rank, pipe) in PipesOfKey(Key)) _session.SetPipeVoicing(rank, pipe, (float)gainDb, (float)cents);
        if (retune) Retrigger();
    }

    /// <summary>The stop back as the organ has it.</summary>
    public void ResetStop()
    {
        foreach (int rank in RanksOfStop) _session.ResetRankVoicing(rank);
        PickStop(Stop);
    }

    // ---- «Intonazione fine» (23 Nov 2026): only for the stops rebuilt from their harmonics ----

    /// <summary>The seven movements, in the order they are shown: name, what it does, and its value in a voicing.</summary>
    public static readonly (string Name, string Tip, Func<FineVoicing, double> Get, Action<FineVoicing, double> Set)[] FineMoves =
    [
        ("Timbro", "Più scuro a sinistra, più chiaro a destra", f => f.Timbre, (f, v) => f.Timbre = v),
        ("Corpo", "Meno o più fondamentale: il suono più sottile o più pieno", f => f.Body, (f, v) => f.Body = v),
        ("Vento vivo", "Quanto si muove il suono mentre il tasto è tenuto: fermo a sinistra, più vivo a destra", f => f.Wind, (f, v) => f.Wind = v),
        ("Pronuncia", "Quanto si sente il colpo della canna quando parla", f => f.Speech, (f, v) => f.Speech = v),
        ("Prontezza", "Quanto in fretta la canna arriva al suo suono", f => f.Promptness, (f, v) => f.Promptness = v),
        // «Coda» alone is already the coda of a canto in the translations
        ("Coda del suono", "Quanto dura il suono dopo che il tasto è lasciato", f => f.Tail, (f, v) => f.Tail = v),
        ("Larghezza", "Quanto è aperto il suono tra sinistra e destra", f => f.Width, (f, v) => f.Width = v),
    ];

    /// <summary>The sliders move the whole organ (under each stop's own) and not the stop picked.</summary>
    public bool WholeOrgan { get; set; }

    /// <summary>The organ has stops rebuilt from their harmonics; the stop picked is one.</summary>
    public bool HasLive => _session.HasLiveRanks;
    public bool StopIsLive => RanksOfStop.Any(_session.RankIsLive);

    /// <summary>The sliders can be moved: there is something they act on.</summary>
    public bool FineEnabled => WholeOrgan ? HasLive : StopIsLive;

    /// <summary>What the sliders show: the organ's fine voicing, or the picked stop's own.</summary>
    public FineVoicing Fine => WholeOrgan
        ? new FineVoicing().Plus(_session.Voicing.OrganFine)
        : RanksOfStop.Where(_session.RankIsLive).Select(r => _session.Voicing.RankFine(r)).FirstOrDefault() ?? new FineVoicing();

    /// <summary>Sets what the sliders show; once the new sound is ready, a note being listened to starts again on it.</summary>
    public async Task SetFine(FineVoicing fine)
    {
        if (!FineEnabled) return;
        if (WholeOrgan) await _session.SetOrganFine(fine);
        else await Task.WhenAll(RanksOfStop.Where(_session.RankIsLive).ToList().Select(r => _session.SetRankFine(r, fine)));
        Retrigger();
    }

    /// <summary>The tuning acts on the next note: a note being listened to starts again to be heard at once.</summary>
    private void Retrigger()
    {
        if (!Listening) return;
        Listen(false);
        Listen(true);
    }

    /// <summary>Sounds the note picked, or stops it.</summary>
    public void Listen(bool on)
    {
        if (on && !Listening && Key >= 1)
        {
            _sounding = PipesOfKey(Key);
            _session.SoundPipes(_sounding, true);
            Listening = true;
        }
        else if (!on && Listening)
        {
            _session.SoundPipes(_sounding, false);
            _sounding = [];
            Listening = false;
        }
    }
}
