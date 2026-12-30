using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Ripieno.Core.Models.Go;

namespace Ripieno.Core.Parsing.Go;

/// <summary>
/// Reads a GrandOrgue .organ file into the GoOrgan model.
/// It must round-trip everything <see cref="OdfWriter"/> writes: what is not read here is
/// silently lost when the user re-saves from the editor.
/// </summary>
public class OdfReader
{
    private List<string> _warnings = new();

    public GoOrgan Read(string filePath)
    {
        var sections = ParseSections(filePath);
        var organ = new GoOrgan();
        _warnings = organ.LoadWarnings;

        if (sections.TryGetValue("_header", out var header))
            foreach (var line in header.RawLines)
                organ.HeaderComments.Add(line);

        if (sections.TryGetValue("Organ", out var organSec))
            ReadOrganSection(organ, organSec);

        foreach (var sec in GetNumberedSections(sections, "Enclosure"))
            organ.Enclosures.Add(ReadEnclosure(sec));

        foreach (var sec in GetNumberedSections(sections, "WindchestGroup"))
            organ.WindchestGroups.Add(ReadWindchest(sec));

        foreach (var sec in GetNumberedSections(sections, "Tremulant"))
            organ.Tremulants.Add(ReadTremulant(sec));

        foreach (var sec in GetNumberedSections(sections, "Switch"))
            organ.Switches.Add(ReadSwitch(sec));

        foreach (var sec in GetNumberedSections(sections, "Rank"))
            organ.Ranks.Add(ReadRank(sec));

        // Manuals: Manual000 is the pedal when HasPedals=Y; NumberOfManuals excludes it
        int numManuals = organSec?.GetInt("NumberOfManuals", 0) ?? 0;
        int first = organ.HasPedals ? 0 : 1;
        for (int i = first; i <= numManuals; i++)
        {
            if (sections.TryGetValue($"Manual{i:D3}", out var sec))
                organ.Manuals.Add(ReadManual(sec, sections));
        }
        if (organ.Manuals.Count == 0)
            foreach (var sec in GetNumberedSections(sections, "Manual"))
                organ.Manuals.Add(ReadManual(sec, sections));

        // Panels: Panel000 (main) + NumberOfPanels additional
        foreach (var sec in GetNumberedSections(sections, "Panel"))
            organ.Panels.Add(ReadPanel(sec, sections));

        foreach (var sec in GetNumberedSections(sections, "General"))
        {
            var gen = new GoGeneral
            {
                Name = sec.GetString("Name", "General"),
                Protected = sec.GetBool("Protected"),
            };
            ReadCombinationRefs(sec, "Stop", gen.StopRefs, withManual: true, numberSuffix: true);
            ReadCombinationRefs(sec, "Coupler", gen.CouplerRefs, withManual: true, numberSuffix: true);
            ReadCombinationRefs(sec, "Tremulant", gen.TremulantRefs, withManual: false, numberSuffix: true);
            ReadCombinationRefs(sec, "Switch", gen.SwitchRefs, withManual: false, numberSuffix: true);
            ReadCombinationRefs(sec, "DivisionalCoupler", gen.DivisionalCouplerRefs, withManual: false, numberSuffix: true);
            organ.Generals.Add(gen);
        }

        foreach (var sec in GetNumberedSections(sections, "DivisionalCoupler"))
        {
            var dc = new GoDivisionalCoupler
            {
                Name = sec.GetString("Name", "DC"),
                BiDirectionalCoupling = sec.GetBool("BiDirectionalCoupling"),
            };
            int n = sec.GetInt("NumberOfManuals");
            for (int i = 1; i <= n; i++) dc.ManualRefs.Add(sec.GetInt($"Manual{i:D3}"));
            organ.DivisionalCouplers.Add(dc);
        }

        foreach (var sec in GetNumberedSections(sections, "ReversiblePiston"))
            organ.ReversiblePistons.Add(new GoReversiblePiston
            {
                Name = sec.GetString("Name", "RP"),
                ObjectType = sec.GetString("ObjectType", ""),
                ObjectNumber = sec.GetInt("ObjectNumber"),
                ManualNumber = sec.GetInt("ManualNumber"),
            });

        return organ;
    }

    // ------------------------------------------------------------------ parsing

    /// <summary>
    /// An organ definition is text: a NUL byte at its start means a binary file (a .ripieno package, a WAV) handed over by
    /// mistake. Read line by line it would be held whole in memory (10 Nov 2026: a 3.5 GB package took Ripieno to 11 GB).
    /// </summary>
    private static void RefuseBinary(string filePath)
    {
        using var stream = Ripieno.Core.Io.OrganFiles.Exists(filePath) && !File.Exists(filePath)
            ? Ripieno.Core.Io.OrganFiles.OpenRead(filePath)
            : new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        Span<byte> head = stackalloc byte[4096];
        int read = stream.ReadAtLeast(head, head.Length, throwOnEndOfStream: false);
        if (head[..read].Contains((byte)0))
            throw new InvalidDataException(L.T("Non è un file di organo (.organ) ma un file binario: ") + filePath);
    }

    /// <summary>The raw [Section] key=value pairs of a .organ file, keyed by section name (case-insensitive).</summary>
    public static Dictionary<string, OdfSection> ParseSections(string filePath)
    {
        var sections = new Dictionary<string, OdfSection>(StringComparer.OrdinalIgnoreCase);
        var headerLines = new List<string>();
        OdfSection? current = null;

        Encoding encoding;
        try { encoding = Encoding.GetEncoding("iso-8859-1"); }
        catch { encoding = Encoding.UTF8; }

        RefuseBinary(filePath);
        bool firstLine = true;
        foreach (var rawLine in File.Exists(filePath) ? File.ReadLines(filePath, encoding) : Ripieno.Core.Io.OrganFiles.ReadLines(filePath, encoding))
        {
            var line = rawLine.Trim();
            if (firstLine)
            {
                // Strip a UTF-8 BOM read as ISO-8859-1 characters
                line = line.TrimStart('ï', '»', '¿', '﻿');
                firstLine = false;
            }
            if (string.IsNullOrEmpty(line)) continue;

            if (line.StartsWith(';'))
            {
                if (current == null) headerLines.Add(line);
                else current.Comments.Add(line);
                continue;
            }

            // A comment may follow the header, as wxFileConfig (GrandOrgue) allows: «[Panel001Stop001] ; Flute 32'» (12 Dec
            // 2026, Barton 3-7: read as no section at all, every stop of the panel lost its place)
            int close = line.StartsWith('[') ? line.IndexOf(']') : -1;
            if (close > 0 && (close == line.Length - 1 || line[(close + 1)..].TrimStart() is var rest && (rest.Length == 0 || rest[0] is ';' or '#')))
            {
                string sectionName = line[1..close];
                current = new OdfSection(sectionName);
                sections[sectionName] = current;
                continue;
            }

            if (current != null)
            {
                int eqIndex = line.IndexOf('=');
                if (eqIndex > 0)
                {
                    string key = line[..eqIndex].Trim();
                    string value = line[(eqIndex + 1)..].Trim();
                    current.Set(key, value);
                }
                current.RawLines.Add(rawLine);
            }
        }

        if (headerLines.Count > 0)
        {
            var headerSection = new OdfSection("_header");
            headerSection.RawLines.AddRange(headerLines);
            sections["_header"] = headerSection;
        }

        return sections;
    }

    private static IEnumerable<OdfSection> GetNumberedSections(Dictionary<string, OdfSection> sections, string prefix)
    {
        for (int i = 0; i < 1000; i++)
            if (sections.TryGetValue($"{prefix}{i:D3}", out var sec))
                yield return sec;
    }

    // ------------------------------------------------------------------ organ

    private void ReadOrganSection(GoOrgan organ, OdfSection sec)
    {
        organ.ChurchName = sec.GetString("ChurchName", "");
        organ.ChurchAddress = sec.GetString("ChurchAddress", "");
        organ.OrganBuilder = sec.GetString("OrganBuilder", "");
        organ.OrganBuildDate = sec.GetString("OrganBuildDate", "");
        organ.OrganComments = sec.GetString("OrganComments", "");
        organ.Wind = GoWind.Read(sec.Comments);
        organ.RecordingDetails = sec.GetString("RecordingDetails", "");
        organ.InfoFilename = sec.GetString("InfoFilename", "");
        organ.HasPedals = sec.GetBool("HasPedals");
        organ.Gain = sec.GetFloat("Gain");
        organ.AmplitudeLevel = sec.GetFloat("AmplitudeLevel", 100f);
        organ.PitchTuning = sec.GetFloat("PitchTuning");
        organ.PitchCorrection = sec.GetFloat("PitchCorrection");
        organ.TrackerDelay = sec.GetInt("TrackerDelay");
        organ.DivisionalsStoreIntermanualCouplers = sec.GetBool("DivisionalsStoreIntermanualCouplers", true);
        organ.DivisionalsStoreIntramanualCouplers = sec.GetBool("DivisionalsStoreIntramanualCouplers", true);
        organ.DivisionalsStoreTremulants = sec.GetBool("DivisionalsStoreTremulants", true);
        organ.GeneralsStoreDivisionalCouplers = sec.GetBool("GeneralsStoreDivisionalCouplers", true);
        organ.CombinationsStoreNonDisplayedDrawstops = sec.GetBool("CombinationsStoreNonDisplayedDrawstops", true);
    }

    // ------------------------------------------------------------------ manuals & drawstops

    private GoManual ReadManual(OdfSection sec, Dictionary<string, OdfSection> allSections)
    {
        var manual = new GoManual
        {
            Name = sec.GetString("Name", "Manual"),
            NumberOfLogicalKeys = sec.GetInt("NumberOfLogicalKeys", 61),
            FirstAccessibleKeyLogicalKeyNumber = sec.GetInt("FirstAccessibleKeyLogicalKeyNumber", 1),
            FirstAccessibleKeyMIDINoteNumber = sec.GetInt("FirstAccessibleKeyMIDINoteNumber", 36),
            NumberOfAccessibleKeys = sec.GetInt("NumberOfAccessibleKeys", 61),
            MIDIInputNumber = sec.GetInt("MIDIInputNumber", 1),
            Displayed = sec.GetBool("Displayed", false),
        };

        int numStops = sec.GetInt("NumberOfStops");
        for (int i = 1; i <= numStops; i++)
        {
            // StopNNN=<global number> -> [Stop<global>]
            string key = $"Stop{i:D3}";
            if (sec.GetString(key) == null)
            {
                _warnings.Add($"[{sec.Name}] declares NumberOfStops={numStops} but has no {key}: that stop is missing.");
                continue;
            }
            if (sec.HasUnparsableInt(key))
                _warnings.Add($"[{sec.Name}] {key}={sec.GetString(key)} is not a stop number.");
            int global = sec.GetInt(key, i);
            if (allSections.TryGetValue($"Stop{global:D3}", out var stopSec))
                manual.Stops.Add(ReadStop(stopSec));
            else
                _warnings.Add($"[{sec.Name}] {key}={global}: there is no [Stop{global:D3}] section, the stop \"{manual.Name}\" #{i} is skipped.");
        }

        int numCouplers = sec.GetInt("NumberOfCouplers");
        for (int i = 1; i <= numCouplers; i++)
        {
            int global = sec.GetInt($"Coupler{i:D3}", i);
            if (allSections.TryGetValue($"Coupler{global:D3}", out var cSec))
                manual.Couplers.Add(ReadCoupler(cSec));
        }

        int numTrem = sec.GetInt("NumberOfTremulants");
        for (int i = 1; i <= numTrem; i++) manual.TremulantRefs.Add(sec.GetInt($"Tremulant{i:D3}"));

        int numSw = sec.GetInt("NumberOfSwitches");
        for (int i = 1; i <= numSw; i++) manual.SwitchRefs.Add(sec.GetInt($"Switch{i:D3}"));

        // DivisionalNNN=<global number> -> [Divisional<global>], numbered across all the manuals
        int numDiv = sec.GetInt("NumberOfDivisionals");
        for (int i = 1; i <= numDiv; i++)
        {
            int global = sec.GetInt($"Divisional{i:D3}", i);
            if (allSections.TryGetValue($"Divisional{global:D3}", out var dSec))
            {
                var div = ReadDivisional(dSec);
                div.OdfNumber = global;
                manual.Divisionals.Add(div);
            }
        }

        foreach (var kv in sec.Values)
        {
            if (kv.Key.StartsWith("MIDIKey", StringComparison.OrdinalIgnoreCase)
                && kv.Key.Length == 10
                && int.TryParse(kv.Key[7..], out int key)
                && int.TryParse(kv.Value, out int note))
                manual.MidiKeyMap[key] = note;
        }

        return manual;
    }

    /// <summary>
    /// A divisional combination. GrandOrgue spells its element keys without the "Number" part
    /// that a general uses ("Switch001" here, "SwitchNumber001" in a general), and a negative
    /// value means the element is stored as disengaged.
    /// </summary>
    private static GoDivisional ReadDivisional(OdfSection sec)
    {
        var div = new GoDivisional
        {
            Name = sec.GetString("Name", "Divisional"),
            Protected = sec.GetBool("Protected"),
        };
        ReadCombinationRefs(sec, "Stop", div.StopRefs, withManual: false, numberSuffix: false);
        ReadCombinationRefs(sec, "Coupler", div.CouplerRefs, withManual: false, numberSuffix: false);
        ReadCombinationRefs(sec, "Tremulant", div.TremulantRefs, withManual: false, numberSuffix: false);
        ReadCombinationRefs(sec, "Switch", div.SwitchRefs, withManual: false, numberSuffix: false);
        return div;
    }

    private static void ReadCombinationRefs(OdfSection sec, string kind, List<GoGeneralRef> refs,
        bool withManual, bool numberSuffix)
    {
        // "NumberOfSwitches", not "NumberOfSwitchs": the wrong spelling emptied every cancel piston on save
        string plural = kind.EndsWith("h") ? kind + "es" : kind + "s";
        int count = sec.GetInt($"NumberOf{plural}");
        for (int i = 1; i <= count; i++)
        {
            string key = numberSuffix ? $"{kind}Number{i:D3}" : $"{kind}{i:D3}";
            int value = sec.GetInt(key);
            refs.Add(new GoGeneralRef
            {
                Index = Math.Abs(value),
                IsOn = value > 0,
                ManualIndex = withManual ? sec.GetInt($"{kind}Manual{i:D3}") : 0,
            });
        }
    }

    private static void ReadSwitchRefs(OdfSection sec, List<int> refs)
    {
        // Function=Not takes exactly one Switch001 and no SwitchCount (GODrawstop::Load)
        int count = string.Equals(sec.GetString("Function"), "Not", StringComparison.OrdinalIgnoreCase)
            ? (sec.GetString("Switch001") != null ? 1 : 0)
            : sec.GetInt("SwitchCount");
        for (int i = 1; i <= count; i++) refs.Add(sec.GetInt($"Switch{i:D3}"));
    }

    private GoStop ReadStop(OdfSection sec)
    {
        var stop = new GoStop
        {
            Name = sec.GetString("Name", "Stop"),
            Function = sec.GetString("Function", "Input"),
            DefaultToEngaged = sec.GetBool("DefaultToEngaged"),
            GcState = sec.GetInt("GCState"),
            // GODrawstop::Load: an explicit N keeps the drawstop out of generals/divisionals
            StoreInDivisional = sec.GetBool("StoreInDivisional", true),
            StoreInGeneral = sec.GetBool("StoreInGeneral", true),
            Displayed = sec.GetBool("Displayed", false),
            FirstAccessiblePipeLogicalKeyNumber = sec.GetInt("FirstAccessiblePipeLogicalKeyNumber", 1),
            NumberOfAccessiblePipes = sec.GetInt("NumberOfAccessiblePipes"),
            FirstAccessiblePipeLogicalPipeNumber = sec.GetInt("FirstAccessiblePipeLogicalPipeNumber", 1),
        };

        int numRanks = sec.GetInt("NumberOfRanks");
        for (int i = 1; i <= numRanks; i++)
        {
            stop.RankRefs.Add(new GoStopRankRef
            {
                RankNumber = sec.GetInt($"Rank{i:D3}"),
                FirstPipeNumber = sec.GetInt($"Rank{i:D3}FirstPipeNumber", 1),
                PipeCount = sec.GetInt($"Rank{i:D3}PipeCount"),
                FirstAccessibleKeyNumber = sec.GetInt($"Rank{i:D3}FirstAccessibleKeyNumber", 1),
            });
        }

        // Old-style stop with its own pipes: the [Stop] section holds the rank keys too
        if (numRanks == 0 && sec.GetString("NumberOfLogicalPipes") != null)
        {
            stop.InlineRank = ReadRank(sec);
            stop.InlineRank.Name = stop.Name;
        }

        ReadSwitchRefs(sec, stop.SwitchRefs);
        stop.SwitchCount = stop.SwitchRefs.Count;
        foreach (var comment in sec.Comments)
        {
            var kind = GoNoise.FromMarker(comment);
            if (kind != GoNoiseKind.None) { stop.NoiseKind = kind; break; }
        }
        return stop;
    }

    private GoCoupler ReadCoupler(OdfSection sec)
    {
        var c = new GoCoupler
        {
            Name = sec.GetString("Name", "Coupler"),
            Displayed = sec.GetBool("Displayed", false),
            UnisonOff = sec.GetBool("UnisonOff"),
            DestinationManual = sec.GetInt("DestinationManual"),
            DestinationKeyshift = sec.GetInt("DestinationKeyshift"),
            // GrandOrgue's defaults when the keys are absent: the coupler covers every key
            FirstMIDINoteNumber = sec.GetInt("FirstMIDINoteNumber", 0),
            NumberOfKeys = sec.GetInt("NumberOfKeys", 127),
            Function = sec.GetString("Function", "Input"),
            DefaultToEngaged = sec.GetBool("DefaultToEngaged"),
            GcState = sec.GetInt("GCState"),
            StoreInDivisional = sec.GetBool("StoreInDivisional", true),
            StoreInGeneral = sec.GetBool("StoreInGeneral", true),
            CoupleToSubsequentUnisonIntermanualCouplers = sec.GetBool("CoupleToSubsequentUnisonIntermanualCouplers"),
            CoupleToSubsequentUpwardIntermanualCouplers = sec.GetBool("CoupleToSubsequentUpwardIntermanualCouplers"),
            CoupleToSubsequentDownwardIntermanualCouplers = sec.GetBool("CoupleToSubsequentDownwardIntermanualCouplers"),
            CoupleToSubsequentUpwardIntramanualCouplers = sec.GetBool("CoupleToSubsequentUpwardIntramanualCouplers"),
            CoupleToSubsequentDownwardIntramanualCouplers = sec.GetBool("CoupleToSubsequentDownwardIntramanualCouplers"),
            CouplerType = sec.GetString("CouplerType", "Normal"),
            UnisonOffKeysOnly = sec.Comments.Any(x => x.StartsWith(GoCoupler.KeysOnlyComment, StringComparison.OrdinalIgnoreCase)),
        };
        ReadSwitchRefs(sec, c.SwitchRefs);
        return c;
    }

    private GoTremulant ReadTremulant(OdfSection sec)
    {
        var t = new GoTremulant
        {
            Name = sec.GetString("Name", "Tremulant"),
            // GrandOrgue's key is TremulantType (what OdfWriter writes); TremType is a misspelling of old files
            TremType = string.Equals(sec.GetString("TremulantType") ?? sec.GetString("TremType", "Synth"), "Wave",
                StringComparison.OrdinalIgnoreCase) ? TremulantType.Wave : TremulantType.Synth,
            Period = sec.GetInt("Period", 160),
            StartRate = sec.GetInt("StartRate", 8),
            StopRate = sec.GetInt("StopRate", 8),
            AmpModDepth = sec.GetInt("AmpModDepth", 18),
            Function = sec.GetString("Function", "Input"),
            DefaultToEngaged = sec.GetBool("DefaultToEngaged"),
            GcState = sec.GetInt("GCState"),
            StoreInDivisional = sec.GetBool("StoreInDivisional", true),
            StoreInGeneral = sec.GetBool("StoreInGeneral", true),
            Displayed = sec.GetBool("Displayed", false),
        };
        ReadSwitchRefs(sec, t.SwitchRefs);
        return t;
    }

    private GoSwitch ReadSwitch(OdfSection sec)
    {
        var s = new GoSwitch
        {
            Name = sec.GetString("Name", "Switch"),
            Function = sec.GetString("Function", "Input"),
            DefaultToEngaged = sec.GetBool("DefaultToEngaged"),
            GcState = sec.GetInt("GCState"),
            StoreInDivisional = sec.GetBool("StoreInDivisional", true),
            StoreInGeneral = sec.GetBool("StoreInGeneral", true),
            Displayed = sec.GetBool("Displayed"),
        };
        ReadSwitchRefs(sec, s.SwitchRefs);
        foreach (string comment in sec.Comments.Where(c => c.StartsWith(GoSwitch.ExcludesPrefix, StringComparison.OrdinalIgnoreCase)))
            foreach (string part in comment[GoSwitch.ExcludesPrefix.Length..].Split(',', StringSplitOptions.TrimEntries))
                if (int.TryParse(part, out int other) && other > 0 && !s.Excludes.Contains(other)) s.Excludes.Add(other);
        return s;
    }

    private GoEnclosure ReadEnclosure(OdfSection sec) => new()
    {
        Name = sec.GetString("Name", "Enclosure"),
        AmpMinimumLevel = sec.GetInt("AmpMinimumLevel", 1),
        MIDIInputNumber = sec.GetInt("MIDIInputNumber"),
    };

    private GoWindchestGroup ReadWindchest(OdfSection sec)
    {
        var wg = new GoWindchestGroup
        {
            Name = sec.GetString("Name", "Windchest"),
            Gain = sec.GetFloat("Gain"),
            AmplitudeLevel = sec.GetFloat("AmplitudeLevel", 100f),
            PitchTuning = sec.GetFloat("PitchTuning"),
            PitchCorrection = sec.GetFloat("PitchCorrection"),
            TrackerDelay = sec.GetInt("TrackerDelay"),
        };
        int numEnc = sec.GetInt("NumberOfEnclosures");
        for (int i = 1; i <= numEnc; i++) wg.EnclosureRefs.Add(sec.GetInt($"Enclosure{i:D3}"));
        int numTrem = sec.GetInt("NumberOfTremulants");
        for (int i = 1; i <= numTrem; i++) wg.TremulantRefs.Add(sec.GetInt($"Tremulant{i:D3}"));
        return wg;
    }

    // ------------------------------------------------------------------ ranks & pipes

    private GoRank ReadRank(OdfSection sec)
    {
        var rank = new GoRank
        {
            Name = sec.GetString("Name", "Rank"),
            FirstMidiNoteNumber = sec.GetInt("FirstMidiNoteNumber", 36),
            NumberOfLogicalPipes = sec.GetInt("NumberOfLogicalPipes"),
            WindchestGroupIndex = sec.GetInt("WindchestGroup", 1),
            HarmonicNumber = sec.GetInt("HarmonicNumber", 8),
            Gain = sec.GetFloat("Gain"),
            AmplitudeLevel = sec.GetFloat("AmplitudeLevel", 100f),
            PitchTuning = sec.GetFloat("PitchTuning"),
            PitchCorrection = sec.GetFloat("PitchCorrection"),
            TrackerDelay = sec.GetInt("TrackerDelay"),
            IsPercussive = sec.GetBool("Percussive"),
            HasIndependentRelease = sec.GetBool("HasIndependentRelease"),
            AcceptsRetuning = sec.GetBool("AcceptsRetuning", true),
            MinVelocityVolume = sec.GetFloat("MinVelocityVolume", 100f),
            MaxVelocityVolume = sec.GetFloat("MaxVelocityVolume", 100f),
        };

        int absentPipes = 0;
        for (int i = 1; i <= rank.NumberOfLogicalPipes; i++)
        {
            string prefix = $"Pipe{i:D3}";
            // A missing pipe is written back as DUMMY so the file stays loadable
            string path = sec.GetString(prefix) ?? "DUMMY";
            if (path.Length == 0) path = "DUMMY";
            if (sec.GetString(prefix) == null) absentPipes++;

            var pipe = new GoPipe
            {
                PipeNumber = i,
                SamplePath = path,
                PitchTuning = sec.GetFloat($"{prefix}PitchTuning"),
                PitchCorrection = sec.GetFloat($"{prefix}PitchCorrection"),
                HarmonicNumber = sec.GetInt($"{prefix}HarmonicNumber"),
                Gain = sec.GetFloat($"{prefix}Gain"),
                AmplitudeLevel = sec.GetFloat($"{prefix}AmplitudeLevel"),
                IsTremulant = sec.GetInt($"{prefix}IsTremulant"),
                MidiKeyNumber = sec.GetInt($"{prefix}MIDIKeyNumber"),
                TrackerDelay = sec.GetInt($"{prefix}TrackerDelay"),
                LoadRelease = sec.GetBool($"{prefix}LoadRelease", true),
            };

            int releases = sec.GetInt($"{prefix}ReleaseCount");
            for (int r = 1; r <= releases; r++)
            {
                string rp = $"{prefix}Release{r:D3}";
                string? relPath = sec.GetString(rp);
                if (string.IsNullOrEmpty(relPath)) continue;
                pipe.Releases.Add(new GoPipeRelease
                {
                    SamplePath = relPath,
                    IsTremulant = sec.GetInt($"{rp}IsTremulant"),
                    MaxKeyPressTime = sec.GetInt($"{rp}MaxKeyPressTime", -1),
                    ReleaseCrossfadeLength = sec.GetInt($"{rp}ReleaseCrossfadeLength"),
                });
            }

            int attacks = sec.GetInt($"{prefix}AttackCount");
            for (int a = 1; a <= attacks; a++)
            {
                string ap = $"{prefix}Attack{a:D3}";
                string? atkPath = sec.GetString(ap);
                if (string.IsNullOrEmpty(atkPath)) continue;
                pipe.Attacks.Add(new GoPipeAttack
                {
                    SamplePath = atkPath,
                    IsTremulant = sec.GetInt($"{ap}IsTremulant"),
                    AttackVelocity = sec.GetInt($"{ap}AttackVelocity"),
                    MaxKeyPressTime = sec.GetInt($"{ap}MaxKeyPressTime", -1),
                    LoopCrossfadeLength = sec.GetInt($"{ap}LoopCrossfadeLength"),
                    ReleaseCrossfadeLength = sec.GetInt($"{ap}ReleaseCrossfadeLength"),
                });
            }

            rank.Pipes.Add(pipe);
        }
        GoWind.ReadPipes(sec.Comments, rank.Pipes);
        if (absentPipes > 0)
            _warnings.Add($"[{sec.Name}] {rank.Name}: {absentPipes} of its {rank.NumberOfLogicalPipes} pipes have no PipeNNN line and are silent (treated as DUMMY).");

        return rank;
    }

    // ------------------------------------------------------------------ panels

    private GoPanel ReadPanel(OdfSection sec, Dictionary<string, OdfSection> allSections)
    {
        var panel = ReadPanelSettings(sec);
        string panelName = sec.Name; // e.g. Panel000
        panel.SourceSection = panelName;

        int numImages = sec.GetInt("NumberOfImages");
        for (int i = 1; i <= numImages; i++)
        {
            // GrandOrgue format: [Panel000Image001] sub-sections
            if (!allSections.TryGetValue($"{panelName}Image{i:D3}", out var imgSec)) continue;
            panel.Images.Add(new GoPanelImage
            {
                ImagePath = imgSec.GetString("Image", ""),
                MaskPath = imgSec.GetString("Mask"),
                PositionX = imgSec.GetInt("PositionX"),
                PositionY = imgSec.GetInt("PositionY"),
                Width = imgSec.GetInt("Width"),
                Height = imgSec.GetInt("Height"),
                TileOffsetX = imgSec.GetInt("TileOffsetX"),
                TileOffsetY = imgSec.GetInt("TileOffsetY"),
            });
        }

        int numElements = sec.GetInt("NumberOfGUIElements");
        for (int i = 1; i <= numElements; i++)
        {
            if (!allSections.TryGetValue($"{panelName}Element{i:D3}", out var elSec)) continue;
            var el = ReadPanelElement(elSec);
            if (el == null) continue;
            el.SourceSection = elSec.Name;
            panel.Elements.Add(el);
        }

        return panel;
    }

    /// <summary>
    /// The display settings of a panel ([PanelNNN], or [Organ] for the main panel of the old format), without its
    /// images and elements.
    /// </summary>
    public static GoPanel ReadPanelSettings(OdfSection sec)
    {
        return new GoPanel
        {
            Name = sec.GetString("Name", "Panel"),
            Group = sec.GetString("Group", ""),
            ScreenWidth = ReadSize(sec.GetString("DispScreenSizeHoriz"), 800, true),
            ScreenHeight = ReadSize(sec.GetString("DispScreenSizeVert"), 500, false),
            HasPedals = sec.GetBool("HasPedals"),
            DrawstopBackgroundImageNum = sec.GetInt("DispDrawstopBackgroundImageNum", 1),
            ConsoleBackgroundImageNum = sec.GetInt("DispConsoleBackgroundImageNum", 1),
            KeyHorizBackgroundImageNum = sec.GetInt("DispKeyHorizBackgroundImageNum", 1),
            KeyVertBackgroundImageNum = sec.GetInt("DispKeyVertBackgroundImageNum", 1),
            ControlLabelFont = sec.GetString("DispControlLabelFont", "Arial"),
            GroupLabelFont = sec.GetString("DispGroupLabelFont", "Arial"),
            DrawstopCols = sec.GetInt("DispDrawstopCols", 2),
            DrawstopRows = sec.GetInt("DispDrawstopRows", 4),
            ButtonCols = sec.GetInt("DispButtonCols", 10),
            ExtraDrawstopRows = sec.GetInt("DispExtraDrawstopRows"),
            ExtraDrawstopCols = sec.GetInt("DispExtraDrawstopCols"),
            ExtraButtonRows = sec.GetInt("DispExtraButtonRows"),
            DrawstopColsOffset = sec.GetBool("DispDrawstopColsOffset"),
            PairDrawstopCols = sec.GetBool("DispPairDrawstopCols"),
        };
    }

    private static readonly HashSet<string> ManualCoreKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "Type", "Manual", "PositionX", "PositionY", "Width", "Height",
    };

    /// <summary>
    /// Display keys GrandOrgue reads for a panel element that the model has no property for; kept verbatim so that
    /// saving the organ does not change what GrandOrgue draws.
    /// </summary>
    private static readonly string[] PassThroughKeys =
    {
        "MouseRadius", "DispKeyLabelOnLeft", "EnclosureStyle", "MouseAxisStart", "MouseAxisEnd",
    };

    /// <summary>The same for a Label: its plate (Image, Mask, DispImageNum) and text box are not in the model.</summary>
    private static readonly string[] LabelPassThroughKeys =
    {
        "Image", "Mask", "DispImageNum", "TextBreakWidth", "TextRectLeft", "TextRectTop", "TextRectWidth", "TextRectHeight",
    };

    /// <summary>Display keys of a keyboard: in the old format GrandOrgue reads them from the [ManualNNN] section itself.</summary>
    private static readonly Regex ManualDisplayKey = new(
        @"^(DispKeyColourInverted|DispKeyColourWooden|DispImageNum|DisplayFirstNote|DisplayKeys|DisplayKey\d{3}(Note)?|Key\d{3}\w+|(ImageOn|ImageOff|MaskOn|MaskOff|Width|Offset|YOffset|MouseRectLeft|MouseRectTop|MouseRectWidth|MouseRectHeight)_\w+)$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>Bitmap001, Mask001...: the shutter pictures of an enclosure.</summary>
    private static readonly Regex EnclosureBitmapKey = new(@"^(Bitmap|Mask)\d{3}$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>Display keys of a button, label or enclosure, as GrandOrgue reads them from the object section in the old format.</summary>
    private static readonly HashSet<string> ControlDisplayKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "DispLabelColour", "DispLabelFontSize", "DispLabelFontName", "DispLabelText", "DispKeyLabelOnLeft", "DispImageNum",
        "DisplayAsPiston", "ImageOn", "ImageOff", "MaskOn", "MaskOff", "Image", "Mask", "Width", "Height", "TileOffsetX", "TileOffsetY",
        "MouseRectLeft", "MouseRectTop", "MouseRectWidth", "MouseRectHeight", "MouseRadius", "TextRectLeft", "TextRectTop",
        "TextRectWidth", "TextRectHeight", "TextBreakWidth", "BitmapCount", "EnclosureStyle", "MouseAxisStart", "MouseAxisEnd",
    };

    /// <summary>
    /// An element of the old format, where the main panel lives in [Organ] and every stop, keyboard or label carries its
    /// own display keys: read as the [Panel000ElementNNN] that makes GrandOrgue draw the same thing, placed where
    /// GrandOrgue's layout put it (<paramref name="x"/>, <paramref name="y"/>).
    /// </summary>
    /// <param name="type">Element Type: Stop, Coupler, Manual, Label, GC, GeneralLabel...</param>
    /// <param name="manual">ODF manual number for keyboards, stops, couplers and divisionals; -1 otherwise.</param>
    /// <param name="index">The object's number (1-based, within the manual for stops, couplers and divisionals); 0 for none.</param>
    public static GoPanelElement? ReadOldFormatElement(OdfSection display, string type, int manual, int index, int x, int y)
    {
        var sec = new OdfSection(display.Name);
        bool isManual = type.Equals("Manual", StringComparison.OrdinalIgnoreCase);
        bool isLabel = type.Equals("Label", StringComparison.OrdinalIgnoreCase);
        foreach (var kv in display.Values)
        {
            bool keep = isManual
                ? ManualDisplayKey.IsMatch(kv.Key)
                : ControlDisplayKeys.Contains(kv.Key) || EnclosureBitmapKey.IsMatch(kv.Key)
                  || (isLabel && kv.Key.Equals("Name", StringComparison.OrdinalIgnoreCase));
            if (keep) sec.Set(kv.Key, kv.Value);
        }
        sec.Set("Type", type);
        if (manual >= 0) sec.Set("Manual", manual.ToString(CultureInfo.InvariantCulture));
        if (!isManual && !isLabel && index > 0) sec.Set(type, index.ToString(CultureInfo.InvariantCulture));
        sec.Set("PositionX", x.ToString(CultureInfo.InvariantCulture));
        sec.Set("PositionY", y.ToString(CultureInfo.InvariantCulture));
        return ReadPanelElement(sec);
    }

    /// <summary>GrandOrgue's label colour when the ODF names none: it depends on the element.</summary>
    internal static string DefaultLabelColour(string type) => type.ToUpperInvariant() switch
    {
        "LABEL" => "Black",
        "ENCLOSURE" => "White",
        _ => "Dark Red",
    };

    /// <summary>DispLabelFontSize: a point size or GrandOrgue's names (Small 6, Normal 7, Large 10).</summary>
    private static int ReadFontSize(OdfSection sec) => sec.GetString("DispLabelFontSize")?.Trim().ToUpperInvariant() switch
    {
        null => 7,
        "SMALL" => 6,
        "NORMAL" => 7,
        "LARGE" => 10,
        var v => int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) && n > 0 ? n : 7,
    };

    private static GoPanelElement? ReadPanelElement(OdfSection sec)
    {
        string type = sec.GetString("Type", "");
        if (string.IsNullOrEmpty(type)) return null;
        // Set, GC, General01.. are GrandOrgue's own buttons: kept as a custom type, or saving
        // the organ silently dropped them from the panel
        string? customType = Enum.TryParse<PanelElementType>(type, ignoreCase: true, out var elementType)
            ? null : type;

        var el = new GoPanelElement
        {
            ElementType = elementType,
            CustomType = customType,
            PositionX = sec.GetInt("PositionX"),
            PositionY = sec.GetInt("PositionY"),
            HasPositionX = sec.GetString("PositionX") != null,
            HasPositionY = sec.GetString("PositionY") != null,
            Width = sec.GetInt("Width"),
            Height = sec.GetInt("Height"),
            ImageOn = sec.GetString("ImageOn"),
            ImageOff = sec.GetString("ImageOff"),
            MaskOn = sec.GetString("MaskOn"),
            MaskOff = sec.GetString("MaskOff"),
            DispImageNum = sec.GetInt("DispImageNum"),
            LabelColour = sec.GetString("DispLabelColour", DefaultLabelColour(type)),
            LabelFontSize = ReadFontSize(sec),
            LabelFontName = sec.GetString("DispLabelFontName"),
            MouseRectLeft = sec.GetInt("MouseRectLeft"),
            MouseRectTop = sec.GetInt("MouseRectTop"),
            MouseRectWidth = sec.GetInt("MouseRectWidth"),
            MouseRectHeight = sec.GetInt("MouseRectHeight"),
            TextRectLeft = sec.GetInt("TextRectLeft"),
            TextRectTop = sec.GetInt("TextRectTop"),
            TextRectWidth = sec.GetInt("TextRectWidth"),
            TextRectHeight = sec.GetInt("TextRectHeight"),
            DisplayAsPiston = sec.GetBool("DisplayAsPiston"),
            TileOffsetX = sec.GetInt("TileOffsetX"),
            TileOffsetY = sec.GetInt("TileOffsetY"),
        };

        switch (customType != null ? (PanelElementType?)null : elementType)
        {
            case null:
                el.LabelText = sec.GetString("DispLabelText");
                break;
            case PanelElementType.Label:
                el.LabelText = sec.GetString("Name", "");
                foreach (var key in LabelPassThroughKeys)
                    if (sec.GetString(key) is { } value) el.ExtraSettings[key] = value;
                break;
            case PanelElementType.Manual:
                el.ManualIndex = sec.GetInt("Manual");
                // Per-key bitmaps/widths (ImageOn_C, Width_Cis, DisplayKeys, ...) are written back as is
                foreach (var kv in sec.Values)
                    if (!ManualCoreKeys.Contains(kv.Key)) el.ExtraSettings[kv.Key] = kv.Value;
                break;
            case PanelElementType.Stop:
            case PanelElementType.Coupler:
            case PanelElementType.Divisional:
                el.ManualIndex = sec.GetInt("Manual");
                el.ElementIndex = sec.GetInt(type);
                el.LabelText = sec.GetString("DispLabelText");
                break;
            default:
                el.ElementIndex = sec.GetInt(type);
                el.LabelText = sec.GetString("DispLabelText");
                break;
        }

        if (customType != null || elementType is not (PanelElementType.Manual or PanelElementType.Label))
        {
            // Written back as they are: a pre-drawn panel needs them (see OdfWriter)
            foreach (var key in PassThroughKeys)
                if (sec.GetString(key) is { } value) el.ExtraSettings[key] = value;
            // The writer only says DisplayAsPiston=Y: a General or a piston shown as a drawstop must keep its N
            if (sec.GetString("DisplayAsPiston") is { } piston && !el.DisplayAsPiston) el.ExtraSettings["DisplayAsPiston"] = piston;
            if (el.LabelText == null && sec.GetString("TextBreakWidth") is { } breakWidth) el.ExtraSettings["TextBreakWidth"] = breakWidth;
        }

        if (elementType == PanelElementType.Enclosure)
        {
            int bitmaps = sec.GetInt("BitmapCount");
            for (int b = 1; b <= bitmaps; b++)
            {
                string? bmp = sec.GetString($"Bitmap{b:D3}");
                if (!string.IsNullOrEmpty(bmp)) el.Bitmaps.Add(bmp);
                if (b == 1) el.MaskOn = sec.GetString("Mask001");
            }
        }

        return el;
    }

    /// <summary>DispScreenSize accepts a pixel count or a named size.</summary>
    private static int ReadSize(string? value, int fallback, bool horizontal)
    {
        if (string.IsNullOrEmpty(value)) return fallback;
        if (int.TryParse(value, out int n)) return n;
        return value switch
        {
            "Small" => horizontal ? 800 : 600,
            "Medium" => horizontal ? 1007 : 663,
            "Medium Large" => horizontal ? 1200 : 750,
            "Large" => horizontal ? 1400 : 800,
            _ => fallback,
        };
    }
}

public class OdfSection
{
    public string Name { get; }
    private readonly Dictionary<string, string> _values = new(StringComparer.OrdinalIgnoreCase);
    public List<string> RawLines { get; } = new();

    /// <summary>Comment lines (starting with ';') found inside the section, in order.</summary>
    public List<string> Comments { get; } = new();

    public OdfSection(string name) => Name = name;

    public void Set(string key, string value) => _values[key] = value;

    public string? GetString(string key) =>
        _values.TryGetValue(key, out var val) ? val : null;

    public string GetString(string key, string defaultValue) =>
        _values.TryGetValue(key, out var val) ? val : defaultValue;

    /// <summary>A number or flag may carry a trailing comment ("Stop001=011 ;Soubasse 16'"), as in old Hauptwerk-era files.</summary>
    private static string WithoutComment(string value)
    {
        int semicolon = value.IndexOf(';');
        return semicolon < 0 ? value : value[..semicolon].Trim();
    }

    public int GetInt(string key, int defaultValue = 0) =>
        _values.TryGetValue(key, out var val) && int.TryParse(WithoutComment(val), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var result) ? result : defaultValue;

    /// <summary>True when the key is present but its value is not a number (the default would be used silently).</summary>
    public bool HasUnparsableInt(string key) =>
        _values.TryGetValue(key, out var val)
        && !int.TryParse(WithoutComment(val), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out _);

    public float GetFloat(string key, float defaultValue = 0f) =>
        _values.TryGetValue(key, out var val) && float.TryParse(WithoutComment(val),
            NumberStyles.Float, CultureInfo.InvariantCulture, out var result) ? result : defaultValue;

    public bool GetBool(string key, bool defaultValue = false)
    {
        if (!_values.TryGetValue(key, out var val)) return defaultValue;
        val = WithoutComment(val);
        return val.Equals("Y", StringComparison.OrdinalIgnoreCase) || val == "1" || val.Equals("true", StringComparison.OrdinalIgnoreCase);
    }

    public IReadOnlyDictionary<string, string> Values => _values;
}
