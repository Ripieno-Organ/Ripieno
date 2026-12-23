using Ripieno.Core.Models.Go;

namespace Ripieno.Player.Engine.Model;

/// <summary>One recording of a rank: the rank (0-based, as <see cref="OrganRanks"/> numbers them) and its microphone ("DIR", "Rear"...).</summary>
public sealed record PerspectiveMember(int RankIndex, string Label);

/// <summary>The ranks of one stop that are the same pipes recorded by different microphones.</summary>
public sealed record PerspectiveGroup(string StopName, bool Pedal, IReadOnlyList<PerspectiveMember> Members);

/// <summary>
/// Finds the microphone perspectives of an organ from the ODF alone (26 Oct 2026, first step of the simulated perspectives).
/// Inside a stop, two ranks are the same pipes heard from elsewhere when they are mapped on the keys the same way and
/// their files are the same notes (equal file names, other folders). The ranks of a mixture are mapped alike too, but
/// each sounds another pitch, so their files are other notes. The microphone is what differs between the rank names
/// ("DIR - Praestant 8" / "DIFF - Praestant 8", "Bourdon 8 Front" / "Bourdon 8 Rear").
/// </summary>
public static class PerspectiveFinder
{
    /// <summary>Share of the pipes whose file names must match for two ranks to be twins.</summary>
    private const double SameFilesShare = 0.8;

    public static List<PerspectiveGroup> Find(GoOrgan odf, OrganRanks ranks)
    {
        var groups = new List<PerspectiveGroup>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (int m = 0; m < odf.Manuals.Count; m++)
        {
            bool pedal = odf.HasPedals && m == 0;
            foreach (var stop in odf.Manuals[m].Stops)
            {
                var links = ranks.LinksOf(stop).ToList();
                if (links.Count < 2) continue;
                foreach (var mapping in links.GroupBy(l => (l.FirstPipeNumber, l.PipeCount, l.FirstAccessibleKeyNumber)))
                {
                    var left = mapping.Select(l => l.RankIndex).Distinct().ToList();
                    while (left.Count >= 2)
                    {
                        int first = left[0];
                        var twins = left.Where(r => r == first || SameNotes(ranks.Ranks[first].Rank, ranks.Ranks[r].Rank)).ToList();
                        left.RemoveAll(twins.Contains);
                        if (twins.Count < 2) continue;
                        // A rank used by several stops (or a coupled copy) is one group only
                        if (!seen.Add(string.Join(",", twins.Order()))) continue;
                        var labels = Labels(twins.Select(r => ranks.Ranks[r].Rank.Name).ToList());
                        groups.Add(new PerspectiveGroup(stop.Name, pedal, twins.Select((r, i) => new PerspectiveMember(r, labels[i])).ToList()));
                    }
                }
            }
        }
        return SplitByKnownMicrophones(groups, ranks);
    }

    /// <summary>
    /// A stop with several ranks per microphone, all reading files named by note (the Sesquialtera of NEOCLASSIC: 2 2/3
    /// and 1 3/5 in DIR, DIFF and DIST folders) looks like one group of six microphones ("DIR - 010 RP SEXQUIALTER
    /// (2'2/3"...; 29 Oct 2026 the user saw them as extra microphones to set). When every rank name carries, as its
    /// first or last word, a microphone the other stops have, the group is split into one group per rank.
    /// </summary>
    private static List<PerspectiveGroup> SplitByKnownMicrophones(List<PerspectiveGroup> groups, OrganRanks ranks)
    {
        var result = new List<PerspectiveGroup>();
        foreach (var group in groups)
        {
            // The microphones the other stops have
            var known = groups.Where(g => !ReferenceEquals(g, group)).SelectMany(g => g.Members.Select(m => m.Label))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (group.Members.All(m => known.Contains(m.Label)))
            {
                result.Add(group);
                continue;
            }
            var found = group.Members.Select(m => (Member: m, Mic: KnownWord(ranks.Ranks[m.RankIndex].Rank.Name, known))).ToList();
            if (found.Any(f => f.Mic == null))
            {
                result.Add(group);
                continue;
            }
            foreach (var rank in found.GroupBy(f => WithoutWord(ranks.Ranks[f.Member.RankIndex].Rank.Name, f.Mic!), StringComparer.OrdinalIgnoreCase))
            {
                var members = rank.Select(f => new PerspectiveMember(f.Member.RankIndex, f.Mic!)).ToList();
                if (members.Count >= 2 && members.Select(m => m.Label).Distinct(StringComparer.OrdinalIgnoreCase).Count() == members.Count)
                    result.Add(group with { Members = members });
            }
        }
        return result;
    }

    private static string[] Words(string name) => name.Split(' ', StringSplitOptions.RemoveEmptyEntries);

    private static string? KnownWord(string name, HashSet<string> known)
    {
        var words = Words(name);
        if (words.Length == 0) return null;
        return known.FirstOrDefault(k => string.Equals(words[0], k, StringComparison.OrdinalIgnoreCase) || string.Equals(words[^1], k, StringComparison.OrdinalIgnoreCase));
    }

    private static string WithoutWord(string name, string word) =>
        string.Join(' ', Words(name).Where(w => !string.Equals(w, word, StringComparison.OrdinalIgnoreCase)));

    /// <summary>
    /// The microphones closest first: a name that says it (DIR, Direct, Close, Front... before DIFF, Mid... before DIST,
    /// Far, Rear, Surround, Ambient), else the order they have in the stops recorded with the most microphones (29 Oct 2026:
    /// NEOCLASSIC's pedal has only DIFF and DIST, so "the first one found" was DIFF, not the close DIR).
    /// </summary>
    public static List<string> ClosestFirst(IReadOnlyList<PerspectiveGroup> groups)
    {
        int most = groups.Count == 0 ? 0 : groups.Max(g => g.Members.Count);
        var labels = groups.SelectMany(g => g.Members.Select(m => m.Label)).Distinct(StringComparer.Ordinal).ToList();
        double Place(string label)
        {
            var at = groups.Where(g => g.Members.Count == most).Select(g => g.Members.ToList().FindIndex(m => m.Label == label)).Where(i => i >= 0).ToList();
            return at.Count == 0 ? most : at.Average();
        }
        return labels.OrderBy(Depth).ThenBy(Place).ToList();
    }

    /// <summary>
    /// <see cref="Distance"/>, with a name that only says «front» standing after one that says close (7 Dec 2026, Oloron:
    /// dry / front / rear, the dry one is the closest).
    /// </summary>
    private static double Depth(string label) => SaidDistance(label) == 0 && !Says(label, DistanceWords[0]) ? 0.5 : Distance(label);

    private static readonly char[] WordBreaks = [' ', '-', '_', '.', '(', ')', '[', ']', ',', ':'];

    private static bool Says(string label, string[] words) =>
        label.ToLowerInvariant().Split(WordBreaks, StringSplitOptions.RemoveEmptyEntries).Any(words.Contains);

    /// <summary>The four places a microphone can stand at, as <see cref="KindsOf"/> numbers them (Noordbroek's four, user 7 Dec 2026).</summary>
    public const int Direct = 0, Diffuse = 1, Distant = 2, Rear = 3;

    /// <summary>
    /// Which of the four places each microphone of a set stands at (<paramref name="closestFirst"/> as
    /// <see cref="ClosestFirst"/> gives them): by the words of its name (behind = <see cref="Rear"/> unless it also says
    /// how far), else by its place in the list (the first close, the last distant, the others diffuse). Two microphones
    /// never share a place: the later one moves on to the next free one. The one owner of this reading: the invented
    /// microphones (<see cref="Sound.InventedMicrophones"/>) are the places nobody stands at.
    /// </summary>
    public static int[] KindsOf(IReadOnlyList<string> closestFirst)
    {
        var kinds = new int[closestFirst.Count];
        var taken = new HashSet<int>();
        for (int i = 0; i < kinds.Length; i++)
        {
            string label = closestFirst[i];
            int kind = DistanceWords.Any(set => Says(label, set)) ? SaidDistance(label)!.Value
                : Says(label, PlaceWords[2]) ? Rear
                : Says(label, PlaceWords[0]) ? Direct
                : i == 0 ? Direct : i == kinds.Length - 1 ? Distant : Diffuse;
            while (kind < Rear && taken.Contains(kind)) kind++;
            taken.Add(kind);
            kinds[i] = kind;
        }
        return kinds;
    }

    private static readonly string[][] DistanceWords =
    [
        ["dir", "direct", "close", "near", "dry", "vicino", "nah", "diretto"],
        ["diff", "diffuse", "mid", "middle", "medio", "semi", "diffuso"],
        ["dist", "distant", "far", "ambient", "ambience", "wet", "lontano", "fern", "distante"],
    ];

    /// <summary>
    /// Words that say where the microphone stands, not how far it hears: they count only when no word of
    /// <see cref="DistanceWords"/> is there (17 Nov 2026, Buckeburg: «Front (Diffuse)» was read as close for its «Front»
    /// and stood before «Front (Direct)», so the far one was the main microphone the others were simulated from).
    /// </summary>
    private static readonly string[][] PlaceWords =
    [
        ["front"],
        [],
        ["rear", "back", "surround", "posteriore", "retro"],
    ];

    /// <summary>0 close, 1 middle, 2 far by the words of the label; 1 when it says nothing.</summary>
    private static int Distance(string label) => SaidDistance(label) ?? 1;

    /// <summary>0 close, 1 middle, 2 far when the label says it, else null.</summary>
    public static int? SaidDistance(string label)
    {
        var words = label.ToLowerInvariant().Split(WordBreaks, StringSplitOptions.RemoveEmptyEntries);
        foreach (var said in new[] { DistanceWords, PlaceWords })
            for (int d = 0; d < said.Length; d++)
                if (words.Any(w => said[d].Contains(w))) return d;
        return null;
    }

    /// <summary>
    /// The microphone in plain Italian with its label (29 Oct 2026, user: DIR/DIFF/DIST mean nothing to a player):
    /// "vicino (DIR)", "medio (DIFF)", "lontano (DIST)"; a label that says nothing is named by its place, the first close.
    /// </summary>
    public static string ItalianName(string label, int index, int count)
    {
        int distance = SaidDistance(label) ?? (index == 0 ? 0 : index == count - 1 ? 2 : 1);
        string name = distance switch { 0 => "vicino", 1 => "medio", _ => "lontano" };
        return string.Equals(name, label, StringComparison.OrdinalIgnoreCase) ? L.T(name) : $"{L.T(name)} ({label})";
    }

    /// <summary>"Raum-PED" / "Nah-PED" -> "Raum" / "Nah": what follows a hyphen in every label is the division, not the microphone.</summary>
    private static List<string> WithoutSharedEnd(List<string> labels)
    {
        var parts = labels.Select(l => l.Split('-')).ToList();
        if (parts.Any(p => p.Length < 2) || parts.Select(p => p[^1].Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Count() > 1) return labels;
        return parts.Select(p => string.Join('-', p[..^1]).Trim()).ToList();
    }

    /// <summary>The only word of a rank name that says how far the microphone is (as written in the name); null when there is none or several.</summary>
    /// <param name="withPlaces">The words that say where it stands (front, rear) count too.</param>
    private static string? DistanceWordOf(string name, bool withPlaces = false)
    {
        var hits = name.Split(WordBreaks, StringSplitOptions.RemoveEmptyEntries)
            .Where(w => DistanceWords.Any(set => set.Contains(w.ToLowerInvariant())) || (withPlaces && PlaceWords.Any(set => set.Contains(w.ToLowerInvariant())))).ToList();
        return hits.Count == 1 ? hits[0] : null;
    }

    /// <summary>The same notes: as many pipes, and most of them read files of the same name.</summary>
    private static bool SameNotes(GoRank a, GoRank b)
    {
        if (a.Pipes.Count != b.Pipes.Count || a.Pipes.Count == 0) return false;
        int compared = 0, same = 0;
        for (int i = 0; i < a.Pipes.Count; i++)
        {
            var pa = a.Pipes[i];
            var pb = b.Pipes[i];
            if (pa.IsDummy || pb.IsDummy || pa.IsReference || pb.IsReference) continue;
            compared++;
            if (string.Equals(FileName(pa.SamplePath), FileName(pb.SamplePath), StringComparison.OrdinalIgnoreCase)
                && !string.Equals(pa.SamplePath, pb.SamplePath, StringComparison.OrdinalIgnoreCase)) same++;
        }
        return compared > 0 && same >= compared * SameFilesShare;
    }

    private static string FileName(string path) => path[(path.LastIndexOfAny(['\\', '/']) + 1)..];

    /// <summary>
    /// The microphone of each rank: its name without the words all the names share at the start and at the end
    /// ("DIR - Praestant 8" -> "DIR"); the rank's number in the group when the names do not differ.
    /// </summary>
    internal static List<string> Labels(List<string> names)
    {
        // COSTA_SERINA: "31 TIMBALLI VICINO" / "10 TIMBALLI LONTANO" (number and stop name differ per rank): the one word
        // that says the distance is the microphone, so every stop shares the same "VICINO" / "LONTANO" instead of 40 of them
        var said = names.Select(n => DistanceWordOf(n)).ToList();
        if (said.All(w => w != null) && said.Distinct(StringComparer.OrdinalIgnoreCase).Count() == said.Count)
            return said!;
        // Oloron (7 Dec 2026): "06. GO Montre 8 (front)" / "39. GO Montre 8 (rear)" / "72. GO Montre 8 (dry)", a number
        // of its own per rank: every stop gave three microphones of its own, 30 on the loading page
        said = names.Select(n => DistanceWordOf(n, withPlaces: true)).ToList();
        if (said.All(w => w != null) && said.Distinct(StringComparer.OrdinalIgnoreCase).Count() == said.Count)
            return said!;

        var words = names.Select(n => n.Split(' ', StringSplitOptions.RemoveEmptyEntries)).ToList();
        int shortest = words.Min(w => w.Length);
        int head = 0;
        while (head < shortest && words.All(w => string.Equals(w[head], words[0][head], StringComparison.OrdinalIgnoreCase))) head++;
        int tail = 0;
        while (tail < shortest - head && words.All(w => string.Equals(w[^(tail + 1)], words[0][^(tail + 1)], StringComparison.OrdinalIgnoreCase))) tail++;
        var labels = WithoutSharedEnd(words.Select(w => string.Join(' ', w[head..(w.Length - tail)]).Trim(' ', '-', '_', '(', ')', '[', ']', ':')).ToList());
        return labels.Any(string.IsNullOrEmpty) || labels.Distinct(StringComparer.OrdinalIgnoreCase).Count() < labels.Count
            ? names.Select((_, i) => (i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture)).ToList()
            : labels;
    }
}
