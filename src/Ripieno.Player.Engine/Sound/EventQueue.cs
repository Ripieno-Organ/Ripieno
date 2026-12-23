namespace Ripieno.Player.Engine.Sound;

internal enum EngineEventType : byte { Retable }

internal readonly record struct EngineEvent(EngineEventType Type, int Index);

/// <summary>
/// Fixed-size ring buffer from the MIDI/UI threads to the audio thread. The lock is held for a
/// few instructions and never allocates; when full the oldest events are kept and new ones dropped
/// (16384 pending pipe changes means the audio thread is not running anyway).
/// </summary>
internal sealed class EventQueue(int capacity)
{
    private readonly EngineEvent[] _items = new EngineEvent[capacity];
    private readonly object _lock = new();
    private int _head;
    private int _count;

    /// <summary>Set whenever an event comes in (null = nobody waits for them: they are taken at the next block).</summary>
    public WakeSignal? Wake { get; set; }

    public void Enqueue(EngineEvent e)
    {
        lock (_lock)
        {
            if (_count == _items.Length) return;
            _items[(_head + _count) % _items.Length] = e;
            _count++;
        }
        Wake?.Set();
    }

    /// <summary>Events waiting to be taken.</summary>
    public int Count { get { lock (_lock) return _count; } }

    public bool TryDequeue(out EngineEvent e)
    {
        lock (_lock)
        {
            if (_count == 0) { e = default; return false; }
            e = _items[_head];
            _head = (_head + 1) % _items.Length;
            _count--;
            return true;
        }
    }

    public void Clear()
    {
        lock (_lock) { _head = 0; _count = 0; }
    }
}
