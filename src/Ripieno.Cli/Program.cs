using Ripieno.Core.Parsing.Hw;
using Ripieno.Conversion.Mapping;
using Ripieno.Conversion.Pipeline;

// --missing-notes=off|transpose|octave, --first-perspective and --no-pitch-align may appear anywhere; the rest are positional
var missingNotes = MissingNotesMode.Off;
bool allPerspectives = true;
bool alignRankPitch = true;
var positional = new List<string>();
foreach (var arg in args)
{
    if (arg.Equals("--first-perspective", StringComparison.OrdinalIgnoreCase))
        allPerspectives = false;
    else if (arg.Equals("--no-pitch-align", StringComparison.OrdinalIgnoreCase))
        alignRankPitch = false;
    else if (arg.StartsWith("--missing-notes=", StringComparison.OrdinalIgnoreCase))
    {
        string value = arg["--missing-notes=".Length..].ToLowerInvariant();
        missingNotes = value switch
        {
            "off" => MissingNotesMode.Off,
            "transpose" => MissingNotesMode.Transpose,
            "octave" => MissingNotesMode.OctaveRepeat,
            _ => (MissingNotesMode)(-1),
        };
        if ((int)missingNotes < 0)
        {
            Console.Error.WriteLine($"Unknown --missing-notes value '{value}' (off, transpose, octave)");
            return 1;
        }
    }
    else positional.Add(arg);
}
args = positional.ToArray();

if (args.Length < 1)
{
    Console.WriteLine("Usage: Ripieno.Cli <input.Organ_Hauptwerk_xml> [output.organ] [--missing-notes=off|transpose|octave] [--first-perspective] [--no-pitch-align]");
    Console.WriteLine("  Converts a Hauptwerk XML file to GrandOrgue ODF format.");
    Console.WriteLine("  --missing-notes: stop keys without a pipe stay silent (off, default), are transposed");
    Console.WriteLine("                   from the nearest pipe, or repeat the pipe an octave away.");
    Console.WriteLine("  --first-perspective: keep only the first microphone perspective of composite sets (default: all, like Hauptwerk).");
    Console.WriteLine("  --no-pitch-align: do not measure the samples to tune each pipe (ranks recorded at another organ pitch or temperament).");
    return 1;
}

string inputPath = args[0];
if (!File.Exists(inputPath))
{
    Console.Error.WriteLine($"File not found: {inputPath}");
    return 1;
}

string outputPath = args.Length > 1
    ? args[1]
    : Path.ChangeExtension(inputPath, ".organ");

// Find code map
string? codeMapPath = FindCodeMap(inputPath);
if (codeMapPath != null)
    Console.WriteLine($"Code map: {codeMapPath}");
else
    Console.WriteLine("WARNING: Code map not found - compressed attributes may not decode!");

var options = new ConversionOptions
{
    HwOdfPath = inputPath,
    OutputPath = outputPath,
    SampleSetBasePath = Path.GetDirectoryName(inputPath) ?? "",
    AttributeCodeMapPath = codeMapPath,
    MissingNotes = missingNotes,
    AllPerspectives = allPerspectives,
    AlignRankPitch = alignRankPitch,
};

Console.WriteLine($"Converting: {Path.GetFileName(inputPath)}");
Console.WriteLine($"Output: {outputPath}");

var pipeline = new ConversionPipeline();
var progress = new Progress<string>(msg => Console.WriteLine($"  {msg}"));

var result = await pipeline.ExecuteAsync(options, progress);

if (result.Success)
{
    Console.WriteLine();
    Console.WriteLine($"Conversion completed in {result.Duration.TotalSeconds:F1}s");
    Console.WriteLine($"  Manuals: {result.Organ!.Manuals.Count}");
    for (int i = 0; i < result.Organ.Manuals.Count; i++)
    {
        var m = result.Organ.Manuals[i];
        Console.WriteLine($"    Manual{i}: {m.Name} Keys={m.NumberOfAccessibleKeys} Stops={m.Stops.Count}");
    }
    Console.WriteLine($"  Ranks: {result.Organ.Ranks.Count}");
    foreach (var c in result.PitchCorrections)
        Console.WriteLine($"    retuned {-c.SampleOffsetCents:+0.0;-0.0} cents: {c.RankName} (samples at another organ pitch)");
    if (result.PitchAlignedPipes > 0)
        Console.WriteLine($"    {result.PitchAlignedPipes} samples tuned one by one to equal temperament (mutations stay pure)");
    int totalPipes = result.Organ.Ranks.Sum(r => r.Pipes.Count);
    int pipesWithReleases = result.Organ.Ranks.Sum(r => r.Pipes.Count(p => p.Releases.Count > 0));
    int totalReleases = result.Organ.Ranks.Sum(r => r.Pipes.Sum(p => p.Releases.Count));
    Console.WriteLine($"  Pipes: {totalPipes} (with releases: {pipesWithReleases}, total releases: {totalReleases})");
    Console.WriteLine($"  Switches: {result.Organ.Switches.Count}");
    Console.WriteLine($"  Windchests: {result.Organ.WindchestGroups.Count}");
    Console.WriteLine($"  Enclosures: {result.Organ.Enclosures.Count}");
    Console.WriteLine($"  Tremulants: {result.Organ.Tremulants.Count}");
    // The always-on noises as the set defines them and what became of them (blower level against Hauptwerk)
    foreach (var line in result.Log.Where(l => l.StartsWith("Rumore", StringComparison.Ordinal)))
        Console.WriteLine($"  {line}");

    if (result.Warnings.Count > 0)
        Console.WriteLine($"  Warnings: {result.Warnings.Count}");

    // Debug: check release matching for first musical rank
    if (result.HwGraph != null && result.Organ.Ranks.Count > 0)
    {
        Console.WriteLine($"\nFirst 10 rank names:");
        foreach (var r in result.Organ.Ranks.Take(10))
            Console.WriteLine($"  '{r.Name}' pipes={r.Pipes.Count}");

        // Check HW Rank names
        Console.WriteLine("\nFirst 5 HW Rank objects:");
        foreach (var hr in result.HwGraph!.GetObjectsByType("Rank").OrderBy(r => r.Id).Take(5))
            Console.WriteLine($"  HW Rank ID={hr.Id}, Name='{hr.GetString("Name")}', b='{hr.GetString("b")}'");

        // Check StopRank → Rank mapping for first musical stop
        Console.WriteLine("\nStopRank debug for stop '2001_Subbas 16f':");
        var hwStop = result.HwGraph.GetObjectsByType("Stop").FirstOrDefault(s =>
            (s.GetString("Name") ?? s.GetString("b") ?? "").Contains("Subbas 16f"));
        if (hwStop != null)
        {
            Console.WriteLine($"  HW Stop ID={hwStop.Id}, Name='{hwStop.GetString("Name") ?? hwStop.GetString("b")}'");
            Console.WriteLine($"  All attrs: {string.Join(", ", hwStop.Attributes.Select(a => $"{a.Key}={a.Value}"))}");
            // Check which HW Rank is the actual musical one for this stop
            int hintRankId = hwStop.GetInt("Hint_PrimaryAssociatedRankID", hwStop.GetInt("e", 0));
            Console.WriteLine($"  Hint_PrimaryAssociatedRankID: {hintRankId}");
            if (hintRankId > 0)
            {
                var hintRank = result.HwGraph.GetObject("Rank", hintRankId);
                Console.WriteLine($"  → Hint Rank: {(hintRank != null ? $"ID={hintRank.Id}, Name='{hintRank.GetString("Name")}'" : "NOT FOUND")}");
            }
            var stopRanks = result.HwGraph.GetObjectsByType("StopRank")
                .Where(sr => (sr.GetInt("StopID", sr.GetInt("a"))) == hwStop.Id).ToList();
            Console.WriteLine($"  StopRanks: {stopRanks.Count}");
            foreach (var sr in stopRanks)
            {
                int rankId = sr.GetInt("RankID", sr.GetInt("d"));
                Console.WriteLine($"    StopRank ID={sr.Id}, StopID={sr.GetInt("StopID", sr.GetInt("a"))}, RankID={rankId}");
                var hwRank = result.HwGraph.GetObject("Rank", rankId);
                Console.WriteLine($"    → HW Rank: {(hwRank != null ? $"ID={hwRank.Id}, Name='{hwRank.GetString("Name")}'" : "NOT FOUND")}");

                // Check pipes for this rank
                var pipes = result.HwGraph.GetObjectsByType("Pipe_SoundEngine01")
                    .Where(p => (p.GetInt("RankID", p.GetInt("b"))) == rankId).Take(2).ToList();
                Console.WriteLine($"    → Pipes: {pipes.Count}");
                foreach (var pipe in pipes)
                {
                    Console.WriteLine($"      Pipe ID={pipe.Id}, RankID={pipe.GetInt("RankID", pipe.GetInt("b"))}, MIDI={pipe.GetInt("NormalMIDINoteNumber", pipe.GetInt("d"))}");
                    var layers = result.HwGraph.GetObjectsByType("Pipe_SoundEngine01_Layer")
                        .Where(l => (l.GetInt("PipeID", l.GetInt("b"))) == pipe.Id).ToList();
                    Console.WriteLine($"      Layers: {layers.Count}");
                    if (layers.Count > 0)
                    {
                        var layer = layers[0];
                        var rels = result.HwGraph.GetObjectsByType("Pipe_SoundEngine01_ReleaseSample")
                            .Where(r => (r.GetInt("LayerID", r.GetInt("b"))) == layer.Id).ToList();
                        Console.WriteLine($"      Layer ID={layer.Id} → Releases: {rels.Count}");
                    }
                }
            }
        }
        var firstRank = result.Organ.Ranks.FirstOrDefault(r => !r.Name.Contains("KeyAction", StringComparison.OrdinalIgnoreCase) && !r.Name.Contains("Noise", StringComparison.OrdinalIgnoreCase) && !r.Name.Contains("Blower", StringComparison.OrdinalIgnoreCase));
        if (firstRank != null)
        {
            Console.WriteLine($"\nDebug first musical rank: {firstRank.Name}");
            Console.WriteLine($"  Pipes: {firstRank.Pipes.Count}, FirstMidi: {firstRank.FirstMidiNoteNumber}");
            var firstPipe = firstRank.Pipes.FirstOrDefault(p => !p.IsDummy);
            if (firstPipe != null)
            {
                Console.WriteLine($"  First pipe: #{firstPipe.PipeNumber} path={firstPipe.SamplePath}");
                Console.WriteLine($"  Releases: {firstPipe.Releases.Count}, LoadRelease: {firstPipe.LoadRelease}");
            }

            // Check HW data for this rank
            var hwRanks = result.HwGraph.GetObjectsByType("Rank").OrderBy(r => r.Id).ToList();
            // Find rank matching by name
            var hwRank = hwRanks.FirstOrDefault(r =>
                (r.GetString("Name") ?? r.GetString("b") ?? "").Contains(firstRank.Name.Split('_').Last()));
            if (hwRank != null)
            {
                Console.WriteLine($"  HW Rank ID: {hwRank.Id}");
                var hwPipes = result.HwGraph.GetObjectsByType("Pipe_SoundEngine01")
                    .Where(p => (p.GetInt("RankID", p.GetInt("b"))) == hwRank.Id)
                    .OrderBy(p => p.Id)
                    .Take(3).ToList();
                foreach (var hp in hwPipes)
                {
                    Console.WriteLine($"  HW Pipe ID={hp.Id}, RankID={hp.GetInt("RankID", hp.GetInt("b"))}, MIDI={hp.GetInt("NormalMIDINoteNumber", hp.GetInt("d"))}");
                    var layers = result.HwGraph.GetObjectsByType("Pipe_SoundEngine01_Layer")
                        .Where(l => (l.GetInt("PipeID", l.GetInt("b"))) == hp.Id).ToList();
                    Console.WriteLine($"    Layers: {layers.Count}");
                    if (layers.Count > 0)
                    {
                        var layer = layers[0];
                        Console.WriteLine($"    Layer ID={layer.Id}, PipeID(b)={layer.GetInt("PipeID", layer.GetInt("b"))}");
                        var rels = result.HwGraph.GetObjectsByType("Pipe_SoundEngine01_ReleaseSample")
                            .Where(r => (r.GetInt("LayerID", r.GetInt("b"))) == layer.Id).ToList();
                        Console.WriteLine($"    Releases for layer {layer.Id}: {rels.Count}");
                    }
                }
            }
        }
    }

    // Debug: show HW object counts
    if (result.HwGraph != null)
    {
        Console.WriteLine();
        Console.WriteLine("HW object counts:");
        foreach (var type in result.HwGraph.ObjectTypes.OrderBy(t => t))
        {
            int count = result.HwGraph.GetObjectCount(type);
            if (count > 0)
                Console.WriteLine($"  {type}: {count}");
        }
    }

    long fileSize = new FileInfo(outputPath).Length;
    Console.WriteLine($"\nOutput file: {fileSize / 1024}KB, {File.ReadAllLines(outputPath).Length} lines");
}
else
{
    Console.Error.WriteLine("Conversion FAILED:");
    foreach (var err in result.Errors)
        Console.Error.WriteLine($"  ERROR: {err}");
}

if (result.Warnings.Count > 0)
{
    Console.WriteLine("\nWarnings:");
    foreach (var w in result.Warnings.Take(20))
        Console.WriteLine($"  {w}");
    if (result.Warnings.Count > 20)
        Console.WriteLine($"  ... and {result.Warnings.Count - 20} more");
}

return result.Success ? 0 : 1;

static string? FindCodeMap(string inputPath)
{
    // Next to the executable first: that is the only copy a published build can count on, since
    // the sample set the input comes from has no reason to carry the dictionary.
    foreach (var beside in new[]
             {
                 Path.Combine(AppContext.BaseDirectory, "Resources", "HwObjectsAttributesDict.txt"),
                 Path.Combine(AppContext.BaseDirectory, "HwObjectsAttributesDict.txt"),
             })
        if (File.Exists(beside)) return beside;

    string? dir = Path.GetDirectoryName(inputPath);
    for (int i = 0; i < 8 && dir != null; i++)
    {
        string[] candidates =
        {
            Path.Combine(dir, "src", "Ripieno.Core", "Resources", "HwObjectsAttributesDict.txt"),
            Path.Combine(dir, "refs", "OdfEdit", "src", "resources", "HwObjectsAttributesDict.txt"),
            Path.Combine(dir, "HwObjectsAttributesDict.txt"),
        };
        foreach (var c in candidates)
            if (File.Exists(c)) return c;
        dir = Path.GetDirectoryName(dir);
    }
    return null;
}
