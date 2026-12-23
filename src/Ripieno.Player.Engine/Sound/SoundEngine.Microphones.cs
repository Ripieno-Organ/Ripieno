using System.Diagnostics;

namespace Ripieno.Player.Engine.Sound;

/// <summary>
/// The simulated microphones (<see cref="MicrophoneSimulator"/>): the voices of the pipes that feed them are mixed into a
/// second lane, which goes through the simulation's response (dry + what the far microphones add) before joining the rest.
/// The convolution can be seconds of response over many pipes: it is the first thing given up when the CPU is short
/// (<see cref="GovernMicrophoneSimulation"/>), the pipes then sound alone, raised to the level of the whole.
/// </summary>
public sealed partial class SoundEngine
{
    private sealed record MicrophoneFeed(OrganSound Organ, bool[] Pipes, MicrophoneSimulation Simulation);

    /// <summary>Seconds of a calm load before a simulation given up is built again (so it does not come and go).</summary>
    public const double MicrophoneResumeSeconds = 10;

    /// <summary>
    /// Seconds the voices must keep the load high before the simulation is given up. 14 Nov 2026 (Skinner, «Su
    /// richiesta»): ONE late block with 2 voices (a garbage collection) gave it up at once, and the organ was quieter
    /// for the 30 s it then took to come back.
    /// </summary>
    public const double MicrophoneShedSeconds = 1;

    private readonly ReverbStage _microphones = new();
    private MicrophoneFeed? _microphoneFeed;
    private bool[]? _blockFeed;                  // this block: pipes mixed into the second lane, null = one lane
    private bool _microphonesShed;
    private long _calmSince, _busySince = Stopwatch.GetTimestamp();

    /// <summary>
    /// Plays the microphones of <paramref name="organ"/> chosen "simulated"; null switches them off. The response is
    /// built off the audio thread and faded in; the pipes go to their lane at once (heard dry until it lands).
    /// </summary>
    public void SetMicrophoneSimulation(OrganSound organ, MicrophoneSimulation? simulation)
    {
        _microphones.SampleRateHint = SampleRate;
        _microphonesShed = false;
        if (simulation == null)
        {
            Volatile.Write(ref _microphoneFeed, null);
            _microphones.Set(() => null);
            return;
        }
        BuildMicrophones(simulation);
        Volatile.Write(ref _microphoneFeed, new MicrophoneFeed(organ, simulation.FeedPipes, simulation));
    }

    private void BuildMicrophones(MicrophoneSimulation simulation)
    {
        int rate = SampleRate;
        var (mid, side) = simulation.InputGains(simulation.SourceCorrelation);
        bool background = !ReverbTailOnAudioThread;
        _microphones.Set(() => new ConvolutionReverb(simulation.ResponseAt(rate), 0, background) { InputMid = mid, InputSide = side });
    }

    /// <summary>The response of <see cref="SetMicrophoneSimulation"/> is still being built.</summary>
    public bool MicrophoneSimulationBuilding => _microphones.Building;

    /// <summary>The simulated microphones are playing for the organ installed.</summary>
    public bool SimulatingMicrophones => _blockFeed != null;

    /// <summary>Given up because the CPU was short (the pipes that fed them sound alone, at the level of the whole).</summary>
    public bool MicrophonesShed => _microphonesShed;

    /// <summary>
    /// Called often from outside the audio thread (the status poll): when the voices keep the load high for
    /// <see cref="MicrophoneShedSeconds"/> the simulation fades into its stand-in (same level, no room), and it comes
    /// back after <see cref="MicrophoneResumeSeconds"/> of calm. Returns true when it changed.
    /// </summary>
    public bool GovernMicrophoneSimulation()
    {
        // Level 1 is one spiky block (a garbage collection, a thread woken late, with two voices sounding): only the
        // voices keeping the load high are a reason, and Performance asks for the cheap settings from the start
        var governed = _governed;
        bool overloaded = Quality == QualityMode.Performance
            || (governed.Level >= 2 && governed.SmoothedLoad > LoadGovernor.CalmLoad);
        return GovernMicrophoneSimulation(overloaded, Stopwatch.GetTimestamp());
    }

    /// <summary>The same with the load and the clock given (tests).</summary>
    internal bool GovernMicrophoneSimulation(bool overloaded, long now)
    {
        var feed = Volatile.Read(ref _microphoneFeed);
        if (feed == null) return false;
        if (overloaded) _calmSince = now;
        else _busySince = now;
        if (overloaded && !_microphonesShed && Stopwatch.GetElapsedTime(_busySince, now).TotalSeconds >= MicrophoneShedSeconds)
        {
            _microphonesShed = true;
            StandInForMicrophones(feed.Simulation);
            return true;
        }
        if (!overloaded && _microphonesShed && Stopwatch.GetElapsedTime(_calmSince, now).TotalSeconds >= MicrophoneResumeSeconds)
        {
            _microphonesShed = false;
            BuildMicrophones(feed.Simulation);
            return true;
        }
        return false;
    }

    /// <summary>
    /// The simulation given up: the pipes that fed it sound alone, raised by what the simulated microphones added
    /// (<see cref="MicrophoneSimulation.SteadyGain"/>), so the volume stays and only their room goes. Costs nothing
    /// (a response of one silent tap) and comes in with the stage's crossfade.
    /// </summary>
    private void StandInForMicrophones(MicrophoneSimulation simulation)
    {
        int rate = SampleRate;
        _microphones.Set(() => new ConvolutionReverb(new ImpulseResponse(new float[1], new float[1], rate), 0)
        {
            WetGain = 0f,
            DryGain = simulation.SteadyGain,
        });
    }
}
