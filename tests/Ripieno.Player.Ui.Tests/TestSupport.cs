using System.Reflection;
using System.Text;
using Ripieno.Core.Models.Go;
using Ripieno.Player.Engine.Model;
using Ripieno.Player.Services;

namespace Ripieno.Player.Ui.Tests;

/// <summary>What several test classes need: a silent organ, a session around it, a small four-voice chorale.</summary>
internal static class TestSupport
{
    internal sealed class Silent : IPipeSink
    {
        public void PipeOn(int pipe) { }
        public void PipeOff(int pipe) { }
    }

    internal static GoOrgan TestOrgan()
    {
        var organ = new GoOrgan { HasPedals = true, ChurchName = "Test" };
        organ.WindchestGroups.Add(new GoWindchestGroup());
        var rank = new GoRank { Name = "R", NumberOfLogicalPipes = 61 };
        for (int i = 1; i <= 61; i++) rank.Pipes.Add(new GoPipe { PipeNumber = i, SamplePath = $"p{i}.wav" });
        organ.Ranks.Add(rank);
        var pedal = new GoManual { Name = "Pedal", NumberOfLogicalKeys = 30, NumberOfAccessibleKeys = 30 };
        var great = new GoManual { Name = "Great" };
        var swell = new GoManual { Name = "Swell" };
        foreach (var (manual, names) in new[] { (pedal, new[] { "Subbass 16", "Octavbass 8" }), (great, new[] { "Principal 8", "Octave 4", "Mixtur IV", "Trompete 8" }), (swell, new[] { "Gedackt 8", "Rohrflöte 4", "Oboe 8" }) })
            foreach (var name in names)
            {
                var stop = new GoStop { Name = name, NumberOfAccessiblePipes = 61 };
                stop.RankRefs.Add(new GoStopRankRef { RankNumber = 1, FirstPipeNumber = 1, FirstAccessibleKeyNumber = 1 });
                manual.Stops.Add(stop);
            }
        organ.Manuals.Add(pedal);
        organ.Manuals.Add(great);
        organ.Manuals.Add(swell);
        organ.Generals.Add(new GoGeneral { Name = "G1" });
        foreach (var m in organ.Manuals) m.Divisionals.Add(new GoDivisional { Name = "D1" });
        return organ;
    }

    /// <summary>A session holding a silent organ, with no sound card, no MIDI, no organ file.</summary>
    internal static OrganSession Session(OrganController organ)
    {
        var session = new OrganSession(touchUserFiles: false);
        typeof(OrganSession).GetProperty(nameof(OrganSession.Organ))!.SetValue(session, organ);
        return session;
    }

    /// <summary>Runs on a thread of its own and rethrows what it threw (kept from the WPF days: the tests that used it need no STA now).</summary>
    internal static void OnSta(Action action)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try { action(); }
            catch (Exception ex) { failure = ex; }
        });
        thread.Start();
        thread.Join();
        if (failure != null) throw new Exception(failure.Message, failure);
    }

    private static readonly string[] Steps = ["C", "C", "D", "D", "E", "F", "F", "G", "G", "A", "A", "B"];

    private static string Note(int midi, int staff, int voice) =>
        $"<note><pitch><step>{Steps[midi % 12]}</step>{(Steps[midi % 12] == Steps[(midi + 11) % 12] ? "<alter>1</alter>" : "")}<octave>{midi / 12 - 1}</octave></pitch><duration>1</duration><voice>{voice}</voice><type>quarter</type><staff>{staff}</staff></note>";

    internal static byte[] Satb()
    {
        int[] s = [72, 74, 76, 77, 79, 77, 76, 74], a = [64, 65, 67, 69, 67, 65, 64, 65], t = [55, 57, 60, 60, 60, 60, 55, 57], b = [48, 50, 48, 41, 43, 45, 48, 43];
        var xml = new StringBuilder("<?xml version=\"1.0\"?><score-partwise version=\"3.1\"><part-list><score-part id=\"P1\"><part-name>Coro</part-name></score-part></part-list><part id=\"P1\">");
        for (int m = 0; m < 6; m++)
        {
            xml.Append($"<measure number=\"{m + 1}\">");
            if (m == 0) xml.Append("<attributes><divisions>1</divisions><time><beats>4</beats><beat-type>4</beat-type></time><staves>2</staves><clef number=\"1\"><sign>G</sign><line>2</line></clef><clef number=\"2\"><sign>F</sign><line>4</line></clef></attributes>");
            foreach (var (line, staff, voice) in new[] { (s, 1, 1), (a, 1, 2), (t, 2, 5), (b, 2, 6) })
            {
                for (int i = 0; i < 4; i++) xml.Append(Note(line[(m % 2) * 4 + i], staff, voice));
                if (voice != 6) xml.Append("<backup><duration>4</duration></backup>");
            }
            xml.Append("</measure>");
        }
        return Encoding.UTF8.GetBytes(xml.Append("</part></score-partwise>").ToString());
    }
}
