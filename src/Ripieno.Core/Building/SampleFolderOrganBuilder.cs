using Ripieno.Core.Io;
using Ripieno.Core.Models.Go;
using Ripieno.Core.Parsing.Go;

namespace Ripieno.Core.Building;

/// <summary>
/// Builds a GrandOrgue organ from scanned sample folders: one windchest group per keyboard, one
/// rank per stop with a pipe for every key (DUMMY where there is no sample, as GrandOrgue requires
/// a non-empty PipeNNN for 1..NumberOfLogicalPipes), releases as PipeNNNReleaseNNN with
/// LoadRelease=N, and a Panel000 that GrandOrgue loads without warnings.
///
/// Panel000 is in the "new format" (NumberOfGUIElements present) with an explicit Type=Stop
/// element per drawstop and a Type=Manual element per keyboard, laid out here with GrandOrgue's
/// built-in bitmaps (drawstop 65x65, manual natural 12 px wide, pedal key 7 px). Manuals and stops
/// are written Displayed=N so the main panel does not draw them a second time. The legacy layout
/// (Displayed=Y) was not chosen: OdfWriter has no DispDrawstopRow/Col for stops, and without them
/// GrandOrgue piles every drawstop on row 1, column 1.
/// </summary>
public static class SampleFolderOrganBuilder
{
    private const int Margin = 16;
    private const int DrawstopCell = 72;   // built-in drawstop bitmap is 65x65
    private const int MaxDrawstopCols = 10;
    private const int ManualKeyHeight = 32;
    private const int PedalKeyHeight = 40;
    private const int KeyboardGap = 10;

    public static SampleOrganBuildResult Build(SampleOrganSpec spec)
    {
        if (spec.Manuals.Count == 0) throw new ArgumentException("Serve almeno una tastiera.", nameof(spec));
        if (string.IsNullOrWhiteSpace(spec.RootFolder)) throw new ArgumentException("Cartella dei campioni non indicata.", nameof(spec));

        var organ = new GoOrgan { ChurchName = string.IsNullOrWhiteSpace(spec.OrganName) ? "Nuovo organo" : spec.OrganName.Trim() };
        var result = new SampleOrganBuildResult { Organ = organ };
        string root = RealPathResolver.GetRealPath(Path.TrimEndingDirectorySeparator(Path.GetFullPath(spec.RootFolder)));

        // The pedal is Manual000 and comes first; the other keyboards keep the order given
        int pedal = spec.Manuals.FindIndex(m => m.IsPedal);
        for (int i = pedal + 1; i < spec.Manuals.Count; i++)
            if (spec.Manuals[i].IsPedal)
                result.Warnings.Add($"Più di una pedaliera: '{spec.Manuals[i].Name}' è trattata come manuale.");
        var order = new List<int>();
        if (pedal >= 0) order.Add(pedal);
        for (int i = 0; i < spec.Manuals.Count; i++) if (i != pedal) order.Add(i);
        organ.HasPedals = pedal >= 0;

        var organIndexOfSpec = new Dictionary<int, int>();
        foreach (int specIndex in order)
        {
            var m = spec.Manuals[specIndex];
            int organIndex = organ.Manuals.Count;
            organIndexOfSpec[specIndex] = organIndex;
            int first = Math.Clamp(m.FirstMidiNote, 0, 127);
            int keys = Math.Clamp(m.KeyCount, 1, Math.Min(192, 128 - first));
            if (keys != m.KeyCount || first != m.FirstMidiNote)
                result.Warnings.Add($"Tastiera '{m.Name}': estensione ridotta a {keys} tasti da MIDI {first}.");
            string name = string.IsNullOrWhiteSpace(m.Name) ? $"Manuale {organIndex}" : m.Name.Trim();
            organ.Manuals.Add(new GoManual
            {
                Name = name,
                NumberOfLogicalKeys = keys,
                FirstAccessibleKeyLogicalKeyNumber = 1,
                FirstAccessibleKeyMIDINoteNumber = first,
                NumberOfAccessibleKeys = keys,
                MIDIInputNumber = organ.HasPedals ? organIndex : organIndex + 1,
                Displayed = false, // drawn by its Panel000 element
            });
            organ.WindchestGroups.Add(new GoWindchestGroup { Name = name });
        }

        foreach (var stopSpec in spec.Stops)
        {
            if (!organIndexOfSpec.TryGetValue(stopSpec.ManualIndex, out int manualIndex))
            {
                result.Warnings.Add($"Registro '{stopSpec.Name ?? stopSpec.Rank.Name}': tastiera {stopSpec.ManualIndex} inesistente, ignorato.");
                continue;
            }
            AddStop(organ, manualIndex, stopSpec, spec, root, result);
        }

        organ.Panels.Add(BuildPanel(organ));
        return result;
    }

    /// <summary>
    /// Writes the organ as rootFolder\fileName (".organ" added when missing) and returns the path.
    /// The sample paths are relative to rootFolder, so it must be the folder given to Build.
    /// </summary>
    public static string Save(GoOrgan organ, string rootFolder, string fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName)) fileName = organ.ChurchName;
        foreach (char c in Ripieno.Core.Io.FileNames.Invalid) fileName = fileName.Replace(c, '_');
        if (!fileName.EndsWith(".organ", StringComparison.OrdinalIgnoreCase)) fileName += ".organ";
        string path = Path.Combine(rootFolder, fileName);
        new OdfWriter().Write(organ, path);
        return path;
    }

    // ------------------------------------------------------------------ stops and ranks

    private static void AddStop(GoOrgan organ, int manualIndex, SampleOrganStopSpec stopSpec, SampleOrganSpec spec,
        string root, SampleOrganBuildResult result)
    {
        var manual = organ.Manuals[manualIndex];
        var scanned = stopSpec.Rank;
        string rankName = scanned.FootageText.Length > 0 ? $"{scanned.Name} {scanned.FootageText}" : scanned.Name;
        string stopName = string.IsNullOrWhiteSpace(stopSpec.Name) ? rankName : stopSpec.Name.Trim();
        int first = manual.FirstAccessibleKeyMIDINoteNumber, keys = manual.NumberOfAccessibleKeys;

        var rank = new GoRank
        {
            Name = rankName,
            FirstMidiNoteNumber = first,
            NumberOfLogicalPipes = keys,
            WindchestGroupIndex = manualIndex + 1,
            HarmonicNumber = Math.Clamp(stopSpec.HarmonicNumber ?? scanned.HarmonicNumber, 1, 1024),
        };

        int dummies = 0, borrowed = 0;
        for (int k = 0; k < keys; k++)
        {
            int note = first + k;
            var pipe = PipeFor(scanned, note, spec, root, result, stopName, out bool wasBorrowed);
            pipe.PipeNumber = k + 1;
            if (pipe.IsDummy) dummies++;
            if (wasBorrowed) borrowed++;
            rank.Pipes.Add(pipe);
        }

        int outside = scanned.Notes.Keys.Count(n => n < first || n >= first + keys);
        if (outside > 0)
            result.Warnings.Add($"Registro '{stopName}': {outside} campioni fuori dall'estensione di '{manual.Name}' non usati.");
        if (dummies == keys)
            result.Warnings.Add($"Registro '{stopName}': nessun campione nell'estensione di '{manual.Name}', il registro è muto.");
        else if (dummies > 0)
            result.Warnings.Add($"Registro '{stopName}': {dummies} tasti senza campione (muti).");
        if (borrowed > 0)
            result.Warnings.Add($"Registro '{stopName}': {borrowed} tasti suonano il campione più vicino trasposto.");

        organ.Ranks.Add(rank);
        var stop = new GoStop
        {
            Name = stopName,
            FirstAccessiblePipeLogicalKeyNumber = 1,
            NumberOfAccessiblePipes = keys,
            Displayed = false, // drawn by its Panel000 element
        };
        stop.RankRefs.Add(new GoStopRankRef { RankNumber = organ.Ranks.Count, PipeCount = keys });
        manual.Stops.Add(stop);
    }

    private static GoPipe PipeFor(ScannedRank scanned, int note, SampleOrganSpec spec, string root,
        SampleOrganBuildResult result, string stopName, out bool borrowed)
    {
        borrowed = false;
        if (!scanned.Notes.TryGetValue(note, out var source) && spec.BorrowNearestSample)
        {
            source = Nearest(scanned, note, spec.MaxBorrowSemitones);
            borrowed = source != null;
        }
        if (source == null) return new GoPipe { SamplePath = "DUMMY" };

        var pipe = new GoPipe { SamplePath = RelativePath(root, source.AttackPath, result, stopName) };
        float tuning = 100f * (note - source.MidiNote);
        if (spec.CorrectDetectedPitch && source.Source == SampleNoteSource.PitchDetection && source.CentsOffset is double cents)
            tuning -= (float)cents;
        pipe.PitchTuning = (float)Math.Round(Math.Clamp(tuning, -1800f, 1800f), 2);

        if (source.ReleasePaths.Count > 0)
        {
            pipe.LoadRelease = false; // the attack file has no release of its own
            foreach (string rel in source.ReleasePaths)
                pipe.Releases.Add(new GoPipeRelease { SamplePath = RelativePath(root, rel, result, stopName) });
        }
        return pipe;
    }

    /// <summary>The closest sample within maxDistance semitones; below wins a tie (less transposition up).</summary>
    private static ScannedNote? Nearest(ScannedRank scanned, int note, int maxDistance)
    {
        for (int d = 1; d <= maxDistance; d++)
        {
            if (scanned.Notes.TryGetValue(note - d, out var below)) return below;
            if (scanned.Notes.TryGetValue(note + d, out var above)) return above;
        }
        return null;
    }

    /// <summary>Path relative to the .organ folder, on-disk spelling, backslashes (GrandOrgue style).</summary>
    private static string RelativePath(string root, string absolute, SampleOrganBuildResult result, string stopName)
    {
        string real = RealPathResolver.GetRealPath(Path.GetFullPath(absolute));
        string rel = Path.GetRelativePath(root, real).Replace('/', '\\');
        if (rel.StartsWith("..", StringComparison.Ordinal) || Path.IsPathRooted(rel))
            result.Warnings.Add($"Registro '{stopName}': il campione '{absolute}' è fuori dalla cartella dell'organo.");
        return rel;
    }

    // ------------------------------------------------------------------ panel

    /// <summary>
    /// Drawstops on top, a group of rows per keyboard (highest keyboard first), then the keyboards
    /// from the highest down to the pedal, centred. Sizes are those of GrandOrgue's own bitmaps.
    /// </summary>
    private static GoPanel BuildPanel(GoOrgan organ)
    {
        var panel = new GoPanel { Name = organ.ChurchName, HasPedals = organ.HasPedals, DrawstopCols = 2, DrawstopRows = 1 };
        var top = Enumerable.Range(0, organ.Manuals.Count).Reverse().ToList();
        int GoManualNumber(int index) => organ.HasPedals ? index : index + 1;

        int cols = Math.Clamp(organ.Manuals.Max(m => m.Stops.Count), 1, MaxDrawstopCols);
        int y = Margin;
        var stopElements = new List<GoPanelElement>();
        foreach (int mi in top)
        {
            var stops = organ.Manuals[mi].Stops;
            for (int s = 0; s < stops.Count; s++)
            {
                stopElements.Add(new GoPanelElement
                {
                    ElementType = PanelElementType.Stop,
                    ManualIndex = GoManualNumber(mi),
                    ElementIndex = s + 1,
                    PositionX = Margin + (s % cols) * DrawstopCell,
                    PositionY = y + (s / cols) * DrawstopCell,
                });
            }
            if (stops.Count > 0) y += ((stops.Count + cols - 1) / cols) * DrawstopCell;
        }

        int keyboardsWidth = organ.Manuals.Select((m, i) => KeyboardWidth(m, organ.HasPedals && i == 0)).Max();
        int width = Math.Max(800, 2 * Margin + Math.Max(cols * DrawstopCell, keyboardsWidth));
        var keyboardElements = new List<GoPanelElement>();
        y += KeyboardGap;
        foreach (int mi in top)
        {
            bool isPedal = organ.HasPedals && mi == 0;
            keyboardElements.Add(new GoPanelElement
            {
                ElementType = PanelElementType.Manual,
                ManualIndex = GoManualNumber(mi),
                PositionX = (width - KeyboardWidth(organ.Manuals[mi], isPedal)) / 2,
                PositionY = y,
            });
            y += (isPedal ? PedalKeyHeight : ManualKeyHeight) + KeyboardGap;
        }

        panel.ScreenWidth = width;
        panel.ScreenHeight = Math.Max(500, y + Margin);
        foreach (var e in keyboardElements) panel.Elements.Add(e);
        foreach (var e in stopElements) panel.Elements.Add(e);
        return panel;
    }

    /// <summary>Width GrandOrgue gives a keyboard drawn with its own bitmaps (GOGUIManual::Load).</summary>
    private static int KeyboardWidth(GoManual manual, bool isPedal)
    {
        int first = manual.FirstAccessibleKeyMIDINoteNumber, count = manual.NumberOfAccessibleKeys, width = 0;
        static bool Sharp(int n) => (n % 12) is 1 or 3 or 6 or 8 or 10;
        for (int i = 0; i < count; i++)
        {
            int n = first + i;
            if (isPedal)
                width += !Sharp(n) && (i + 1 == count || !Sharp(n + 1)) ? 14 : 7;
            else if (!Sharp(n))
                width += 12;
        }
        return width + 1;
    }
}
