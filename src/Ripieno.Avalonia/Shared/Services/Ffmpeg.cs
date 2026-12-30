using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace Ripieno.Player.Services;

/// <summary>
/// FFmpeg, the program that makes the recordings' files on every system (1 Dec 2026, user: «fallo con ffmpeg su tutti i
/// sistemi … se manca lo scarica al momento da solo ripieno»): the film (H.264 + ALAC 24 bit in an MP4), FLAC and MP3.
/// Ripieno never links it: it runs ffmpeg as a separate program and hands it pictures and sound. Found beside Ripieno,
/// in %LocalAppData%\Ripieno\ffmpeg (where Ripieno puts the one it downloads) or among the system's programs (Linux
/// packages, Homebrew); when missing it is downloaded once, checked against its SHA-256, and kept.
/// Builds: Windows and Linux from FFmpeg-Builds (the 8.1 release branch, GPL, with x264 and LAME), macOS from Martin Riedl's
/// builds (release, arm64 or Intel). Both publish a SHA-256 beside each file.
/// </summary>
public static class Ffmpeg
{
    private static string ExeName => OperatingSystem.IsWindows() ? "ffmpeg.exe" : "ffmpeg";

    /// <summary>Where Ripieno keeps the ffmpeg it downloaded.</summary>
    public static string Folder => Path.Combine(OrganSession.WorkFolder, "ffmpeg");

    private static readonly object Gate = new();
    private static string? _found;
    private static HashSet<string>? _encoders;

    /// <summary>The ffmpeg to use, or null when there is none on this PC (then <see cref="FetchAsync"/>).</summary>
    public static string? Find()
    {
        lock (Gate)
        {
            if (_found != null && File.Exists(_found)) return _found;
            _found = null;
            _encoders = null;
            foreach (string candidate in Candidates())
            {
                if (!File.Exists(candidate) || Encoders(candidate) is not { Count: > 0 } encoders) continue;
                _encoders = encoders;
                return _found = candidate;
            }
            return null;
        }
    }

    private static IEnumerable<string> Candidates()
    {
        if (Environment.GetEnvironmentVariable("RIPIENO_FFMPEG") is { Length: > 0 } asked) yield return asked;
        yield return Path.Combine(AppContext.BaseDirectory, ExeName);
        yield return Path.Combine(AppContext.BaseDirectory, "ffmpeg", ExeName);
        yield return Path.Combine(Folder, ExeName);
        foreach (string dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            yield return Path.Combine(dir.Trim('"'), ExeName);
        if (!OperatingSystem.IsWindows())
            foreach (string dir in new[] { "/opt/homebrew/bin", "/usr/local/bin", "/usr/bin" })
                yield return Path.Combine(dir, ExeName);
    }

    /// <summary>The encoders an ffmpeg knows (libx264, libmp3lame, alac, flac…); null when it does not run.</summary>
    private static HashSet<string>? Encoders(string exe)
    {
        var (code, output, _) = Run(exe, ["-hide_banner", "-encoders"], TimeSpan.FromSeconds(15));
        if (code != 0) return null;
        var names = new HashSet<string>(StringComparer.Ordinal);
        // lines like " V....D libx264              libx264 H.264 / AVC ..."
        foreach (string line in output.Split('\n'))
        {
            var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 2 && parts[0].Length == 6 && parts[0][0] is 'V' or 'A' or 'S') names.Add(parts[1]);
        }
        return names;
    }

    /// <summary>Whether the ffmpeg found has <paramref name="encoder"/>.</summary>
    public static bool Has(string encoder)
    {
        Find();
        lock (Gate) return _encoders?.Contains(encoder) == true;
    }

    /// <summary>
    /// The H.264 encoder for the film: x264 when there (every build Ripieno downloads has it), else the system's own
    /// (a distribution's ffmpeg without x264), else MPEG-4 part 2, which every ffmpeg has.
    /// </summary>
    public static string[] VideoCodec()
    {
        if (Has("libx264")) return ["-c:v", "libx264", "-preset", "veryfast", "-crf", "20"];
        foreach (string own in new[] { "h264_mf", "h264_videotoolbox", "libopenh264" })
            if (Has(own)) return ["-c:v", own, "-b:v", "8M"];
        return ["-c:v", "mpeg4", "-q:v", "3"];
    }

    /// <summary>
    /// The H.264 encoder of an NVIDIA card, tried on a few pictures; null when it is not there or does not start. For a film with
    /// every picture new while the organ plays: x264 took 1.7 cores and left out 560 pictures of 3400, the card 0.2 (25 Dec 2026).
    /// </summary>
    public static string[]? CardCodec(string ffmpeg)
    {
        string[] codec = ["-c:v", "h264_nvenc", "-preset", "p5", "-cq", "16"];
        return Run(ffmpeg, ["-hide_banner", "-loglevel", "error", "-f", "lavfi", "-i", "color=size=640x360:rate=25", "-frames:v", "5", .. codec, "-f", "null", "-"],
            TimeSpan.FromSeconds(20)).Code == 0 ? codec : null;
    }

    /// <summary>Runs ffmpeg (or another program) and waits; exit code, what it wrote, what it complained of. -1 = did not start or too slow.</summary>
    public static (int Code, string Output, string Errors) Run(string exe, IEnumerable<string> arguments, TimeSpan timeout)
    {
        var start = new ProcessStartInfo(exe)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (string a in arguments) start.ArgumentList.Add(a);
        try
        {
            using var process = Process.Start(start);
            if (process == null) return (-1, "", "");
            var output = process.StandardOutput.ReadToEndAsync();
            var errors = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(timeout))
            {
                try { process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
                return (-1, "", L.T("FFmpeg non ha finito in tempo"));
            }
            return (process.ExitCode, output.Result, errors.Result);
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException or InvalidOperationException)
        {
            return (-1, "", ex.Message);
        }
    }

    /// <summary>The last lines ffmpeg complained with, for a message.</summary>
    public static string Tail(string errors) =>
        string.Join(" ", errors.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).TakeLast(3));

    /// <summary>The file to download for this system, and where its SHA-256 is written (null: the file's own URL + ".sha256").</summary>
    internal static (string Url, string? Checksums) Source()
    {
        bool arm = RuntimeInformation.OSArchitecture == Architecture.Arm64;
        const string builds = "https://github.com/BtbN/FFmpeg-Builds/releases/download/latest/";
        if (OperatingSystem.IsWindows())
            return (builds + $"ffmpeg-n8.1-latest-{(arm ? "winarm64" : "win64")}-gpl-8.1.zip", builds + "checksums.sha256");
        if (OperatingSystem.IsMacOS())
            return ($"https://ffmpeg.martin-riedl.de/redirect/latest/macos/{(arm ? "arm64" : "amd64")}/release/ffmpeg.zip", null);
        if (OperatingSystem.IsLinux())
            return (builds + $"ffmpeg-n8.1-latest-{(arm ? "linuxarm64" : "linux64")}-gpl-8.1.tar.xz", builds + "checksums.sha256");
        throw new PlatformNotSupportedException(L.T("Non so dove prendere FFmpeg per questo sistema: installalo e riprova."));
    }

    /// <summary>
    /// Downloads ffmpeg into <see cref="Folder"/> (once), checks its SHA-256 and that it runs; <paramref name="progress"/> 0..1.
    /// The program appears only when complete and checked.
    /// </summary>
    public static async Task<string> FetchAsync(IProgress<double> progress, CancellationToken cancel)
    {
        var (url, checksums) = Source();
        Directory.CreateDirectory(Folder);
        string archive = Path.Combine(Folder, "scaricato.part");
        using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(30) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Ripieno");
        string fileName;
        string got;
        using (var response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancel))
        {
            response.EnsureSuccessStatusCode();
            // GitHub hands the file from a signed address with a made-up name: the list names it as asked. The macOS builds
            // are asked by a «latest» address that leads to the real file, whose .sha256 sits beside it
            var final = response.RequestMessage?.RequestUri ?? new Uri(url);
            fileName = Path.GetFileName((checksums == null ? final : new Uri(url)).AbsolutePath);
            checksums ??= final.AbsoluteUri + ".sha256";
            long total = response.Content.Headers.ContentLength ?? 100_000_000;
            // The archive and the program taken out of it, side by side for a moment (28 Dec 2026: 177 MB on a system disk with 430 free)
            if (Ripieno.Core.Io.Disk.FreeBytes(Folder) is { } free && free < total * 3)
                throw new IOException(L.F("Il disco {0} è quasi pieno ({1:0} MB liberi): per FFmpeg ne servono circa {2:0}. Libera spazio e riprova; l'audio in WAV si registra anche senza.",
                    Ripieno.Core.Io.Disk.NameOf(Folder), free / 1e6, total * 3 / 1e6));
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            await using (var source = await response.Content.ReadAsStreamAsync(cancel))
            await using (var file = File.Create(archive))
            {
                var buffer = new byte[1 << 16];
                long done = 0;
                int read;
                while ((read = await source.ReadAsync(buffer, cancel)) > 0)
                {
                    await file.WriteAsync(buffer.AsMemory(0, read), cancel);
                    hash.AppendData(buffer, 0, read);
                    done += read;
                    progress.Report(Math.Min(0.97, 0.97 * done / total));
                }
            }
            got = Convert.ToHexStringLower(hash.GetHashAndReset());
        }
        try
        {
            string list = await http.GetStringAsync(checksums, cancel);
            string? expected = ExpectedHash(list, fileName);
            if (expected == null) throw new InvalidDataException(L.F("FFmpeg: nessuna impronta SHA-256 per {0}", fileName));
            if (!string.Equals(expected, got, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException(L.T("FFmpeg scaricato non integro (l'impronta SHA-256 non corrisponde): non lo uso."));
            string exe = Path.Combine(Folder, ExeName);
            Extract(archive, fileName, exe);
            progress.Report(1);
            lock (Gate) _found = null;
            return Find() == exe ? exe : throw new InvalidOperationException(L.T("FFmpeg scaricato ma non parte su questo PC."));
        }
        finally
        {
            try { File.Delete(archive); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    /// <summary>The hash listed for <paramref name="fileName"/> in a sha256sum list ("hash  name" lines; one bare hash = that file).</summary>
    internal static string? ExpectedHash(string list, string fileName)
    {
        var lines = list.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (string line in lines)
        {
            var parts = line.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 2 && parts[1].TrimStart('*', ' ') == fileName) return parts[0];
        }
        return lines.Length == 1 && lines[0].Split(' ')[0] is { Length: 64 } only ? only : null;
    }

    /// <summary>The ffmpeg program taken out of the downloaded zip or tar.xz into <paramref name="exe"/> (made runnable on Linux and macOS).</summary>
    private static void Extract(string archive, string fileName, string exe)
    {
        string part = exe + ".part";
        bool found = false;
        using (var stream = File.OpenRead(archive))
        using (var reader = SharpCompress.Readers.ReaderFactory.OpenReader(stream))
        {
            while (reader.MoveToNextEntry())
            {
                if (reader.Entry.IsDirectory || Path.GetFileName(reader.Entry.Key ?? "") != ExeName) continue;
                using (var output = File.Create(part)) reader.WriteEntryTo(output);
                found = true;
                break;
            }
        }
        if (!found) throw new InvalidDataException(L.F("{0} non contiene {1}", fileName, ExeName));
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(part, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute
                | UnixFileMode.GroupRead | UnixFileMode.GroupExecute | UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
        File.Move(part, exe, overwrite: true);
    }
}
