namespace Ripieno.Player.Themes;

/// <summary>The keyboard theme seen as a console theme: apart from the theme itself, which does not know the console (pictures, stops).</summary>
public sealed partial class KeyboardTheme
{
    /// <summary>The same colours as a console theme, for the furniture shared with the themed console (slips, shoes, knee board).</summary>
    public ConsoleTheme AsConsoleTheme() => new()
    {
        Name = Name, JambWood = CaseWood, CentreWood = CaseWood, Cheeks = Cheeks, Pistons = Pistons, PistonText = PistonText,
        PedalSharps = Shoes, Naturals = Naturals, Sharps = Sharps, PedalNaturals = PedalNaturals, Font = Font,
    };
}
