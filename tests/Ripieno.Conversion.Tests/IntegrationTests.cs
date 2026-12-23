using Ripieno.Core.Parsing.Hw;
using Ripieno.Conversion.Pipeline;

namespace Ripieno.Conversion.Tests;

public class IntegrationTests
{
    private static string? FindHwXmlFile()
    {
        string dir = Directory.GetCurrentDirectory();
        for (int i = 0; i < 10; i++)
        {
            string? parent = Path.GetDirectoryName(dir);
            if (parent == null) break;
            dir = parent;
            var files = Directory.GetFiles(dir, "*.Organ_Hauptwerk_xml");
            if (files.Length > 0) return files[0];
        }
        return null;
    }

    private static string? FindCodeMap()
    {
        string dir = Directory.GetCurrentDirectory();
        for (int i = 0; i < 10; i++)
        {
            string? parent = Path.GetDirectoryName(dir);
            if (parent == null) break;
            dir = parent;
            string path = Path.Combine(dir, "refs", "OdfEdit", "src", "resources", "HwObjectsAttributesDict.txt");
            if (File.Exists(path)) return path;
            path = Path.Combine(dir, "src", "Ripieno.Core", "Resources", "HwObjectsAttributesDict.txt");
            if (File.Exists(path)) return path;
        }
        return null;
    }

    [Fact]
    public void HwXmlReader_ParsesKeyboards()
    {
        string? hwXml = FindHwXmlFile();
        if (hwXml == null) return; // skip if test file not available

        string? codeMapPath = FindCodeMap();
        HwAttributeCodeMap? codeMap = null;
        if (codeMapPath != null)
            codeMap = HwAttributeCodeMap.LoadFromFile(codeMapPath);

        var reader = new HwXmlReader(codeMap);
        var graph = reader.Parse(hwXml);

        // Should have keyboards
        int kbCount = graph.GetObjectCount("Keyboard");
        Assert.True(kbCount > 0, "Should have keyboards");

        // Should have divisions
        int divCount = graph.GetObjectCount("Division");
        Assert.True(divCount > 0, "Should have divisions");

        // Should have stops
        int stopCount = graph.GetObjectCount("Stop");
        Assert.True(stopCount > 0, "Should have stops");

        // Should have pipes
        int pipeCount = graph.GetObjectCount("Pipe_SoundEngine01");
        Assert.True(pipeCount > 0, "Should have pipes");

        // Should have release samples
        int relCount = graph.GetObjectCount("Pipe_SoundEngine01_ReleaseSample");
        Assert.True(relCount > 0, $"Should have release samples, got {relCount}");

        // Keyboard names should be decoded
        var kb1 = graph.GetObject("Keyboard", 1);
        Assert.NotNull(kb1);
        string? name = kb1.GetString("Name") ?? kb1.GetString("b");
        Assert.Equal("PEDAL", name);
    }

    [Fact]
    public async Task Pipeline_ProducesManuals()
    {
        string? hwXml = FindHwXmlFile();
        if (hwXml == null) return;

        string? codeMapPath = FindCodeMap();
        string outPath = Path.GetTempFileName() + ".organ";

        try
        {
            var options = new ConversionOptions
            {
                HwOdfPath = hwXml,
                OutputPath = outPath,
                SampleSetBasePath = Path.GetDirectoryName(hwXml) ?? "",
                AttributeCodeMapPath = codeMapPath,
            };

            var pipeline = new ConversionPipeline();
            var result = await pipeline.ExecuteAsync(options);

            Assert.NotNull(result.Organ);
            Assert.True(result.Organ.Manuals.Count > 0, $"Should have manuals. Log:\n{string.Join("\n", result.Log)}");

            // Should have PEDAL
            bool hasPedal = result.Organ.Manuals.Any(m =>
                m.Name.Contains("PED", StringComparison.OrdinalIgnoreCase));
            Assert.True(hasPedal, "Should have a pedal manual");

            // Should have stops
            int totalStops = result.Organ.Manuals.Sum(m => m.Stops.Count);
            Assert.True(totalStops > 0, "Should have stops");

            // Should have ranks
            Assert.True(result.Organ.Ranks.Count > 0, "Should have ranks");

            // Log summary for debugging
            var output = new System.Text.StringBuilder();
            output.AppendLine($"Manuals: {result.Organ.Manuals.Count}");
            for (int i = 0; i < result.Organ.Manuals.Count; i++)
            {
                var m = result.Organ.Manuals[i];
                output.AppendLine($"  Manual{i}: {m.Name} Keys={m.NumberOfAccessibleKeys} MIDI={m.FirstAccessibleKeyMIDINoteNumber} Stops={m.Stops.Count}");
                foreach (var s in m.Stops.Take(3))
                    output.AppendLine($"    Stop: {s.Name} Ranks={s.RankRefs.Count}");
            }
            output.AppendLine($"Total Ranks: {result.Organ.Ranks.Count}");
            int totalPipes = result.Organ.Ranks.Sum(r => r.Pipes.Count);
            int pipesWithReleases = result.Organ.Ranks.Sum(r => r.Pipes.Count(p => p.Releases.Count > 0));
            int totalReleases = result.Organ.Ranks.Sum(r => r.Pipes.Sum(p => p.Releases.Count));
            output.AppendLine($"Total Pipes: {totalPipes}, With Releases: {pipesWithReleases}, Total Releases: {totalReleases}");

            // Debug: check ReleaseSample matching
            var graph = result.HwGraph!;
            int relSampleCount = graph.GetObjectCount("Pipe_SoundEngine01_ReleaseSample");
            int layerCount = graph.GetObjectCount("Pipe_SoundEngine01_Layer");
            int atkCount = graph.GetObjectCount("Pipe_SoundEngine01_AttackSample");
            output.AppendLine($"HW ReleaseSamples: {relSampleCount}, Layers: {layerCount}, AttackSamples: {atkCount}");

            // Check first layer and its releases
            var firstLayer = graph.GetObjectsByType("Pipe_SoundEngine01_Layer").FirstOrDefault();
            if (firstLayer != null)
            {
                output.AppendLine($"First Layer ID={firstLayer.Id}, attrs: {string.Join(", ", firstLayer.Attributes.Select(a => $"{a.Key}={a.Value}"))}");
                var matchingRels = graph.GetObjectsByType("Pipe_SoundEngine01_ReleaseSample")
                    .Where(r => r.GetInt("LayerID", r.GetInt("b")) == firstLayer.Id)
                    .ToList();
                output.AppendLine($"Releases matching first layer ID {firstLayer.Id}: {matchingRels.Count}");
                if (matchingRels.Count == 0)
                {
                    // Show first few ReleaseSamples to debug
                    var firstRels = graph.GetObjectsByType("Pipe_SoundEngine01_ReleaseSample").Take(3).ToList();
                    foreach (var r in firstRels)
                        output.AppendLine($"  ReleaseSample ID={r.Id}, attrs: {string.Join(", ", r.Attributes.Select(a => $"{a.Key}={a.Value}"))}");
                }
            }
            // Show log lines with releases found (non-zero)
            var pipeLogLines = result.Log.Where(l => (l.Contains("release samples found") && !l.Contains(": 0 release")) || l.Contains("BuildPipe #1 ")).Take(20).ToList();
            output.AppendLine($"Pipe debug log ({pipeLogLines.Count} lines):");
            foreach (var line in pipeLogLines)
                output.AppendLine($"  {line}");

            output.AppendLine($"ChurchName: {result.Organ.ChurchName}");
            output.AppendLine($"Errors: {result.Errors.Count}");
            output.AppendLine($"Warnings: {result.Warnings.Count}");

            // Write to a temp file we can check
            string logPath = Path.Combine(Path.GetTempPath(), "go_convert_test.txt");
            File.WriteAllText(logPath, output.ToString());

            // Read first 100 lines for inspection
            if (File.Exists(outPath))
            {
                var organContent = File.ReadAllLines(outPath).Take(100);
                output.AppendLine("\n--- .organ file (first 100 lines) ---");
                foreach (var line in organContent)
                    output.AppendLine(line);
            }
            File.WriteAllText(logPath, output.ToString());
        }
        finally
        {
            if (File.Exists(outPath)) File.Delete(outPath);
        }
    }

    [Fact]
    public async Task ConvertedOrgan_SurvivesOpenAndSaveUnchanged()
    {
        // Opening a converted .organ in the app and saving it used to drop the Set/GC pistons,
        // the per-key keyboard bitmaps and every cancel piston's switch list
        string? hwXml = FindHwXmlFile();
        if (hwXml == null) return;
        string? sp = Directory.GetFiles(Path.GetDirectoryName(hwXml)!, "SP Modern*.Organ_Hauptwerk_xml").FirstOrDefault();
        if (sp != null) hwXml = sp;

        string converted = Path.GetTempFileName() + ".organ";
        string saved = Path.GetTempFileName() + ".organ";
        try
        {
            var result = await new ConversionPipeline().ExecuteAsync(new ConversionOptions
            {
                HwOdfPath = hwXml,
                OutputPath = converted,
                SampleSetBasePath = Path.GetDirectoryName(hwXml) ?? "",
                AttributeCodeMapPath = FindCodeMap(),
            });
            Assert.True(result.Success);

            var organ = new Ripieno.Core.Parsing.Go.OdfReader().Read(converted);
            new Ripieno.Core.Parsing.Go.OdfWriter().Write(organ, saved);

            var before = File.ReadAllLines(converted, System.Text.Encoding.Latin1);
            var after = File.ReadAllLines(saved, System.Text.Encoding.Latin1);
            int firstDiff = Enumerable.Range(0, Math.Min(before.Length, after.Length))
                .FirstOrDefault(i => before[i] != after[i], -1);
            Assert.True(firstDiff < 0 && before.Length == after.Length,
                firstDiff < 0
                    ? $"Line count {before.Length} -> {after.Length}"
                    : $"Line {firstDiff + 1}: '{before[firstDiff]}' -> '{after[firstDiff]}'");
        }
        finally
        {
            if (File.Exists(converted)) File.Delete(converted);
            if (File.Exists(saved)) File.Delete(saved);
        }
    }
}
