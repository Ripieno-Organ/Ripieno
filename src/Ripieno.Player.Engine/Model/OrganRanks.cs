using Ripieno.Core.Models.Go;

namespace Ripieno.Player.Engine.Model;

/// <summary>A rank as the player numbers it: an ODF [RankXXX] or the hidden rank of a stop with its own pipes.</summary>
public sealed record EffectiveRank(GoRank Rank, int FirstMidiNote, int FirstGlobalPipe);

/// <summary>
/// The ranks of an organ in the order GrandOrgue creates them: the [RankXXX] sections, then one
/// hidden rank per old-style stop (pipes written in the [Stop] section), manual by manual.
/// The sound loader and the organ model both number pipes from this list, so they always agree.
/// </summary>
public sealed class OrganRanks
{
    private readonly Dictionary<GoStop, int> _inlineIndex = new(ReferenceEqualityComparer.Instance);

    public OrganRanks(GoOrgan odf)
    {
        int pipe = 0;
        foreach (var r in odf.Ranks)
        {
            Ranks.Add(new EffectiveRank(r, r.FirstMidiNoteNumber, pipe));
            pipe += r.Pipes.Count;
        }
        foreach (var m in odf.Manuals)
        {
            int firstLogicalMidi = m.FirstAccessibleKeyMIDINoteNumber - m.FirstAccessibleKeyLogicalKeyNumber + 1;
            foreach (var s in m.Stops)
            {
                if (s.InlineRank == null) continue;
                // GOStop::Load: the hidden rank starts where the stop's first key and first pipe meet
                int firstMidi = firstLogicalMidi - s.FirstAccessiblePipeLogicalPipeNumber + s.FirstAccessiblePipeLogicalKeyNumber;
                _inlineIndex[s] = Ranks.Count;
                Ranks.Add(new EffectiveRank(s.InlineRank, firstMidi, pipe));
                pipe += s.InlineRank.Pipes.Count;
            }
        }
        TotalPipes = pipe;
        DivisionOfRank = Divisions(odf);
    }

    /// <summary>
    /// The division each rank belongs to (the index of its keyboard in the ODF's manuals; -1 = none): the first keyboard
    /// with a sounding stop that plays it, the manuals of the console before the others and the pedalboard after them,
    /// so a rank the pedal borrows stays with the manual it stands on. Noises and ranks no stop plays have none.
    /// The one owner of «which pipes are a division» (29 Dec 2026, the volumes of the divisions in the couplers' bar).
    /// </summary>
    public IReadOnlyList<int> DivisionOfRank { get; }

    private int[] Divisions(GoOrgan odf)
    {
        var of = new int[Ranks.Count];
        Array.Fill(of, -1);
        var console = ConsoleKeyboards.Of(odf).Where(i => i >= 0 && i < odf.Manuals.Count).ToList();
        bool Pedal(int manual) => odf.HasPedals && manual == 0;
        var order = console.Where(m => !Pedal(m))
            .Concat(Enumerable.Range(0, odf.Manuals.Count).Where(m => !Pedal(m) && !console.Contains(m)))
            .Concat(odf.HasPedals && odf.Manuals.Count > 0 ? [0] : Array.Empty<int>());
        foreach (int manual in order)
            foreach (var stop in odf.Manuals[manual].Stops)
            {
                if (stop.NoiseKind != GoNoiseKind.None) continue;
                foreach (var link in LinksOf(stop))
                    if (of[link.RankIndex] < 0) of[link.RankIndex] = manual;
            }
        return of;
    }

    public List<EffectiveRank> Ranks { get; } = new();
    public int TotalPipes { get; }

    /// <summary>
    /// The pipes the pedalboard's stops can sound: each by its number in the whole organ, with how many keys it is
    /// above the first one of its stop (0 = the lowest pedal). Empty for an organ without pedals; a pipe shared by
    /// two stops comes once for each.
    /// </summary>
    public IEnumerable<(int GlobalPipe, int Key)> PedalPipes(GoOrgan odf)
    {
        if (!odf.HasPedals || odf.Manuals.Count == 0) yield break;
        foreach (var stop in odf.Manuals[0].Stops)
            foreach (var (rank, first, count, firstKey) in LinksOf(stop))
            {
                // (a rank longer than the stop: the pipes beyond the stop's last key are not the pedal's)
                int keys = stop.NumberOfAccessiblePipes > 0 ? stop.NumberOfAccessiblePipes : int.MaxValue;
                for (int i = 0; i < count && first - 1 + i < Ranks[rank].Rank.Pipes.Count && Math.Max(1, firstKey) - 1 + i < keys; i++)
                    yield return (Ranks[rank].FirstGlobalPipe + first - 1 + i, Math.Max(1, firstKey) - 1 + i);
            }
    }

    /// <summary>0-based index of the hidden rank of an old-style stop, -1 for a stop that references ranks.</summary>
    public int InlineRankOf(GoStop stop) => _inlineIndex.TryGetValue(stop, out int i) ? i : -1;

    /// <summary>
    /// The rank links of a stop: its RankNNN references, or its own hidden rank mapped as GrandOrgue
    /// does (first pipe = FirstAccessiblePipeLogicalPipeNumber, from the stop's first key).
    /// </summary>
    public IEnumerable<(int RankIndex, int FirstPipeNumber, int PipeCount, int FirstAccessibleKeyNumber)> LinksOf(GoStop stop)
    {
        int inline = InlineRankOf(stop);
        if (inline >= 0)
        {
            yield return (inline, Math.Max(1, stop.FirstAccessiblePipeLogicalPipeNumber),
                stop.NumberOfAccessiblePipes > 0 ? stop.NumberOfAccessiblePipes : Ranks[inline].Rank.Pipes.Count, 1);
            yield break;
        }
        foreach (var r in stop.RankRefs)
        {
            if (r.RankNumber < 1 || r.RankNumber > Ranks.Count) continue;
            int first = Math.Max(1, r.FirstPipeNumber);
            int count = r.PipeCount > 0 ? r.PipeCount : Ranks[r.RankNumber - 1].Rank.Pipes.Count - first + 1;
            yield return (r.RankNumber - 1, first, count, r.FirstAccessibleKeyNumber);
        }
    }

    /// <summary>
    /// Resolves "REF:manual:stop:pipe" (GOReferencePipe): pipe N of the FIRST rank of that stop.
    /// Returns (rank index, 0-based pipe) or null when the reference points nowhere.
    /// </summary>
    public (int Rank, int Pipe)? ResolveReference(GoOrgan odf, string reference)
    {
        var parts = reference.Length > 4 ? reference[4..].Split(':') : [];
        if (parts.Length != 3 || !int.TryParse(parts[0], out int manual) || !int.TryParse(parts[1], out int stop)
            || !int.TryParse(parts[2], out int pipe)) return null;
        int manualIndex = odf.HasPedals ? manual : manual - 1;
        if ((uint)manualIndex >= (uint)odf.Manuals.Count) return null;
        var stops = odf.Manuals[manualIndex].Stops;
        if (stop < 1 || stop > stops.Count) return null;
        foreach (var link in LinksOf(stops[stop - 1]))
            return pipe >= 1 && pipe <= Ranks[link.RankIndex].Rank.Pipes.Count ? (link.RankIndex, pipe - 1) : null;
        return null;
    }

    /// <summary>Every REF: pipe that points nowhere (such a pipe stays silent), described for the user.</summary>
    public List<string> UnresolvedReferences(GoOrgan odf)
    {
        var problems = new List<string>();
        foreach (var r in Ranks)
            foreach (var pipe in r.Rank.Pipes)
                if (pipe.IsReference && ResolveReference(odf, pipe.SamplePath) == null)
                    problems.Add($"{r.Rank.Name} pipe {pipe.PipeNumber}: {pipe.SamplePath} points to no existing stop or pipe, so it stays silent.");
        return problems;
    }
}
