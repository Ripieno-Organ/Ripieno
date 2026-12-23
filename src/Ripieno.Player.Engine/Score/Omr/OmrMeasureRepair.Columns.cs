using System.Globalization;
using System.Xml.Linq;

namespace Ripieno.Player.Engine.Score.Omr;

/// <summary>
/// The third repair (10 Nov 2026): a note sounds when its column says. On the page the notes of every voice and staff
/// that sound together are printed one above the other, and the columns follow each other in time; the file keeps where
/// each note was printed (<c>default-x</c>). When two voices share one note head (a unison) the recognition gives the
/// head to one of them: the other is one note short, and everything after in that voice sounds too early, on the beat of
/// the column before («Terra promessa»: the alto's last note sounded with the soprano's last but one, and the syllable
/// under it had no note of its own). Such a note is moved to the time its own column has in the other voices, by a
/// silence put before it. Nothing is touched when the columns and the times already agree.
/// The staves of a system share their barlines, not always where a bar begins (a clef read wider on one staff: «Noi
/// canteremo gloria a te», 10 Nov 2026, the bass staff's first bar began 15 tenths before the treble's): when every
/// part gives the width of its bar the columns are measured from the bar's right edge.
/// </summary>
internal static partial class OmrMeasureRepair
{
    private const double SameColumn = 8;   // tenths of a staff space: less than a note head

    private static List<string> LateColumns(XElement root, IReadOnlyList<string> partNames)
    {
        var repairs = new List<string>();
        var parts = root.Elements("part").Select(p => p.Elements("measure").ToList()).ToList();
        var divisions = parts.Select(_ => 1).ToArray();
        int bars = parts.Count == 0 ? 0 : parts.Max(p => p.Count);
        for (int m = 0; m < bars; m++)
        {
            var segments = new List<Segment>?[parts.Count];
            var edge = new double[parts.Count];
            bool widths = true;
            for (int p = 0; p < parts.Count; p++)
            {
                if (m >= parts[p].Count) continue;
                if (double.TryParse((string?)parts[p][m].Attribute("width"), NumberStyles.Float, CultureInfo.InvariantCulture, out double w)) edge[p] = w;
                else widths = false;
                if (Int(parts[p][m].Element("attributes")?.Element("divisions")) is > 0 and var d) divisions[p] = d;
                segments[p] = Segments(parts[p][m]);
            }
            var changed = new HashSet<int>();
            // One note at a time: moving it moves what follows in its voice, so the bar is looked at again
            for (int guard = 0; guard < 64; guard++)
            {
                var notes = new List<(double X, double Onset, int Part, XElement Note, Segment Segment)>();
                for (int p = 0; p < parts.Count; p++)
                {
                    if (segments[p] == null) continue;
                    foreach (var (note, onset, segment) in Heads(segments[p]!, null))
                        if (note.Element("rest") == null && Position(note) is { } x)
                            notes.Add((widths ? x - edge[p] : x, onset / (double)divisions[p], p, note, segment));
                }
                notes.Sort((a, b) => a.X.CompareTo(b.X));
                bool moved = false;
                double before = double.NegativeInfinity;   // when the column before sounds
                for (int from = 0; from < notes.Count && !moved;)
                {
                    int to = from;
                    while (to + 1 < notes.Count && notes[to + 1].X - notes[from].X <= SameColumn) to++;
                    var column = notes.GetRange(from, to - from + 1);
                    from = to + 1;
                    var later = column.Where(n => n.Onset > before + 1e-6).Select(n => n.Onset).ToList();
                    if (later.Count == 0) continue;   // nothing in the column says when it sounds
                    double time = later.Min();
                    foreach (var n in column.Where(n => n.Onset <= before + 1e-6))
                    {
                        double wait = (time - n.Onset) * divisions[n.Part];
                        if (Math.Abs(wait - Math.Round(wait)) > 1e-6) continue;
                        n.Segment.Items.Insert(n.Segment.Items.IndexOf(n.Note), new XElement("forward", new XElement("duration", ((int)Math.Round(wait)).ToString(CultureInfo.InvariantCulture))));
                        changed.Add(n.Part);
                        string name = n.Part < partNames.Count ? partNames[n.Part] : L.F("parte {0}", n.Part + 1);
                        repairs.Add(L.F("Battuta {0}, {1}: una nota suonava prima della sua colonna (la voce {2} aveva perso una nota): rimessa al suo posto", m + 1, name, n.Note.Element("voice")?.Value ?? "1"));
                        moved = true;
                        break;
                    }
                    before = time;
                }
                if (!moved) break;
            }
            foreach (int p in changed) Rebuild(parts[p][m], segments[p]!);
        }
        return repairs;
    }

    private static double? Position(XElement note) =>
        double.TryParse((string?)note.Attribute("default-x"), NumberStyles.Float, CultureInfo.InvariantCulture, out double x) ? x : null;
}
