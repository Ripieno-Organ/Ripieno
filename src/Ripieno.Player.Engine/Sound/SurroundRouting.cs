using Ripieno.Player.Engine.Model;

namespace Ripieno.Player.Engine.Sound;

/// <summary>
/// What the user asks of the speakers (general settings, audio tab). <see cref="Auto"/>: surround by itself when
/// Windows says the device has the speakers for it, stereo otherwise. The others force it: all in stereo, or that
/// many channels when the card can open them (for the cards that cannot tell: ASIO, Linux, macOS).
/// </summary>
public enum SurroundMode { Auto, Stereo, Quad, Surround51, Surround71 }

/// <summary>
/// THE owner of the surround choice (6 Dec 2026; SSOT): how many channels the card is opened with, which microphones
/// of an organ go behind, and which channels each bus of the native engine goes to. The engine (plan header), the
/// audio output and the settings pages all read it here; nothing else decides.
/// The engine's shape is GrandOrgue's (audio groups mixed apart + a gain matrix to the channels); there the user
/// fills groups and matrix by hand, here they come from the microphones' names and the card's channels.
/// Bus 0 = the front pair (everything, on a stereo card), bus 1 = the rear microphones: the ones whose name says far
/// or behind (<see cref="PerspectiveFinder.SaidDistance"/> = 2: Rear, Surround, DIST, Lontano...), real or simulated.
/// </summary>
public sealed class SurroundRouting
{
    /// <summary>MAX_BUSES and MAX_OUT of engine.rs.</summary>
    public const int MaxBuses = 4, MaxOut = 8;

    /// <summary>Everything in front: a stereo card, an organ without rear microphones, or the user's «Tutto in stereo».</summary>
    public static readonly SurroundRouting Stereo = new(2, 1, 0, [], "");

    public int Channels { get; }
    public int Buses { get; }
    /// <summary>The bus what the simulated microphones add goes to; 0 = on top of their source.</summary>
    public int WetBus { get; }
    /// <summary>What goes behind, for the log and the pages; empty when nothing does.</summary>
    public string Behind { get; }
    private readonly byte[] _busOfMicrophone;
    private readonly float[] _matrix = new float[MaxOut * 2 * MaxBuses];

    private SurroundRouting(int channels, int buses, int wetBus, byte[] busOfMicrophone, string behind)
    {
        (Channels, Buses, WetBus, _busOfMicrophone, Behind) = (channels, buses, wetBus, busOfMicrophone, behind);
        Send(0, 0, 1, 1f);
        var rear = RearChannels(channels);
        float gain = rear.Length > 2 ? MathF.Sqrt(0.5f) : 1f;   // two pairs behind (7.1): the same power as one
        for (int i = 0; i + 1 < rear.Length; i += 2)
            for (int bus = 1; bus < MaxBuses; bus++) Send(bus, rear[i], rear[i + 1], gain);
    }

    private void Send(int bus, int left, int right, float gain)
    {
        _matrix[left * 2 * MaxBuses + 2 * bus] = gain;
        _matrix[right * 2 * MaxBuses + 2 * bus + 1] = gain;
    }

    /// <summary>The bus of a pipe by its microphone (<see cref="PipeSound.Microphone"/>, -1 = a set with one).</summary>
    public int BusOf(int microphone) => (uint)microphone < (uint)_busOfMicrophone.Length ? _busOfMicrophone[microphone] : 0;

    /// <summary>Gain of each side of each bus into each channel: channel c from side k (2 * bus + right) at c * 2 * MaxBuses + k.</summary>
    public ReadOnlySpan<float> Matrix => _matrix;

    /// <summary>
    /// The channels of the rear pairs in the order Windows (and every 5.1/7.1 card) numbers them: 4.0 = FL FR BL BR,
    /// 5.1 = FL FR C LFE BL BR, 7.1 = FL FR C LFE BL BR SL SR (back and side both play the rear microphones).
    /// Empty = no rear speakers: stereo.
    /// </summary>
    public static int[] RearChannels(int channels) => channels switch
    {
        4 => [2, 3],
        6 => [4, 5],
        8 => [4, 5, 6, 7],
        _ => [],
    };

    /// <summary>The channels a mode asks for; 0 = whatever the device says.</summary>
    public static int ChannelsOf(SurroundMode mode) => mode switch
    {
        SurroundMode.Quad => 4,
        SurroundMode.Surround51 => 6,
        SurroundMode.Surround71 => 8,
        SurroundMode.Stereo => 2,
        _ => 0,
    };

    /// <summary>
    /// The channels to open the card with.
    /// </summary>
    /// <param name="cardChannels">The most channels the device can open.</param>
    /// <param name="speakers">
    /// The speakers Windows has for the device (its shared format: 2, 4, 6, 8); 0 = nobody can tell (ASIO, Linux,
    /// macOS: a card with 8 outputs is not a room with 8 speakers).
    /// </param>
    public static int ChannelsFor(SurroundMode mode, int cardChannels, int speakers)
    {
        int wanted = mode == SurroundMode.Auto ? speakers : ChannelsOf(mode);
        return wanted <= cardChannels && RearChannels(wanted).Length > 0 ? wanted : 2;
    }

    /// <summary>The modes the settings page offers for a card: always Auto and Stereo, then what it can open.</summary>
    public static IReadOnlyList<SurroundMode> Offered(int cardChannels) =>
        [SurroundMode.Auto, SurroundMode.Stereo,
            .. new[] { SurroundMode.Quad, SurroundMode.Surround51, SurroundMode.Surround71 }.Where(m => ChannelsOf(m) <= cardChannels)];

    /// <summary>True when the microphone's name says it stands far or behind.</summary>
    public static bool IsRear(string label) => PerspectiveFinder.SaidDistance(label) == 2;

    /// <summary>
    /// The routing of an organ on a card.
    /// </summary>
    /// <param name="channels">The channels the card was opened with.</param>
    /// <param name="allStereo">The organ's own «Tutto in stereo».</param>
    /// <param name="microphones"><see cref="OrganSound.Microphones"/>.</param>
    /// <param name="loaded">Which of them have pipes loaded (same order).</param>
    /// <param name="simulated">The simulated microphones playing (<see cref="MicrophoneSimulation.Targets"/>); null = none.</param>
    public static SurroundRouting For(int channels, bool allStereo, IReadOnlyList<string> microphones, IReadOnlyList<bool> loaded, IReadOnlyList<string>? simulated)
    {
        if (allStereo || RearChannels(channels).Length == 0) return Stereo;
        var bus = new byte[microphones.Count];
        var behind = new List<string>();
        bool front = microphones.Count == 0;
        for (int m = 0; m < microphones.Count; m++)
        {
            if (m >= loaded.Count || !loaded[m]) continue;
            if (IsRear(microphones[m])) { bus[m] = 1; behind.Add(microphones[m]); }
            else front = true;
        }
        // Only far microphones loaded: they are the organ, in front
        if (!front) { Array.Clear(bus); behind.Clear(); }
        int wet = simulated != null && simulated.Any(IsRear) ? 1 : 0;
        if (wet != 0) behind.AddRange(simulated!.Where(IsRear).Select(s => s + " (simulato)"));
        return behind.Count == 0 ? Stereo : new SurroundRouting(channels, 2, wet, bus, string.Join(", ", behind));
    }
}
