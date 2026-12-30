namespace Ripieno.Player.Services;

/// <summary>
/// The couplers' bar of the organ loaded (29 Dec 2026): the choice is kept in its <see cref="OrganView.CouplerBar"/>, what is
/// in force is the organ's own <see cref="Ripieno.Player.Engine.Model.OrganController.AddedCouplersInUse"/>, one thing with it.
/// </summary>
public sealed partial class OrganSession
{
    /// <summary>The bar is on: every coupler can be drawn, the organ's own and those Ripieno adds.</summary>
    public bool CouplerBar => Organ?.AddedCouplersInUse ?? false;

    /// <summary>Turns the bar on or off and keeps the choice for this organ. Off, the added couplers are pushed in.</summary>
    public void SetCouplerBar(bool on)
    {
        if (Loaded is { } loaded)
        {
            Settings.ViewFor(loaded.OrganPath).CouplerBar = on;
            Settings.Save();
        }
        UseCouplerBar(on);
    }

    /// <summary>The choice kept for this organ put in force again (after «Annulla» of its settings).</summary>
    public void ApplyCouplerBar()
    {
        if (Loaded is { } loaded) UseCouplerBar(Settings.ViewFor(loaded.OrganPath).CouplerBar);
    }

    private void UseCouplerBar(bool on)
    {
        if (CouplerBar == on) return;
        Do(o => o.AddedCouplersInUse = on);
        RaiseStateChanged();
    }
}
