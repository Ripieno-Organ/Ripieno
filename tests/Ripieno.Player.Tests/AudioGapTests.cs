using Ripieno.Player.Engine.Sound;

namespace Ripieno.Player.Tests;

/// <summary>The pauses of the audio are of the whole program: tried alone, while no other test renders.</summary>
[CollectionDefinition("pause dell'audio", DisableParallelization = true)]
public sealed class AudioGapCollection;

/// <summary>
/// What can wait (the decoders of the samples read on demand, 13 Nov 2026) works between one audio block and the next.
/// </summary>
[Collection("pause dell'audio")]
public sealed class AudioGapTests
{
    [Fact]
    public void Work_that_can_wait_is_done_between_two_audio_blocks()
    {
        Task<long> waiter;
        AudioGap.Enter();
        try
        {
            waiter = Task.Run(() => { var c = System.Diagnostics.Stopwatch.StartNew(); AudioGap.Wait(5000); return c.ElapsedMilliseconds; });
            Thread.Sleep(150);
            Assert.False(waiter.IsCompleted);   // waits while the block is rendered
        }
        finally { AudioGap.Exit(); }
        Assert.True(waiter.Wait(8000));
        Assert.True(waiter.Result >= 100);

        // A block that never ends: the work goes on after the time given
        AudioGap.Enter();
        try
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            AudioGap.Wait(30);
            Assert.InRange(clock.ElapsedMilliseconds, 15, 2000);
        }
        finally { AudioGap.Exit(); }
    }
}
