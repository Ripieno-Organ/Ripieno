using Ripieno.Player.Engine.Score;

namespace Ripieno.Player.Views;

/// <summary>
/// Words edited on the score (9 Nov 2026, the user: «l'editor delle parole dobbiamo farlo direttamente nella partitura»):
/// with «Note» on, touching a note or a syllable shows one box per stanza with the syllable sung on that note. Typing and
/// Invio writes it and goes to the next syllable; ◀ ▶ walk along the notes in the order they are sung. «quan-» = the word
/// goes on, an empty box = no syllable on this note. Same undo as the notes.
/// One thing is chosen at a time (10 Nov 2026, the user: «seleziona tutto, note e tutte le parole, e non si sa cosa modifica»):
/// a touch on a syllable frames that stanza's syllable only and leaves the note alone; a touch on a note picks the note and
/// only shows its words. A box emptied by mistake deletes nothing: only Invio on the empty box takes the syllable off.
/// </summary>
public sealed partial class CantoEditing
{
    private string[] _syllables = [];

    /// <summary>The slot (note sung in order) whose syllables are shown, -1 = none; how many slots; when its note sounds.</summary>
    public int Slot { get; private set; } = -1;
    public int SlotCount { get; private set; }
    public double SlotSeconds { get; private set; }

    /// <summary>The syllable of each stanza (index 0 = stanza 1) on the slot shown, as the file holds them.</summary>
    public IReadOnlyList<string> Syllables => _syllables;

    /// <summary>The stanza (1-based) whose syllable is chosen: framed on the score, its box has the keyboard; 0 = none (a note is picked).</summary>
    public int ChosenStanza { get; private set; }

    /// <summary>The stanza box to give the keyboard after a move.</summary>
    public int FocusStanza { get; private set; } = 1;

    private void HideWords()
    {
        Slot = -1;
        ChosenStanza = 0;
        _syllables = [];
        Raise(CantoChange.Words);
    }

    /// <summary>A syllable was touched on the score: that stanza's syllable is chosen (framed, its box gets the keyboard); the note is left alone.</summary>
    public void LyricTapped(double seconds, int verse)
    {
        if (LoadMusicBytes() is not { } music) return;
        var slots = StanzaWords.SlotNotes(music);
        var notes = MusicXmlEdit.Notes(music).ToDictionary(n => n.Index);
        int best = -1;
        double gap = 0.25;
        for (int k = 0; k < slots.Count; k++)
        {
            double d = Math.Abs(Song.SecondsAt(notes[slots[k]].Tick) - seconds);
            if (d < gap) { gap = d; best = k; }
        }
        if (best < 0) { SetNoteHint(L.T("Questa sillaba non si può modificare: non viene dal file della partitura.")); return; }
        FocusStanza = verse + 1;
        ShowSlot(music, slots, notes, best, choose: true);
    }

    /// <summary>The note picked: its words are shown beside the note tools, none chosen until a box is touched.</summary>
    private void ShowWordsOf(byte[] music, EditNote note)
    {
        var slots = StanzaWords.SlotNotes(music);
        var notes = MusicXmlEdit.Notes(music).ToDictionary(n => n.Index);
        int k = -1;
        for (int i = 0; i < slots.Count && k < 0; i++) if (slots[i] == note.Index) k = i;
        if (k < 0)
            for (int i = 0; i < slots.Count && k < 0; i++)
                if (notes[slots[i]].Tick == note.Tick) k = i;
        if (k < 0) { HideWords(); return; }
        ShowSlot(music, slots, notes, k, choose: false);
    }

    /// <param name="choose">The syllable of <see cref="FocusStanza"/> is chosen: framed on the score, its box gets the keyboard, no note stays picked.</param>
    private void ShowSlot(byte[] music, IReadOnlyList<int> slots, Dictionary<int, EditNote> notes, int k, bool choose)
    {
        Slot = k;
        SlotCount = slots.Count;
        SlotSeconds = Song.SecondsAt(notes[slots[k]].Tick);
        int stanzas = StanzaWords.StanzaCount(music);
        _syllables = Enumerable.Range(1, stanzas).Select(s => StanzaWords.SyllableAt(music, k, s)).ToArray();
        ChosenStanza = 0;
        FocusStanza = Math.Clamp(FocusStanza, 1, Math.Max(1, stanzas));
        Raise(CantoChange.Words);
        if (choose && stanzas > 0) ChooseWord(FocusStanza);
    }

    /// <summary>One stanza's syllable becomes the thing being edited: framed on the score, said in words, and no note stays picked.</summary>
    public void ChooseWord(int stanza)
    {
        if (Slot < 0 || stanza < 1 || stanza > _syllables.Length) return;
        FocusStanza = ChosenStanza = stanza;
        Picked = null;
        string now = _syllables[stanza - 1];
        NoteHint = now.Length > 0 ? L.F("Strofa {0}, sillaba {1} di {2} «{3}»: scrivi e premi Invio.", stanza, Slot + 1, SlotCount, now)
            : L.F("Strofa {0}, sillaba {1} di {2} (vuota): scrivi e premi Invio.", stanza, Slot + 1, SlotCount);
        Raise(CantoChange.Pick | CantoChange.Words | CantoChange.Hint);
    }

    /// <summary>Invio on a box: writes it (an empty one takes the syllable off) and goes to the next syllable of the same stanza.</summary>
    public void EnterWord(int stanza, string text)
    {
        if (Slot < 0 || stanza < 1 || stanza > _syllables.Length) return;
        FocusStanza = stanza;
        int at = Slot;
        if (text != _syllables[stanza - 1] && !WriteSyllable(stanza, text)) return;
        GoToSlot(at + 1);
    }

    /// <summary>
    /// A box loses the keyboard (another syllable touched, ◀ ▶): what was typed is written. An emptied box is not: the text
    /// to show again is returned (its syllable), because a box wiped by a slip of the finger took the word off the score
    /// without a trace. Null = keep what the box shows.
    /// </summary>
    public string? LeaveWord(int stanza, string text)
    {
        if (Slot < 0 || stanza < 1 || stanza > _syllables.Length) return null;
        string was = _syllables[stanza - 1];
        if (text == was) return null;
        if (string.IsNullOrWhiteSpace(text)) return was;
        WriteSyllable(stanza, text);
        return null;
    }

    /// <summary>The syllable a box should show back (Esc): what the file holds.</summary>
    public string Written(int stanza) => stanza >= 1 && stanza <= _syllables.Length ? _syllables[stanza - 1] : "";

    /// <summary>Writes the syllable typed for a stanza and draws the score again. False when it could not be saved.</summary>
    private bool WriteSyllable(int stanza, string text)
    {
        if (Slot < 0 || LoadMusicBytes() is not { } music) return false;
        int slot = Slot;
        string was = _syllables[stanza - 1];
        var changed = StanzaWords.SetSyllable(music, slot, stanza, text);
        if (ReferenceEquals(changed, music)) return false;
        double seconds = SlotSeconds;
        var syllables = _syllables;
        if (!WriteMusic(changed)) return false;
        PushUndo(music);
        // The music was read again: the same slot, its syllables as the file now holds them
        Slot = slot;
        SlotSeconds = seconds;
        _syllables = syllables;
        string now = _syllables[stanza - 1] = StanzaWords.SyllableAt(changed, slot, stanza);
        ChosenStanza = stanza;
        NoteHint = now.Length == 0
            ? L.F("Strofa {0}: tolta la sillaba «{1}». «↶ Annulla» la rimette.", stanza, was)
            : was.Length > 0 ? L.F("Strofa {0}: scritto «{1}» al posto di «{2}». «↶ Annulla» torna indietro.", stanza, now, was)
            : L.F("Strofa {0}: scritto «{1}». «↶ Annulla» torna indietro.", stanza, now);
        Raise(CantoChange.Words | CantoChange.Hint);
        return true;
    }

    /// <summary>Goes to another syllable of the stanza being edited (◀ ▶ Sillaba, Invio).</summary>
    public void GoToSlot(int k)
    {
        if (LoadMusicBytes() is not { } music) return;
        var slots = StanzaWords.SlotNotes(music);
        if (slots.Count == 0) return;
        k = Math.Clamp(k, 0, slots.Count - 1);
        var notes = MusicXmlEdit.Notes(music).ToDictionary(n => n.Index);
        ShowSlot(music, slots, notes, k, choose: true);
    }

    /// <summary>«Parole»: the syllables of the slot shown, else of the first one.</summary>
    public void EditWords() => GoToSlot(Slot >= 0 ? Slot : 0);
}
