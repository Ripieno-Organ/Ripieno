namespace Ripieno.Player.Engine.Sound;

/// <summary>
/// The reverb slot (also the simulated microphones' response): builds a new <see cref="ConvolutionReverb"/> off the
/// audio thread when the settings change and hands it to the native engine, which convolves it and crossfades it in
/// over 50 ms. With no response the block passes through untouched.
/// </summary>
internal sealed class ReverbStage
{
    private sealed record Pending(ConvolutionReverb? Reverb);

    private Pending? _pending;
    private int _building;
    private int _generation;

    /// <summary>True while a build requested by <see cref="Set"/> is still running (handed over with the next plan).</summary>
    public bool Building => Volatile.Read(ref _building) > 0;

    /// <summary>Whatever is sounding now in the native engine (current, or the one fading out).</summary>
    public bool Active => NativeActive;

    private ConvolutionReverb? _nativeCurrent;
    private uint _nativeChange;
    private readonly List<ConvolutionReverb> _handed = [];

    /// <summary>What the native engine said of this stage after its last block.</summary>
    internal bool NativeActive { get; set; }

    /// <summary>
    /// For the plan of the next block: the response the native stage must hold. A build that has landed becomes the
    /// current one here and a new number tells the native stage to cross over to it.
    /// </summary>
    internal NativeStageSet NativeSet()
    {
        var pending = Interlocked.Exchange(ref _pending, null);
        if (pending != null)
        {
            _nativeCurrent = pending.Reverb;
            _nativeChange++;
            if (_nativeCurrent != null)
            {
                _nativeCurrent.NativeHandle();
                _nativeCurrent.HandedToNative = true;
                _handed.Add(_nativeCurrent);
            }
        }
        var r = _nativeCurrent;
        return new NativeStageSet
        {
            Reverb = r?.NativeHandle() ?? 0, Change = _nativeChange, Rate = SampleRateHint,
            Wet = r?.WetGain ?? 0f, Dry = r?.DryGain ?? 1f, Mid = r?.InputMid ?? 1f, Side = r?.InputSide ?? 1f,
            Bypass = Bypass ? 1 : 0,
        };
    }

    /// <summary>The native engine no longer uses this response: freed if it is one of this stage's. True when it was.</summary>
    internal bool NativeRetired(nint handle)
    {
        int at = _handed.FindIndex(r => r.IsNative(handle));
        if (at < 0) return false;
        var reverb = _handed[at];
        _handed.RemoveAt(at);
        if (ReferenceEquals(reverb, _nativeCurrent)) _nativeCurrent = null;
        reverb.FreeNative();
        reverb.Dispose();
        return true;
    }

    /// <summary>
    /// The A/B switch: true plays the dry mix alone, false the reverb as set. The room keeps
    /// running underneath, so either way the change is a 20 ms fade, not a rebuild.
    /// </summary>
    public bool Bypass { get; set; }

    /// <summary>Last build error, if the file could not be loaded; null when all is well.</summary>
    public string? LastError { get; private set; }

    /// <summary>Set by the engine so the crossfade length is right; 48000 until then.</summary>
    public int SampleRateHint { get; set; } = 48000;

    /// <summary>
    /// Builds the response on the thread pool (<paramref name="build"/> returns null for none) and hands it to the
    /// native engine with the next plan. A later call supersedes an earlier one still building; null fades it out.
    /// </summary>
    internal void Set(Func<ConvolutionReverb?> build)
    {
        int generation = Interlocked.Increment(ref _generation);
        Interlocked.Increment(ref _building);
        _ = Task.Run(() =>
        {
            ConvolutionReverb? built = null;
            try
            {
                built = build();
                LastError = null;
            }
            catch (Exception e)
            {
                LastError = e.Message;
                EngineLog.Report("riverbero non costruito", e);
            }
            if (Volatile.Read(ref _generation) == generation)
            {
                var old = Interlocked.Exchange(ref _pending, new Pending(built));
                old?.Reverb?.Dispose();
            }
            else built?.Dispose();
            Interlocked.Decrement(ref _building);
        });
    }

    /// <summary>Frees what is held (engine going away, the native engine already stopped).</summary>
    public void Dispose()
    {
        Interlocked.Increment(ref _generation);   // a build still running is dropped when it lands
        Interlocked.Exchange(ref _pending, null)?.Reverb?.Dispose();
        foreach (var reverb in _handed)
        {
            reverb.FreeNative();
            reverb.Dispose();
        }
        _handed.Clear();
        _nativeCurrent = null;
    }
}
