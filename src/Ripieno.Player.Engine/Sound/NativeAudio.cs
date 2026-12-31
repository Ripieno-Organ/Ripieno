using System.Runtime.InteropServices;
using Ripieno.Player.Engine.Samples;

namespace Ripieno.Player.Engine.Sound;

/// <summary>
/// The audio engine outside .NET (native\ripieno-audio, Rust; ripieno_audio.dll made by tools\build-native.ps1).
/// 15 Nov 2026: a garbage collection longer than one audio buffer is a click, and a native thread that never enters
/// managed code is not stopped by it. Since 21 Nov 2026 it is the only engine: the C# mixing was removed.
/// </summary>
internal static unsafe class NativeAudio
{
    private const string Library = "ripieno_audio";

    /// <summary>The ABI this code was written for (ABI_VERSION in lib.rs).</summary>
    private const int Abi = 29;

    [DllImport(Library)] private static extern nint ripieno_reverb_new(float* left, float* right, int frames, int background);
    [DllImport(Library)] private static extern void ripieno_reverb_free(nint reverb);
    [DllImport(Library)] private static extern void ripieno_reverb_process(nint reverb, float* input, float* wet, int frames);
    [DllImport(Library)] private static extern int ripieno_reverb_late_tail_blocks(nint reverb);

    /// <summary>
    /// The convolution of <see cref="ConvolutionReverb"/> for the same response and delay (slow: off the audio thread).
    /// </summary>
    public static nint NewReverb(ImpulseResponse ir, int delayFrames = 0, bool backgroundTail = true)
    {
        _ = Ready.Value;
        var (left, right) = ConvolutionReverb.Prepare(ir, Math.Max(0, delayFrames));
        fixed (float* l = left)
        fixed (float* r = right)
        {
            nint reverb = ripieno_reverb_new(l, r, left.Length, backgroundTail ? 1 : 0);
            return reverb != 0 ? reverb : throw new InvalidOperationException("ripieno_reverb_new refused the response");
        }
    }

    public static void FreeReverb(nint reverb) => ripieno_reverb_free(reverb);

    public static int LateTailBlocks(nint reverb) => ripieno_reverb_late_tail_blocks(reverb);

    /// <summary>Convolves <paramref name="input"/> into <paramref name="wet"/> with the response alone (no gains, no dry).</summary>
    public static void Reverb(nint reverb, ReadOnlySpan<float> input, Span<float> wet)
    {
        int frames = Math.Min(input.Length, wet.Length) / 2;
        fixed (float* i = input)
        fixed (float* w = wet)
            ripieno_reverb_process(reverb, i, w, frames);
    }

    [DllImport(Library)] private static extern nint ripieno_limiter_new();
    [DllImport(Library)] private static extern void ripieno_limiter_free(nint limiter);
    [DllImport(Library)] private static extern void ripieno_limiter_process(nint limiter, float* stereo, int frames, int rate, float* gain, float* trim);

    public static nint NewLimiter() { _ = Ready.Value; return ripieno_limiter_new(); }
    public static void FreeLimiter(nint limiter) => ripieno_limiter_free(limiter);

    /// <summary>The peak limiter with its slow trim (<see cref="Limiter"/>); returns the gain of the last frame and the trim.</summary>
    public static (float Gain, float Trim) Limit(nint limiter, Span<float> stereo, int rate)
    {
        float gain = 1f, trim = 1f;
        fixed (float* s = stereo) ripieno_limiter_process(limiter, s, stereo.Length / 2, rate, &gain, &trim);
        return (gain, trim);
    }

    [DllImport(Library)] private static extern nint ripieno_places_new(int count, int* late, int* counts, int* delays, float* gains, int taps);
    [DllImport(Library)] internal static extern void ripieno_places_free(nint places);

    /// <summary>The places of the simulated stereo with the room (places.rs) for a sample rate, from <see cref="Ripieno.Core.Audio.StereoPlaces"/>.</summary>
    public static nint NewPlaces(int rate)
    {
        _ = Ready.Value;
        var sides = SoundEngine.PlaceSides(rate);
        int[] late = sides.Select(s => s.Late).ToArray(), counts = sides.Select(s => s.Tail.Length).ToArray();
        int[] delays = sides.SelectMany(s => s.Tail.Select(t => t.Delay)).ToArray();
        float[] gains = sides.SelectMany(s => s.Tail.Select(t => t.Gain)).ToArray();
        fixed (int* l = late, c = counts, d = delays)
        fixed (float* g = gains)
        {
            nint places = ripieno_places_new(sides.Length / 2, l, c, d, g, delays.Length);
            return places != 0 ? places : throw new InvalidOperationException("ripieno_places_new refused the places");
        }
    }

    [DllImport(Library)] private static extern nint ripieno_synth_table_new(byte* bytes, int length);
    [DllImport(Library)] private static extern void ripieno_synth_table_free(nint table);
    [DllImport(Library)] private static extern void ripieno_synth_table_info(nint table, int* info);
    [DllImport(Library)] private static extern nint ripieno_synth_voice_new(nint table);
    [DllImport(Library)] private static extern void ripieno_synth_voice_free(nint voice);

    /// <summary>
    /// The table of a synthetic pipe (the layout of LiveTable.Make), read once at load; 0 when the bytes are not one
    /// or the pipe has other than 1 or 2 channels. Freed with <see cref="FreeSynthTable"/> once no plan taken by a
    /// block names it, after every voice made for it.
    /// </summary>
    public static nint NewSynthTable(ReadOnlySpan<byte> bytes)
    {
        _ = Ready.Value;
        fixed (byte* b = bytes) return ripieno_synth_table_new(b, bytes.Length);
    }

    public static void FreeSynthTable(nint table) => ripieno_synth_table_free(table);

    /// <summary>What the control side needs of a table: its rate, channels, harmonics (the cost of a voice grows with them) and release length in frames.</summary>
    public static (int Rate, int Channels, int Harmonics, int ReleaseFrames) SynthTableInfo(nint table)
    {
        int* info = stackalloc int[4];
        ripieno_synth_table_info(table, info);
        return (info[0], info[1], info[2], info[3]);
    }

    /// <summary>
    /// The sounding state of one synthetic voice of <paramref name="table"/> (allocates: control side). Goes in
    /// <see cref="NativeVoice.Synth"/> of one voice; freed with <see cref="FreeSynthVoice"/> once no plan taken by a
    /// block names it, or handed to a later voice of the same table.
    /// </summary>
    public static nint NewSynthVoice(nint table) => ripieno_synth_voice_new(table);

    public static void FreeSynthVoice(nint voice) => ripieno_synth_voice_free(voice);

    [DllImport(Library)] internal static extern nint ripieno_engine_new(int maxVoices);
    [DllImport(Library)] internal static extern void ripieno_engine_free(nint engine);
    [DllImport(Library)] internal static extern void ripieno_engine_sizes(int* sizes);
    [DllImport(Library)] internal static extern void ripieno_governor_numbers(double* numbers);
    [DllImport(Library)] internal static extern void ripieno_engine_plan_begin(nint engine, NativePlanHeader** header, NativePlanEntry** entries);
    [DllImport(Library)] internal static extern int ripieno_engine_plan_chests(nint engine, NativeChestSet** chests);
    [DllImport(Library)] internal static extern int ripieno_engine_key(nint engine, int kind, int index, nint pointer);
    [DllImport(Library)] internal static extern int ripieno_engine_keys_waiting(nint engine);
    [DllImport(Library)] internal static extern void ripieno_engine_reserve(nint engine, int frames);
    [DllImport(Library)] internal static extern ulong ripieno_engine_taken(nint engine);
    [DllImport(Library)] internal static extern void ripieno_engine_wind_lanes(nint engine, int on);
    [DllImport(Library)] private static extern int ripieno_audio_bakes();
    [DllImport(Library)] internal static extern unsafe int ripieno_bake_place(NativeBakePlan* plan, int at);

    /// <summary>The library, made ready (its filter tables given), bakes samples (<see cref="Baking"/>); throws when it has no such function.</summary>
    internal static bool Bakes() { _ = Ready.Value; return Finest && ripieno_audio_bakes() == 1; }
    [DllImport(Library)] internal static extern unsafe int ripieno_bake_plan(int frames, int loopStart, int loopEnd, double cents, NativeBakePlan* plan);
    [DllImport(Library)] internal static extern unsafe int ripieno_bake(NativeBakePlan* plan, short* data, byte* low, int channels, short* output, byte* outputLow);
    // (31 Dec 2026: an older library has none of these three, and the samples read on demand are then not baked)
    [DllImport(Library)] internal static extern unsafe int ripieno_bake_start(NativeBakePlan* plan, short* data, byte* low, int channels, int have, short* output, byte* outputLow, int room);
    [DllImport(Library)] internal static extern unsafe int ripieno_bake_part(NativeBakePlan* plan, short* data, byte* low, int channels, int first, int count, int from, short* output, byte* outputLow, int room);
    [DllImport(Library)] internal static extern unsafe int ripieno_decoders_bake(nint decoders, int id, NativeBakePlan* plan);
    [DllImport(Library)] internal static extern long ripieno_engine_clock(nint engine);
    [DllImport(Library)] internal static extern void ripieno_engine_keys_due(nint engine, long frame, int obey);
    [DllImport(Library)] internal static extern int ripieno_engine_key_times(nint engine, long* times, int room);
    [DllImport(Library)] internal static extern void ripieno_engine_take_keys(nint engine, NativeKeySettings* settings, int frames);
    [DllImport(Library)] internal static extern int ripieno_organ_wind(nint organ, int* ofPipe, float* need, float* pitchShare, float* levelShare, int pipes, NativeWindShape* shapes, int count);
    [DllImport(Library)] internal static extern nint ripieno_organ_new(NativePipeDesc* pipes, int pipeCount, NativeAttackDesc* attacks, int attackCount,
        NativeReleaseDesc* releases, int releaseCount, NativeSampleDesc* samples, int sampleCount, NativeLoopDesc* loops, int loopCount,
        int* aligners, int alignerInts, int windchests, NativeTremulantDesc* tremulants, int tremulantCount, int* links, int linkCount);
    [DllImport(Library)] internal static extern void ripieno_organ_update(nint organ, NativePipeDesc* pipes, int pipeCount, NativeAttackDesc* attacks, int attackCount,
        NativeReleaseDesc* releases, int releaseCount, NativeSampleDesc* samples, int sampleCount, NativeLoopDesc* loops, int loopCount);
    [DllImport(Library)] internal static extern void ripieno_pan_gains(float pan, float* left, float* right);
    [DllImport(Library)] internal static extern void ripieno_organ_free(nint organ);
    [DllImport(Library)] internal static extern nint ripieno_organ_pipe(nint organ, int index);
    [DllImport(Library)] internal static extern nint ripieno_pipe_new(NativePipeDesc* pipe, NativeAttackDesc* attacks, int attackCount,
        NativeReleaseDesc* releases, int releaseCount, NativeSampleDesc* samples, int sampleCount, NativeLoopDesc* loops, int loopCount,
        int* aligners, int alignerInts);
    [DllImport(Library)] internal static extern int ripieno_pipe_synth_put(nint pipe, nint state);
    [DllImport(Library)] internal static extern nint ripieno_pipe_synth_take(nint pipe);
    [DllImport(Library)] internal static extern int ripieno_pipe_synth_waiting(nint pipe);
    // What the block hands back (back.rs): see SoundEngine.Back.cs
    [DllImport(Library)] internal static extern int ripieno_engine_take_event(nint engine, NativeEvent* e);
    [DllImport(Library)] internal static extern int ripieno_engine_take_low(nint engine);
    [DllImport(Library)] internal static extern nint ripieno_engine_take_spare(nint engine);
    [DllImport(Library)] internal static extern void ripieno_engine_plan_commit(nint engine);
    [DllImport(Library)] internal static extern void ripieno_engine_block(nint engine, float* output, int frames);
    [DllImport(Library)] internal static extern void ripieno_engine_block_wide(nint engine, float* output, int frames, int channels, float* downmix);
    [DllImport(Library)] internal static extern int ripieno_engine_read(nint engine, NativePublished* header, NativeVoice* states, int* alive, int capacity);
    [DllImport(Library)] internal static extern nint ripieno_engine_take_retired(nint engine);
    [DllImport(Library)] internal static extern void ripieno_engine_set_signal(nint engine, nint handle);
    [DllImport(Library)] internal static extern void ripieno_engine_set_gap(nint engine, nint count, nint idle);
    // Linux/macOS: the events the engine sets (WakeSignal); not called on Windows, so an older DLL there still serves
    // The console (console.rs) and the MIDI input (midi.rs): see Model.NativeConsole and Midi.MidiRouter
    [DllImport(Library)] internal static extern nint ripieno_console_new();
    [DllImport(Library)] internal static extern void ripieno_console_free(nint console);
    [DllImport(Library)] internal static extern int ripieno_console_build(nint console, int what, int a, int b, int c, int d, int e, int f, int g);
    [DllImport(Library)] internal static extern int ripieno_console_do(nint console, int what, int a, int b, int c);
    [DllImport(Library)] internal static extern int ripieno_console_sounding(nint console, int* pipes, int capacity);
    [DllImport(Library)] internal static extern int* ripieno_console_keys(nint console, int manual);
    [DllImport(Library)] internal static extern void ripieno_console_attach(nint console, nint engine, nint onlyIf);
    [DllImport(Library)] internal static extern int ripieno_console_drain(nint console, Model.NativeConsoleEvent* events, int capacity);
    [DllImport(Library)] internal static extern nint ripieno_midi_router_new();
    [DllImport(Library)] internal static extern void ripieno_midi_router_free(nint router);
    [DllImport(Library)] internal static extern void ripieno_midi_router_route(nint router, nint console, Midi.MidiRoute* bindings, int count, int transpose);
    [DllImport(Library)] internal static extern void ripieno_midi_router_help(nint router, Midi.MidiHelps* helps);
    [DllImport(Library)] internal static extern void ripieno_midi_router_do(nint router, int what, int a, int b);
    [DllImport(Library)] internal static extern int ripieno_midi_router_take(nint router, int millis, Midi.RoutedMidi* events, int capacity);
    [DllImport(Library)] internal static extern int ripieno_midi_in_count();
    [DllImport(Library)] internal static extern int ripieno_midi_in_name(int device, char* name, int capacity);
    [DllImport(Library)] internal static extern nint ripieno_midi_in_open(nint router, int device, int slot);
    [DllImport(Library)] internal static extern void ripieno_midi_in_close(nint port);

    // The samples read on demand and their decoders (demand.rs, decoders.rs): see Samples.DemandSample and Loading.DemandSamples
    [DllImport(Library), SuppressGCTransition] internal static extern long ripieno_now_ms();
    // The starts of the samples read on demand locked in RAM (lock.rs): see Loading.DemandSamples.LockStarts
    [DllImport(Library)] internal static extern void ripieno_lock_starts(int on);
    [DllImport(Library)] internal static extern void ripieno_lock_numbers(ulong* locked, ulong* most, ulong* refused);
    [DllImport(Library)] internal static extern nint ripieno_decoders_new(int full, int mono, long reserve, long floor, double head, nint gapCount, nint gapIdle);
    [DllImport(Library)] internal static extern void ripieno_decoders_free(nint decoders);
    [DllImport(Library)] internal static extern int ripieno_decoders_file(nint decoders, byte* path, int length);
    [DllImport(Library)] internal static extern int ripieno_decoders_add(nint decoders, Loading.NativePlace* place, nint* rest);
    [DllImport(Library)] internal static extern void ripieno_decoders_start(nint decoders, double* priorities, int count, int threads, double slowdown, int ahead);
    [DllImport(Library)] internal static extern void ripieno_decoders_tell(nint decoders, int what, long value);
    [DllImport(Library)] internal static extern void ripieno_decoders_ask(nint decoders, int id, int want, double seconds);
    [DllImport(Library)] internal static extern void ripieno_decoders_soon(nint decoders, int* ids, int count);
    [DllImport(Library)] internal static extern int ripieno_decoders_state(nint decoders, int id);
    [DllImport(Library)] internal static extern int ripieno_decoders_hold(nint decoders, int id, short** data, byte** low, int* length);
    [DllImport(Library)] internal static extern void ripieno_decoders_unhold(nint decoders, int id, int mine, int giveBack, long since);
    [DllImport(Library)] internal static extern void ripieno_decoders_numbers(nint decoders, Loading.DecoderNumbers* numbers);
    [DllImport(Library)] internal static extern void ripieno_rest_free(nint rest);
    // The codec of the packages (pack.rs): see Samples.DeltaBlock and Loading.ProgressiveSample
    [DllImport(Library)] internal static extern int ripieno_pack_next(byte* encoded, int length, DeltaBlock.Cursor* cursor, short* output, int count);
    [DllImport(Library)] internal static extern int ripieno_pack_whole(byte* encoded, int length, short* output, int count, int channels);
    [DllImport(Library)] internal static extern int ripieno_pack_split(byte* bytes, int length, Loading.PackSample* sample, DeltaBlock.Cursor* first, DeltaBlock.Cursor* second, int from, int to, short* data, byte* low, int count);
    [DllImport(Library)] internal static extern int ripieno_pack_plain(byte* bytes, int length, Loading.PackSample* sample, short* data, byte* low, int count);
    [DllImport(Library), SuppressGCTransition] internal static extern void ripieno_rest_touch(nint rest);
    [DllImport(Library), SuppressGCTransition] internal static extern long ripieno_rest_last_used(nint rest);

    [DllImport(Library)] internal static extern nint ripieno_signal_new(int manual, int initially);
    [DllImport(Library)] internal static extern void ripieno_signal_free(nint signal);
    [DllImport(Library)] internal static extern void ripieno_signal_set(nint signal, int on);
    [DllImport(Library)] internal static extern int ripieno_signal_wait(nint signal, int millis);

    [DllImport(Library)] internal static extern nint ripieno_card_new(nint engine, int ringFrames);
    [DllImport(Library)] internal static extern void ripieno_card_free(nint card);
    [DllImport(Library)] internal static extern void ripieno_card_channels(nint card, int channels);
    [DllImport(Library)] private static extern int ripieno_rates_can(int from, int to);
    [DllImport(Library)] private static extern int ripieno_card_rates(nint card, int engineRate, int cardRate);

    /// <summary>
    /// What the engine renders at <paramref name="from"/> Hz can be given to a card at <paramref name="to"/> Hz
    /// (resample.rs). False also with a library older than 27 Dec 2026, which has no such thing: the engine is then
    /// made at the card's rate, as before.
    /// </summary>
    internal static bool CanResample(int from, int to)
    {
        try { return ripieno_rates_can(from, to) != 0; }
        catch (Exception ex) when (ex is EntryPointNotFoundException or DllNotFoundException or BadImageFormatException) { return false; }
    }

    /// <summary>Tells a card that its engine renders at another rate; false when that cannot be done.</summary>
    internal static bool CardRates(nint card, int engineRate, int cardRate)
    {
        try { return ripieno_card_rates(card, engineRate, cardRate) != 0; }
        catch (EntryPointNotFoundException) { return false; }
    }
    [DllImport(Library)] private static extern unsafe void ripieno_lane_counts(int on, ulong* to, int count);

    /// <summary>
    /// How the frames of the voices were made since the last call (voice.rs, <c>TALLY</c>), counting on from now when
    /// <paramref name="on"/>: attacks then releases, each: copied, filtered in stretches, one by one, and in stretches
    /// with the level still; then the nanoseconds of the blocks and those of them spent on the voices. Null with a library
    /// older than 29 Dec 2026. For the checks (RipienoCheck perf).
    /// </summary>
    public static unsafe long[]? LaneCounts(bool on)
    {
        var counts = new ulong[10];
        try { fixed (ulong* p = counts) ripieno_lane_counts(on ? 1 : 0, p, counts.Length); }
        catch (Exception ex) when (ex is EntryPointNotFoundException or DllNotFoundException or BadImageFormatException) { return null; }
        return Array.ConvertAll(counts, c => (long)c);
    }
    [DllImport(Library)] internal static extern nint ripieno_card_portaudio();
    [DllImport(Library)] internal static extern void ripieno_card_stop(nint card, int stop);
    [DllImport(Library)] internal static extern void ripieno_card_tap(nint card, int on);
    [DllImport(Library)] internal static extern int ripieno_card_read(nint card, float* output, int frames);
    [DllImport(Library)] internal static extern ulong ripieno_card_count(nint card, int which);
    [DllImport(Library)] internal static extern int ripieno_card_extra_write(nint card, float* stereo, int frames);
    [DllImport(Library)] internal static extern void ripieno_card_extra_recorded(nint card, int on);
    [DllImport(Library)] internal static extern ulong ripieno_card_run(nint card, float* capture, int captureFrames, int frames, int blocks, int periodMicros);

    /// <summary>Makes sure the DLL is loaded and speaks this ABI; throws otherwise, saying what to do (shown to the user as it is).</summary>
    public static void EnsureReady()
    {
        if (Fault() is { } fault)
            throw new InvalidOperationException(L.F("Il motore del suono non parte: {0}\n\nScarica di nuovo Ripieno. Se lo hai compilato dai sorgenti, esegui prima tools\\build-native.ps1 (Linux e macOS: tools/build-native.sh) e poi compila di nuovo.", fault));
    }

    /// <summary>The convolution over a response already prepared (<see cref="ConvolutionReverb.Prepare"/>).</summary>
    public static nint NewReverb(float[] left, float[] right, bool backgroundTail)
    {
        _ = Ready.Value;
        fixed (float* l = left)
        fixed (float* r = right)
        {
            nint reverb = ripieno_reverb_new(l, r, left.Length, backgroundTail ? 1 : 0);
            return reverb != 0 ? reverb : throw new InvalidOperationException("ripieno_reverb_new refused the response");
        }
    }
    /// <summary>
    /// The DLL is beside the program and answers with the ABI this code was written for. False on a PC where it is
    /// missing: Ripieno cannot sound there.
    /// </summary>
    public static bool Available
    {
        get
        {
            try { return Ready.Value; }
            catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException or InvalidOperationException) { return false; }
        }
    }

    [DllImport(Library)]
    private static extern int ripieno_audio_init(float* coefs, int count, float* fine, int fineCount);

    [DllImport(Library)]
    private static extern int ripieno_voice_mix(NativeVoice* voice, float* output, int frames, float targetGain,
        double targetPitch, float targetPanL, float targetPanR, float targetShade);

    private static readonly Lazy<bool> Ready = new(() =>
    {
        // The interpolation tables are computed once, here, and handed to the native engine
        fixed (float* coefs = PolyphaseTable.Coefs, fine = PolyphaseTable.FineCoefs)
        {
            int abi = ripieno_audio_init(coefs, PolyphaseTable.Coefs.Length, fine, PolyphaseTable.FineCoefs.Length);
            if (abi != Abi) throw new InvalidOperationException($"ripieno_audio.dll: ABI {abi}, expected {Abi}");
        }
        // A library built before 29 Dec 2026 has not got the finest filter: «Massima qualità» then plays as «Automatica»
        try
        {
            fixed (float* finest = PolyphaseTable.FinestCoefs) Finest = ripieno_audio_finest(finest, PolyphaseTable.FinestCoefs.Length) == 1;
        }
        catch (EntryPointNotFoundException) { }
        return true;
    });

    [DllImport(Library)]
    private static extern int ripieno_audio_finest(float* coefs, int count);

    /// <summary>The engine has the finest filter (set once, when the library is made ready).</summary>
    public static bool Finest { get; private set; }

    /// <summary>Why the native engine cannot be used (library missing, another version of it), or null when it is ready: for the self-check.</summary>
    public static string? Fault()
    {
        try { return Ready.Value ? null : "?"; }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException or InvalidOperationException) { return ex.Message; }
    }

    /// <summary>Mixes one voice on its own into <paramref name="stereo"/> (tests); false when the voice has ended.</summary>
    public static bool Mix(ref NativeVoice voice, Span<float> stereo, int frames, float targetGain, double targetPitch = 1.0,
        float targetPanL = 1f, float targetPanR = 1f, float targetShade = 0f)
    {
        _ = Ready.Value;
        ArgumentOutOfRangeException.ThrowIfLessThan(stereo.Length, 2 * frames);
        fixed (NativeVoice* v = &voice)
        fixed (float* output = stereo)
        {
            int alive = ripieno_voice_mix(v, output, frames, targetGain, targetPitch, targetPanL, targetPanR, targetShade);
            if (alive < 0) throw new InvalidOperationException("ripieno_voice_mix refused the voice");
            return alive != 0;
        }
    }
}

/// <summary>
/// The state of a voice of the native engine: the same fields, in the same order, as <c>Voice</c> in
/// native\ripieno-audio\src\voice.rs (8-byte fields first). Change both together and raise the ABI number.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
internal unsafe struct NativeVoice
{
    public short* Data;
    public byte* Low;
    public double Pos;
    public double Step;
    public double LastPitch;
    public double HoldLow;
    public long MissedFrames;
    public long HeldFrames;
    /// <summary>
    /// A synthetic pipe instead of a sample (0 = a sample voice): the state made by <see cref="NativeAudio.NewSynthVoice"/>
    /// for this voice alone and the pipe's table (<see cref="NativeAudio.NewSynthTable"/>). <see cref="Data"/> is then
    /// null and <see cref="Step"/> the table's rate over the engine's.
    /// </summary>
    public nint Synth;
    public nint SynthTable;
    /// <summary>The engine's frame the voice started at (a synthetic voice: the frame its key went up, once it has).</summary>
    public long StartFrame;

    public int Channels;
    public int LoopStart;
    public int LoopEnd;
    public int End;
    public int Offset;
    public int ReadEnd;
    public int ExtStart;
    public int LoopCrossfade;
    public int SmoothLoop;
    public int Polyphase;
    public int ExtActive;
    public int Direction;
    public int ShadeLive;
    public int Pending;
    public int IsRelease;
    public int SampleRate;
    public int CutReleases;
    public uint Generation;
    /// <summary>A synthetic voice: 1 = the key is up, the pipe dies along its release in this same voice.</summary>
    public int KeyUp;
    /// <summary>
    /// What the voice plays (the engine starts it, this side learns of it afterwards): the pipe, which of its attacks
    /// or releases (<see cref="Born"/>: 0 = an attack, 1 = a release, 2 = the synthetic pipe itself), and the releases
    /// the key up may play (-1 = none).
    /// </summary>
    public int Pipe;
    public int Section;
    public int Born;
    public int Ready0;
    public int Ready1;
    public int TremulantState;
    public int ReleaseCrossfadeMs;
    /// <summary>The organ it belongs to (<see cref="NativePublished.Epoch"/> when it started).</summary>
    public uint Epoch;
    /// <summary>1 = fading out fast because the load governor needed the CPU it costs.</summary>
    public int Stolen;

    public float LastGain;
    public float Fade;
    public float FadeDelta;
    public float Decay;
    public float DecayDelta;
    public float LastPanL;
    public float LastPanR;
    public float LastShade;
    public float ShadeCoefficient;
    public float ShadeL;
    public float ShadeR;
    public float ExtDecay;
    public float ExtGain;
    public float LastPeak;
    public float LifePeak;
    public float EndLevel;
    public float Envelope;
    public float DemandGain;
    /// <summary>The pipe's own gain (a release after a short note: scaled), before windchest, master and the rest.</summary>
    public float Gain;
    public float PadF;

    /// <summary>A release cut short goes on past its end (tests: the engine does it by itself, keys.rs).</summary>
    public void ExtendPastEnd(float decayPerFrame, int sampleRate)
    {
        int segment = (int)(ReleaseExtension.SegmentSeconds * sampleRate);
        segment = Math.Min(segment, (End - (int)Pos) / 2);
        if (decayPerFrame <= 0f || segment < 16) return;
        ExtStart = End - segment;
        ExtDecay = decayPerFrame;
    }
}
