using Ripieno.Player.Engine.Liturgy;
using Ripieno.Player.Engine.Midi;
using Ripieno.Player.Engine.Recording;

namespace Ripieno.Player.Tests;

/// <summary>
/// 14 Nov 2026, user: a note stayed down after «Mira il tuo popolo». Every note-on a hymn sends must have its note-off,
/// per key, and nothing may stay down at the end.
/// </summary>
public class StuckNoteTests
{
    /// <summary>Keys down by (track, channel, note), counted: an off with no on is reported.</summary>
    private sealed class Keys : IMidiSongTarget
    {
        public readonly Dictionary<(int, int, int), int> Down = new();
        public int Orphans;
        public void Note(int track, int channel, int note, int velocity)
        {
            var key = (track, channel, note);
            if (velocity > 0) { Down[key] = Down.GetValueOrDefault(key) + 1; return; }
            if (Down.GetValueOrDefault(key) <= 0) { Orphans++; return; }
            if (--Down[key] == 0) Down.Remove(key);
        }
        public void Controller(int track, int channel, int controller, int value) { }
        public void Stop(string name, bool on) { }
        public void ReleaseAll() => Down.Clear();
    }

    private static void PlayToEnd(HymnPlayer hymn, Keys keys, Random random)
    {
        double clock = 0;
        int guard = 0;
        while (hymn.Pump(clock, keys) && guard++ < 2_000_000) clock += 0.001 + random.NextDouble() * 0.02;
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(3, false)]
    [InlineData(3, true)]
    public void Mira_il_tuo_popolo_leaves_no_key_down(int verses, bool intone)
    {
        string path = Path.Combine(AppContext.BaseDirectory, "Data", "MiraIlTuoPopolo.cantoRipieno");
        if (!File.Exists(path)) return;   // a hymn of the user's book: kept out of the public copy (tools/public)
        var song = CantoPackage.LoadSong(path);
        var canto = CantoPackage.LoadCanto(path)!;
        if (OrganReduction.LooksLikeArrangement(song)) song = OrganReduction.Reduce(song);
        if (canto.Transpose != 0) song = song.Transposed(canto.Transpose);
        var order = RepertoireItem.StanzaOrder(CantoRender.StanzaTexts(song, canto).Count, 12, []);
        foreach (double speed in new[] { 0.8, 1.0, 1.3 })
        {
            var hymn = new HymnPlayer(CantoRender.Render(song, canto, order), verses) { Speed = speed };
            var keys = new Keys();
            if (intone) hymn.Intone(); else hymn.Play();
            PlayToEnd(hymn, keys, new Random(7));
            Assert.True(keys.Down.Count == 0, $"speed {speed}: down at the end: {string.Join(", ", keys.Down.Keys)}");
        }
    }

    /// <summary>Two voices on one staff striking the same pitch, overlapped: every on has its off, in order.</summary>
    [Fact]
    public void Unison_overlap_in_a_canto_is_released()
    {
        var notes = new List<NoteEvent>();
        for (int i = 0; i < 8; i++)
        {
            notes.Add(new NoteEvent(1, "Grand'Organo", 60, i, i + 0.9));
            notes.Add(new NoteEvent(1, "Grand'Organo", 60, i + 0.5, i + 1.2));
        }
        var builder = new MidiFileBuilder().AddTempoTrack(60, 4, 4, "Inno");
        builder.AddNoteTrack("Grand'Organo", 1, notes, 8);
        var song = MidiSong.Read(builder.Build());
        var canto = new Canto
        {
            Sections = [new() { Name = "Strofa", Kind = CantoSectionKind.Strofa, FromBar = 1, ToBar = 2 }],
            Round = ["Strofa"],
        };
        var hymn = new HymnPlayer(CantoRender.Render(song, canto, stanzas: 3), verses: 3);
        var keys = new Keys();
        hymn.Play();
        PlayToEnd(hymn, keys, new Random(3));
        Assert.Empty(keys.Down);
    }
}
