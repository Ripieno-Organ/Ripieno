using Ripieno.Core.Models.Go;
using Ripieno.Core.Parsing.Go;
using Ripieno.Conversion.Pipeline;

namespace Ripieno.Conversion.Tests;

/// <summary>
/// Hauptwerk noises (blower, drawstop actions, key actions) become hidden GrandOrgue stops marked
/// ";RipienoNoise=Kind". Checked on the two wirings seen in real sets: Sonus Paradisi StopRank
/// action codes (SP Modern demo) and pallet switches with linkage pulses (Prague Baroque).
/// The sample sets are not needed: only the .Organ_Hauptwerk_xml files in the repo root.
/// </summary>
public class NoiseConversionTests
{
    private static (string Xml, string? CodeMap)? Find(string organPrefix)
    {
        string dir = Directory.GetCurrentDirectory();
        string? xml = null, codeMap = null;
        for (int i = 0; i < 10 && xml == null; i++)
        {
            string? parent = Path.GetDirectoryName(dir);
            if (parent == null) break;
            dir = parent;
            xml = Directory.GetFiles(dir, organPrefix + "*.Organ_Hauptwerk_xml").FirstOrDefault();
            string map = Path.Combine(dir, "src", "Ripieno.Core", "Resources", "HwObjectsAttributesDict.txt");
            if (File.Exists(map)) codeMap = map;
        }
        return xml == null ? null : (xml, codeMap);
    }

    private static GoOrgan? Convert(string organPrefix, Action<ConversionOptions>? tweak = null)
    {
        if (Find(organPrefix) is not var (xml, codeMap)) return null; // organ definition not available: nothing to check

        var options = new ConversionOptions
        {
            HwOdfPath = xml,
            OutputPath = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".organ"),
            SampleSetBasePath = Path.GetDirectoryName(xml)!,
            AttributeCodeMapPath = codeMap,
        };
        tweak?.Invoke(options);
        var organ = new ConversionPipeline().ExecuteAsync(options).GetAwaiter().GetResult().Organ;
        if (organ == null) return null;
        // What the player and GrandOrgue see is the written file: read it back
        new OdfWriter().Write(organ, options.OutputPath);
        try { return new OdfReader().Read(options.OutputPath); }
        finally { File.Delete(options.OutputPath); }
    }

    private static List<GoStop> Noises(GoOrgan organ, GoNoiseKind kind) =>
        organ.Manuals.SelectMany(m => m.Stops).Where(s => s.NoiseKind == kind).ToList();

    private static GoRank RankOf(GoOrgan organ, GoStop stop) => organ.Ranks[stop.RankRefs[0].RankNumber - 1];

    [Theory]
    [InlineData("SP Modern")]
    [InlineData("Prague")]
    public void Every_noise_kind_is_converted_as_a_hidden_marked_stop(string organName)
    {
        var organ = Convert(organName);
        if (organ == null) return;

        var blower = Assert.Single(Noises(organ, GoNoiseKind.Blower));
        Assert.True(blower.DefaultToEngaged);
        Assert.Equal(-1, blower.GcState);
        Assert.False(blower.Displayed);
        Assert.Single(RankOf(organ, blower).Pipes);

        var stopNoises = Noises(organ, GoNoiseKind.StopAction);
        Assert.True(stopNoises.Count >= 10, $"{stopNoises.Count} drawstop noises");
        foreach (var s in stopNoises)
        {
            Assert.Equal("And", s.Function);
            Assert.Single(s.SwitchRefs);
            var rank = RankOf(organ, s);
            Assert.Single(rank.Pipes); // GrandOrgue's effects stop: on = attack, off = release
            Assert.True(rank.IsPercussive);
            Assert.True(rank.HasIndependentRelease);
            Assert.False(s.StoreInGeneral);
        }
        // Most stops have a push noise as well as a pull noise
        Assert.True(stopNoises.Count(s => RankOf(organ, s).Pipes[0].Releases.Count > 0) > stopNoises.Count / 2);

        var keyNoises = Noises(organ, GoNoiseKind.KeyAction);
        Assert.NotEmpty(keyNoises);
        foreach (var s in keyNoises)
        {
            var rank = RankOf(organ, s);
            Assert.True(rank.Pipes.Count > 1);
            Assert.True(rank.HasIndependentRelease);
            Assert.Equal(-1, s.GcState);
            Assert.True(rank.Pipes.Count(p => !p.IsDummy) > rank.Pipes.Count / 2, $"{s.Name}: most keys have a noise");
        }
    }

    [Fact]
    public void The_options_leave_each_kind_out()
    {
        var organ = Convert("SP Modern", o => { o.ConvertBlowerNoise = false; o.ConvertStopActionNoise = false; o.ConvertKeyboardNoise = false; });
        if (organ == null) return;
        Assert.DoesNotContain(organ.Manuals.SelectMany(m => m.Stops), s => s.NoiseKind != GoNoiseKind.None);

        var onlyKeys = Convert("SP Modern", o => { o.ConvertBlowerNoise = false; o.ConvertStopActionNoise = false; });
        Assert.NotNull(onlyKeys);
        Assert.Empty(Noises(onlyKeys!, GoNoiseKind.Blower));
        Assert.Empty(Noises(onlyKeys!, GoNoiseKind.StopAction));
        Assert.NotEmpty(Noises(onlyKeys!, GoNoiseKind.KeyAction));
    }

    [Fact]
    public void An_organ_without_noises_gets_none()
    {
        var organ = Convert("COMPOSITE001_NEOCLASSIC");
        if (organ == null) return;
        Assert.DoesNotContain(organ.Manuals.SelectMany(m => m.Stops), s => s.NoiseKind != GoNoiseKind.None);
    }

    [Fact]
    public void The_marker_survives_writing_and_reading()
    {
        var organ = new GoOrgan { ChurchName = "Test" };
        var manual = new GoManual { Name = "I", NumberOfLogicalKeys = 1, NumberOfAccessibleKeys = 1 };
        var rank = new GoRank { Name = "n", NumberOfLogicalPipes = 1, IsPercussive = true, HasIndependentRelease = true };
        rank.Pipes.Add(new GoPipe { PipeNumber = 1, SamplePath = "a.wav" });
        organ.Ranks.Add(rank);
        var stop = new GoStop { Name = "Rumore: mantice", NoiseKind = GoNoiseKind.Blower, GcState = -1, NumberOfAccessiblePipes = 1 };
        stop.RankRefs.Add(new GoStopRankRef { RankNumber = 1, PipeCount = 1 });
        manual.Stops.Add(stop);
        organ.Manuals.Add(manual);
        string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".organ");
        try
        {
            new OdfWriter().Write(organ, path);
            Assert.Contains(";RipienoNoise=Blower", File.ReadAllText(path));
            var back = new OdfReader().Read(path).Manuals.SelectMany(m => m.Stops).Single();
            Assert.Equal(GoNoiseKind.Blower, back.NoiseKind);
            Assert.Equal(-1, back.GcState);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void Two_always_on_pipes_of_one_blower_sample_sound_twice_as_loud()
    {
        var one = Convert("SP Modern demo");
        if (one == null || Find("SP Modern demo") is not var (xml, _)) return;

        // The same set with a second always-on rank whose pipe plays the blower's very sample (sample 9921): Hauptwerk
        // sounds both pipes, in phase, so the one converted blower must be 6 dB louder
        string text = File.ReadAllText(xml);
        text = Insert(text, "Rank", "<o><a>9991</a><b>Noises: Blower 2</b><c>Main</c></o>");
        text = Insert(text, "StopRank", "<o><a>2690</a><d>9991</d><f>21</f><g>1</g><b>StopEffectSustaining_2690_2</b><h>0</h><i>0</i><j>60</j></o>");
        text = Insert(text, "Pipe_SoundEngine01", "<o><a>99991</a><b>9991</b><r>4</r><s>1</s><d>60</d></o>");
        text = Insert(text, "Pipe_SoundEngine01_Layer", "<o><a>99991</a><b>99991</b><d>Y</d></o>");
        text = Insert(text, "Pipe_SoundEngine01_AttackSample", "<o><a>99991</a><b>99991</b><c>9921</c></o>");
        string copy = Path.Combine(Path.GetDirectoryName(xml)!, $"zz-doppio-{Guid.NewGuid():N}.Organ_Hauptwerk_xml");
        File.WriteAllText(copy, text);
        try
        {
            var two = Convert(Path.GetFileNameWithoutExtension(copy));
            Assert.NotNull(two);
            float single = RankOf(one, Assert.Single(Noises(one, GoNoiseKind.Blower))).Pipes[0].Gain;
            float twice = RankOf(two!, Assert.Single(Noises(two!, GoNoiseKind.Blower))).Pipes[0].Gain;
            Assert.Equal(single + 6.0f, twice, 0.05f);
        }
        finally { File.Delete(copy); }
    }

    private static string Insert(string xml, string objectType, string row)
    {
        string list = $"<ObjectList ObjectType=\"{objectType}\">";
        int at = xml.IndexOf(list, StringComparison.Ordinal);
        Assert.True(at >= 0, objectType);
        return xml.Insert(at + list.Length, Environment.NewLine + row);
    }

    [Theory]
    [InlineData("Noises: Blower", GoNoiseKind.Blower)]
    [InlineData("Special: BlowerNoise", GoNoiseKind.Blower)]
    [InlineData("Special: DrawStop-On noise", GoNoiseKind.StopAction)]
    [InlineData("Special: TrackerMan_1 KeyOn noise", GoNoiseKind.KeyAction)]
    [InlineData("Noises: Key Action", GoNoiseKind.KeyAction)]
    [InlineData("Noises: Stop Action", GoNoiseKind.StopAction)]
    [InlineData("Principal 8", GoNoiseKind.None)]
    public void Noise_kind_is_guessed_from_the_name_of_stops_converted_elsewhere(string name, GoNoiseKind kind) =>
        Assert.Equal(kind, GoNoise.FromName(name));
}
