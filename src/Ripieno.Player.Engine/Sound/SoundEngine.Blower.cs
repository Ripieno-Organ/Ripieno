namespace Ripieno.Player.Engine.Sound;

/// <summary>
/// The blower: Ripieno's own (<see cref="SyntheticBlower"/>) for a set without a recorded one, its preview from the
/// settings, and the spin-up of a recorded blower (8-9 Dec 2026). In the Hauptwerk recording of Szczecinek the blower rises
/// about 17 dB over the first 4-5 s after the organ starts, then stays steady; Ripieno played Blower.wav at full level from
/// the first block. Ripieno's own blower carries its spin-up in its sound (pitch and level rise together), so the engine's
/// rise is only for the recorded ones; it starts again from the switch-on each time it is switched on.
/// </summary>
public sealed partial class SoundEngine
{
    /// <summary>How long a recorded blower takes to reach its level, from the organ's start or from being switched on.</summary>
    internal const double BlowerRiseSeconds = 4.5;

    /// <summary>Where the rise starts, under the steady level (Szczecinek: about -57 to -40 dBFS).</summary>
    internal const double BlowerRiseFromDb = -18;

    /// <summary>
    /// Plays Ripieno's own blower: the organ chose one of Ripieno's voices, also in place of its recorded one
    /// (OrganAudio.Blower, 10 Dec 2026). Read at every block:
    /// switching it on starts the blower from its switch-on, off lets it go.
    /// </summary>
    public bool SyntheticBlowerOn { get; set; }

    /// <summary>
    /// Plays Ripieno's blower alone, whatever the organ and the switch above, for the preview in the settings: the organ's
    /// recorded blower is silent meanwhile and the level is the organ's «Volume elettroventilatore» even when it is switched off.
    /// </summary>
    public bool SyntheticBlowerPreview { get; set; }

    /// <summary>
    /// Level of Ripieno's blower against this organ (<see cref="OrganLevel.SyntheticBlowerDb"/>, linear): as far under a
    /// loud or a soft organ as under one at the reference level. Over the organ's own blower level.
    /// </summary>
    public float SyntheticBlowerGain { get; set; } = 1f;

    private long _blowerRiseStart;
    private volatile bool _blowerRestart;
    private volatile float _blowerLevel = 1f;
    private volatile PendingBlower? _pendingBlower;
    private bool _previewing;
    private int _syntheticBlowerPipe = -1;

    private sealed record PendingBlower(OrganSound Organ, PipeSound Pipe);

    // Spin-up of each noise kind (index = GoNoiseKind), only the blower's moves
    private readonly float[] _noiseRise = [1f, 1f, 1f, 1f];

    /// <summary>
    /// Changes the voice of Ripieno's blower in <paramref name="organ"/> (if that is still the organ playing): the audio
    /// thread lets the old one go and starts the new one from its switch-on. <paramref name="pipe"/> is made off the audio
    /// thread (<see cref="SyntheticBlower.Pipe"/>), on the windchest of the one it replaces.
    /// </summary>
    public void ChangeSyntheticBlower(OrganSound organ, PipeSound pipe) => _pendingBlower = new PendingBlower(organ, pipe);

    /// <summary>
    /// Level of a blower <paramref name="seconds"/> after it was started, linear: from <see cref="BlowerRiseFromDb"/> to
    /// 0 dB like a fan coming up to speed, fast at first and settling at the end (dB eased out, quadratic).
    /// </summary>
    internal static float BlowerRise(double seconds)
    {
        if (seconds >= BlowerRiseSeconds) return 1f;
        double rest = 1 - Math.Max(0, seconds) / BlowerRiseSeconds;
        return (float)Math.Pow(10, BlowerRiseFromDb * rest * rest / 20);
    }

    /// <summary>
    /// What the noise voices are multiplied by, for the plan: each kind's level and rise; for the blowers, Ripieno's
    /// own takes no rise (its sound has one) and, while previewing, sounds alone at the organ's blower level.
    /// </summary>
    private unsafe void NoiseLevels(ref NativePlanHeader header)
    {
        const int blower = (int)Ripieno.Core.Models.Go.GoNoiseKind.Blower;
        for (int kind = 0; kind < _noiseGain.Length; kind++) header.Noise[kind] = _noiseGain[kind] * _noiseRise[kind];
        // The recorded blower is silent while Ripieno's sounds in its place
        if (_previewing || SyntheticBlowerOn) header.Noise[blower] = 0f;
        header.BlowerKind = blower;
        header.BlowerPipe = _syntheticBlowerPipe;
        header.BlowerFactor = (_previewing ? _blowerLevel : _noiseGain[blower]) * SyntheticBlowerGain;
    }

    // Ripieno's blower was asked to sound (its key is on in the engine)
    private volatile bool _blowerOn;

    /// <summary>Starts, changes or lets go of Ripieno's blower as asked, then moves the recorded one's rise on. Once per block, after its events.</summary>
    private void UpdateBlower(OrganSound organ)
    {
        int pipe = organ.SyntheticBlower;
        _syntheticBlowerPipe = pipe;
        bool restart = _blowerRestart;
        _blowerRestart = false;
        if (_native is not { } native) return;
        if (_pendingBlower is { } pending && pending.Organ == organ && (uint)pipe < (uint)organ.Pipes.Length && _table is { } table)
        {
            _pendingBlower = null;
            if (_blowerOn) native.Key(NativeEngine.PipeOff, pipe);
            _blowerOn = false;
            organ.Pipes[pipe] = pending.Pipe;
            native.Key(NativeEngine.SetPipe, pipe, table.NewPipe(pending.Pipe));
        }
        if ((uint)pipe < (uint)organ.Pipes.Length)
        {
            bool preview = SyntheticBlowerPreview;
            bool wanted = preview || SyntheticBlowerOn;
            // Switched on again (or the preview begins): from the switch-on, as a new start fades the old voice out
            if (wanted && (!_blowerOn || restart || preview && !_previewing))
            {
                native.Key(NativeEngine.PipeOn, pipe);
                _blowerOn = true;
            }
            else if (!wanted && _blowerOn)
            {
                native.Key(NativeEngine.PipeOff, pipe);
                _blowerOn = false;
            }
            _previewing = preview;
        }
        if (restart) _blowerRiseStart = _frame;
        _noiseRise[(int)Ripieno.Core.Models.Go.GoNoiseKind.Blower] = BlowerRise((_frame - _blowerRiseStart) / (double)SampleRate);
    }
}
