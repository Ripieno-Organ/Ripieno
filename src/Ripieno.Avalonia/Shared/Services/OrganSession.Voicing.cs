using System.IO;
using System.Text.Json;
using Ripieno.Core.Synthesis;
using Ripieno.Player.Engine.Loading;
using Ripieno.Player.Engine.Model;

namespace Ripieno.Player.Services;

/// <summary>
/// The voicing of the organ loaded (8 Nov 2026, Hauptwerk's per-rank and per-pipe voicing): one JSON file per organ in
/// %AppData%\Ripieno\Intonazione, read at every load and saved at every change.
/// </summary>
public sealed partial class OrganSession
{
    private static readonly JsonSerializerOptions VoicingJson = new() { WriteIndented = true };
    private OrganRanks? _voicingRanks;
    private string? _voicingFile;

    /// <summary>The organ's voicing; change it with <see cref="SetRankVoicing"/> / <see cref="SetPipeVoicing"/>.</summary>
    public PipeVoicing Voicing { get; private set; } = new();

    /// <summary>The ranks as the loader numbers them, for the voicing page (null without an organ).</summary>
    public OrganRanks? VoicingRanks => _voicingRanks;

    public static string VoicingFolder => Path.Combine(PlayerSettings.Folder, "Intonazione");

    /// <summary>Where the voicing of the organ opened at <paramref name="organPath"/> is kept.</summary>
    internal static string VoicingFileFor(string organPath) => CombinationStore.FileIn(VoicingFolder, organPath);

    /// <summary>Reads the voicing of the organ just loaded and hands it to the engine (also empty: the last organ's must go).</summary>
    private void LoadVoicing(LoadedOrgan loaded)
    {
        ForgetShoes();   // the last organ's
        _voicingRanks = new OrganRanks(loaded.Odf);
        _voicingFile = VoicingFileFor(loaded.OrganPath);
        Voicing = new PipeVoicing();
        try
        {
            Voicing = Ripieno.Core.Io.SafeFile.Read(_voicingFile, text => JsonSerializer.Deserialize<PipeVoicing>(text, VoicingJson)) ?? new PipeVoicing();
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            // A damaged file must not stop the organ: it plays as the sample set made it
            AudioLoadLog.AppendError("intonazione non letta " + _voicingFile, ex);
        }
        PushVoicing();
        PushSavedFine();
    }

    public void SetRankVoicing(int rank, float gainDb, float cents)
    {
        Voicing.SetRank(rank, gainDb, cents);
        VoicingChanged();
    }

    public void SetPipeVoicing(int rank, int pipe, float gainDb, float cents)
    {
        Voicing.SetPipe(rank, pipe, gainDb, cents);
        VoicingChanged();
    }

    /// <summary>
    /// The keyboards of the console that have pipes of their own (<see cref="OrganRanks.DivisionOfRank"/>), each with its
    /// index in the ODF's manuals: the sliders of Controls.KeyboardVolumes. A keyboard that only plays others' has none.
    /// </summary>
    public IReadOnlyList<(int Division, ManualControl Manual)> Divisions()
    {
        if (Organ is not { } organ || _voicingRanks is not { } ranks) return [];
        var used = ranks.DivisionOfRank.ToHashSet();
        return organ.ConsoleManuals.Select(m => (Division: organ.Manuals.IndexOf(m), Manual: m)).Where(d => used.Contains(d.Division)).ToList();
    }

    /// <summary>The loudness of a whole division in dB, 0 = as the sample set made it.</summary>
    public float DivisionVolume(int division) => Voicing.DivisionDb(division);

    /// <summary>
    /// Sets it: heard at once, also by the notes sounding. <paramref name="save"/> false while a slider is still being
    /// dragged (the file is written when the hand lets go).
    /// </summary>
    public void SetDivisionVolume(int division, float gainDb, bool save = true)
    {
        float before = Voicing.DivisionDb(division);
        Voicing.SetDivision(division, gainDb);
        if (Voicing.DivisionDb(division) != before) PushVoicing();
        if (save) SaveVoicing();
    }

    public void ResetRankVoicing(int rank)
    {
        bool fine = Voicing.Ranks.TryGetValue(rank, out var had) && had.Fine is { IsNone: false };
        Voicing.ResetRank(rank);
        VoicingChanged();
        if (fine) _ = PushFine([rank]);
    }

    // ---- «Intonazione fine» (23 Nov 2026): only the ranks played live from their harmonics hear it ----

    private readonly LiveStops.Voicer _fineVoicer = new();
    private readonly SemaphoreSlim _fineGate = new(1, 1);

    /// <summary>The rank is played live from its harmonics: its «Intonazione fine» can be moved.</summary>
    public bool RankIsLive(int rank) => _voicingRanks != null && rank >= 0 && rank < _voicingRanks.Ranks.Count && LiveStops.IsLive(_voicingRanks.Ranks[rank]);

    /// <summary>Any rank of the organ is played live.</summary>
    public bool HasLiveRanks => _voicingRanks != null && _voicingRanks.Ranks.Any(LiveStops.IsLive);

    /// <summary>The fine voicing of a rank; the task ends when the notes that follow play it.</summary>
    public Task SetRankFine(int rank, FineVoicing fine)
    {
        Voicing.SetRankFine(rank, fine);
        SaveVoicing();
        return PushFine([rank]);
    }

    /// <summary>The fine voicing of the whole organ, under each rank's own.</summary>
    public Task SetOrganFine(FineVoicing fine)
    {
        Voicing.SetOrganFine(fine);
        SaveVoicing();
        return PushFine(null);
    }

    /// <summary>
    /// The live ranks voiced when the organ was last played: their tables are made again behind the load, and again for a
    /// new engine (the sound card started again), which knows only the tables of the load.
    /// </summary>
    private void PushSavedFine()
    {
        if (Voicing.OrganFine is { IsNone: false } || Voicing.Ranks.Values.Any(r => r.Fine is { IsNone: false })) _ = PushFine(null);
    }

    /// <summary>
    /// Makes the tables of the given ranks (null = every live rank) with their voicing and hands them to the engine, off
    /// the caller's thread, one change after the other. A rank back at zero takes the tables of the load again.
    /// </summary>
    private Task PushFine(IReadOnlyCollection<int>? ranks)
    {
        var (loaded, engine, all) = (Loaded, Engine, _voicingRanks);
        if (loaded == null || engine == null || all == null) return Task.CompletedTask;
        var jobs = Enumerable.Range(0, all.Ranks.Count).Where(r => (ranks == null || ranks.Contains(r)) && LiveStops.IsLive(all.Ranks[r]))
            .Select(r => (Rank: all.Ranks[r], Fine: Voicing.FineOf(r))).ToList();
        if (jobs.Count == 0) return Task.CompletedTask;
        return Task.Run(async () =>
        {
            await _fineGate.WaitAsync().ConfigureAwait(false);
            try
            {
                var problems = new List<string>();
                foreach (var (rank, fine) in jobs)
                {
                    if (!ReferenceEquals(Loaded, loaded)) return;   // another organ meanwhile
                    if (fine.IsNone)
                    {
                        for (int p = 0; p < rank.Rank.Pipes.Count; p++)
                            if (loaded.Sound.Pipes[rank.FirstGlobalPipe + p]?.Live is { } own) engine.SetSynthTable(rank.FirstGlobalPipe + p, own, own);
                        continue;
                    }
                    foreach (var (pipe, table) in _fineVoicer.Tables(loaded.OrganPath, rank, fine, problems))
                        if (loaded.Sound.Pipes[pipe]?.Live is { } own) engine.SetSynthTable(pipe, own, table);
                }
                foreach (string problem in problems.Distinct()) AudioLoadLog.AppendError("intonazione fine", problem);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
            {
                // The organ goes on playing as it was
                AudioLoadLog.AppendError("intonazione fine non applicata", ex);
            }
            finally { _fineGate.Release(); }
        });
    }

    /// <summary>The voicing as it is now, the volumes of the keyboards with it: what «Annulla» of the organ's settings gives back to <see cref="RestoreVoicing"/>.</summary>
    public string VoicingNow() => JsonSerializer.Serialize(Voicing, VoicingJson);

    /// <summary>Puts back a voicing taken with <see cref="VoicingNow"/>: heard at once and written; nothing to do when nothing moved.</summary>
    public void RestoreVoicing(string old)
    {
        if (old == VoicingNow()) return;
        Voicing = JsonSerializer.Deserialize<PipeVoicing>(old, VoicingJson) ?? new PipeVoicing();
        VoicingChanged();
        _ = PushFine(null);
    }

    private void VoicingChanged()
    {
        PushVoicing();
        SaveVoicing();
    }

    private float[] _pushedCents = [];

    private void PushVoicing()
    {
        if (_voicingRanks == null) return;
        var (gain, cents) = Voicing.ToArrays(_voicingRanks, VolumeShoe);
        // A volume moves no pitch: the engine keeps the tuning it has worked out for these very cents
        if (cents.AsSpan().SequenceEqual(_pushedCents)) cents = _pushedCents; else _pushedCents = cents;
        Engine?.SetVoicing(gain, cents);
    }

    private void SaveVoicing()
    {
        if (_voicingFile == null) return;
        try
        {
            if (Voicing.IsEmpty) { if (File.Exists(_voicingFile)) Ripieno.Core.Io.SafeFile.Delete(_voicingFile); return; }
            Directory.CreateDirectory(VoicingFolder);
            Ripieno.Core.Io.SafeFile.WriteAllText(_voicingFile, JsonSerializer.Serialize(Voicing, VoicingJson));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AudioLoadLog.AppendError("intonazione non salvata " + _voicingFile, ex);
        }
    }

    /// <summary>Sounds (or silences) the given pipes directly, to hear a pipe while voicing it.</summary>
    public void SoundPipes(IEnumerable<(int Rank, int Pipe)> pipes, bool on)
    {
        if (_voicingRanks == null || Engine == null) return;
        foreach (var (rank, pipe) in pipes)
        {
            if (rank < 0 || rank >= _voicingRanks.Ranks.Count) continue;
            int global = _voicingRanks.Ranks[rank].FirstGlobalPipe + pipe - 1;
            if (on) Engine.PipeOn(global); else Engine.PipeOff(global);
        }
    }
}
