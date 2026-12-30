using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;

namespace Ripieno.Player.Services;

/// <summary>
/// One MIDI input through RtMidi's C interface (librtmidi 5 or later: ALSA on Linux, CoreMIDI on macOS), the MIDI of
/// Linux and macOS (20 Nov 2026); Windows keeps NAudio's WinMM in <see cref="MidiInput"/>. RtMidi calls
/// <see cref="Received"/> on its own thread with the raw message packed as WinMM does (status | data1 &lt;&lt; 8 | data2 &lt;&lt; 16).
/// </summary>
internal sealed unsafe class RtMidiIn : IDisposable
{
    internal const string Library = "rtmidi";

    // struct RtMidiWrapper { void* ptr; void* data; bool ok; const char* msg; }
    [StructLayout(LayoutKind.Sequential)]
    private struct Wrapper
    {
        public IntPtr Ptr, Data;
        public byte Ok;
        public IntPtr Message;
    }

    [DllImport(Library)] private static extern Wrapper* rtmidi_in_create_default();
    [DllImport(Library)] private static extern void rtmidi_in_free(Wrapper* device);
    [DllImport(Library)] private static extern uint rtmidi_get_port_count(Wrapper* device);
    [DllImport(Library)] private static extern int rtmidi_get_port_name(Wrapper* device, uint port, byte* buffer, int* length);
    [DllImport(Library)] private static extern void rtmidi_open_port(Wrapper* device, uint port, byte* name);
    [DllImport(Library)] private static extern void rtmidi_close_port(Wrapper* device);
    [DllImport(Library)] private static extern void rtmidi_in_set_callback(Wrapper* device,
        delegate* unmanaged[Cdecl]<double, byte*, nuint, void*, void> callback, void* user);
    [DllImport(Library)] private static extern void rtmidi_in_cancel_callback(Wrapper* device);

    /// <summary>The input ports in port order, by names that stay the same when a keyboard is plugged in again.</summary>
    public static List<string> PortNames()
    {
        var device = Create();
        try
        {
            var names = new List<string>();
            uint count = rtmidi_get_port_count(device);
            for (uint i = 0; i < count; i++) names.Add(StableName(PortName(device, i)));
            return names;
        }
        finally
        {
            rtmidi_in_free(device);
        }
    }

    /// <summary>
    /// On Linux RtMidi ends the name with the ALSA numbers of the port («Digital Keyboard:Digital Keyboard MIDI 1 24:0»), given in the
    /// order things are plugged in: a manual bound to that name lost its keyboard the next time (27 Dec 2026). Two equal
    /// keyboards are told apart by MidiDeviceNames.MakeUnique, as on Windows.
    /// </summary>
    internal static string StableName(string name) =>
        OperatingSystem.IsLinux() ? System.Text.RegularExpressions.Regex.Replace(name, @" \d+:\d+$", "") : name;

    private static Wrapper* Create()
    {
        var device = rtmidi_in_create_default();
        if (device == null) throw new InvalidOperationException("RtMidi: no MIDI input");
        if (device->Ok == 0)
        {
            string text = Text(device);
            rtmidi_in_free(device);
            throw new InvalidOperationException("RtMidi: " + text);
        }
        return device;
    }

    private static string Text(Wrapper* device) => Marshal.PtrToStringUTF8(device->Message) ?? "?";

    private static string PortName(Wrapper* device, uint port)
    {
        int length = 0;
        rtmidi_get_port_name(device, port, null, &length);
        if (length <= 1) return $"MIDI {port + 1}";
        var buffer = stackalloc byte[length];
        rtmidi_get_port_name(device, port, buffer, &length);
        return Marshal.PtrToStringUTF8((IntPtr)buffer) ?? $"MIDI {port + 1}";
    }

    private Wrapper* _device;
    private GCHandle _self;

    /// <summary>A message came in (RtMidi's thread).</summary>
    public event Action<int>? Received;

    /// <summary>Opens input port <paramref name="port"/>; throws when RtMidi refuses (busy, gone).</summary>
    public RtMidiIn(int port)
    {
        _device = Create();
        _self = GCHandle.Alloc(this);
        rtmidi_in_set_callback(_device, &Callback, (void*)GCHandle.ToIntPtr(_self));
        var name = Encoding.UTF8.GetBytes("Ripieno\0");
        fixed (byte* n = name) rtmidi_open_port(_device, (uint)port, n);
        if (_device->Ok == 0)
        {
            string text = Text(_device);
            Dispose();
            throw new InvalidOperationException("RtMidi: " + text);
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void Callback(double timeStamp, byte* message, nuint size, void* user)
    {
        if (size == 0 || size > 3) return;   // channel messages only (system exclusive is ignored by RtMidi by default)
        if (GCHandle.FromIntPtr((IntPtr)user).Target is not RtMidiIn self) return;
        int raw = message[0];
        if (size > 1) raw |= message[1] << 8;
        if (size > 2) raw |= message[2] << 16;
        try { self.Received?.Invoke(raw); }
        catch (Exception ex) { AudioLoadLog.AppendError("MIDI (RtMidi)", ex); }   // never into RtMidi's thread
    }

    public void Dispose()
    {
        if (_device != null)
        {
            rtmidi_in_cancel_callback(_device);
            rtmidi_close_port(_device);
            rtmidi_in_free(_device);
            _device = null;
        }
        if (_self.IsAllocated) _self.Free();
    }
}
