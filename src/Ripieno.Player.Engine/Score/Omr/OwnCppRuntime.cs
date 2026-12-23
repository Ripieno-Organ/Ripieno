using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Ripieno.Player.Engine.Score.Omr;

/// <summary>
/// The Microsoft C++ runtime Ripieno ships beside its exe (msvcp140, vcruntime140, vcruntime140_1, 14.51), loaded by full
/// path before anything asks for it by name (24 Nov 2026, the user: «windows è un disastro, facciamo in modo di avere
/// tutto dentro ripieno»). Windows resolves a DLL import by name to a module already loaded: once these are in, ONNX
/// Runtime and every other native library get them, never the old copy in System32 (14.31 on the office PC, with which
/// ONNX Runtime 1.29 fails to start). Call it as early as possible: at the start of the program, and before ONNX Runtime.
/// </summary>
public static class OwnCppRuntime
{
    private static readonly string[] Files = ["vcruntime140.dll", "vcruntime140_1.dll", "msvcp140.dll"];
    private static int s_done;

    /// <summary>What happened, for the log: which copy of msvcp140.dll the process holds.</summary>
    public static string Report { get; private set; } = "";

    public static void Load()
    {
        if (!OperatingSystem.IsWindows() || Interlocked.Exchange(ref s_done, 1) == 1) return;
        string folder = AppContext.BaseDirectory;
        foreach (string file in Files)
        {
            string path = Path.Combine(folder, file);
            if (!File.Exists(path)) continue;
            try { NativeLibrary.Load(path); }
            catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException) { Report += $"{file}: {ex.Message} "; }
        }
        var held = Process.GetCurrentProcess().Modules.Cast<ProcessModule>()
            .Where(m => string.Equals(m.ModuleName, "msvcp140.dll", StringComparison.OrdinalIgnoreCase))
            .Select(m => $"{m.FileName} {m.FileVersionInfo.FileVersion}");
        Report += "msvcp140 in uso: " + string.Join("; ", held);
    }
}
