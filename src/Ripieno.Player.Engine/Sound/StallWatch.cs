namespace Ripieno.Player.Engine.Sound;

/// <summary>
/// Notices a card that stopped asking for sound without saying so (17 Nov 2026, «casi di nessun suono»): ASIO drivers and
/// PortAudio keep a stream «active» whose callback no longer comes when the device is unplugged or the driver resets, and
/// the organ just goes silent. Fed with the frames played so far; says «stalled» once when they have not moved for
/// <paramref name="limit"/>, then again only after the count moved (a card that came back and stopped again).
/// </summary>
public sealed class StallWatch(TimeSpan limit)
{
    private long _frames = -1;
    private TimeSpan _since;
    private bool _told;

    /// <summary>True once, the moment the frames have stood still for the limit.</summary>
    public bool Stalled(long frames, TimeSpan now)
    {
        if (frames != _frames)
        {
            (_frames, _since, _told) = (frames, now, false);
            return false;
        }
        if (_told || now - _since < limit) return false;
        _told = true;
        return true;
    }
}
