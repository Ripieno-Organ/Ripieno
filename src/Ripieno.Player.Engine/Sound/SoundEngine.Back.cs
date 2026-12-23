using Ripieno.Player.Engine.Samples;

namespace Ripieno.Player.Engine.Sound;

// What the block hands back to the control side (back.rs, 10 Dec 2026). The voices live in the engine and nowhere
// else: this side no longer looks at each of them after every block. It is told the few things it has something to do
// about - a release started on a compressed tail (decoded here: TailVoice), a click to write down, a synthetic pipe
// short of sounding states - and reads the totals from what is published.
public sealed partial class SoundEngine
{
    // The voices on a compressed tail: the only ones followed here, and the only ones a plan lists
    private readonly List<TailVoice> _tails = new(64);
    // Those let go, for the next tails: following one allocates nothing (a garbage collection is a late plan)
    private readonly Stack<TailVoice> _tailsFree = new(64);
    // Tails born in a block whose voices are not published yet (the event can be read before)
    private readonly List<NativeEvent> _tailsBorn = new(64);
    private uint _eventsLost, _lowLost;
    private long _seenMissed, _seenHeld;
    private uint _seenCut;

    /// <summary>Tests: the voices on a compressed tail followed now.</summary>
    internal IReadOnlyList<TailVoice> Tails => _tails;

    /// <summary>The decoded tails into the plan being filled: where each is now, how far it is decoded.</summary>
    private void PlanTails(NativeEngine native)
    {
        foreach (var t in _tails)
        {
            ref readonly var n = ref native.State(t.Slot);
            if (n.Generation == t.Generation && t.Plan(ref native.Next, n.Pos)) native.Keep();
        }
    }

    /// <summary>The organ goes, or the engine: the tails being decoded are let go.</summary>
    private void LetTailsGo()
    {
        foreach (var t in _tails)
        {
            t.LetGo(_later);
            _tailsFree.Push(t);
        }
        _tails.Clear();
        _tailsBorn.Clear();
    }

    /// <summary>What the engine has to tell since the last look, <paramref name="p"/> just read.</summary>
    private void TakeBack(NativeEngine native, in NativePublished p)
    {
        // What the voices counted for the samples read on demand goes to the counters everybody reads
        if (p.MissedFrames != _seenMissed) Interlocked.Add(ref Loading.DemandSamples.MissedFrames, p.MissedFrames - _seenMissed);
        if (p.HeldFrames != _seenHeld) Interlocked.Add(ref Loading.DemandSamples.HeldOnStart, p.HeldFrames - _seenHeld);
        if (p.CutReleases != _seenCut) Interlocked.Add(ref Loading.DemandSamples.CutReleases, (long)p.CutReleases - _seenCut);
        _seenMissed = p.MissedFrames;
        _seenHeld = p.HeldFrames;
        _seenCut = p.CutReleases;

        // The tails whose voice has ended, or whose slot holds another note
        for (int i = _tails.Count - 1; i >= 0; i--)
        {
            var t = _tails[i];
            if (native.Alive(t.Slot) && native.State(t.Slot).Generation == t.Generation) continue;
            t.LetGo(_later);
            _tailsFree.Push(t);
            _tails.RemoveAt(i);
        }

        for (int i = _tailsBorn.Count - 1; i >= 0; i--)
        {
            if (_tailsBorn[i].Stamp > p.Stamp) continue;
            Follow(native, _tailsBorn[i]);
            _tailsBorn.RemoveAt(i);
        }
        while (native.TakeEvent(out var e))
        {
            switch (e.Kind)
            {
                case NativeEvent.TailBorn:
                    if (e.Stamp > p.Stamp) _tailsBorn.Add(e);
                    else Follow(native, e);
                    break;
                case NativeEvent.AbruptEnd:
                    Report(SoundIssueKind.AbruptEnd, e.Pipe, Db(e.Value));
                    break;
                case NativeEvent.ClickingLoop:
                    Report(SoundIssueKind.ClickingLoop, e.Pipe, 0);
                    break;
            }
        }
        if (p.EventsLost != _eventsLost)
        {
            // More happened than the list holds: every voice is looked at once, so no tail stays without its decoder
            _eventsLost = p.EventsLost;
            int slots = Math.Min(p.Slots, _maxVoices);
            for (int slot = 0; slot < slots; slot++) Follow(native, slot);
        }

        // Synthetic pipes: more sounding states where few wait, and those no pipe had room for are freed
        for (int pipe = native.TakeLow(); pipe >= 0; pipe = native.TakeLow())
            if ((uint)pipe < (uint)_synthPools.Length) _synthPools[pipe]?.Fill();
        if (p.LowLost != _lowLost)
        {
            _lowLost = p.LowLost;
            foreach (var pool in _synthPools) pool?.Fill();
        }
        for (nint spare = native.TakeSpare(); spare != 0; spare = native.TakeSpare()) NativeAudio.FreeSynthVoice(spare);
    }

    private void Follow(NativeEngine native, in NativeEvent born)
    {
        if ((uint)born.Slot < (uint)_maxVoices && native.State(born.Slot).Generation == born.Generation) Follow(native, born.Slot);
    }

    /// <summary>
    /// The voice of <paramref name="slot"/>, when it is a release on a sample with a compressed tail not followed
    /// yet: its tail starts being decoded, and the voice is handed what is decoded plan after plan.
    /// </summary>
    private void Follow(NativeEngine native, int slot)
    {
        if (!native.Alive(slot)) return;
        ref readonly var n = ref native.State(slot);
        if (n.Born != 1 || SampleOf(n) is not { Tail: { } tail } sample) return;
        foreach (var t in _tails)
            if (t.Slot == slot && t.Generation == n.Generation) return;
        _tails.Add((_tailsFree.Count > 0 ? _tailsFree.Pop() : new TailVoice()).Begin(slot, n, TailDecoders.Start(tail, sample.Data)));
    }

    /// <summary>The sample a voice of the organ playing plays (null: a synthetic pipe, another organ's, not known here).</summary>
    private SampleData? SampleOf(in NativeVoice n)
    {
        if (n.Synth != 0 || n.Epoch != _epoch || _organ is not { } organ
            || (uint)n.Pipe >= (uint)organ.Pipes.Length || organ.Pipes[n.Pipe] is not { } sound) return null;
        if (n.Born == 1) return (uint)n.Section < (uint)sound.Releases.Length ? sound.Releases[n.Section].Sample : null;
        return (uint)n.Section < (uint)sound.Attacks.Length ? sound.Attacks[n.Section].Sample : null;
    }

    /// <summary>
    /// The samples read on demand the voices play now, each once (the level measure decodes them; same thread as
    /// Render): read from what the engine last published.
    /// </summary>
    internal IReadOnlyList<SampleData> DemandSamplesPlaying()
    {
        var playing = new HashSet<SampleData>();
        if (NativeForBlock() is { } native)
        {
            int slots = Math.Min(native.Published.Slots, _maxVoices);
            for (int slot = 0; slot < slots; slot++)
                if (native.Alive(slot) && SampleOf(native.State(slot)) is { Demand: not null } sample) playing.Add(sample);
        }
        return playing.ToList();
    }

    /// <summary>Tests: every voice as the engine last published it.</summary>
    internal VoiceNow[] VoicesNow()
    {
        if (NativeForBlock() is not { } native) return [];
        var all = new VoiceNow[Math.Clamp(native.Published.Slots, 0, _maxVoices)];
        for (int slot = 0; slot < all.Length; slot++)
        {
            ref readonly var n = ref native.State(slot);
            all[slot] = new VoiceNow(native.Alive(slot), n.IsRelease != 0, n.Stolen != 0, n.Pipe, n.Pos, n.End, n.Fade, n.FadeDelta, n.Decay, n.LastPeak);
        }
        return all;
    }
}
