namespace Ripieno.Player.Engine.Midi;

/// <summary>
/// How the real keyboards go onto an organ, one rule for the PC (PlayerSettings) and the phone. Arrays are in the organ's
/// order: the pedalboard first when there is one, then the manuals from the lowest.
/// </summary>
public static class ConsoleMidi
{
    /// <summary>
    /// The console the user has, <paramref name="saved"/>, on an organ of <paramref name="manualCount"/> (pedal included),
    /// whatever its size (15 Nov 2026, user: «3 tastiere salvate, organo con 2: la prima in basso e la seconda, poi la
    /// pedaliera; la terza non farà nulla»).
    /// </summary>
    public static MidiBinding[] Onto(IReadOnlyList<MidiBinding> saved, bool savedPedal, int manualCount, bool hasPedals)
    {
        // The console's keyboards from the lowest up, its pedalboard to the pedalboard; what the organ has more than the
        // console stays unconnected (16 Nov 2026, user: «4 o più: partendo dal basso sempre e l'ultima in alto rimane non
        // assegnata»), to be given a keyboard in the organ's own settings
        var result = new MidiBinding[manualCount];
        int savedFirst = savedPedal ? 1 : 0, organFirst = hasPedals ? 1 : 0;
        if (hasPedals && manualCount > 0) result[0] = savedPedal && saved.Count > 0 ? saved[0] : MidiBinding.None;
        for (int m = 0; organFirst + m < manualCount; m++)
            result[organFirst + m] = savedFirst + m < saved.Count ? saved[savedFirst + m] : MidiBinding.None;
        return result;
    }

    /// <summary>First run: the manuals get channels 1, 2, 3... from the first above the pedal, the pedal the next free one.</summary>
    public static int[] UsualChannels(int manualCount, bool hasPedals)
    {
        var channels = new int[manualCount];
        int next = 1;
        for (int i = hasPedals ? 1 : 0; i < manualCount; i++) channels[i] = next++;
        if (hasPedals && manualCount > 0) channels[0] = next;
        return channels;
    }

    /// <summary>First run: the controllers of the swell boxes (expression, volume, modulation, foot).</summary>
    public static int[] UsualControllers(int enclosureCount)
    {
        int[] defaults = [11, 7, 1, 4];
        return Enumerable.Range(0, enclosureCount).Select(i => i < defaults.Length ? defaults[i] : 0).ToArray();
    }

    /// <summary>
    /// A keyboard given to <paramref name="row"/>: whoever answered to it before lets it go, so one key plays one manual.
    /// </summary>
    public static void Give(MidiBinding[] rows, int row, MidiBinding binding)
    {
        for (int i = 0; i < rows.Length; i++)
            if (i != row && binding.IsSet && rows[i].Channel == binding.Channel
                && (rows[i].Device == null || binding.Device == null || string.Equals(rows[i].Device, binding.Device, StringComparison.OrdinalIgnoreCase)))
                rows[i] = MidiBinding.None;
        rows[row] = binding;
    }
}
