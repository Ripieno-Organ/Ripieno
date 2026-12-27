using System.Globalization;

namespace Ripieno.Player.Engine.Midi;

/// <summary>The speed the player gives a piece while it sounds, 1 = as written: one rule for the PC's bar and the phone's (23 Dec 2026).</summary>
public static class SongSpeed
{
    /// <summary>One press of «−» or «+», a notch of the wheel: 5%, as the Liturgia's speed.</summary>
    public const double Step = 0.05;

    /// <summary>The speed after a step, between half and one and a half of the written one (the canto's player limits).</summary>
    public static double Stepped(double now, double delta) => Math.Round(Math.Clamp(now + delta, 0.5, 1.5), 2);

    public static string Text(double factor) => string.Create(CultureInfo.InvariantCulture, $"{factor * 100:0}%");
}
