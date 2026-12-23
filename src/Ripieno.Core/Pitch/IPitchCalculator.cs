namespace Ripieno.Core.Pitch;

public interface IPitchCalculator
{
    double MidiToFrequency(int midiNote, double a4Frequency = 440.0);
    double MidiToFrequency(int midiNote, int pitchFractionCents, double a4Frequency = 440.0);
    int FrequencyToMidi(double frequency, double a4Frequency = 440.0);
    double FrequencyDiffToCents(double referenceHz, double targetHz);
    int AdjustMidiForHarmonic(int sampleMidiNote, int harmonicNumber, double basePitchHz = 440.0);
    PitchTuningResult CalculatePipePitchTuning(PipePitchContext context);
}
