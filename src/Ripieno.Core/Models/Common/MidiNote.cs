namespace Ripieno.Core.Models.Common;

public readonly record struct MidiNote(int Value)
{
    public static readonly MidiNote None = new(0);
    public const int MinValue = 0;
    public const int MaxValue = 127;

    public bool IsValid => Value >= MinValue && Value <= MaxValue;

    public static implicit operator int(MidiNote note) => note.Value;
    public static explicit operator MidiNote(int value) => new(value);

    public override string ToString() => $"MIDI {Value}";
}
