namespace Ripieno.Player.Services;

/// <summary>The audio file of a recording without film (1 Dec 2026, user: the format chosen in Impostazioni › Registrazione).</summary>
public enum RecordingFormat
{
    /// <summary>The float WAV the engine's sound is written into, as it is: lossless, the largest.</summary>
    Wav,

    /// <summary>Lossless at 24 bit, about half the WAV.</summary>
    Flac,

    /// <summary>Compressed, 320 kbit/s: the smallest, opened everywhere.</summary>
    Mp3,
}

/// <summary>
/// Turns the recorded float WAV into FLAC (24 bit, lossless) or MP3 (320 kbit/s, LAME) with FFmpeg, on every system
/// (1 Dec 2026, in place of Windows' Media Foundation, which made only the MP3 and only on Windows).
/// </summary>
public static class AudioEncoder
{
    /// <summary>The file's extension for <paramref name="format"/>.</summary>
    public static string Extension(RecordingFormat format) => format switch
    {
        RecordingFormat.Flac => ".flac",
        RecordingFormat.Mp3 => ".mp3",
        _ => ".wav",
    };

    /// <summary>Encodes <paramref name="wav"/> beside itself in <paramref name="format"/> (not WAV) and returns that path.</summary>
    /// <exception cref="InvalidOperationException">FFmpeg missing or refusing (the WAV stays).</exception>
    public static string Encode(string wav, RecordingFormat format)
    {
        string target = Path.ChangeExtension(wav, Extension(format));
        string exe = Ffmpeg.Find() ?? throw new InvalidOperationException(L.T("FFmpeg non c'è: la registrazione resta in WAV."));
        if (format == RecordingFormat.Mp3 && !Ffmpeg.Has("libmp3lame"))
            throw new InvalidOperationException(L.T("Questo FFmpeg non sa scrivere MP3 (manca LAME): la registrazione resta in WAV."));
        string[] codec = format == RecordingFormat.Mp3
            ? ["-c:a", "libmp3lame", "-b:a", "320k"]
            : ["-c:a", "flac", "-sample_fmt", "s32", "-bits_per_raw_sample", "24"];
        var (code, _, errors) = Ffmpeg.Run(exe, ["-hide_banner", "-loglevel", "error", "-y", "-i", wav, .. codec, target], TimeSpan.FromHours(1));
        if (code == 0 && File.Exists(target)) return target;
        try { File.Delete(target); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        throw new InvalidOperationException(L.F("FFmpeg non ha scritto il file {0}: la registrazione resta in WAV. {1}", Extension(format), Ffmpeg.Tail(errors)));
    }
}
