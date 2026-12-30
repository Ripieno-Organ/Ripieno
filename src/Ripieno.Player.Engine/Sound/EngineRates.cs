namespace Ripieno.Player.Engine.Sound;

/// <summary>
/// The rate the engine renders at: the one owner of that choice (27 Dec 2026). It is the rate of the organ's samples
/// when the card's is another: a pipe at its own pitch then plays its sample frame for frame, with nothing to work out
/// (voice.rs, <c>whole</c>), and the finished mix is brought to the card's rate once, by a long filter
/// (native\ripieno-audio, resample.rs), instead of every voice by a short one. Nothing is prepared and no cache
/// changes: an organ imported long ago gains as much as a new one.
/// </summary>
public static class EngineRates
{
    /// <summary>The rate most of the organ's sampled pipes were recorded at; 0 when it has none (an organ played live from its measures).</summary>
    public static int Of(OrganSound organ)
    {
        var count = new Dictionary<int, int>();
        foreach (var pipe in organ.Pipes)
        {
            if (pipe == null || pipe.Live != null || pipe.Attacks.Length == 0) continue;
            int rate = pipe.Attacks[0].Sample.SampleRate;
            if (rate > 0) count[rate] = count.GetValueOrDefault(rate) + 1;
        }
        // The same answer whatever the order of the pipes: the most common, the higher of two as common
        return count.Count == 0 ? 0 : count.OrderByDescending(c => c.Value).ThenByDescending(c => c.Key).First().Key;
    }

    /// <summary>
    /// The rate to make the engine at for an organ recorded at <paramref name="organRate"/> (0 = none loaded, or not
    /// known) on a card at <paramref name="cardRate"/>: the organ's when the library can bring it to the card's,
    /// otherwise the card's, as before.
    /// </summary>
    public static int For(int organRate, int cardRate) =>
        organRate > 0 && cardRate > 0 && organRate != cardRate && NativeAudio.CanResample(organRate, cardRate) ? organRate : cardRate;
}
