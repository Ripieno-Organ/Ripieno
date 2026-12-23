using Ripieno.Player.Engine.Samples;

namespace Ripieno.Player.Engine.Sound;

/// <summary>
/// Release phase alignment, as GrandOrgue's GOSoundReleaseAlignTable: the first 1/20 s of the
/// release is classified by amplitude (32 buckets) and slope (rising/falling). When a key is
/// released, the release starts at a point whose amplitude and slope match where the attack
/// was, so the crossfade sums two waves in phase instead of cancelling (no dip, no click).
/// </summary>
public sealed class ReleaseAlignTable
{
    internal const int Derivatives = 2;
    internal const int Amplitudes = 32;
    private const int MinFrequency = 20;  // Hz: the lowest pipe expected
    private const int History = 2;

    private readonly int _maxAmplitude;
    private readonly int _maxDerivative;
    private readonly int[,] _positions = new int[Derivatives, Amplitudes];

    private ReleaseAlignTable(int maxAmplitude, int maxDerivative)
    {
        _maxAmplitude = maxAmplitude;
        _maxDerivative = maxDerivative;
    }

    /// <summary>
    /// Builds the table of a release starting at <paramref name="start"/>; the maxima cover the
    /// release and the attacks it may follow. Null when the release is too short to help.
    /// </summary>
    public static ReleaseAlignTable? Compute(SampleData release, int start, int maxAmplitude, int maxDerivative)
    {
        if (maxAmplitude == 0 || maxDerivative == 0) return null;
        int searchLength = release.SampleRate / MinFrequency;
        if (release.Frames < searchLength + History + start) return null;
        if (searchLength < Amplitudes * Derivatives * 2) return null;

        var table = new ReleaseAlignTable(maxAmplitude, maxDerivative);
        var filled = new bool[Derivatives, Amplitudes];

        int previous = release.FrameSum(start + History - 1);
        for (int i = History; i < searchLength; i++)
        {
            int f = release.FrameSum(start + i);
            int d = BucketIndex(f - previous + maxDerivative - 1, maxDerivative, Derivatives);
            int a = BucketIndex(f + maxAmplitude - 1, maxAmplitude, Amplitudes);
            if (!filled[d, a])
            {
                table._positions[d, a] = i + 1 + start;
                filled[d, a] = true;
            }
            previous = f;
        }

        // Cells the release never visited borrow the nearest visited one
        for (int d = 0; d < Derivatives; d++)
            for (int a = 0; a < Amplitudes; a++)
                if (!filled[d, a] && NearestFilled(filled, d, a) is var (nd, na))
                    table._positions[d, a] = table._positions[nd, na];
        return table;
    }

    /// <summary>
    /// Where the release starts, given the attack's channel sums at the current frame
    /// (<paramref name="previous"/>) and the next one (<paramref name="current"/>).
    /// </summary>
    public int PositionFor(int previous, int current)
    {
        int d = BucketIndex(current - previous + _maxDerivative - 1, _maxDerivative, Derivatives);
        int a = BucketIndex(current + _maxAmplitude - 1, _maxAmplitude, Amplitudes);
        return _positions[d, a];
    }

    /// <summary>Numbers a table takes in a plan of the native engine (ALIGN_INTS in engine.rs).</summary>
    internal const int PlanInts = 2 + Derivatives * Amplitudes;

    /// <summary>The table for the native engine: the two maxima, then the start of every slope and amplitude bucket.</summary>
    internal void CopyTo(Span<int> plan)
    {
        plan[0] = _maxAmplitude;
        plan[1] = _maxDerivative;
        System.Runtime.InteropServices.MemoryMarshal.CreateReadOnlySpan(ref _positions[0, 0], Derivatives * Amplitudes).CopyTo(plan[2..]);
    }

    internal static int BucketIndex(int shiftedValue, int maxValue, int buckets) =>
        maxValue == 0 ? buckets / 2 : (int)((long)Math.Clamp(shiftedValue, 0, 2 * maxValue - 1) * buckets / (2L * maxValue));

    /// <summary>Same derivative row first, then outwards: 0, +1, -1, +2, -2...</summary>
    internal static (int D, int A)? NearestFilled(bool[,] filled, int d, int a)
    {
        for (int ds = 0; ds < 2 * Derivatives - 1; ds++)
        {
            int nd = d + SignedOffset(ds);
            if (nd < 0 || nd >= Derivatives) continue;
            for (int s = 0; s < 2 * Amplitudes - 1; s++)
            {
                int na = a + SignedOffset(s);
                if (na >= 0 && na < Amplitudes && filled[nd, na]) return (nd, na);
            }
        }
        return null;
    }

    private static int SignedOffset(int step) => (step & 1) != 0 ? (step + 1) / 2 : -(step / 2);
}
