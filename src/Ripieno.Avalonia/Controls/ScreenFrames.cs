using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;
using Ripieno.Player.Services;

namespace Ripieno.Avalonia.Controls;

/// <summary>What a film says of its pictures when it is finished.</summary>
internal interface IFilmPictures : IDisposable
{
    double FramesPerSecond { get; }

    /// <summary>The longest time, in seconds, the film held one picture.</summary>
    double LongestWait { get; }
}

/// <summary>
/// A film taken from the screen itself by FFmpeg (25 Dec 2026): Ripieno draws its window once, as when it is played, where
/// <see cref="WindowFrameGrabber"/> makes it draw everything a second time for each picture: a console with many stops then
/// showed 3 pictures a second. The card films and encodes without the pictures ever leaving it: read back and encoded by
/// the processor while the organ played, one in six was lost. The window must stand on the first screen with nothing
/// over it, so this is for the demonstration films only, never for «Registra». Windows and an NVIDIA card only.
/// </summary>
internal sealed partial class ScreenFrames : IFilmPictures
{
    private readonly Process _ffmpeg;
    private readonly TaskCompletionSource<bool> _first = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly List<string> _errors = [];
    private double _last;
    private int _frames;

    private ScreenFrames(string film, int width, int height, string ffmpeg, string[] codec)
    {
        var start = new ProcessStartInfo(ffmpeg) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, RedirectStandardInput = true };
        int fps = RecordingSession.VideoFps;
        // showinfo: one line for each picture as it is taken, so the film knows when it began and what it missed
        foreach (string a in (string[])["-hide_banner", "-nostats", "-loglevel", "info", "-y", "-f", "lavfi",
                     "-i", $"ddagrab=framerate={fps}:draw_mouse=0:video_size={width}x{height},showinfo=checksum=0",
                     .. codec, "-fps_mode", "cfr", "-r", $"{fps}", film])
            start.ArgumentList.Add(a);
        _ffmpeg = Process.Start(start) ?? throw new InvalidOperationException(L.T("FFmpeg non è partito"));
        try { _ffmpeg.PriorityClass = ProcessPriorityClass.AboveNormal; } catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
        _ffmpeg.ErrorDataReceived += (_, e) => Heard(e.Data);
        _ffmpeg.BeginErrorReadLine();
    }

    /// <summary>Begins to film; back when the first picture is taken, so that the film's clock can start with it. Null: it did not start.</summary>
    public static async Task<ScreenFrames?> Start(string film, int width, int height, string ffmpeg)
    {
        if (await Task.Run(() => Ffmpeg.CardCodec(ffmpeg)) is not { } codec) { Console.WriteLine("ERRORE: con --schermo serve una scheda NVIDIA che codifica H.264"); return null; }
        var made = new ScreenFrames(film, width, height, ffmpeg, codec);
        if (await Task.WhenAny(made._first.Task, Task.Delay(10000)) == made._first.Task && made._first.Task.Result) return made;
        Console.WriteLine("ERRORE: lo schermo non si riprende: " + made.Errors());
        made.Dispose();
        return null;
    }

    public double FramesPerSecond => _frames / Math.Max(0.001, _last);
    public double LongestWait { get; private set; }

    private void Heard(string? line)
    {
        if (line == null) { _first.TrySetResult(false); return; }
        if (Taken().Match(line) is not { Success: true } taken)
        {
            if (!line.Contains("showinfo")) lock (_errors) _errors.Add(line);
            return;
        }
        double at = double.Parse(taken.Groups[1].Value, CultureInfo.InvariantCulture);
        if (_frames++ > 0) LongestWait = Math.Max(LongestWait, at - _last);
        _last = at;
        _first.TrySetResult(true);
    }

    [GeneratedRegex(@"showinfo.* n: *\d+ .*pts_time:([\d.]+)")]
    private static partial Regex Taken();

    private string Errors()
    {
        lock (_errors) return Ffmpeg.Tail(string.Join('\n', _errors));
    }

    /// <summary>Ends the film and closes its file (not on the UI thread: it waits for ffmpeg). Null, or what went wrong.</summary>
    public string? Finish()
    {
        try
        {
            _ffmpeg.StandardInput.Write('q');
            _ffmpeg.StandardInput.Flush();
        }
        catch (IOException) { }   // it had stopped by itself: its code says why
        if (!_ffmpeg.WaitForExit(20000)) return "FFmpeg non ha chiuso il video";
        return _ffmpeg.ExitCode == 0 ? null : Errors();
    }

    public void Dispose()
    {
        try { if (!_ffmpeg.HasExited) _ffmpeg.Kill(); } catch (InvalidOperationException) { }
        _ffmpeg.Dispose();
    }
}
