using System.Buffers;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;

namespace Ripieno.Player.Services;

/// <summary>
/// Records the film of a take with FFmpeg (1 Dec 2026, in place of Windows' Media Foundation: the same on Windows, Linux and
/// macOS). While playing, the console's BGRA frames (UI thread) are only copied and queued; one background thread feeds
/// them to ffmpeg at a constant rate, which writes the picture alone (H.264). At the end the sound recorded in the WAV
/// (<see cref="AudioRecorder"/>) is put beside it as ALAC 24 bit, lossless (9 Nov 2026, user decision), in one MP4.
/// A frame that comes late is held, one that comes twice in the same slot is dropped, so the picture keeps the sound's time.
/// </summary>
public sealed class VideoRecorder : IVideoFrames, IDisposable
{
    private readonly record struct Frame(byte[] Pixels, long Ticks);

    private readonly ConcurrentQueue<Frame> _queue = new();
    private readonly AutoResetEvent _signal = new(false);
    private readonly Thread _thread;
    private readonly Process _ffmpeg;
    private readonly Stream _input;
    private readonly StringBuilder _errors = new();
    private readonly string _exe;
    private readonly int _width, _height, _fps, _frameBytes;
    private readonly byte[] _last;
    private bool _haveLast;
    private long _written;
    private long _wanted = -1;
    private volatile bool _running = true;
    private Exception? _failure;

    /// <summary>The MP4 being made.</summary>
    public string Path { get; }

    /// <summary>The picture alone, while recording; becomes <see cref="Path"/> with the sound at <see cref="Finish"/>.</summary>
    private string PicturePath => System.IO.Path.ChangeExtension(Path, ".video.mp4");

    /// <summary>Why the film failed (ffmpeg stopped, disk full…), if it did.</summary>
    public Exception? Failure => _failure;

    /// <summary>Starts ffmpeg (<paramref name="ffmpeg"/>); throws when it does not start.</summary>
    public VideoRecorder(string path, int width, int height, int fps, string ffmpeg)
    {
        Path = path;
        _exe = ffmpeg;
        _width = Math.Max(2, width & ~1);
        _height = Math.Max(2, height & ~1);
        _fps = Math.Max(1, fps);
        _frameBytes = _width * _height * 4;
        _last = new byte[_frameBytes];
        var start = new ProcessStartInfo(ffmpeg)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardError = true,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (string a in (string[])["-hide_banner", "-loglevel", "error", "-y",
                     "-f", "rawvideo", "-pix_fmt", "bgra", "-video_size", $"{_width}x{_height}", "-framerate", $"{_fps}", "-i", "-",
                     .. Ffmpeg.VideoCodec(), "-pix_fmt", "yuv420p", "-an", PicturePath])
            start.ArgumentList.Add(a);
        _ffmpeg = Process.Start(start) ?? throw new InvalidOperationException(L.T("FFmpeg non è partito"));
        // the organ comes first: the encoder works in what the PC has left
        try { _ffmpeg.PriorityClass = ProcessPriorityClass.BelowNormal; } catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
        _ffmpeg.ErrorDataReceived += (_, e) => { if (e.Data != null) lock (_errors) _errors.AppendLine(e.Data); };
        _ffmpeg.BeginErrorReadLine();
        _input = _ffmpeg.StandardInput.BaseStream;
        _thread = new Thread(WriteLoop) { IsBackground = true, Name = "Registrazione video", Priority = ThreadPriority.BelowNormal };
        _thread.Start();
    }

    /// <summary>Frames that may wait for the encoder: about one second.</summary>
    internal const int MaxQueuedFrames = 30;
    private int _framesQueued;
    private int _framesSkipped;

    /// <summary>Frames left out because the encoder was behind (the PC busy elsewhere).</summary>
    public int FramesSkipped => Volatile.Read(ref _framesSkipped);

    /// <summary>A BGRA32 frame of width*height*4 bytes, top-down, at <paramref name="time"/> since the start. UI thread.</summary>
    public void PushFrame(ReadOnlySpan<byte> bgra32, TimeSpan time)
    {
        if (!_running || _failure != null) return;
        if (bgra32.Length < _frameBytes) throw new ArgumentException($"servono {_frameBytes} byte BGRA, ne arrivano {bgra32.Length}");
        // 10 Nov 2026: with every core busy the queued frames (8 MB each) grew until memory ran out. A frame that finds a second
        // of them waiting is skipped: the picture holds a little, the time stays right, the sound is never touched.
        if (Volatile.Read(ref _framesQueued) >= MaxQueuedFrames)
        {
            Interlocked.Increment(ref _framesSkipped);
            return;
        }
        var copy = ArrayPool<byte>.Shared.Rent(_frameBytes);
        bgra32[.._frameBytes].CopyTo(copy);
        Interlocked.Increment(ref _framesQueued);
        _queue.Enqueue(new Frame(copy, time.Ticks));
        _signal.Set();
    }

    private void WriteLoop()
    {
        while (true)
        {
            bool last = !_running;
            while (_queue.TryDequeue(out var frame))
            {
                try { if (_failure == null) Place(frame.Pixels, frame.Ticks); }
                catch (IOException ex) { _failure = Failed(ex); }
                ArrayPool<byte>.Shared.Return(frame.Pixels);
                Interlocked.Decrement(ref _framesQueued);
            }
            if (last) break;
            _signal.WaitOne(200);
        }
        // the picture held to the end of the sound, so the two tracks are as long
        try
        {
            while (_failure == null && _haveLast && _written < Volatile.Read(ref _wanted)) Write(_last);
        }
        catch (IOException ex) { _failure = Failed(ex); }
    }

    /// <summary>The frame put in its slot of the constant rate: earlier slots still empty get the frame before it.</summary>
    private void Place(byte[] pixels, long ticks)
    {
        long slot = ticks * _fps / TimeSpan.TicksPerSecond;
        if (_haveLast && slot < _written) return;   // its slot is already filled
        while (_haveLast && _written < slot) Write(_last);
        Buffer.BlockCopy(pixels, 0, _last, 0, _frameBytes);
        _haveLast = true;
        Write(_last);
    }

    private void Write(byte[] frame)
    {
        _input.Write(frame, 0, _frameBytes);
        _written++;
    }

    private Exception Failed(Exception ex) => new IOException(L.T("FFmpeg ha smesso di ricevere le immagini: ") + Errors(), ex);

    private string Errors()
    {
        lock (_errors) return Ffmpeg.Tail(_errors.ToString());
    }

    /// <summary>
    /// Ends the film (not on the UI thread: it waits for ffmpeg): the picture held to <paramref name="seconds"/> of sound, then
    /// the WAV's sound put in as ALAC 24 bit (<paramref name="wav"/> null = a silent film). True when <see cref="Path"/> is made;
    /// else <see cref="Failure"/> says why and nothing half made is left.
    /// </summary>
    public bool Finish(string? wav, double seconds)
    {
        Interlocked.Exchange(ref _wanted, (long)Math.Ceiling(seconds * _fps));
        Stop();
        if (_failure == null && _ffmpeg.ExitCode != 0)
            _failure = new IOException(L.T("FFmpeg non ha chiuso il video: ") + Errors());
        if (_failure == null)
        {
            if (wav == null) File.Move(PicturePath, Path, overwrite: true);
            else
            {
                var (code, _, errors) = Ffmpeg.Run(_exe, ["-hide_banner", "-loglevel", "error", "-y", "-i", PicturePath, "-i", wav,
                    "-map", "0:v:0", "-map", "1:a:0", "-c:v", "copy", "-c:a", "alac", "-sample_fmt", "s32p", "-movflags", "+faststart", Path],
                    TimeSpan.FromHours(1));
                if (code != 0) _failure = new IOException(L.T("FFmpeg non ha unito il suono al video: ") + Ffmpeg.Tail(errors));
            }
        }
        Delete(PicturePath);
        if (_failure != null) Delete(Path);
        return _failure == null;
    }

    /// <summary>Stops feeding ffmpeg and waits for it to close its file.</summary>
    private void Stop()
    {
        if (!_running) return;
        _running = false;
        _signal.Set();
        _thread.Join();
        try { _input.Dispose(); } catch (IOException) { }
        if (!_ffmpeg.WaitForExit(TimeSpan.FromMinutes(5)))
        {
            try { _ffmpeg.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
            _failure ??= new IOException(L.T("FFmpeg non ha finito il video in tempo"));
        }
        _ffmpeg.WaitForExit();
    }

    private static void Delete(string path)
    {
        try { File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    /// <summary>A film abandoned: ffmpeg stopped, nothing kept.</summary>
    public void Dispose()
    {
        if (_running)
        {
            Stop();
            Delete(PicturePath);
        }
        _ffmpeg.Dispose();
        _signal.Dispose();
    }
}
