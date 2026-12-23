namespace Ripieno.Core.Models.Go;

/// <summary>
/// THE owner of which stops of an ODF are registers, voices an organist draws to play (6 Dec 2026, user: «quello che non
/// sono effettivamente registri, come i rumori, non mettiamoli» in «Crea composizione»). Analysed on Lars Palo's
/// Norrfjärden, whose pedal carries 99 stops for 7 registers:
/// <list type="bullet">
/// <item>noises: blower, drawstop and key actions, marked by the conversion or named so (<see cref="GoNoise.IsNoise"/>);</item>
/// <item>effects and signals of one or a few keys: Calcant, Motor, Vogel (nightingale), Stern (Zimbelstern), and every
/// «stopnoise ON/OFF» - fewer accessible keys than an octave is never a register;</item>
/// <item>stops of helper manuals (split keys, an alternative compass), which repeat the real ones: only the manuals of
/// <see cref="ConsoleKeyboards"/> give registers;</item>
/// <item>stops with no rank at all (switch-like): left to the caller, which knows how it maps ranks.</item>
/// </list>
/// </summary>
public static class OrganRegisters
{
    /// <summary>True when <paramref name="stop"/> is a register by itself (not a noise, not an effect of a few keys).</summary>
    public static bool IsRegister(GoStop stop) =>
        !GoNoise.IsNoise(stop)
        && (stop.NumberOfAccessiblePipes <= 0 || stop.NumberOfAccessiblePipes >= ConsoleKeyboards.MinimumKeys);

    /// <summary>Every register of the organ as (index into <see cref="GoOrgan.Manuals"/>, index into its stops), console keyboards only.</summary>
    public static IEnumerable<(int Manual, int Stop)> Of(GoOrgan odf)
    {
        foreach (int m in ConsoleKeyboards.Of(odf))
            for (int s = 0; s < odf.Manuals[m].Stops.Count; s++)
                if (IsRegister(odf.Manuals[m].Stops[s])) yield return (m, s);
    }
}
