using System.IO;
using Ripieno.Player.Engine.Liturgy;
using Ripieno.Player.Engine.Midi;

namespace Ripieno.Player.Views;

/// <summary>
/// «Coro…» in the canto editor (17 Nov 2026, user: the parts for «Prove» are set «nei canti»): which line of the score
/// sings soprano, alto, tenor and bass. The lines are read here, the box of each program only shows
/// <see cref="ChoirPartsChoice"/> and hands its result to <see cref="SetChoirParts"/>.
/// </summary>
public sealed partial class CantoEditing
{
    public static string ChoirTitle => L.T("Coro");

    /// <summary>The lines of the score with the parts chosen now and the ones Ripieno guesses; null = <paramref name="problem"/> says why not.</summary>
    public ChoirPartsChoice? ChoirChoice(out string? problem)
    {
        problem = null;
        if (LoadMusicBytes() is not { } music) { problem = NoteHint; return null; }
        IReadOnlyList<ChoirLine> lines;
        try
        {
            bool midi = music.Length > 3 && music[0] == 'M' && music[1] == 'T' && music[2] == 'h' && music[3] == 'd';
            lines = ChoirParts.Lines(midi ? MidiSong.Read(music) : MusicXmlSong.Read(music), midi ? null : music);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or System.Xml.XmlException or FormatException)
        {
            problem = L.F("Non riesco a leggere la partitura: {0}", ex.Message);
            return null;
        }
        if (lines.Count == 0) { problem = L.T("La partitura non ha note."); return null; }
        return new ChoirPartsChoice(Name, lines, ChoirParts.Of(Canto, lines), ChoirParts.Guess(lines));
    }
}

/// <summary>
/// The box of «Coro…» without its screen: one row per voice, the line of the score it sings, the list a touch on a row
/// offers, and «Come le riconosce Ripieno». Same for the WPF and the Avalonia box (rule SSOT).
/// </summary>
public sealed class ChoirPartsChoice
{
    private readonly IReadOnlyDictionary<ChoirVoice, string> _guess;
    private Dictionary<ChoirVoice, string> _chosen;

    public ChoirPartsChoice(string canto, IReadOnlyList<ChoirLine> lines, IReadOnlyDictionary<ChoirVoice, string> current, IReadOnlyDictionary<ChoirVoice, string> guess)
    {
        Canto = canto;
        Lines = lines;
        _chosen = current.ToDictionary(kv => kv.Key, kv => kv.Value);
        _guess = guess;
    }

    public string Canto { get; }
    public IReadOnlyList<ChoirLine> Lines { get; }

    /// <summary>What is chosen now (the result of «Fatto»).</summary>
    public Dictionary<ChoirVoice, string> Chosen => _chosen.ToDictionary(kv => kv.Key, kv => kv.Value);

    public static IReadOnlyList<ChoirVoice> Voices => RehearsalModel.Voices;

    public string Title => L.F("Coro · {0}", Canto);
    public static string Text => L.T("Per ogni voce del coro, il rigo della partitura che la canta. Tocca il rigo per cambiarlo.");
    public static string NoLine => L.T("— nessun rigo —");
    public static string Question => L.T("Quale rigo canta questa voce?");
    public static string DoneText => L.T("Fatto");
    public static string GuessText => L.T("Come le riconosce Ripieno");
    public static string CancelText => L.T("Annulla");
    public static string VoiceName(ChoirVoice voice) => RehearsalModel.VoiceName(voice);

    /// <summary>The line a voice sings, as its row shows it.</summary>
    public string Describe(ChoirVoice voice) =>
        _chosen.TryGetValue(voice, out var key) && Lines.FirstOrDefault(l => l.Key == key) is { } line ? RehearsalModel.LineText(line) : NoLine;

    /// <summary>The answers of the question after a touch on a row: every line, «nessun rigo», «Annulla».</summary>
    public string[] Answers => Lines.Select(RehearsalModel.LineText).Append(NoLine).Append(CancelText).ToArray();

    /// <summary>The answer to <see cref="Answers"/> for a voice; false = nothing changed (cancelled).</summary>
    public bool Answer(ChoirVoice voice, int answer)
    {
        if (answer < 0 || answer > Lines.Count) return false;
        if (answer == Lines.Count) _chosen.Remove(voice); else _chosen[voice] = Lines[answer].Key;
        return true;
    }

    /// <summary>«Come le riconosce Ripieno»: the guess replaces what was chosen.</summary>
    public void UseGuess() => _chosen = _guess.ToDictionary(kv => kv.Key, kv => kv.Value);
}
