namespace Ripieno.Player.Engine.Sound;

/// <summary>
/// How the engine trades sound for safety when the computer cannot keep up ("Qualità" in the settings).
/// Automatic keeps everything (the fine filter too) while the computer makes it, lowers the quality a step at a
/// time only when a dropout is coming, and raises it back when the load falls; Performance starts from the cheap
/// settings and stays there. Exact never touches the sound whatever the load: tests and offline renders only.
/// It was the user's «Massima qualità» (value 1) until 11 Dec 2026: on a heavy organ it crackled for seconds
/// where Automatic played clean, and on a light one the two sound the same; a saved 1 is read as Automatic.
/// <para>Maximum (29 Dec 2026) is the «Massima qualità» of today, another thing: Automatic in everything, but while
/// the computer has time to spare the voices are worked out with the finest filter (64 taps, the rows of the table
/// blended: what is not the tone 109-131 dB under it instead of 75-93). It costs two and a half times the 32 taps, and
/// the governor gives it up first, before anything else (governor.rs, <c>FINEST_LOAD</c>): it never crackles more
/// than Automatic.</para>
/// </summary>
public enum QualityMode { Automatic = 0, Performance = 2, Exact = 3, Maximum = 4 }
