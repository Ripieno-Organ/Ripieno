using System.Collections.Concurrent;
using System.Text.Json;

namespace Ripieno.Core.Synthesis;

/// <summary>What a stop folder of a synthesized organ holds instead of its WAVs: the measure and how to make the pipes.</summary>
public sealed class SynthRank
{
    /// <summary>Changes when the synthesis changes, so a cache made by an older one can be told apart.</summary>
    public int Version { get; set; } = 2;
    /// <summary>Rank name: it seeds the small differences from pipe to pipe, so the same organ comes out at every load.</summary>
    public string Name { get; set; } = "";
    /// <summary>One scale for the whole rank (only down), fixed when the organ was made.</summary>
    public double Scale { get; set; } = 1;
    /// <summary>Sounding note (MIDI) of each key's pipe, by the key's MIDI note; a key not listed sounds its own note.</summary>
    public Dictionary<int, int> Sounding { get; set; } = new();
    /// <summary>The far microphone of the stop.</summary>
    public bool Far { get; set; }
    public double Cents { get; set; }
    public double GainDb { get; set; }
    /// <summary>16 or 24.</summary>
    public int Bits { get; set; } = 16;
    /// <summary>The measure, by sounding note (empty when <see cref="MeasureFile"/> names a shared one).</summary>
    public RankMeasure Measure { get; set; } = new();
    /// <summary>A measure shared by several ranks, relative to this file's folder (gzipped JSON of a RankMeasure).</summary>
    public string? MeasureFile { get; set; }

    public int SoundingOf(int key) => Sounding.TryGetValue(key, out int s) ? s : key;

    /// <summary>GrandOrgue HarmonicNumber of the key's pipe: 8 for unison, 16 an octave up, 24 a twelfth (64 / feet).</summary>
    public int HarmonicOf(int key) => (int)Math.Round(8 * Math.Pow(2, (SoundingOf(key) - key) / 12.0));

    /// <summary>
    /// Frequency of the key's pipe: the key in equal temperament times its harmonic, so fifths and thirds of the ripieno are
    /// pure against their key as on a real organ (an equal-tempered Terza would beat 14 cents against the Principale).
    /// </summary>
    public double HzOf(int key) => 440 * Math.Pow(2, (key - 69) / 12.0) * HarmonicOf(key) / 8.0;
    public SynthOptions Options => new() { Far = Far, Cents = Cents, GainDb = GainDb };
}

/// <summary>
/// Samples of a synthesized organ (18 Nov 2026, user: «non pesare giga sul wav ma dare i dati con il codice»): the .organ names
/// WAVs as usual ("Principale 8\036.wav", "036-rilascio.wav", the number = the key), but the folder holds only
/// <see cref="FileName"/>; the import makes each WAV in memory from it, so the organ ships as a few MB and becomes an ordinary
/// cache on the user's PC. A real WAV beside it always wins.
/// </summary>
public static class SynthesizedSamples
{
    public const string FileName = "sintesi.json";
    public const string ReleaseSuffix = "-rilascio";

    private static readonly ConcurrentDictionary<string, SynthRank?> Ranks = new(StringComparer.OrdinalIgnoreCase);
    // Making a pipe gives its release too: kept here until the import asks for it
    private static readonly ConcurrentDictionary<string, byte[]> Made = new(StringComparer.OrdinalIgnoreCase);

    public static int Seed(string rankName, int key) => 7919 * key + rankName.Sum(c => c) * 31 % 100003;

    /// <summary>The description of the folder of <paramref name="wavPath"/>, the key and whether it is the release; null when not synthesized.</summary>
    private static (SynthRank Rank, int Key, bool Release)? Describe(string wavPath)
    {
        string name = Path.GetFileNameWithoutExtension(wavPath);
        if (!Path.GetExtension(wavPath).Equals(".wav", StringComparison.OrdinalIgnoreCase)) return null;
        bool release = name.EndsWith(ReleaseSuffix, StringComparison.OrdinalIgnoreCase);
        if (release) name = name[..^ReleaseSuffix.Length];
        if (name.Length != 3 || !int.TryParse(name, out int key)) return null;
        string? folder = Path.GetDirectoryName(Path.GetFullPath(wavPath));
        if (folder == null) return null;
        var rank = Ranks.GetOrAdd(folder, Load);
        if (rank == null || rank.Measure.Pipes.Count == 0) return null;
        return (rank, key, release);
    }

    private static SynthRank? Load(string folder)
    {
        string file = Path.Combine(folder, FileName);
        if (!File.Exists(file)) return null;
        try
        {
            using var stream = File.OpenRead(file);
            // The description may be gzipped (the organ ships smaller)
            Stream input = stream.ReadByte() == 0x1f ? new System.IO.Compression.GZipStream(Rewind(stream), System.IO.Compression.CompressionMode.Decompress) : Rewind(stream);
            var rank = JsonSerializer.Deserialize<SynthRank>(input);
            if (rank?.MeasureFile is { } shared)
                rank.Measure = SharedMeasures.GetOrAdd(Path.GetFullPath(Path.Combine(folder, shared)), ReadMeasure) ?? new RankMeasure();
            return rank;
        }
        catch (JsonException) { return null; }
        catch (InvalidDataException) { return null; }
    }

    private static Stream Rewind(Stream s) { s.Position = 0; return s; }

    private static readonly ConcurrentDictionary<string, RankMeasure?> SharedMeasures = new(StringComparer.OrdinalIgnoreCase);

    private static RankMeasure? ReadMeasure(string path)
    {
        if (!File.Exists(path)) return null;
        using var stream = File.OpenRead(path);
        Stream input = stream.ReadByte() == 0x1f ? new System.IO.Compression.GZipStream(Rewind(stream), System.IO.Compression.CompressionMode.Decompress) : Rewind(stream);
        return JsonSerializer.Deserialize<RankMeasure>(input);
    }

    /// <summary>Size in bytes of the WAV that would be made for <paramref name="wavPath"/>; null when it is not a synthesized one.</summary>
    public static long? Size(string wavPath)
    {
        if (File.Exists(wavPath) || Describe(wavPath) is not { } d) return null;
        int rate = d.Rank.Measure.Rate > 0 ? d.Rank.Measure.Rate : 48000;
        int sounding = d.Rank.SoundingOf(d.Key);
        var (sustain, release) = Synth.Frames(Synth.At(d.Rank.Measure, sounding), sounding, rate, Seed(d.Rank.Name, d.Key), d.Rank.Options, d.Rank.HzOf(d.Key));
        if (d.Release) return release > 0 ? Dsp.WavSize(release, 2, d.Rank.Bits, false) : null;
        return Dsp.WavSize(sustain, 2, d.Rank.Bits, true);
    }

    /// <summary>Name of the rank whose pipe <paramref name="wavPath"/> is made from data (e.g. «Grand'Organo Principale 8' Vicino»); null when not synthesized.</summary>
    public static string? RankName(string wavPath) => File.Exists(wavPath) ? null : Describe(wavPath)?.Rank.Name;

    /// <summary>Last write time of the description (UTC ticks), the date the import gives the made files.</summary>
    public static long Ticks(string wavPath) =>
        File.GetLastWriteTimeUtc(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(wavPath)) ?? "", FileName)).Ticks;

    /// <summary>The WAV for <paramref name="wavPath"/>, made now; null when it is not a synthesized one.</summary>
    public static byte[]? Make(string wavPath)
    {
        string key = Path.GetFullPath(wavPath);
        if (Made.TryRemove(key, out var ready)) return ready;
        if (File.Exists(wavPath) || Describe(wavPath) is not { } d) return null;
        var (sustain, release) = Files(d.Rank, d.Key);
        string folder = Path.GetDirectoryName(key)!;
        string sustainPath = Path.Combine(folder, $"{d.Key:000}.wav"), releasePath = Path.Combine(folder, $"{d.Key:000}{ReleaseSuffix}.wav");
        if (d.Release)
        {
            Made[sustainPath] = sustain;
            return release;
        }
        if (release != null) Made[releasePath] = release;
        return sustain;
    }

    /// <summary>The two files of one key: the sustained sample with its loop, and the release (null when the rank has none).</summary>
    public static (byte[] Sustain, byte[]? Release) Files(SynthRank rank, int key)
    {
        var voice = Voice(rank, key);
        int unity = voice.Note, seed = Seed(rank.Name, key);
        byte[] Wav(float[][] ch, (int, int)? loop, int s) => rank.Bits == 24 ? Dsp.Wav24(ch, voice.Rate, unity, loop) : Dsp.Wav16(ch, voice.Rate, unity, loop, s);
        return (Wav(voice.Sustain, (voice.LoopStart, voice.LoopEnd), seed), voice.Release.Length > 0 ? Wav(voice.Release, null, seed + 1) : null);
    }

    /// <summary>One pipe of the rank, both sides, at the rank's scale.</summary>
    public static Synth.Voice Voice(SynthRank rank, int key)
    {
        int rate = rank.Measure.Rate > 0 ? rank.Measure.Rate : 48000;
        int sounding = rank.SoundingOf(key);
        var voice = Synth.Make(Synth.At(rank.Measure, sounding), sounding, rate, Seed(rank.Name, key), rank.Options, rank.HzOf(key));
        float scale = (float)rank.Scale;
        if (scale != 1)
            foreach (var ch in voice.Sustain.Concat(voice.Release))
                for (int i = 0; i < ch.Length; i++) ch[i] *= scale;
        return voice;
    }

    /// <summary>Forgets what was read and made (a new import, or the description changed).</summary>
    public static void Forget()
    {
        Ranks.Clear();
        SharedMeasures.Clear();
        Made.Clear();
    }
}
