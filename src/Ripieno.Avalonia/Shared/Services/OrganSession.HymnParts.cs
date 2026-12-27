using Ripieno.Player.Engine.Liturgy;

namespace Ripieno.Player.Services;

/// <summary>
/// The stops a part of a canto has of its own (26 Dec 2026, user: «la strofa con una certa registrazione, il ritornello con
/// un'altra»): when Ripieno plays the canto by itself and comes to the refrain or to the last round, it draws that part's
/// stops, and puts back what was drawn before when the part is over. Which part rules is <see cref="Canto.PartAt"/>'s; this
/// only draws. A canto without parts of its own never touches a stop here.
/// </summary>
public sealed partial class OrganSession
{
    private Canto? _hymnCanto;          // the canto of the piece on the stand
    private CantoPart? _hymnPart;       // the part whose own stops are drawn now; null = the canto's own
    private string[]? _hymnBaseStops;   // what was drawn when a part took over: put back after it
    private int _hymnPartTurn = -1;     // the last HymnPlayer.PartTurn looked at

    /// <summary>The part of the canto whose own stops are drawn now, null = none (the stops are the canto's or the organist's).</summary>
    public CantoPart? HymnPartDrawn => _hymnPart;

    /// <summary>A piece comes on the stand or leaves it: nothing of the one before is remembered.</summary>
    private void ForgetHymnParts(Canto? canto)
    {
        (_hymnCanto, _hymnPart, _hymnBaseStops, _hymnPartTurn) = (canto, null, null, -1);
    }

    /// <summary>
    /// On every change of the hymn (the playing thread or the screen's, under the organ's lock or not): at the start of a
    /// section of another kind or of a round the stops of its part are drawn; at the end of the hymn the ones of before come back.
    /// A rehearsal draws its stops its own way and is left alone.
    /// </summary>
    private void FollowHymnParts(HymnPlayer hymn)
    {
        if (_hymnCanto is not { } canto || Organ == null || HymnOrigin == HymnOrigin.Rehearsal) return;
        if (hymn.Phase == HymnPhase.Finished)
        {
            DrawHymnPart(canto, null);
            _hymnPartTurn = -1;
            return;
        }
        if (hymn.PartTurn == _hymnPartTurn || hymn.PartKind is not { } kind) return;
        _hymnPartTurn = hymn.PartTurn;
        DrawHymnPart(canto, canto.PartAt(kind, hymn.LastRound, OrganName));
    }

    private void DrawHymnPart(Canto canto, CantoPart? part)
    {
        if (part == _hymnPart) return;
        // What the canto (or the organist) had drawn is kept once, when the first part takes over
        if (_hymnPart == null) _hymnBaseStops = CaptureRegistration();
        if (part is { } own)
        {
            if (canto.RegistrationFor(own, OrganName) is { } stops) DrawSavedStops(stops);
            else if (canto.SoundOf(own) is { } sound) DrawHymnSound(sound);
        }
        else if (_hymnBaseStops is { } before) DrawSavedStops(before);
        _hymnPart = part;
    }
}
