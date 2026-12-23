using System.Runtime.InteropServices;

namespace Ripieno.Player.Engine.Sound;

/// <summary>
/// The pauses between one audio block and the next (13 Nov 2026). The work that can wait a few milliseconds, such as
/// decoding the samples read on demand, is done in them: on the home PC (8 logical cores) four decoders running while
/// the mixers filled the cores made the blocks late seven times as often as with the organ all in memory, though the
/// decoders have a lower priority (two threads on the two halves of one core slow each other down whatever their priority).
/// The count and the event are things the native engine can touch too (16 Nov 2026): when the card calls it without
/// passing through .NET, it is the one that says when a block starts and ends (<see cref="Counter"/>, <see cref="IdleHandle"/>).
/// </summary>
internal static unsafe class AudioGap
{
    // In native memory: the native engine raises and lowers it through this address
    private static readonly int* s_rendering = (int*)NativeMemory.AllocZeroed(sizeof(int));
    private static readonly WakeSignal s_idle = new(manualReset: true, initiallySet: true);

    /// <summary>The address of the count of engines rendering a block (an int, changed atomically).</summary>
    public static nint Counter => (nint)s_rendering;

    /// <summary>The event (Windows handle, or the native signal on Linux/macOS) set while no engine is rendering a block.</summary>
    public static nint IdleHandle => s_idle.Handle;

    /// <summary>An engine starts rendering a block (audio thread: no allocation).</summary>
    public static void Enter()
    {
        if (Interlocked.Increment(ref *s_rendering) == 1) s_idle.Reset();
    }

    public static void Exit()
    {
        if (Interlocked.Decrement(ref *s_rendering) == 0) s_idle.Set();
    }

    /// <summary>
    /// Waits for the block being rendered to be done, at most <paramref name="milliseconds"/>: when the audio never
    /// pauses (the PC cannot keep up) the work still goes on, slowly, rather than not at all. The native decoders of the
    /// samples read on demand wait the same way on the same event (decoders.rs, <c>wait_gap</c>).
    /// </summary>
    public static void Wait(int milliseconds)
    {
        if (Volatile.Read(ref *s_rendering) != 0) s_idle.WaitOne(milliseconds);
    }
}
