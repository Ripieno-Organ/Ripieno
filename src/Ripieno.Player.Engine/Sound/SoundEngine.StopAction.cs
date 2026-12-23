using System.Diagnostics;

namespace Ripieno.Player.Engine.Sound;

/// <summary>Ripieno's drawstop noise (<see cref="SyntheticStopAction"/>, 12 Dec 2026): a knob pulled out or pushed in.</summary>
public sealed partial class SoundEngine
{
    /// <summary>
    /// Stops moved within this time sound as one (a combination, the general cancel, a piece that draws its registration):
    /// one pull and one push, not a burst of knocks.
    /// </summary>
    internal static readonly TimeSpan StopActionGap = TimeSpan.FromMilliseconds(45);

    private long _lastPull, _lastPush;

    /// <summary>
    /// Sounds a knob of <paramref name="organ"/> pulled out (<paramref name="pulled"/>) or pushed in, from any thread: the
    /// take <paramref name="take"/> of that way (each stop its own, <see cref="SyntheticStopAction.TakeOf"/>), at the level
    /// of the organ's «Rumore dei registri» (the StopAction noise). Nothing for an organ without Ripieno's drawstop noises;
    /// the takes are percussive, so the key goes up at once and the take rings to its end.
    /// </summary>
    public void StopAction(OrganSound organ, bool pulled, int take)
    {
        // switched off: no voice at all (a voice started in the block the level changes in takes a moment to hear it)
        if (_native is not { } native || organ.SyntheticStopActions < 0 || Volatile.Read(ref _noiseGain[(int)Ripieno.Core.Models.Go.GoNoiseKind.StopAction]) == 0f) return;
        long now = Stopwatch.GetTimestamp();
        ref long last = ref pulled ? ref _lastPull : ref _lastPush;
        long before = Volatile.Read(ref last);
        if (before != 0 && Stopwatch.GetElapsedTime(before, now) < StopActionGap) return;
        if (Interlocked.CompareExchange(ref last, now, before) != before) return;   // another thread sounded it just now
        int pipe = organ.SyntheticStopActions + (pulled ? 0 : SyntheticStopAction.Variants) + Math.Clamp(take, 0, SyntheticStopAction.Variants - 1);
        native.Key(NativeEngine.PipeOn, pipe);
        native.Key(NativeEngine.PipeOff, pipe);
    }
}
