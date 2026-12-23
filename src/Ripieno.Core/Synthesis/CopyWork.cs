namespace Ripieno.Core.Synthesis;

/// <summary>
/// The loops inside the measure of one pipe. Alone (a tool measuring one stop) they spread over the cores; when many
/// pipes are measured at once (the Fourier import: one pipe per core) each runs on its own thread: nested parallel
/// loops left most cores waiting for each other (25 Nov 2026: 19 pipes at once went slower than one at a time).
/// </summary>
public static class CopyWork
{
    /// <summary>True inside <see cref="OnePerCore"/>: every inner loop is a plain loop on the calling thread.</summary>
    [ThreadStatic] private static bool plain;

    /// <summary>True when the inner loops run on the calling thread: no point in cutting the work into one piece per core.</summary>
    internal static bool Plain => plain;

    /// <summary>Runs <paramref name="body"/> for one pipe of many measured side by side: its inner loops stay on this thread.</summary>
    public static T OnePerCore<T>(Func<T> body)
    {
        bool was = plain;
        plain = true;
        try { return body(); }
        finally { plain = was; }
    }

    public static void For(int from, int to, Action<int> body)
    {
        if (plain) { for (int i = from; i < to; i++) body(i); }
        else Parallel.For(from, to, body);
    }
}
