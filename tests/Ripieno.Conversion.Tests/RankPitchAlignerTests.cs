using System.Text;
using Ripieno.Core.Models.Go;
using Ripieno.Conversion.Pipeline;

namespace Ripieno.Conversion.Tests;

/// <summary>
/// SP Great Baroque (27 Sept 2026): a composite of ranks recorded on eight organs, every sample
/// stated as the key of its file name. After a per-rank retuning two principals still beat on the
/// C (+23 and +4 cents): each rank kept the temperament of its own organ. Every pipe must land on
/// equal temperament, and mutations must keep their pure interval - the wide search reads a Tierce
/// as the key a major third up and a Larigot as a minor third up.
/// </summary>
public class RankPitchAlignerTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "gos-align-" + Guid.NewGuid().ToString("N"));

    public void Dispose() { try { Directory.Delete(_root, true); } catch (IOException) { } }

    private const int FirstNote = 48, Notes = 13;
    // A meantone-like temperament: cents from equal temperament for C, C#, D ... B
    private static readonly double[] Meantone = { 10, -14, 3, 20, -3, 14, -10, 7, -17, 0, 17, -7 };

    private record TestRank(string Name, string Source, double OrganCents, bool Meantone, int Harmonic, double[] Partials);

    private static readonly TestRank[] Ranks =
    {
        new("Principal 8", "Alpha", -194, true, 1, new[] { 1.0, 0.5, 0.3, 0.2 }),
        new("Octave 4", "Alpha", -194, true, 2, new[] { 1.0, 0.4, 0.2 }),
        new("Flute 8", "Alpha", -194, true, 1, new[] { 1.0, 0.1, 0.2 }),
        new("Tierce", "Alpha", -194, true, 5, new[] { 1.0, 0.2 }),
        new("Larigot", "Alpha", -194, true, 6, new[] { 1.0, 0.2 }),
        new("Principal 8 B", "Beta", 5, false, 1, new[] { 1.0, 0.6, 0.3 }),
        new("Flute 4 B", "Beta", 5, false, 2, new[] { 1.0, 0.2 }),
    };

    [Fact]
    public async Task EveryPipeLandsOnEqualTemperament_MutationsStayPure()
    {
        var organ = await Convert();

        foreach (var (spec, i) in Ranks.Select((r, i) => (r, i)))
        {
            var rank = organ.Ranks.Single(r => r.Name == spec.Name);
            Assert.Equal(Notes, rank.Pipes.Count);
            for (int n = 0; n < Notes; n++)
            {
                int note = FirstNote + n;
                // the key the sample is drawn on sounds this far from equal temperament...
                double keyCents = spec.OrganCents + (spec.Meantone ? Meantone[note % 12] : 0);
                // ...so GrandOrgue must move it back; a pure mutation keeps its interval
                Assert.InRange(rank.Pipes[n].PitchTuning + keyCents, -1.5, 1.5);
            }
        }
    }

    private async Task<GoOrgan> Convert()
    {
        string defs = Path.Combine(_root, "OrganDefinitions");
        string package = Path.Combine(_root, "OrganInstallationPackages", "000077");
        Directory.CreateDirectory(defs);

        var xml = new StringBuilder("<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<Hauptwerk FileFormat=\"Organ\" FileFormatVersion=\"4.20014\">\n");
        void List(string type, IEnumerable<string> rows) =>
            xml.Append($"<ObjectList ObjectType=\"{type}\">\n{string.Concat(rows.Select(r => $"<{type}>{r}</{type}>\n"))}</ObjectList>\n");
        static string F(params (string, object)[] fields) => string.Concat(fields.Select(f => $"<{f.Item1}>{f.Item2}</{f.Item1}>"));

        List("_General", new[] { F(("Identification_Name", "Align test"), ("OrganInfo_InstallationPackageID", 77), ("AudioEngine_BasePitchHz", 440)) });
        List("Division", new[] { F(("DivisionID", 1), ("Name", "Great"), ("InpGen_NumberOfInputs", Notes), ("InpGen_MIDINoteNumberOfFirstInput", FirstNote)) });
        List("Keyboard", new[] { F(("KeyboardID", 1), ("Name", "Great"), ("NumberOfKeys", Notes), ("FirstMIDINoteNumber", FirstNote), ("Hint_PrimaryAssociatedDivisionID", 1)) });
        List("Switch", Ranks.Select((_, i) => F(("SwitchID", i + 1), ("Name", $"S{i + 1}"))));
        List("Stop", Ranks.Select((r, i) => F(("StopID", i + 1), ("Name", r.Name), ("DivisionID", 1), ("ControllingSwitchID", i + 1))));
        List("StopRank", Ranks.Select((_, i) => F(("StopID", i + 1), ("RankID", i + 1))));
        List("Rank", Ranks.Select((r, i) => F(("RankID", i + 1), ("Name", r.Name))));

        var pipes = new List<string>(); var layers = new List<string>(); var attacks = new List<string>(); var samples = new List<string>();
        for (int i = 0; i < Ranks.Length; i++)
        {
            var spec = Ranks[i];
            for (int n = 0; n < Notes; n++)
            {
                int note = FirstNote + n, id = (i + 1) * 100 + n;
                string file = $"{spec.Source}/{i:00}_{spec.Name.Replace(' ', '_')}/{note:000}.wav";
                double keyHz = 440 * Math.Pow(2, (note - 69) / 12.0)
                               * Math.Pow(2, (spec.OrganCents + (spec.Meantone ? Meantone[note % 12] : 0)) / 1200);
                WriteTone(Path.Combine(package, file), keyHz * spec.Harmonic, spec.Partials);
                pipes.Add(F(("PipeID", id), ("RankID", i + 1), ("NormalMIDINoteNumber", note), ("Pitch_Tempered_RankBasePitch64ftHarmonicNum", 8)));
                layers.Add(F(("LayerID", id), ("PipeID", id)));
                attacks.Add(F(("UniqueID", id), ("LayerID", id), ("SampleID", id)));
                samples.Add(F(("SampleID", id), ("InstallationPackageID", 77), ("SampleFilename", file),
                    ("Pitch_SpecificationMethodCode", 3), ("Pitch_RankBasePitch64ftHarmonicNum", 8), ("Pitch_NormalMIDINoteNumber", note)));
            }
        }
        List("Pipe_SoundEngine01", pipes);
        List("Pipe_SoundEngine01_Layer", layers);
        List("Pipe_SoundEngine01_AttackSample", attacks);
        List("Sample", samples);
        xml.Append("</Hauptwerk>\n");

        string xmlPath = Path.Combine(defs, "Align test.Organ_Hauptwerk_xml");
        File.WriteAllText(xmlPath, xml.ToString());
        var result = await new ConversionPipeline().ExecuteAsync(new ConversionOptions
        {
            HwOdfPath = xmlPath,
            OutputPath = Path.Combine(defs, "Align test.organ"),
            SampleSetBasePath = _root,
            AttributeCodeMapPath = FindCodeMap(),
        });
        Assert.True(result.Organ != null, string.Join("\n", result.Errors));
        return result.Organ!;
    }

    private static string? FindCodeMap()
    {
        for (var dir = new DirectoryInfo(Directory.GetCurrentDirectory()); dir != null; dir = dir.Parent)
        {
            string map = Path.Combine(dir.FullName, "src", "Ripieno.Core", "Resources", "HwObjectsAttributesDict.txt");
            if (File.Exists(map)) return map;
        }
        return null;
    }

    /// <summary>1 s of an organ-like tone, 16-bit mono.</summary>
    private static void WriteTone(string path, double f0, double[] partials, int rate = 48000)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        int frames = rate;
        using var w = new BinaryWriter(File.Create(path));
        w.Write("RIFF"u8); w.Write(36 + frames * 2); w.Write("WAVE"u8);
        w.Write("fmt "u8); w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(rate);
        w.Write(rate * 2); w.Write((short)2); w.Write((short)16);
        w.Write("data"u8); w.Write(frames * 2);
        for (int t = 0; t < frames; t++)
        {
            double v = 0;
            for (int k = 0; k < partials.Length && f0 * (k + 1) < rate / 2.0; k++)
                v += partials[k] * Math.Sin(2 * Math.PI * f0 * (k + 1) * t / rate + k);
            w.Write((short)Math.Clamp(v * 6000, short.MinValue, short.MaxValue));
        }
    }
}
