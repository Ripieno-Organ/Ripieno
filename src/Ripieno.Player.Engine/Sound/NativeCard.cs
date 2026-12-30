namespace Ripieno.Player.Engine.Sound;

/// <summary>
/// The sound card's side of an engine whose blocks are rendered outside .NET (native\ripieno-audio, card.rs): the
/// address of the function the card's driver calls for every buffer, and what that function leaves for this side -
/// what was played (for the recorder), the buffers the driver said it missed. Made by <see cref="SoundEngine.Detach"/>.
/// Dispose only after the stream that calls <see cref="Callback"/> is closed: the engine then takes its blocks back.
/// </summary>
public sealed unsafe class NativeCard : IDisposable
{
    private readonly SoundEngine _engine;
    private nint _card;

    internal NativeCard(SoundEngine engine, nint nativeEngine, int ringFrames)
    {
        _engine = engine;
        _card = NativeAudio.ripieno_card_new(nativeEngine, ringFrames);
        if (_card == 0) throw new InvalidOperationException("ripieno_card_new failed");
    }

    /// <summary>
    /// PortAudio's stream callback (cdecl: input, output, frames, time info, status flags, user data) for a stereo
    /// float32 output stream; <see cref="UserData"/> is the user data to open the stream with.
    /// </summary>
    public nint Callback => NativeAudio.ripieno_card_portaudio();

    public nint UserData => _card;

    /// <summary>The channels of the stream the callback is given to (2 = stereo; more: <see cref="SurroundRouting"/>). Before the stream starts.</summary>
    public int Channels
    {
        set
        {
            _engine.OutputChannels = Math.Clamp(value, 2, SurroundRouting.MaxOut);
            NativeAudio.ripieno_card_channels(_card, _engine.OutputChannels);
        }
    }

    /// <summary>
    /// The card plays at this rate and the engine renders at its own (<see cref="EngineRates"/>): the callback gives the
    /// card's. After <see cref="Channels"/>, before the stream starts. What <see cref="Read"/> gives and
    /// <see cref="WriteExtra"/> takes stays at the engine's rate. Throws when the pair of rates cannot be done.
    /// </summary>
    public int CardRate
    {
        set
        {
            if (value == _engine.SampleRate) return;
            if (!NativeAudio.CardRates(_card, _engine.SampleRate, value))
                throw new InvalidOperationException($"il motore a {_engine.SampleRate} Hz non si porta a {value} Hz");
        }
    }

    /// <summary>What is played is kept (two seconds at most) for <see cref="Read"/>.</summary>
    public bool Tapped { set => NativeAudio.ripieno_card_tap(_card, value ? 1 : 0); }

    /// <summary>True: the callback gives silence and asks the stream to end. Set before stopping the stream.</summary>
    public bool Stopping { set => NativeAudio.ripieno_card_stop(_card, value ? 1 : 0); }

    /// <summary>Takes what was played since the last call (interleaved stereo), oldest first; returns the frames taken. One reader.</summary>
    public int Read(Span<float> stereo)
    {
        if (stereo.Length < 2) return 0;
        fixed (float* output = stereo) return NativeAudio.ripieno_card_read(_card, output, stereo.Length / 2);
    }

    /// <summary>Buffers the driver reported as underflows.</summary>
    public int Underruns => (int)NativeAudio.ripieno_card_count(_card, 0);

    /// <summary>Buffers rendered for the card.</summary>
    public long Blocks => (long)NativeAudio.ripieno_card_count(_card, 1);

    /// <summary>Frames played that <see cref="Read"/> never got: nobody was reading.</summary>
    public long Dropped => (long)NativeAudio.ripieno_card_count(_card, 2);

    /// <summary>
    /// Queues sound to be added to what the engine renders - what is made here and can be made a little ahead of
    /// time, the metronome's clicks: played in the order queued, a frame for every frame the card asks; with nothing
    /// queued nothing is added. Returns the frames taken (fewer when two seconds are already waiting). One writer.
    /// </summary>
    public int WriteExtra(ReadOnlySpan<float> stereo)
    {
        if (stereo.Length < 2) return 0;
        fixed (float* s = stereo) return NativeAudio.ripieno_card_extra_write(_card, s, stereo.Length / 2);
    }

    /// <summary>Frames queued with <see cref="WriteExtra"/> that the card has not played yet.</summary>
    public int ExtraQueued => (int)NativeAudio.ripieno_card_count(_card, 3);

    /// <summary>The extra sound is in what <see cref="Read"/> gives too (the metronome in the recording).</summary>
    public bool ExtraRecorded { set => NativeAudio.ripieno_card_extra_recorded(_card, value ? 1 : 0); }

    /// <summary>
    /// Plays the card's part without a card (tests, checks): <paramref name="blocks"/> buffers of
    /// <paramref name="frames"/> frames, one every <paramref name="periodMicros"/>, rendered on the calling thread,
    /// which stays outside .NET until the end. What was rendered goes into <paramref name="capture"/> as far as it
    /// has room. Returns the longest a buffer took to render, in milliseconds.
    /// </summary>
    public double Run(Span<float> capture, int frames, int blocks, int periodMicros)
    {
        fixed (float* c = capture)
            return NativeAudio.ripieno_card_run(_card, c, capture.Length / _engine.OutputChannels, frames, blocks, periodMicros) / 1e6;
    }

    public void Dispose()
    {
        if (_card == 0) return;
        _engine.Attach();   // no block is rendered any more: the control thread stops
        NativeAudio.ripieno_card_free(_card);
        _card = 0;
    }
}
