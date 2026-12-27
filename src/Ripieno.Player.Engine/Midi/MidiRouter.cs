using System.Runtime.InteropServices;
using Ripieno.Player.Engine.Model;
using Ripieno.Player.Engine.Sound;

namespace Ripieno.Player.Engine.Midi;

/// <summary>Where a manual listens, for the native router (midi.rs ManualBinding).</summary>
[StructLayout(LayoutKind.Sequential)]
public struct MidiRoute
{
    /// <summary>The device's slot, <see cref="MidiRouter.AnyDevice"/> or <see cref="MidiRouter.NoDevice"/>.</summary>
    public int Slot;
    /// <summary>1..16; 0 = not connected.</summary>
    public int Channel;
}

/// <summary>
/// The helps of «Una tastiera sola» as the native router takes them (midi.rs Helps); <see cref="OneKeyboard.On"/> makes them.
/// A manual is its place among the organ's; below 0 = none. <c>default</c> is not «no help»: use <see cref="None"/>.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public struct MidiHelps
{
    /// <summary>The manual the hands play; below 0 = no help at all.</summary>
    public int From;
    /// <summary>The first key of the right hand, as the keyboard sends it (before the transposer).</summary>
    public int Point;
    /// <summary>The manual of the feet, which gets the bass of the left hand.</summary>
    public int BassTo;
    /// <summary>The manual that also gets the highest key of the right hand.</summary>
    public int MelodyTo;
    /// <summary>The manual the right hand plays in place of <see cref="From"/>.</summary>
    public int Upper;

    public static readonly MidiHelps None = new() { From = -1, Point = OneKeyboard.DefaultPoint, BassTo = -1, MelodyTo = -1, Upper = -1 };
}

/// <summary>A message that came in (midi.rs MidiEvent).</summary>
[StructLayout(LayoutKind.Sequential)]
public struct RoutedMidi
{
    public int Slot;
    /// <summary>status | data1 &lt;&lt; 8 | data2 &lt;&lt; 16.</summary>
    public int Raw;
    /// <summary>1 = the native side already played it; 0 = left to this side (<see cref="MidiRouter.Play"/>).</summary>
    public int Played;
}

/// <summary>
/// MIDI input outside .NET (native\ripieno-audio, midi.rs; 10 Dec 2026): a note goes from the driver's thread to the
/// organ's console and the engine's keys without waiting for .NET. The one owner of «which manual listens to which
/// device and channel» while playing: this side gives it the bindings (<see cref="Route"/>) and hears of every
/// message afterwards (<see cref="Take"/>). On Windows the devices are opened there (WinMM); elsewhere whoever opens
/// them feeds each message in (<see cref="Feed"/>).
/// </summary>
public sealed unsafe class MidiRouter : IDisposable
{
    public const int AnyDevice = -1, NoDevice = -2;
    private const int FeedIt = 0, PlayIt = 1, HoldIt = 2, WakeIt = 3;

    private nint _router;
    private readonly List<nint> _ports = new();

    public MidiRouter()
    {
        NativeAudio.EnsureReady();
        _router = NativeAudio.ripieno_midi_router_new();
    }

    /// <summary>The product names of the system's MIDI inputs in device order (Windows; none elsewhere).</summary>
    public static IReadOnlyList<string> SystemInputs()
    {
        NativeAudio.EnsureReady();
        var names = new List<string>();
        char* name = stackalloc char[64];
        int count = NativeAudio.ripieno_midi_in_count();
        for (int i = 0; i < count; i++)
            names.Add(new string(name, 0, NativeAudio.ripieno_midi_in_name(i, name, 64)));
        return names;
    }

    /// <summary>Opens system input <paramref name="device"/>; its messages arrive as <paramref name="slot"/>. False when it refuses (busy, gone).</summary>
    public bool Open(int device, int slot)
    {
        nint port = NativeAudio.ripieno_midi_in_open(_router, device, slot);
        if (port == 0) return false;
        _ports.Add(port);
        return true;
    }

    public void CloseAll()
    {
        foreach (nint port in _ports) NativeAudio.ripieno_midi_in_close(port);
        _ports.Clear();
    }

    /// <summary>The organ the notes play (null = none), where each manual listens (in the organ's order) and the transposer.</summary>
    public void Route(OrganController? organ, ReadOnlySpan<MidiRoute> manuals, int transpose)
    {
        fixed (MidiRoute* m = manuals)
            NativeAudio.ripieno_midi_router_route(_router, organ?.Console.Handle ?? 0, m, manuals.Length, transpose);
        GC.KeepAlive(organ);
    }

    /// <summary>The helps of «Una tastiera sola» (<see cref="MidiHelps.None"/> = none); what the old ones held is let go.</summary>
    public void Help(MidiHelps helps) => NativeAudio.ripieno_midi_router_help(_router, &helps);

    /// <summary>A message from a device opened by this side, on its thread.</summary>
    public void Feed(int slot, int raw) => NativeAudio.ripieno_midi_router_do(_router, FeedIt, slot, raw);

    /// <summary>Plays a message that was left to this side (<see cref="RoutedMidi.Played"/> 0).</summary>
    public void Play(int slot, int raw) => NativeAudio.ripieno_midi_router_do(_router, PlayIt, slot, raw);

    /// <summary>While on, notes are not played natively: a listener decides and gives them back with <see cref="Play"/>.</summary>
    public void Hold(bool on) => NativeAudio.ripieno_midi_router_do(_router, HoldIt, on ? 1 : 0, 0);

    /// <summary>Waits for messages at most <paramref name="millis"/> and moves the oldest into <paramref name="into"/>; how many.</summary>
    public int Take(int millis, Span<RoutedMidi> into)
    {
        fixed (RoutedMidi* e = into) return NativeAudio.ripieno_midi_router_take(_router, millis, e, into.Length);
    }

    /// <summary>Ends a <see cref="Take"/> that is waiting.</summary>
    public void Wake() => NativeAudio.ripieno_midi_router_do(_router, WakeIt, 0, 0);

    /// <summary>Nobody may be inside <see cref="Take"/> any more.</summary>
    public void Dispose()
    {
        CloseAll();
        NativeAudio.ripieno_midi_router_free(_router);
        _router = 0;
    }
}
