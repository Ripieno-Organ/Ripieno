using Ripieno.Player.Engine.Midi;
using Xunit;

namespace Ripieno.Player.Tests;

/// <summary>What the phone adds to the MIDI input (24 Dec 2026): bytes into messages, a keyboard given to a manual.</summary>
public sealed class ConsoleMidiTests
{
    private static List<int> Read(params byte[][] pieces)
    {
        var got = new List<int>();
        var framer = new MidiFramer(got.Add);
        foreach (var p in pieces) framer.Feed(p);
        return got;
    }

    private static int Raw(int status, int a, int b = 0) => status | a << 8 | b << 16;

    [Fact]
    public void AMessageCutInPiecesIsPutTogether() =>
        Assert.Equal([Raw(0x90, 60, 100)], Read([0x90], [60], [100]));

    [Fact]
    public void RunningStatusKeepsTheLastStatusAndClockBytesPassThrough() =>
        Assert.Equal([Raw(0x91, 60, 100), Raw(0x91, 60, 0), Raw(0xC1, 5), Raw(0xC1, 6)], Read([0x91, 60, 0xF8, 100, 60, 0xFE, 0, 0xC1, 5, 6]));

    [Fact]
    public void SystemExclusiveIsSkippedAndEndsTheRunningStatus() =>
        Assert.Equal([Raw(0x80, 60, 0)], Read([0xF0, 0x7E, 1, 2], [3, 0xF7, 9, 9, 0x80, 60, 0]));

    [Fact]
    public void AKeyboardGivenToAManualLeavesTheOneItHad()
    {
        MidiBinding[] rows = [new(null, 3), new(null, 1), new(null, 2)];
        ConsoleMidi.Give(rows, 2, new("Cavo", 1));
        Assert.Equal([new(null, 3), MidiBinding.None, new("Cavo", 1)], rows);
        ConsoleMidi.Give(rows, 0, new("Pedaliera", 1));   // another device on the same channel
        Assert.Equal(new MidiBinding("Cavo", 1), rows[2]);
    }

    [Fact]
    public void WithoutAChoiceTheLowestManualIsOnChannelOneAndThePedalAfterTheManuals()
    {
        Assert.Equal([3, 1, 2], ConsoleMidi.UsualChannels(3, true));
        Assert.Equal([1], ConsoleMidi.UsualChannels(1, false));
    }
}
