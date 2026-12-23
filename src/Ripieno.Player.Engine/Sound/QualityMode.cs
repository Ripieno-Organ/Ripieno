namespace Ripieno.Player.Engine.Sound;

/// <summary>
/// How the engine trades sound for safety when the computer cannot keep up ("Qualità" in the settings).
/// Automatic keeps everything (the fine filter too) while the computer makes it, lowers the quality a step at a
/// time only when a dropout is coming, and raises it back when the load falls; Performance starts from the cheap
/// settings and stays there. Exact never touches the sound whatever the load: tests and offline renders only.
/// It was the user's «Massima qualità» (value 1) until 11 Dec 2026: on a heavy organ it crackled for seconds
/// where Automatic played clean, and on a light one the two sound the same; a saved 1 is read as Automatic.
/// </summary>
public enum QualityMode { Automatic = 0, Performance = 2, Exact = 3 }
