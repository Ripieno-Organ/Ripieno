using Ripieno.Core.Models.Go;
using Ripieno.Core.Synthesis;

namespace Ripieno.Player.Engine.Model;

/// <summary>
/// The organist's voicing of an organ (8 Nov 2026, Hauptwerk's «Voicing»): loudness and tuning of a whole rank and of each
/// of its pipes, on top of the sample set. Ranks are numbered as <see cref="OrganRanks"/> does (0-based), pipes from 1 as in
/// the ODF, so the voicing stays with the organ file it was made for. Saved as JSON beside the combinations.
/// </summary>
public sealed class PipeVoicing
{
    public const float MinDb = -24f, MaxDb = 12f, MaxCents = 100f;

    public class Adjust
    {
        public float GainDb { get; set; }
        public float Cents { get; set; }
        public bool IsNone => GainDb == 0f && Cents == 0f;
    }

    public sealed class RankAdjust : Adjust
    {
        /// <summary>Pipe number (1-based, as Pipe001 in the ODF) -> its own adjustment, added to the rank's.</summary>
        public Dictionary<int, Adjust> Pipes { get; set; } = new();

        /// <summary>«Intonazione fine» of the rank (only ranks played live from their harmonics hear it); null = as measured.</summary>
        public FineVoicing? Fine { get; set; }

        internal bool HasNothing => IsNone && Pipes.Count == 0 && Fine is not { IsNone: false };
    }

    /// <summary>Rank index (0-based, as <see cref="OrganRanks"/>) -> adjustment.</summary>
    public Dictionary<int, RankAdjust> Ranks { get; set; } = new();

    /// <summary>«Intonazione fine» of the whole organ, under each rank's own; null = as measured.</summary>
    public FineVoicing? OrganFine { get; set; }

    /// <summary>The loudest and the quietest a whole division can be set (the bar's slider).</summary>
    public const float DivisionMinDb = -18f, DivisionMaxDb = 6f;

    /// <summary>
    /// Loudness of a whole division in dB (the index of its keyboard in the ODF's manuals, <see cref="OrganRanks.DivisionOfRank"/>),
    /// on top of its ranks' and pipes' own: GrandOrgue's «Coupler Manuals and Volume» (29 Dec 2026). Only those moved are kept.
    /// </summary>
    public Dictionary<int, float> Divisions { get; set; } = new();

    public float DivisionDb(int division) => Divisions.GetValueOrDefault(division);

    public void SetDivision(int division, float gainDb)
    {
        gainDb = Math.Clamp(MathF.Round(gainDb * 2f) / 2f, DivisionMinDb, DivisionMaxDb);
        if (gainDb == 0f) Divisions.Remove(division); else Divisions[division] = gainDb;
    }

    public bool IsEmpty => Divisions.Count == 0 && OrganFine is not { IsNone: false } && Ranks.Values.All(r => r.IsNone && r.Pipes.Values.All(p => p.IsNone) && r.Fine is not { IsNone: false });

    /// <summary>What a live rank is voiced by: its own fine voicing on top of the organ's.</summary>
    public FineVoicing FineOf(int rank) => (OrganFine ?? new FineVoicing()).Plus(Ranks.TryGetValue(rank, out var r) ? r.Fine : null);

    /// <summary>The rank's own fine voicing (a copy; all zero when it has none).</summary>
    public FineVoicing RankFine(int rank) => new FineVoicing().Plus(Ranks.TryGetValue(rank, out var r) ? r.Fine : null);

    public void SetRankFine(int rank, FineVoicing fine)
    {
        var r = Ranks.TryGetValue(rank, out var found) ? found : Ranks[rank] = new RankAdjust();
        r.Fine = fine.IsNone ? null : fine.Clamped();
        Tidy(rank);
    }

    public void SetOrganFine(FineVoicing fine) => OrganFine = fine.IsNone ? null : fine.Clamped();

    public Adjust RankOf(int rank) => Ranks.TryGetValue(rank, out var r) ? r : new Adjust();

    public Adjust PipeOf(int rank, int pipe) =>
        Ranks.TryGetValue(rank, out var r) && r.Pipes.TryGetValue(pipe, out var p) ? p : new Adjust();

    public void SetRank(int rank, float gainDb, float cents)
    {
        var r = Ranks.TryGetValue(rank, out var found) ? found : Ranks[rank] = new RankAdjust();
        (r.GainDb, r.Cents) = (Math.Clamp(gainDb, MinDb, MaxDb), Math.Clamp(cents, -MaxCents, MaxCents));
        Tidy(rank);
    }

    public void SetPipe(int rank, int pipe, float gainDb, float cents)
    {
        var r = Ranks.TryGetValue(rank, out var found) ? found : Ranks[rank] = new RankAdjust();
        var p = r.Pipes.TryGetValue(pipe, out var old) ? old : r.Pipes[pipe] = new Adjust();
        (p.GainDb, p.Cents) = (Math.Clamp(gainDb, MinDb, MaxDb), Math.Clamp(cents, -MaxCents, MaxCents));
        Tidy(rank);
    }

    /// <summary>Back to the sample set: the rank and every pipe of it.</summary>
    public void ResetRank(int rank) => Ranks.Remove(rank);

    private void Tidy(int rank)
    {
        if (!Ranks.TryGetValue(rank, out var r)) return;
        foreach (int pipe in r.Pipes.Where(p => p.Value.IsNone).Select(p => p.Key).ToList()) r.Pipes.Remove(pipe);
        if (r.HasNothing) Ranks.Remove(rank);
    }

    /// <summary>
    /// What the sound engine reads: linear gain and cents for every pipe of the organ (indexed as the loader numbers them);
    /// two empty arrays when nothing is voiced.
    /// </summary>
    /// <param name="shoe">How far open the volume shoe of a division is, 0..1, on top of its loudness; null = none has one.</param>
    public (float[] Gain, float[] Cents) ToArrays(OrganRanks ranks, Func<int, float>? shoe = null)
    {
        var shoes = ranks.DivisionOfRank.Select(d => d >= 0 && shoe != null ? shoe(d) : 1f).ToArray();
        if (shoes.All(s => s == 1f) && Divisions.Count == 0 && Ranks.Values.All(r => r.IsNone && r.Pipes.Values.All(p => p.IsNone))) return ([], []);
        var gain = new float[ranks.TotalPipes];
        var cents = new float[ranks.TotalPipes];
        Array.Fill(gain, 1f);
        // The division first: a rank voiced by itself then takes its own level on top of it
        var division = new float[ranks.Ranks.Count];
        for (int index = 0; index < ranks.Ranks.Count; index++)
        {
            division[index] = ranks.DivisionOfRank[index] is >= 0 and var d ? DivisionDb(d) : 0f;
            if (division[index] == 0f) continue;
            var rank = ranks.Ranks[index];
            Array.Fill(gain, MathF.Pow(10f, division[index] / 20f), rank.FirstGlobalPipe, rank.Rank.Pipes.Count);
        }
        foreach (var (index, r) in Ranks)
        {
            if (index < 0 || index >= ranks.Ranks.Count) continue;
            var rank = ranks.Ranks[index];
            for (int p = 0; p < rank.Rank.Pipes.Count; p++)
            {
                var own = r.Pipes.GetValueOrDefault(p + 1);
                float db = division[index] + r.GainDb + (own?.GainDb ?? 0f), c = r.Cents + (own?.Cents ?? 0f);
                gain[rank.FirstGlobalPipe + p] = MathF.Pow(10f, db / 20f);
                cents[rank.FirstGlobalPipe + p] = c;
            }
        }
        for (int index = 0; index < shoes.Length; index++)
        {
            if (shoes[index] == 1f) continue;
            var rank = ranks.Ranks[index];
            foreach (ref float g in gain.AsSpan(rank.FirstGlobalPipe, rank.Rank.Pipes.Count)) g *= shoes[index];
        }
        return (gain, cents);
    }

    /// <summary>A stop key (1-based from the stop's first key) -> the pipes it sounds: (rank index, pipe number) per rank of the stop.</summary>
    public static IEnumerable<(int Rank, int Pipe)> PipesOfKey(OrganRanks ranks, GoStop stop, int key)
    {
        foreach (var (rank, firstPipe, count, firstKey) in ranks.LinksOf(stop))
        {
            int offset = key - Math.Max(1, firstKey);
            if (offset < 0 || offset >= count) continue;
            int pipe = firstPipe + offset;
            if (pipe >= 1 && pipe <= ranks.Ranks[rank].Rank.Pipes.Count && !ranks.Ranks[rank].Rank.Pipes[pipe - 1].IsDummy)
                yield return (rank, pipe);
        }
    }
}
