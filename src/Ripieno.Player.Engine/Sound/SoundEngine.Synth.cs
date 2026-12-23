namespace Ripieno.Player.Engine.Sound;

// Synthetic pipes played live by the native engine (PipeSound.Live, 22 Nov 2026 trial): a key starts one voice on the
// pipe's table, the key up lets the same voice die along its own release (keys.rs). Their sounding states are made
// here, on the control side, and handed to the engine's pipe ahead of the notes (SynthPool).
public sealed partial class SoundEngine
{
    private SynthPool?[] _synthPools = [];

    // The pools of the tables replaced while the organ plays: they keep alive the tables what still sounds reads
    private readonly List<SynthPool> _oldPools = [];

    /// <summary>A pool for every synthetic pipe of the organ being installed, its first states handed to the engine; those of the organ before are closed.</summary>
    private void InstallSynthPools(OrganSound organ, NativeOrgan table)
    {
        CloseSynthPools();
        bool any = false;
        foreach (var p in organ.Pipes) any |= p?.Live != null;
        if (!any) return;
        var pools = new SynthPool?[organ.Pipes.Length];
        for (int p = 0; p < pools.Length; p++)
            if (organ.Pipes[p]?.Live is { } live) (pools[p] = new SynthPool(live)).Fill(table.Pipe(p));
        _synthPools = pools;
    }

    private readonly System.Collections.Concurrent.ConcurrentQueue<(NativeOrgan Organ, int Pipe, SynthPool Pool)> _pendingTables = new();

    // The organ last handed to the engine (SetOrgan): the one the keys pushed from now on play. Under _pendingOrgans
    private NativeOrgan? _lastTable;

    /// <summary>
    /// Another table for a synthetic pipe of the organ playing («Intonazione fine», 23 Nov 2026): the notes that follow
    /// play it, a note sounding goes on with the one it started on. <paramref name="loaded"/> is the table the organ was
    /// loaded with (PipeSound.Live): a change that arrives after another organ was installed is dropped. From any thread.
    /// The engine's pipe on the new table is made here, with its first sounding states, and pushed among the keys: a
    /// key pressed after this call plays the new table, one pressed before it the old (the order of the calls).
    /// </summary>
    public void SetSynthTable(int pipe, SynthTable loaded, SynthTable table)
    {
        if (_nativeDisposed || _native is not { } native) return;
        lock (_pendingOrgans)
        {
            if (_lastTable is not { } organ || (uint)pipe >= (uint)organ.Organ.Pipes.Length
                || organ.Organ.Pipes[pipe] is not { } sound || !ReferenceEquals(sound.Live, loaded)) return;
            var pool = new SynthPool(table);
            organ.KeepFirst(pipe);
            nint made = organ.NewPipe(sound, table);
            pool.Fill(made);
            if (!native.Key(NativeEngine.SetPipe, pipe, made))
            {
                // The queue of the keys is full (the engine is not running): the pipe never becomes the organ's
                // (a few hundred bytes left behind), its states are taken back
                pool.Close(drain: true);
                return;
            }
            _pendingTables.Enqueue((organ, pipe, pool));
        }
        _events.Enqueue(new EngineEvent(EngineEventType.Retable, 0));
    }

    // Pools of tables replaced whose pipe may still be named by a key not taken yet: emptied once none waits
    private bool _poolsToDrain;

    /// <summary>
    /// This side follows the tables handed over by <see cref="SetSynthTable"/> (where the events are taken, between
    /// blocks, and when an organ is installed): the pool of the new pipe takes the place of the one before.
    /// </summary>
    private void TakeTables()
    {
        int count = _pendingTables.Count;
        while (count-- > 0 && _pendingTables.TryDequeue(out var next))
        {
            var (organ, pipe, pool) = next;
            if (ReferenceEquals(organ, _table) && (uint)pipe < (uint)_synthPools.Length && _synthPools[pipe] is { } old)
            {
                // What still sounds on the old table ends on it: its states go back to the old pipe, freed with the
                // organ. Those waiting there stay for a key pressed before the change and not taken yet (DrainOldPools)
                old.Close(drain: false);
                _oldPools.Add(old);
                _poolsToDrain = true;
                _synthPools[pipe] = pool;
                pool.Fill();   // (a note may have started on it meanwhile, and the engine told the pool before)
            }
            else if (IsPending(organ)) _pendingTables.Enqueue(next);   // its organ is not installed here yet: after it
            else pool.Close(drain: false);   // an organ gone: the states waiting in its pipe went, or go, with it
        }
    }

    private bool IsPending(NativeOrgan organ)
    {
        lock (_pendingOrgans) return _pendingOrgans.Contains(organ);
    }

    /// <summary>
    /// With no key waiting, every key pushed before a table was replaced has been taken: no note can start on the
    /// pipe replaced any more, and the states left waiting in it are freed.
    /// </summary>
    private void DrainOldPools(NativeEngine native)
    {
        if (!_poolsToDrain || native.KeysWaiting != 0) return;
        _poolsToDrain = false;
        foreach (var old in _oldPools) old.Drain();
    }

    /// <summary>Tests: sounding states waiting in the pool of a synthetic pipe (-1 = the pipe has none).</summary>
    internal int SynthReady(int pipe) => (uint)pipe < (uint)_synthPools.Length && _synthPools[pipe] is { } pool ? pool.Ready : -1;

    /// <summary>
    /// The pools go, before the organ they were made for is freed: what waits in the engine's pipes now, what was
    /// still sounding with the pipes themselves.
    /// </summary>
    private void CloseSynthPools()
    {
        foreach (var pool in _synthPools) pool?.Close(drain: true);
        foreach (var old in _oldPools) old.Close(drain: true);
        _synthPools = [];
        _oldPools.Clear();
        _poolsToDrain = false;
    }
}
