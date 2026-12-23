using System.Runtime;
using Ripieno.Player.Engine.Sound;

namespace Ripieno.Player.Services;

/// <summary>
/// Moves the garbage collections out of the music: while the organ is silent it collects and opens a "no GC region"
/// big enough for minutes of the player's allocations (redraws, status bar, MIDI), so no collection stops the audio
/// threads while notes sound. 14 Nov 2026: gen 0/1 collections of 5-22 ms (heap 1.9-5.5 GB) made late ASIO blocks of
/// 5.3 ms, i.e. clicks, with the CPU at 7-31 %; SustainedLowLatency only keeps out the full blocking ones.
/// If the budget runs out while playing the runtime collects as before (and the region ends); the next silence
/// opens a new one. Cost: the budget is committed memory (<see cref="BudgetBytes"/>).
/// </summary>
internal sealed class QuietCollector : IDisposable
{
    /// <summary>Allocations allowed between two quiet collections: at ~2 MB/s of redraws, minutes of playing.</summary>
    public const long BudgetBytes = 256L * 1024 * 1024;

    /// <summary>Silence needed before collecting (no voice sounds, releases included).</summary>
    private const int QuietMs = 1500;

    /// <summary>Part of the budget used after which a silence renews it (a fresh budget before the next piece).</summary>
    private const double RenewAt = 0.4;

    private readonly Func<SoundEngine?> _engine;
    private readonly Timer _timer;
    private long _quietSince = -1;
    private long _allocatedAtStart;
    private long _budget = BudgetBytes;
    private int _busy;

    /// <summary>Quiet collections done (for the log).</summary>
    public static long QuietCollections;

    public QuietCollector(Func<SoundEngine?> engine)
    {
        _engine = engine;
        _timer = new Timer(_ => Tick(), null, 500, 500);
    }

    private void Tick()
    {
        if (Interlocked.Exchange(ref _busy, 1) != 0) return;
        try
        {
            var engine = _engine();
            long now = Environment.TickCount64;
            if (engine == null || engine.ActiveVoices > 0) { _quietSince = -1; return; }
            if (_quietSince < 0) { _quietSince = now; return; }
            if (now - _quietSince < QuietMs) return;
            bool inRegion = GCSettings.LatencyMode == GCLatencyMode.NoGCRegion;
            if (inRegion && GC.GetTotalAllocatedBytes(false) - _allocatedAtStart < RenewAt * _budget) return;
            if (inRegion)
            {
                try { GC.EndNoGCRegion(); } catch (InvalidOperationException) { } // already ended by a collection
            }
            Start();
            _quietSince = now;   // not again at the next tick: the next renewal needs the budget used
        }
        catch (Exception) { /* never take the player down for this */ }
        finally { Volatile.Write(ref _busy, 0); }
    }

    private void Start()
    {
        // TryStartNoGCRegion collects first: that collection is the one moved into the silence
        while (_budget >= 16L * 1024 * 1024)
        {
            try
            {
                if (GC.TryStartNoGCRegion(_budget)) { _allocatedAtStart = GC.GetTotalAllocatedBytes(false); Interlocked.Increment(ref QuietCollections); }
                // Outside the region (a region that could not start): back to no full blocking collections
                if (GCSettings.LatencyMode != GCLatencyMode.NoGCRegion) GCSettings.LatencyMode = GCLatencyMode.SustainedLowLatency;
                return;
            }
            catch (ArgumentOutOfRangeException) { _budget /= 2; }   // more than this runtime allows
            catch (InvalidOperationException) { return; }            // already in a region
        }
    }

    public void Dispose()
    {
        _timer.Dispose();
        try { if (GCSettings.LatencyMode == GCLatencyMode.NoGCRegion) GC.EndNoGCRegion(); } catch (InvalidOperationException) { }
    }
}
