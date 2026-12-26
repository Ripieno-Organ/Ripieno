namespace Ripieno.Player.Engine.Midi;

/// <summary>
/// Whole messages out of the bytes of a MIDI cable, which come in pieces of any length: running status, clock bytes in the
/// middle of a message, system exclusive skipped. One for each input; a message = status | data1 &lt;&lt; 8 | data2 &lt;&lt; 16.
/// </summary>
public sealed class MidiFramer(Action<int> message)
{
    private int _status, _first = -1;

    public void Feed(ReadOnlySpan<byte> bytes)
    {
        foreach (byte b in bytes)
        {
            if (b >= 0xF8) continue;   // clock, active sensing: anywhere, and they change nothing
            if (b >= 0x80)
            {
                _status = b < 0xF0 ? b : 0;   // the data of system messages goes unread
                _first = -1;
            }
            else if (_status == 0) continue;
            else if ((_status & 0xE0) == 0xC0) message(_status | b << 8);   // program change, channel pressure: one byte
            else if (_first < 0) _first = b;
            else
            {
                message(_status | _first << 8 | b << 16);
                _first = -1;
            }
        }
    }
}
