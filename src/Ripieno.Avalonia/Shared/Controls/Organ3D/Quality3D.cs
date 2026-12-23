namespace Ripieno.Player.Controls.Organ3D;

/// <summary>
/// How much work the live 3D organ asks of the graphics card (26 Nov 2026, user: «visto che è molto pesante per via dei
/// dettagli creiamo anche dei bottoni per ridurre la qualità tipo spegni i riflessi delle luci»). One setting for the PC
/// (it depends on the card, not on the organ), in settings.json. Only the live view follows it: the pictures made off
/// screen (look page, keyboards in perspective) are always drawn at full quality.
/// </summary>
public sealed class Quality3D
{
    /// <summary>The church windows mirrored in the varnish, the ebony and the bone (a formula of the church, no environment map).</summary>
    public bool Reflections { get; set; } = true;

    /// <summary>The shadows cast by the key light (a shadow map, drawn again only when the scene changes).</summary>
    public bool Shadows { get; set; } = true;

    /// <summary>The dark in the corners and between the keys (screen-space, from the picture's depth).</summary>
    public bool ContactShadows { get; set; } = true;

    /// <summary>Pores and fibres of the wood that catch the light (normal and roughness maps).</summary>
    public bool WoodRelief { get; set; } = true;

    /// <summary>Everything on: the pictures made off screen and the default.</summary>
    public static Quality3D Full => new();

    /// <summary>Everything off: for a weak graphics card.</summary>
    public static Quality3D Light => new() { Reflections = false, Shadows = false, ContactShadows = false, WoodRelief = false };

    public Quality3D Copy() => (Quality3D)MemberwiseClone();
}

/// <summary>
/// What the graphics card of this PC did with the 3D organ drawn by Ripieno's own renderer (27 Nov 2026, user: «di default
/// sono spente cioè valuti la velocità della scheda grafica?»): the whole organ drawn at the size of the view, with
/// everything on, without the contact shading (the heaviest thing) and with everything off. Measured once for a card,
/// at the first «Organo 3D» page; what it says is chosen for the user, who can still change it in «Qualità…».
/// </summary>
public sealed class Own3DTrial
{
    /// <summary>A picture slower than this misses the screen's 60 a second (16.7 ms), with a little room to spare.</summary>
    public const double SmoothMs = 15;

    public string Card { get; set; } = "";
    public double FullMs { get; set; }
    public double NoContactMs { get; set; }
    public double LightMs { get; set; }
    public DateTime When { get; set; }

    /// <summary>What to draw on this card: everything when it keeps up with the screen, else without the contact shading, else nothing but the organ.</summary>
    public Quality3D Choice() =>
        FullMs <= SmoothMs ? Quality3D.Full : NoContactMs <= SmoothMs ? new Quality3D { ContactShadows = false } : Quality3D.Light;
}