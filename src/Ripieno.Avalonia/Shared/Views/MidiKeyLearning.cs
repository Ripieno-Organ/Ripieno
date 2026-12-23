using Ripieno.Player.Engine.Midi;
using Ripieno.Player.Services;

namespace Ripieno.Player.Views;

/// <summary>
/// «Premi un tasto…» of the general keyboards (WPF MidiKeyLearnWindow, Avalonia MidiKeyLearnBox): takes the device and
/// channel of the next note played on a real keyboard, without an organ being loaded, and keeps the notes from sounding.
/// What it listens for and says, shared by both programs; the window or box only lays it out.
/// </summary>
public sealed class MidiKeyLearning(OrganSession session, string keyboardName)
{
    private MidiMessage? _last;

    public string Title => keyboardName;
    public static string WindowTitle => L.T("MIDI della tastiera");
    public static string Prompt => L.T("Premi un tasto qualsiasi della tastiera vera: il player prende il dispositivo e il canale da cui arriva la nota.");
    public static string Waiting => L.T("In attesa del MIDI…");
    public static string OnlyDeviceText => L.T("Solo da questo dispositivo MIDI");
    public static string Use => L.T("Usa questo");
    public static string None => L.T("Nessun MIDI");

    /// <summary>Only the device the note came from (true), or any device on that channel.</summary>
    public bool OnlyDevice { get; set; } = true;

    /// <summary>
    /// Listens to the MIDI: <paramref name="heard"/> is called on the MIDI thread at each note pressed (the caller moves it
    /// to its screen's thread and calls <see cref="Heard"/> there). Notes are swallowed while listening.
    /// </summary>
    public void Start(Action<MidiMessage> heard) => session.StartLearning(m =>
    {
        if (m.Kind == MidiKind.NoteOn) heard(m);
        return m.Kind is MidiKind.NoteOn or MidiKind.NoteOff;
    });

    public void Stop() => session.StopLearning();

    /// <summary>A note arrived (on the screen's thread).</summary>
    public void Heard(MidiMessage m) => _last = m;

    /// <summary>What «Usa questo» keeps: null before a note was heard.</summary>
    public MidiBinding? Learned() =>
        _last is { } m ? new MidiBinding(OnlyDevice && m.Device.Length > 0 ? m.Device : null, m.Channel) : null;

    /// <summary>The line under the prompt once a note was heard (null before).</summary>
    public string? HeardText() => Learned() is { } learned && _last is { } m ? L.F("Ricevuto: {0} (nota {1})", learned, m.Data1) : null;
}
