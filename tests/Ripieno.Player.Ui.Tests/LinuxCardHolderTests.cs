using Ripieno.Player.Services;
using Xunit;

namespace Ripieno.Player.Ui.Tests;

/// <summary>Who holds the card, out of a made-up /proc: the same answers on every system the tests run on.</summary>
public sealed class LinuxCardHolderTests : IDisposable
{
    private readonly string _proc = Directory.CreateTempSubdirectory("ripieno-proc").FullName;
    public void Dispose() => Directory.Delete(_proc, true);

    private void Write(string path, string text)
    {
        string file = Path.Combine(_proc, path);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, text);
    }

    private void Held(string side, int thread, int program, string name)
    {
        Write($"asound/card0/{side}/sub0/status", $"state: RUNNING\nowner_pid   : {thread}\ntrigger_time: 12.5\n");
        Write($"{thread}/status", $"Name:\tdata-loop.0\nTgid:\t{program}\nPid:\t{thread}\n");
        Write($"{program}/comm", name + "\n");
    }

    [Fact]
    public void AnotherProgramIsNamed()
    {
        Held("pcm0p", 4321, 4321, "aplay");
        Assert.Equal("aplay", LinuxCardHolder.Holder(0, _proc));
        Assert.Null(LinuxCardHolder.Holder(1, _proc));
    }

    [Theory]
    [InlineData("pipewire")]
    [InlineData("pulseaudio")]
    public void TheSoundServerIsNotAnotherProgram(string server)
    {
        Held("pcm0p", 902, 900, server);
        Assert.Null(LinuxCardHolder.Holder(0, _proc));
    }

    [Fact]
    public void OursAClosedOneAndAMicrophoneAreFree()
    {
        Held("pcm0p", 77, 70, "Ripieno");
        Write("asound/card0/pcm1p/sub0/status", "closed\n");
        Held("pcm0c", 500, 500, "arecord");
        Assert.Null(LinuxCardHolder.Holder(0, _proc, self: 70));
    }

    [Theory]
    [InlineData("HDA Intel PCH: ALC257 Analog (hw:0,0)", 0)]
    [InlineData("M-Track Duo HD: USB Audio (hw:12,0)", 12)]
    [InlineData("default", null)]
    [InlineData(null, null)]
    public void TheCardInTheNameOfADevice(string? device, int? card) => Assert.Equal(card, LinuxCardHolder.CardOf(device));
}
