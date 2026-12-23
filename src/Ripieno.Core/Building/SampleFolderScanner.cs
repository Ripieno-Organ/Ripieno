using Ripieno.Core.Audio;

namespace Ripieno.Core.Building;

/// <summary>
/// Finds the ranks of a folder of WAV samples: every folder that directly holds .wav files is a
/// rank, its release subfolder (rel, release, releases, rilascio) belongs to it.
///
/// The note of each file comes, in order, from its name (<see cref="SampleNaming.ParseMidiNote"/>),
/// from the smpl chunk's unity note, or from the measured pitch. The last two give the SOUNDING
/// pitch (as GrandOrgue reads them: GOSoundingPipe adds log2(HarmonicNumber/8) octaves to the key),
/// so they are moved down by the rank's footage to the key the pipe is drawn on: a 4' C3 sample is
/// key C2. A folder without footage is taken as 8'.
/// </summary>
public class SampleFolderScanner
{
    private static readonly HashSet<string> GenericFolderNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "attack", "attacks", "attacco", "attacchi", "sustain", "sustains", "pipe", "pipes",
        "canne", "samples", "campioni", "wav", "wave", "waves", "main", "dry",
    };

    private readonly WavMetadataReader _metadata = new();
    private readonly UnknownPitchEstimator _estimator = new();

    public SampleFolderScanResult Scan(string rootFolder, SampleFolderScanOptions? options = null,
        IProgress<string>? progress = null, CancellationToken ct = default)
    {
        options ??= new SampleFolderScanOptions();
        string root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(rootFolder));
        var result = new SampleFolderScanResult { RootFolder = root };
        if (!Directory.Exists(root))
        {
            result.Warnings.Add($"La cartella '{rootFolder}' non esiste.");
            return result;
        }

        var wavFolders = new List<(string Dir, List<string> Files)>();
        foreach (string dir in AllFolders(root, result))
        {
            var files = WavFiles(dir);
            if (files.Count > 0) wavFolders.Add((dir, files));
        }

        var attackFolders = wavFolders.Where(f => !SampleNaming.IsReleaseFolderName(Path.GetFileName(f.Dir))).ToList();
        var ranksByFolder = new Dictionary<string, ScannedRank>(StringComparer.OrdinalIgnoreCase);
        foreach (var (dir, files) in attackFolders)
        {
            ct.ThrowIfCancellationRequested();
            progress?.Report($"Analisi di {Relative(root, dir)}");
            var rank = NewRank(root, dir);
            ReadAttackFolder(rank, files, options);
            ranksByFolder[dir] = rank;
            result.Ranks.Add(rank);
        }

        foreach (var (dir, files) in wavFolders.Where(f => SampleNaming.IsReleaseFolderName(Path.GetFileName(f.Dir))))
        {
            var owner = ReleaseOwner(dir, ranksByFolder);
            if (owner == null)
            {
                result.Warnings.Add($"La cartella di rilasci '{Relative(root, dir)}' non accompagna nessuna cartella di attacchi: ignorata.");
                continue;
            }
            foreach (string file in files) AddReleaseCandidate(owner, file, options);
        }

        foreach (var rank in result.Ranks)
        {
            ct.ThrowIfCancellationRequested();
            if (options.DetectPitch && rank.PendingFiles.Count > 0)
                DetectPending(rank, options, progress, ct);
            Finish(rank, options);
        }

        result.Ranks.Sort((a, b) => string.Compare(a.RelativeFolder, b.RelativeFolder, StringComparison.OrdinalIgnoreCase));
        return result;
    }

    /// <summary>
    /// Measures the pitch of the files of a rank whose note is still unknown (the scan ran with
    /// <see cref="SampleFolderScanOptions.DetectPitch"/> off) and maps their releases. Returns how
    /// many files got a note.
    /// </summary>
    public int ResolvePendingByPitch(ScannedRank rank, SampleFolderScanOptions? options = null,
        IProgress<string>? progress = null, CancellationToken ct = default)
    {
        options ??= new SampleFolderScanOptions();
        int before = rank.Notes.Count;
        rank.Warnings.RemoveAll(w => w.StartsWith(PendingWarningPrefix, StringComparison.Ordinal));
        DetectPending(rank, options, progress, ct);
        Finish(rank, options);
        return rank.Notes.Count - before;
    }

    // ------------------------------------------------------------------ folders

    private static IEnumerable<string> AllFolders(string root, SampleFolderScanResult result)
    {
        var stack = new Stack<string>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            string dir = stack.Pop();
            yield return dir;
            string[] children;
            try { children = Directory.GetDirectories(dir); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                result.Warnings.Add($"Cartella non leggibile: {dir} ({e.Message})");
                continue;
            }
            foreach (string child in children.OrderByDescending(c => c, StringComparer.OrdinalIgnoreCase))
                stack.Push(child);
        }
    }

    private static List<string> WavFiles(string dir)
    {
        try
        {
            return Directory.EnumerateFiles(dir)
                .Where(f => string.Equals(Path.GetExtension(f), ".wav", StringComparison.OrdinalIgnoreCase))
                .OrderBy(f => Path.GetFileName(f), StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return new List<string>(); }
    }

    private static string Relative(string root, string path)
    {
        string rel = Path.GetRelativePath(root, path).Replace('/', '\\');
        return rel;
    }

    private static ScannedRank NewRank(string root, string dir)
    {
        // "Principale 8'/attack": the generic folder takes the name of its parent
        string nameFolder = Path.GetFileName(dir);
        if (GenericFolderNames.Contains(nameFolder) && !string.Equals(Path.GetFullPath(dir), root, StringComparison.OrdinalIgnoreCase))
            nameFolder = Path.GetFileName(Path.GetDirectoryName(dir)) ?? nameFolder;

        var rank = new ScannedRank { FolderPath = dir, RelativeFolder = Relative(root, dir) };
        if (SampleNaming.TryParseFootage(nameFolder, out double feet, out string text, out string rest))
        {
            rank.Footage = feet;
            rank.FootageText = text;
            rank.Name = SampleNaming.CleanName(rest);
        }
        else
        {
            rank.Name = SampleNaming.CleanName(nameFolder);
        }
        if (rank.Name.Length == 0) rank.Name = SampleNaming.CleanName(nameFolder);
        if (rank.Name.Length == 0) rank.Name = "Registro";
        return rank;
    }

    /// <summary>The rank a release folder belongs to: its parent, or the parent's only attack subfolder.</summary>
    private static ScannedRank? ReleaseOwner(string releaseDir, Dictionary<string, ScannedRank> ranksByFolder)
    {
        string? parent = Path.GetDirectoryName(releaseDir);
        if (parent == null) return null;
        if (ranksByFolder.TryGetValue(parent, out var rank)) return rank;
        var siblings = ranksByFolder
            .Where(kv => string.Equals(Path.GetDirectoryName(kv.Key), parent, StringComparison.OrdinalIgnoreCase))
            .Select(kv => kv.Value)
            .ToList();
        return siblings.Count == 1 ? siblings[0] : null;
    }

    // ------------------------------------------------------------------ files

    private const string PendingWarningPrefix = "Nota da misurare: ";

    private void ReadAttackFolder(ScannedRank rank, List<string> files, SampleFolderScanOptions options)
    {
        var fromSmpl = new List<(string File, int Unity, double Fraction)>();
        foreach (string file in files)
        {
            string stem = Path.GetFileNameWithoutExtension(file);
            if (SampleNaming.TryStripReleaseMarker(stem, out _))
            {
                AddReleaseCandidate(rank, file, options);
                continue;
            }

            int? note = SampleNaming.ParseMidiNote(stem);
            if (note != null)
            {
                AddNote(rank, new ScannedNote { MidiNote = note.Value, AttackPath = file, Source = SampleNoteSource.FileName });
                continue;
            }

            var meta = options.UseWavUnityNote ? _metadata.ReadMetadata(file) : null;
            if (meta != null && meta.MidiUnityNote is > 0 and <= 127)
                fromSmpl.Add((file, meta.MidiUnityNote, meta.MidiPitchFraction));
            else
                rank.PendingFiles.Add(file);
        }

        // Editors that write 60 in every file: a unity note shared by the whole folder says nothing
        if (fromSmpl.Count >= 3 && fromSmpl.Select(s => s.Unity).Distinct().Count() == 1)
        {
            rank.Warnings.Add($"Tutti i file senza nota nel nome hanno la stessa nota MIDI nel chunk smpl ({fromSmpl[0].Unity}): valore ignorato.");
            rank.PendingFiles.AddRange(fromSmpl.Select(s => s.File));
            fromSmpl.Clear();
        }

        foreach (var (file, unity, fraction) in fromSmpl)
        {
            var (key, cents) = KeyFromSounding(unity + fraction / 100.0, rank);
            if (key is < 0 or > 127) { rank.PendingFiles.Add(file); continue; }
            AddNote(rank, new ScannedNote { MidiNote = key, AttackPath = file, Source = SampleNoteSource.WavUnityNote, CentsOffset = cents });
        }
        rank.PendingFiles.Sort(StringComparer.OrdinalIgnoreCase);
    }

    private void AddReleaseCandidate(ScannedRank rank, string file, SampleFolderScanOptions options)
    {
        string stem = Path.GetFileNameWithoutExtension(file);
        SampleNaming.TryStripReleaseMarker(stem, out string bare);
        int? note = SampleNaming.ParseMidiNote(bare);
        if (note == null && options.UseWavUnityNote)
        {
            var meta = _metadata.ReadMetadata(file);
            if (meta != null && meta.MidiUnityNote is > 0 and <= 127)
            {
                var (key, _) = KeyFromSounding(meta.MidiUnityNote + meta.MidiPitchFraction / 100.0, rank);
                if (key is >= 0 and <= 127) note = key;
            }
        }
        rank.Releases.Add(new ReleaseCandidate { Path = file, StemKey = SampleNaming.StemKey(bare), Note = note });
    }

    private static void AddNote(ScannedRank rank, ScannedNote note)
    {
        if (rank.Notes.TryGetValue(note.MidiNote, out var existing))
        {
            rank.Warnings.Add($"Nota {SampleNaming.FormatNote(note.MidiNote)} ({note.MidiNote}): '{Path.GetFileName(note.AttackPath)}' " +
                $"doppione di '{Path.GetFileName(existing.AttackPath)}', ignorato.");
            return;
        }
        rank.Notes[note.MidiNote] = note;
    }

    private void DetectPending(ScannedRank rank, SampleFolderScanOptions options, IProgress<string>? progress, CancellationToken ct)
    {
        var still = new List<string>();
        foreach (string file in rank.PendingFiles)
        {
            ct.ThrowIfCancellationRequested();
            progress?.Report($"Misura dell'intonazione: {Path.GetFileName(file)}");
            double? hz = _estimator.Estimate(file);
            if (hz == null || hz <= 0) { still.Add(file); continue; }
            double sounding = 69 + 12 * Math.Log2(hz.Value / options.ReferencePitchHz);
            var (key, cents) = KeyFromSounding(sounding, rank);
            if (key is < 0 or > 127) { still.Add(file); continue; }
            AddNote(rank, new ScannedNote
            {
                MidiNote = key, AttackPath = file, Source = SampleNoteSource.PitchDetection,
                CentsOffset = cents, DetectedHz = hz,
            });
        }
        rank.PendingFiles.Clear();
        rank.PendingFiles.AddRange(still);
    }

    /// <summary>
    /// The key a sounding pitch (fractional MIDI note) belongs to, and how many cents it is off the
    /// key's ideal pitch: 12·log2(8/feet) semitones above it (a pure interval for a mutation).
    /// </summary>
    private static (int Key, double Cents) KeyFromSounding(double soundingMidi, ScannedRank rank)
    {
        double keyExact = soundingMidi - SampleNaming.SoundingOffsetSemitones(rank.Footage ?? 8);
        int key = (int)Math.Round(keyExact, MidpointRounding.AwayFromZero);
        return (key, Math.Round((keyExact - key) * 100, 2));
    }

    /// <summary>Pairs the releases with their attacks and writes the summary warnings.</summary>
    private static void Finish(ScannedRank rank, SampleFolderScanOptions options)
    {
        var noteByStem = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var n in rank.Notes.Values)
            noteByStem.TryAdd(SampleNaming.StemKey(Path.GetFileNameWithoutExtension(n.AttackPath)), n.MidiNote);

        foreach (var rel in rank.Releases.Where(r => !r.Attached))
        {
            int? note = noteByStem.TryGetValue(rel.StemKey, out int byName) ? byName : rel.Note;
            if (note == null || !rank.Notes.TryGetValue(note.Value, out var target)) continue;
            rel.Attached = true;
            if (target.ReleasePaths.Count > 0)
            {
                rank.Warnings.Add($"Nota {SampleNaming.FormatNote(note.Value)} ({note.Value}): rilascio '{Path.GetFileName(rel.Path)}' " +
                    $"doppione di '{Path.GetFileName(target.ReleasePaths[0])}', ignorato.");
                continue;
            }
            target.ReleasePaths.Add(rel.Path);
        }

        rank.Warnings.RemoveAll(w => w.StartsWith(PendingWarningPrefix, StringComparison.Ordinal)
            || w.StartsWith(OrphanReleasePrefix, StringComparison.Ordinal)
            || w.StartsWith(GapsPrefix, StringComparison.Ordinal));
        if (rank.PendingFiles.Count > 0)
        {
            rank.Warnings.Add(PendingWarningPrefix + (options.DetectPitch
                ? $"{rank.PendingFiles.Count} file senza nota riconoscibile (rinominarli, es. 036-c.wav): " + Names(rank.PendingFiles)
                : $"{rank.PendingFiles.Count} file senza nota nel nome: misurare l'intonazione per assegnarli."));
        }
        var orphans = rank.Releases.Where(r => !r.Attached).Select(r => r.Path).ToList();
        // A release still waiting for a pending attack is not an orphan yet
        if (orphans.Count > 0 && rank.PendingFiles.Count == 0)
            rank.Warnings.Add(OrphanReleasePrefix + Names(orphans));
        var gaps = rank.Gaps;
        if (gaps.Count > 0)
            rank.Warnings.Add(GapsPrefix + string.Join(", ", gaps.Select(g => $"{SampleNaming.FormatNote(g)} ({g})")));
    }

    private const string OrphanReleasePrefix = "Rilasci senza attacco della stessa nota, ignorati: ";
    private const string GapsPrefix = "Note mancanti nell'estensione: ";

    private static string Names(IEnumerable<string> paths)
    {
        var names = paths.Select(Path.GetFileName).ToList();
        return names.Count <= 8 ? string.Join(", ", names) : string.Join(", ", names.Take(8)) + $" e altri {names.Count - 8}";
    }
}
