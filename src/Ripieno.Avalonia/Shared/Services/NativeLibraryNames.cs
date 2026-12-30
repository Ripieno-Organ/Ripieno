using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Ripieno.Player.Services;

/// <summary>
/// Where the system libraries of PortAudio and RtMidi are on Linux and macOS (20 Nov 2026). .NET looks for
/// «portaudio» as libportaudio.so / .dylib beside the program and on the system's paths, but the distributions ship
/// only the versioned name (libportaudio.so.2, librtmidi.so.6/7) and Homebrew puts its libraries in folders macOS does
/// not search (/opt/homebrew/lib, /usr/local/lib). Windows: nothing changes, the DLLs beside the program are used.
/// </summary>
internal static class NativeLibraryNames
{
    private static readonly Dictionary<string, string[]> Candidates = new(StringComparer.Ordinal)
    {
        ["portaudio"] =
        [
            "libportaudio.so.2", "libportaudio.so",
            "libportaudio.2.dylib", "libportaudio.dylib",
            "/opt/homebrew/lib/libportaudio.dylib", "/usr/local/lib/libportaudio.dylib",
        ],
        [RtMidiIn.Library] =
        [
            "librtmidi.so.7", "librtmidi.so.6", "librtmidi.so",
            "librtmidi.dylib", "/opt/homebrew/lib/librtmidi.dylib", "/usr/local/lib/librtmidi.dylib",
        ],
    };

#pragma warning disable CA2255   // a module initializer is the only place that runs before the first P/Invoke of this assembly
    [ModuleInitializer]
#pragma warning restore CA2255
    internal static void Register()
    {
        if (OperatingSystem.IsWindows()) return;
        NativeLibrary.SetDllImportResolver(typeof(NativeLibraryNames).Assembly, Resolve);
    }

    /// <summary>
    /// The native libraries Ripieno cannot play without that this PC does not load, none when all is well: what «--prova-avvio»
    /// answers with (28 Dec 2026: on Ubuntu 20.04 the engine asks a newer system library than is there, and the check said 0).
    /// </summary>
    public static List<string> Missing()
    {
        var own = typeof(NativeLibraryNames).Assembly;
        var missing = new[] { "ripieno_audio", "ripieno_3d" }.Where(name => !NativeLibrary.TryLoad(name, own, null, out _)).ToList();
        if (!OperatingSystem.IsWindows()) missing.AddRange(Candidates.Keys.Where(name => Resolve(name, own, null) == IntPtr.Zero));
        return missing;
    }

    private static IntPtr Resolve(string name, Assembly assembly, DllImportSearchPath? searchPath)
    {
        if (!Candidates.TryGetValue(name, out var names)) return IntPtr.Zero;   // the usual search
        // A copy beside the program wins (a packaged build), then the system's
        if (NativeLibrary.TryLoad(name, assembly, searchPath, out var beside)) return beside;
        foreach (var candidate in names)
            if (NativeLibrary.TryLoad(candidate, out var handle)) return handle;
        return IntPtr.Zero;
    }
}
