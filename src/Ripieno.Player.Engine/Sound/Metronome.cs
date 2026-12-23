using System.Diagnostics;

namespace Ripieno.Player.Engine.Sound;

public enum MetronomeSubdivision { Beat, Eighths, Triplets, Sixteenths, Swing }

public enum MetronomeSound { Wood, Click, Bell, Rimshot, Cowbell }

/// <summary>
/// A digital metronome mixed on the audio thread: sample-accurate (a running sample counter, no
/// timer drift), synthesised sounds (no files), optional count-in and tap tempo. Settings are
/// plain properties written from the UI thread and read at each beat; <see cref="Render"/> never
/// allocates. Who adds it to the mix decides whether it goes into the recording
/// (<see cref="IncludeInRecording"/>).
/// </summary>
public sealed class Metronome
{
    private const int MaxTaps = 5;

    private double _bpm = 100;
    private int _beatsPerBar = 4, _beatUnit = 4, _secondaryAccentEvery, _countInBars;
    private double _volume = 0.5;

    public double Bpm { get => _bpm; set => _bpm = Math.Clamp(value, 30, 300); }
    public int BeatsPerBar { get => _beatsPerBar; set => _beatsPerBar = Math.Clamp(value, 1, 12); }
    /// <summary>4 = the beat is a quarter, 8 = an eighth (6/8, 9/8...). The BPM always counts beat units.</summary>
    public int BeatUnit { get => _beatUnit; set => _beatUnit = value == 8 ? 8 : 4; }
    public MetronomeSubdivision Subdivision { get; set; } = MetronomeSubdivision.Beat;
    public bool AccentFirst { get; set; } = true;
    /// <summary>A lighter accent every N beats (3 in 6/8, 2 in 4/4 for a backbeat); 0 = none.</summary>
    public int SecondaryAccentEvery { get => _secondaryAccentEvery; set => _secondaryAccentEvery = Math.Max(0, value); }
    public MetronomeSound Sound { get; set; } = MetronomeSound.Wood;
    public double Volume { get => _volume; set => _volume = Math.Clamp(value, 0, 1); }
    /// <summary>False (default): the click is heard but kept out of the recorded files.</summary>
    public bool IncludeInRecording { get; set; }
    public int CountInBars { get => _countInBars; set => _countInBars = Math.Clamp(value, 0, 2); }

    /// <summary>Setting it true (re)starts from the first beat of a bar on the next audio block.</summary>
    public bool Running { get; set; }

    /// <summary>Fired on the audio thread at every main beat: (beat index in the bar, accented).</summary>
    public event Action<int, bool>? Beat;

    // ---- audio-thread state
    private bool _wasRunning;
    private long _position;          // samples rendered since start
    private double _beatStart;       // exact sample of the current beat's start
    private double _beatSamples;     // length of the current beat
    private long _nextTick;
    private int _beatIndex;          // 0..BeatsPerBar-1
    private int _tickIndex;          // subdivision within the beat
    private int _barsPlayed;
    private int _countInRemaining;
    private Action? _afterCountIn;

    // ---- the one sound playing (a new tick restarts it)
    private MetronomeSound _voiceSound;
    private int _voiceT = -1, _voiceLength;
    private float _voiceAmp, _voiceFreq, _voiceFreq2, _voiceTau;
    private float _noiseLp;
    private uint _noise = 0x9E3779B9;

    // ---- tap tempo
    private readonly long[] _taps = new long[MaxTaps];
    private int _tapCount;

    /// <summary>Plays <see cref="CountInBars"/> bars, then calls <paramref name="afterCountIn"/> (on the audio thread) and keeps ticking.</summary>
    public void StartWithCountIn(Action afterCountIn)
    {
        if (CountInBars == 0)
        {
            Running = true;
            afterCountIn();
            return;
        }
        _afterCountIn = afterCountIn;
        _countInRemaining = CountInBars;
        Running = true;
    }

    /// <summary>Tap tempo: the BPM is the mean of the last four intervals; a pause over 2 s starts over.</summary>
    public void Tap() => Tap(Stopwatch.GetTimestamp());

    /// <summary>A tap at <paramref name="now"/> (<see cref="Stopwatch"/> ticks).</summary>
    internal void Tap(long now)
    {
        if (_tapCount > 0 && (now - _taps[_tapCount - 1]) > 2 * Stopwatch.Frequency) _tapCount = 0;
        if (_tapCount == MaxTaps)
        {
            Array.Copy(_taps, 1, _taps, 0, MaxTaps - 1);
            _tapCount--;
        }
        _taps[_tapCount++] = now;
        if (_tapCount < 2) return;
        double seconds = (double)(_taps[_tapCount - 1] - _taps[0]) / Stopwatch.Frequency / (_tapCount - 1);
        Bpm = Math.Round(60 / seconds);
    }

    /// <summary>Adds the click to an interleaved stereo block. Call once per block from the audio thread.</summary>
    public void Render(Span<float> stereo, int sampleRate)
    {
        bool running = Running;
        if (running && !_wasRunning) Restart(sampleRate);
        _wasRunning = running;
        if (!running && _voiceT < 0) return;

        int frames = stereo.Length / 2;
        float gain = (float)Volume * 0.5f;
        for (int f = 0; f < frames; f++)
        {
            if (running && _position == _nextTick) Tick(sampleRate);
            if (_voiceT >= 0)
            {
                float s = NextSample(sampleRate) * gain;
                stereo[2 * f] += s;
                stereo[2 * f + 1] += s;
            }
            _position++;
        }
    }

    private void Restart(int sampleRate)
    {
        _position = 0;
        _beatStart = 0;
        _beatSamples = BeatLength(sampleRate);
        _nextTick = 0;
        _beatIndex = 0;
        _tickIndex = 0;
        _barsPlayed = 0;
    }

    private double BeatLength(int sampleRate) => 60.0 / Bpm * sampleRate;

    private static int TicksPerBeat(MetronomeSubdivision s) => s switch
    {
        MetronomeSubdivision.Eighths => 2,
        MetronomeSubdivision.Triplets => 3,
        MetronomeSubdivision.Sixteenths => 4,
        MetronomeSubdivision.Swing => 2,
        _ => 1,
    };

    private void Tick(int sampleRate)
    {
        var subdivision = Subdivision;
        int ticks = TicksPerBeat(subdivision);
        if (_tickIndex == 0)
        {
            // The BPM in force when a beat starts decides its length: a change applies from the next beat
            _beatSamples = BeatLength(sampleRate);
            bool first = _beatIndex == 0;
            bool accent = (first && AccentFirst) || (SecondaryAccentEvery > 0 && !first && _beatIndex % SecondaryAccentEvery == 0);
            if (first && _barsPlayed > 0 && _countInRemaining > 0 && --_countInRemaining == 0)
            {
                var done = _afterCountIn;
                _afterCountIn = null;
                done?.Invoke();
            }
            Strike(accent ? 2 : 1, sampleRate, first && AccentFirst);
            Beat?.Invoke(_beatIndex, accent);
        }
        else
        {
            Strike(0, sampleRate, false);
        }

        _tickIndex++;
        if (_tickIndex >= ticks)
        {
            // Next beat
            _tickIndex = 0;
            _beatStart += _beatSamples;
            _beatIndex++;
            if (_beatIndex >= BeatsPerBar) { _beatIndex = 0; _barsPlayed++; }
            _nextTick = (long)Math.Round(_beatStart);
        }
        else
        {
            double fraction = subdivision == MetronomeSubdivision.Swing ? 2.0 / 3 : (double)_tickIndex / ticks;
            _nextTick = (long)Math.Round(_beatStart + _beatSamples * fraction);
        }
        if (_nextTick <= _position) _nextTick = _position + 1;
    }

    /// <summary>level: 2 = accent (+6 dB, higher tone), 1 = beat, 0 = subdivision (-9 dB, shorter).</summary>
    private void Strike(int level, int sampleRate, bool downbeat)
    {
        var sound = Sound;
        if (sound == MetronomeSound.Bell && level < 2) sound = MetronomeSound.Click; // the bell marks the downbeat only
        _voiceSound = sound;
        _voiceT = 0;
        _noiseLp = 0;
        float amp = level == 2 ? 2f : level == 1 ? 1f : 0.355f;
        double lengthMs, tauMs;
        switch (sound)
        {
            case MetronomeSound.Wood:
                _voiceFreq = level == 2 ? 2600 : 2000;
                lengthMs = 30; tauMs = 4; break;
            case MetronomeSound.Click:
                _voiceFreq = level == 2 ? 1400 : 1000;
                lengthMs = 3; tauMs = 0; break;
            case MetronomeSound.Bell:
                _voiceFreq = 2500; _voiceFreq2 = 4100;
                lengthMs = 150; tauMs = 40; break;
            case MetronomeSound.Rimshot:
                lengthMs = 20; tauMs = 6; break;
            default: // Cowbell
                _voiceFreq = 587; _voiceFreq2 = 845;
                lengthMs = 80; tauMs = 25; break;
        }
        if (level == 0) lengthMs *= 0.5;
        _voiceLength = (int)(lengthMs * sampleRate / 1000);
        _voiceTau = (float)(tauMs * sampleRate / 1000);
        _voiceAmp = amp;
    }

    private float NextSample(int sampleRate)
    {
        int t = _voiceT;
        if (t >= _voiceLength) { _voiceT = -1; return 0f; }
        _voiceT++;
        float time = (float)t / sampleRate;
        float env = _voiceTau > 0 ? MathF.Exp(-t / _voiceTau) : MathF.Sin(MathF.PI * t / _voiceLength);
        float s;
        switch (_voiceSound)
        {
            case MetronomeSound.Wood:
            {
                float tone = MathF.Sin(2 * MathF.PI * _voiceFreq * time);
                float noise = t < sampleRate * 5 / 1000 ? Noise() * (1f - t / (sampleRate * 5f / 1000)) : 0f;
                s = 0.6f * tone + 0.3f * noise;
                break;
            }
            case MetronomeSound.Click:
                s = MathF.Sin(2 * MathF.PI * _voiceFreq * time);
                break;
            case MetronomeSound.Bell:
                s = 0.6f * MathF.Sin(2 * MathF.PI * _voiceFreq * time) + 0.4f * MathF.Sin(2 * MathF.PI * _voiceFreq2 * time);
                break;
            case MetronomeSound.Rimshot:
                // white noise through a one-pole low-pass: a dull, woody snap
                _noiseLp += 0.35f * (Noise() - _noiseLp);
                s = _noiseLp * 1.2f;
                break;
            default:
                s = 0.5f * (MathF.Sin(2 * MathF.PI * _voiceFreq * time) >= 0 ? 1f : -1f)
                  + 0.5f * (MathF.Sin(2 * MathF.PI * _voiceFreq2 * time) >= 0 ? 1f : -1f);
                s *= 0.6f;
                break;
        }
        return s * env * _voiceAmp;   // every sound is scaled so that accent x2 and the 0.5 headroom gain stay within +-1
    }

    private float Noise()
    {
        _noise ^= _noise << 13; _noise ^= _noise >> 17; _noise ^= _noise << 5;
        return (_noise & 0xFFFF) / 32768f - 1f;
    }
}
