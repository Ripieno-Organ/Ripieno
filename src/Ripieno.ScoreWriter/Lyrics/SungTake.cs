namespace Ripieno.ScoreWriter.Lyrics;

/// <summary>
/// What a take sung over the music needs besides the sound, kept beside it so a take can be put on the notes again
/// later (Ripieno «--dettatura voce.wav»): where the music's start falls on the recording's clock, the notes as the music
/// plays them, and stanza 1 when another stanza is sung (which notes it gives a syllable, and its words).
/// </summary>
public sealed record SungTake(double MusicAtMs, List<SungNote> Notes, List<bool>? FirstStanzaPattern = null, string? FirstStanza = null)
{
    /// <summary>
    /// The words heard put on the notes: the moments of the notes from the voice itself when it follows the melody
    /// (<see cref="SungTiming"/>), else from the music; the invented words taken away first. The one way a sung take is
    /// placed, for the box and for the check from a file.
    /// </summary>
    public Placed Place(float[] samples, int rate, IReadOnlyList<HeardWord> heard)
    {
        var words = HeardWords.Clean(heard, samples.Length * 1000.0 / rate);
        var fromVoice = SungTiming.Find(VoiceTrack.Of(samples, rate), Notes, MusicAtMs);
        var cues = fromVoice ?? Notes.Select(n => new NoteCue(n.StartMs + MusicAtMs)).ToList();
        if (FirstStanzaPattern is { } pattern)
            cues = cues.Select((c, j) => c with { FirstStanzaHas = j < pattern.Count ? pattern[j] : null }).ToList();
        return new Placed(SungLyrics.Align(cues, words, FirstStanza), cues, fromVoice != null, words.Count);
    }

    /// <param name="FromVoice">Whether the moments came from the voice (false = from the score, the voice not followed).</param>
    public sealed record Placed(string Text, List<NoteCue> Cues, bool FromVoice, int Words);
}
