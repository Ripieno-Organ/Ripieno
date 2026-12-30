using System.IO;
using Ripieno.Player.Services;
using Xunit;
using Xunit.Abstractions;

namespace Ripieno.Player.Ui.Tests;

/// <summary>
/// Never beside other tests. And run it with the filter, in a process of its own: opening the real card
/// (AudioOutput.Start, with either engine, also the usual one) in the process where the other tests of this project
/// have run, or are running, brings the test host down with an internal CLR error 0x80131506 (16 Nov 2026; cause not
/// found - the program opens the card all day beside the same windows without it).
/// </summary>
[CollectionDefinition("Scheda audio", DisableParallelization = true)]
public sealed class SoundCardCollection;

/// <summary>
/// The real sound card calling the native engine. Opens the PC's card, so it runs
/// only when asked: set RIPIENO_PROVA_SCHEDA to "condiviso" (the Windows default device, shared: other programs go
/// on playing) or "esclusivo" (the card for the test alone for a few seconds), then
///   dotnet test tests\Ripieno.Player.Ui.Tests --filter NativeCardOutputTests
/// No organ is loaded: what is played is silence.
/// </summary>
[Collection("Scheda audio")]
public class NativeCardOutputTests(ITestOutputHelper output)
{
    [Fact]
    public void The_cards_format_is_told_by_the_bits_that_count()
    {
        // 29 Dec 2026: what the card really gets, beside the rate and the buffer
        Assert.Equal("24 bit (in 32)", PortAudioOut.FormatText(32, 24, false));
        Assert.Equal("16 bit", PortAudioOut.FormatText(16, 16, false));
        Assert.Equal("32 bit in virgola mobile", PortAudioOut.FormatText(32, 32, true));
        Assert.Null(PortAudioOut.FormatText(0, 0, false));
    }

    [Fact]
    public void The_card_asks_the_native_engine_for_its_buffers_and_the_recorder_gets_them()
    {
        string? asked = Environment.GetEnvironmentVariable("RIPIENO_PROVA_SCHEDA");
        if (asked is not ("condiviso" or "esclusivo")) return;   // not asked: nothing opened
        var settings = new PlayerSettings
        {
            Driver = asked == "esclusivo" ? AudioDriver.WasapiExclusive : AudioDriver.WasapiShared,
            AudioDevice = null,
            BufferFrames = 480,
        };
        using var audio = new AudioOutput();
        var engine = audio.Start(settings);
        output.WriteLine($"{audio.Description} · latenza {audio.LatencyMs:0.0} ms · {audio.Notice}");
        Assert.True(engine.Detached);

        string file = Path.Combine(Path.GetTempPath(), $"ripieno-prova-scheda-{Guid.NewGuid():N}.wav");
        try
        {
            audio.Recorder.Start(engine.SampleRate, file);
            // Collections while the card plays: with the engine outside .NET they must not cost a buffer
            var until = DateTime.UtcNow.AddSeconds(3);
            int collections = 0;
            var junk = new List<object[]>();
            while (DateTime.UtcNow < until)
            {
                for (int i = 0; i < 500; i++) junk.Add(new object[500]);
                if (junk.Count > 20000) junk.RemoveRange(0, 10000);
                GC.Collect(2, GCCollectionMode.Forced, blocking: true);
                collections++;
                Thread.Sleep(5);
            }
            var recorded = audio.Recorder.Elapsed;
            audio.Recorder.Stop();
            output.WriteLine($"{collections} collezioni bloccanti in 3 s · registrati {recorded.TotalSeconds:0.00} s · buffer che la scheda dice mancati: {audio.CardUnderruns} · blocchi in ritardo {engine.LateBlocks}");
            Assert.InRange(recorded.TotalSeconds, 2.5, 3.5);
            Assert.Equal(0, audio.CardUnderruns);
        }
        finally
        {
            audio.Stop();
            try { File.Delete(file); } catch (IOException) { }
        }
        Assert.False(engine.Detached);
    }

    /// <summary>
    /// The stall watch (17 Nov 2026) never fires on a card that plays: 5 s of silence, no «Failed».
    /// Same RIPIENO_PROVA_SCHEDA switch as above.
    /// </summary>
    [Fact]
    public void A_playing_card_is_never_taken_for_stalled()
    {
        string? asked = Environment.GetEnvironmentVariable("RIPIENO_PROVA_SCHEDA");
        if (asked is not ("condiviso" or "esclusivo")) return;
        var settings = new PlayerSettings
        {
            Driver = asked == "esclusivo" ? AudioDriver.WasapiExclusive : AudioDriver.WasapiShared,
            AudioDevice = null,
            BufferFrames = 480,
        };
        using var audio = new AudioOutput();
        var failures = new List<Exception>();
        audio.Failed += ex => { lock (failures) failures.Add(ex); };
        audio.Start(settings);
        output.WriteLine($"{audio.Description} · {audio.Notice}");
        Thread.Sleep(5000);
        audio.Stop();
        lock (failures) Assert.Empty(failures);
    }
}
