using System.Globalization;

namespace Ripieno.Player.Services;

/// <summary>
/// Linux: is the card the sound goes to held by another program (29 Dec 2026, the laptop: with the card taken by <c>aplay</c>
/// PortAudio never came back from the opening, and Ripieno stood there with its buttons dead and no word)? Asked to the kernel
/// before PortAudio is touched, as <c>AudioOutput.AskIfFree</c> does on Windows. The desktop's own sound server is not another
/// program: the sound goes through it. When the kernel or the desktop does not say, nothing is refused.
/// </summary>
internal static class LinuxCardHolder
{
    private static readonly string[] Servers = ["pipewire", "pipewire-pulse", "pulseaudio", "wireplumber", "jackd", "jackdbus"];

    /// <summary>Throws, saying which program, when the card <paramref name="device"/> plays on is taken.</summary>
    public static void AskIfFree(string? device)
    {
        if (!OperatingSystem.IsLinux() || (CardOf(device) ?? LinuxSystemVolume.CardNumber()) is not { } card) return;
        if (Holder(card) is { } program)
            throw new InvalidOperationException(L.F("la scheda audio è usata da un altro programma («{0}»): chiudilo e riprova", program));
    }

    /// <summary>The card in a name of PortAudio's, «HDA Intel PCH: ALC257 Analog (hw:0,0)»; null for «default», «pipewire»…</summary>
    internal static int? CardOf(string? device)
    {
        int at = device?.IndexOf("(hw:", StringComparison.Ordinal) ?? -1;
        if (at < 0) return null;
        string digits = new([.. device![(at + 4)..].TakeWhile(char.IsAsciiDigit)]);
        return int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out int card) ? card : null;
    }

    /// <summary>The program that has a playback side of the card open, null when it is free, ours or the sound server's.</summary>
    internal static string? Holder(int card, string proc = "/proc", int? self = null)
    {
        try
        {
            string folder = Path.Combine(proc, "asound", $"card{card}");
            if (!Directory.Exists(folder)) return null;
            foreach (string side in Directory.GetDirectories(folder, "pcm*p"))
                foreach (string sub in Directory.GetDirectories(side, "sub*"))
                {
                    if (Number(Path.Combine(sub, "status"), "owner_pid") is not { } thread) continue;   // «closed»
                    // The kernel names the thread that opened it: its program is the Tgid
                    int program = Number(Path.Combine(proc, $"{thread}", "status"), "Tgid") ?? thread;
                    if (program == (self ?? Environment.ProcessId)) continue;
                    string name = File.ReadAllText(Path.Combine(proc, $"{program}", "comm")).Trim();
                    if (name.Length > 0 && !Servers.Contains(name)) return name;
                }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } // gone meanwhile, or not ours to read
        return null;
    }

    private static int? Number(string file, string key)
    {
        if (!File.Exists(file)) return null;
        foreach (string line in File.ReadLines(file))
        {
            int colon = line.IndexOf(':');
            if (colon > 0 && line[..colon].Trim() == key)
                return int.TryParse(line[(colon + 1)..].Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int n) ? n : null;
        }
        return null;
    }
}
