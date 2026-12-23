using Ripieno.Core.Models.Go;
using Ripieno.Core.Models.Hw;
using Ripieno.Conversion.Mapping;
using Ripieno.Conversion.Pipeline;

namespace Ripieno.Conversion.Steps;

public class BuildManualsStep : IConversionStep
{
    public string Name => "Build Manuals";

    public Task ExecuteAsync(ConversionContext context, IProgress<string>? progress, CancellationToken ct)
    {
        var keyboards = context.HwGraph.GetObjectsByType("Keyboard")
            .OrderBy(k => k.Id)
            .ToList();

        if (keyboards.Count == 0)
        {
            context.LogWarning("No keyboards found in HW ODF");
            context.LogInfo($"Available object types: {string.Join(", ", context.HwGraph.ObjectTypes)}");
            context.LogInfo($"Total objects: {context.HwGraph.TotalObjectCount}");
            return Task.CompletedTask;
        }

        context.LogInfo($"Found {keyboards.Count} total keyboard objects");

        // Read keyboard properties using both compressed and uncompressed attribute names
        var kbInfos = keyboards.Select(k => new KeyboardInfo
        {
            Keyboard = k,
            // Try full name first, then compressed code
            AsgnCode = k.GetInt("DefaultInputOutputKeyboardAsgnCode", k.GetInt("d")),
            Name = k.GetString("Name") ?? k.GetString("b") ?? $"Keyboard {k.Id}",
            ShortName = k.GetString("ShortName") ?? k.GetString("c") ?? "",
            NumKeys = k.GetInt("NumberOfKeys", k.GetInt("h", 61)),
            FirstMidi = k.GetInt("FirstMIDINoteNumber", k.GetInt("i", 36)),
        }).ToList();

        // Log all keyboards for debugging
        foreach (var kb in kbInfos)
            context.LogInfo($"  Keyboard ID={kb.Keyboard.Id}: Name='{kb.Name}', AsgnCode={kb.AsgnCode}, Keys={kb.NumKeys}, FirstMidi={kb.FirstMidi}");

        // Filter: only keep keyboards with assignment codes 1-6 (real playable keyboards)
        // Skip Input/Output keyboards (typically ID >= 65) unless they have valid assignment codes
        var playableKeyboards = kbInfos
            .Where(k => k.AsgnCode >= 1 && k.AsgnCode <= 6)
            .OrderBy(k => k.AsgnCode)
            .ToList();

        // If no keyboards have assignment codes, try to use all keyboards with ID < 20
        if (playableKeyboards.Count == 0)
        {
            context.LogWarning("No keyboards with valid assignment codes found, using heuristic");
            playableKeyboards = kbInfos
                .Where(k => k.Keyboard.Id < 20) // small IDs are typically real keyboards
                .OrderBy(k => k.Keyboard.Id)
                .ToList();
        }

        if (playableKeyboards.Count == 0)
        {
            context.LogError("Could not identify any playable keyboards!");
            return Task.CompletedTask;
        }

        context.LogInfo($"Using {playableKeyboards.Count} playable keyboards");

        bool hasPedal = playableKeyboards.Any(k =>
            k.AsgnCode == 1 ||
            k.Name.Contains("Ped", StringComparison.OrdinalIgnoreCase));
        context.GoOrgan.HasPedals = hasPedal;

        int goManualIndex = 0;
        var boards = new Dictionary<int, (int Manual, bool Pedal, int First, int Count)>();
        var owners = DivisionOwners(context, playableKeyboards.Select(k => k.Keyboard).ToList());

        foreach (var kb in playableKeyboards)
        {
            bool isPedal = kb.AsgnCode == 1 ||
                (kb.AsgnCode == 0 && kb.Name.Contains("Ped", StringComparison.OrdinalIgnoreCase));

            // Get corresponding Division(s) - match by keyboard's Hint_PrimaryAssociatedDivisionID (x) or by same ID
            int hintDivId = kb.Keyboard.GetInt("Hint_PrimaryAssociatedDivisionID", kb.Keyboard.GetInt("x"));
            var divisions = context.HwGraph.GetObjectsByType("Division")
                .Where(d => d.Id == (hintDivId > 0 ? hintDivId : kb.Keyboard.Id))
                .ToList();

            int firstMidi = kb.FirstMidi > 0 ? kb.FirstMidi : 36;
            int numKeys = kb.NumKeys > 0 ? kb.NumKeys : 61;

            if (isPedal && numKeys > 32) numKeys = 32;

            // Use short name if more meaningful, otherwise full name
            string displayName = kb.ShortName.Length > 0 && kb.ShortName.Length < kb.Name.Length
                ? kb.ShortName
                : kb.Name;
            // Clean up common prefixes
            if (displayName.StartsWith("CustPg")) displayName = kb.Name;

            var manual = new GoManual
            {
                Name = displayName,
                NumberOfLogicalKeys = numKeys,
                FirstAccessibleKeyLogicalKeyNumber = 1,
                FirstAccessibleKeyMIDINoteNumber = firstMidi,
                NumberOfAccessibleKeys = numKeys,
                MIDIInputNumber = isPedal ? 0 : (hasPedal ? goManualIndex : goManualIndex + 1),
                Displayed = true,
            };

            context.GoOrgan.Manuals.Add(manual);
            context.IdMapper.MapObject(
                IdMapper.MakeHwUid("Keyboard", kb.Keyboard.Id),
                $"Manual{goManualIndex:D3}",
                goManualIndex);

            foreach (var div in divisions.Where(d => !owners.TryGetValue(d.Id, out int owner) || owner == kb.Keyboard.Id))
            {
                context.IdMapper.MapObject(
                    IdMapper.MakeHwUid("Division", div.Id),
                    $"Manual{goManualIndex:D3}",
                    goManualIndex);
            }

            context.LogInfo($"  -> Manual{goManualIndex:D3}: '{manual.Name}' MIDI {firstMidi}-{firstMidi + numKeys - 1} ({(isPedal ? "Pedal" : "Manual")})");
            boards[kb.Keyboard.Id] = (goManualIndex, isPedal, firstMidi, numKeys);
            goManualIndex++;
        }

        MapKeyActionDivisions(context, boards);
        return Task.CompletedTask;
    }

    /// <summary>
    /// The keyboard a division belongs to when several playable keyboards point at it (Costa Serina and Serina Annunciata:
    /// the manual and the «Terza mano», 18 Dec 2026: the last one won, so every stop stood on the third-hand keyboard and
    /// the real one reached them only through the short-octave couplers). The owner plays the division with no switch in
    /// between, on the most keys; failing that, the first keyboard.
    /// </summary>
    private static Dictionary<int, int> DivisionOwners(ConversionContext context, IReadOnlyList<HwObject> keyboards)
    {
        int Hint(HwObject k) { int h = k.GetInt("Hint_PrimaryAssociatedDivisionID", k.GetInt("x")); return h > 0 ? h : k.Id; }
        var fixedKeys = new Dictionary<(int Keyboard, int Division), int>();
        foreach (var ka in context.HwGraph.GetObjectsByType("KeyAction"))
        {
            if (HwDisplayResolver.A(ka, "ConditionSwitchID", "f") > 0 || HwDisplayResolver.B(ka, "DestIsKeyboardNotDivision", "b")) continue;
            var key = (HwDisplayResolver.A(ka, "SourceKeyboardID", "a"), HwDisplayResolver.A(ka, "DestDivisionID", "d"));
            fixedKeys[key] = fixedKeys.GetValueOrDefault(key) + HwDisplayResolver.A(ka, "NumberOfKeys", "m", 61);
        }
        var owners = new Dictionary<int, int>();
        foreach (var group in keyboards.GroupBy(Hint).Where(g => g.Count() > 1))
            owners[group.Key] = group.OrderByDescending(k => fixedKeys.GetValueOrDefault((k.Id, group.Key))).First().Id;
        return owners;
    }

    /// <summary>
    /// Divisions with no keyboard of their own, fed from one by KeyActions (8 Nov 2026, Kaufmann TruhenOrgel: the stops of the
    /// bass half and of the treble half of the manual stand in divisions 5-8, so every one of them was dropped as "unknown
    /// Division"): each goes to the manual of the keyboard that feeds it, limited to the keys that feed it. Where two such
    /// halves overlap (the keys of a split that moves), the upper half keeps the overlap, so no key sounds both.
    /// </summary>
    private static void MapKeyActionDivisions(ConversionContext context, Dictionary<int, (int Manual, bool Pedal, int First, int Count)> boards)
    {
        var feeds = new Dictionary<int, List<(int Keyboard, int First, int Last)>>();
        foreach (var ka in context.HwGraph.GetObjectsByType("KeyAction").OrderBy(k => k.Id))
        {
            int division = HwDisplayResolver.A(ka, "DestDivisionID", "d");
            if (division <= 0 || context.IdMapper.GetGoIndex(IdMapper.MakeHwUid("Division", division)) >= 0) continue;
            if (HwDisplayResolver.B(ka, "DestIsKeyboardNotDivision", "b")) continue;
            if (!boards.TryGetValue(HwDisplayResolver.A(ka, "SourceKeyboardID", "a"), out var board)) continue;
            int first = HwDisplayResolver.A(ka, "MIDINoteNumOfFirstSourceKey", "l", board.First);
            int count = HwDisplayResolver.A(ka, "NumberOfKeys", "m", board.Count);
            if (count <= 0) continue;
            if (!feeds.TryGetValue(division, out var list)) feeds[division] = list = new();
            list.Add((HwDisplayResolver.A(ka, "SourceKeyboardID", "a"), first, first + count - 1));
        }

        var placed = new List<(int Division, int Manual, int First, int Last)>();
        foreach (var (division, list) in feeds.OrderBy(f => f.Key))
        {
            // a manual before a pedalboard (the pedals only borrow the stops), then the keyboard that feeds most keys
            var keyboard = list.GroupBy(f => f.Keyboard)
                .OrderBy(g => boards[g.Key].Pedal).ThenByDescending(g => g.Sum(f => f.Last - f.First + 1)).First();
            int manual = boards[keyboard.Key].Manual;
            placed.Add((division, manual, keyboard.Min(f => f.First), keyboard.Max(f => f.Last)));
        }
        for (int i = 0; i < placed.Count; i++)
        {
            var p = placed[i];
            foreach (var other in placed)
                if (other.Manual == p.Manual && other.First > p.First && other.First <= p.Last) p.Last = other.First - 1;
            placed[i] = p;
            context.IdMapper.MapObject(IdMapper.MakeHwUid("Division", p.Division), $"Manual{p.Manual:D3}", p.Manual);
            context.DivisionKeyRanges[p.Division] = (p.First, p.Last);
            context.LogInfo($"  -> Division {p.Division} plays on Manual{p.Manual:D3}, keys {p.First}-{p.Last} (fed by key actions)");
        }
    }

    private class KeyboardInfo
    {
        public HwObject Keyboard { get; set; } = null!;
        public int AsgnCode { get; set; }
        public string Name { get; set; } = "";
        public string ShortName { get; set; } = "";
        public int NumKeys { get; set; }
        public int FirstMidi { get; set; }
    }
}
