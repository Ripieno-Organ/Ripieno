using System.Diagnostics;

namespace Ripieno.Player.Engine.Sound;

/// <summary>
/// Surround (6 Dec 2026): the engine only carries out what <see cref="SurroundRouting"/> decides - the bus of every
/// voice and the matrix of the plan. Here: the channels the card was opened with, the organ's «Tutto in stereo», and
/// the routing in use, made again only when one of the things it comes from changes (never while planning a block).
/// </summary>
public sealed partial class SoundEngine
{
    /// <summary>The channels of the card's stream (2 = stereo), given by <see cref="Detach"/> or by a wide <see cref="Render(Span{float}, int, Span{float})"/>.</summary>
    public int OutputChannels { get; internal set; } = 2;

    /// <summary>The organ's own «Tutto in stereo»: the rear microphones in front even on a surround card.</summary>
    public bool AllStereo { get; set; }

    /// <summary>What is playing where now (<see cref="SurroundRouting.Stereo"/> when nothing goes behind).</summary>
    public SurroundRouting Surround => Volatile.Read(ref _routing);

    private SurroundRouting _routing = SurroundRouting.Stereo;
    private OrganSound? _routedOrgan;
    private MicrophoneSimulation? _routedSimulation;
    private int _routedChannels;
    private bool _routedStereo;
    private bool[] _loadedMicrophones = [];

    private SurroundRouting RouteBlock(OrganSound organ, MicrophoneFeed? feed)
    {
        var simulation = feed?.Simulation;
        if (ReferenceEquals(organ, _routedOrgan) && ReferenceEquals(simulation, _routedSimulation) && _routedChannels == OutputChannels && _routedStereo == AllStereo)
            return _routing;
        if (!ReferenceEquals(organ, _routedOrgan))
        {
            _loadedMicrophones = new bool[organ.Microphones.Count];
            foreach (var pipe in organ.Pipes)
                if (pipe != null && (uint)pipe.Microphone < (uint)_loadedMicrophones.Length) _loadedMicrophones[pipe.Microphone] = true;
        }
        (_routedOrgan, _routedSimulation, _routedChannels, _routedStereo) = (organ, simulation, OutputChannels, AllStereo);
        var routing = SurroundRouting.For(OutputChannels, AllStereo, organ.Microphones, _loadedMicrophones, simulation?.Targets);
        Volatile.Write(ref _routing, routing);
        return routing;
    }

    /// <summary>
    /// The next block for a card of <paramref name="channels"/> channels, asked from here (tests, RipienoCheck): what a
    /// surround card would be given, without one. <paramref name="downmix"/> (stereo, may be empty) gets the buses summed.
    /// </summary>
    public void Render(Span<float> output, int channels, Span<float> downmix)
    {
        AudioGap.Enter();
        try
        {
            long started = Stopwatch.GetTimestamp();
            if (_control != null || NativeForBlock() is not { } native)
            {
                output.Clear();
                return;
            }
            OutputChannels = Math.Clamp(channels, 2, SurroundRouting.MaxOut);
            int frames = output.Length / OutputChannels;
            BeforeBlock(native, frames, started);
            native.BlockWide(output, frames, OutputChannels, downmix);
            AfterNative(native, started);
        }
        finally { AudioGap.Exit(); }
    }
}
