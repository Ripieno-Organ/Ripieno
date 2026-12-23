namespace Ripieno.Player.Controls.Organ3D;

/// <summary>
/// Whether this Ripieno can draw the 3D console: the code is in every build on every system (1 Dec 2026, HelixToolkit gone),
/// the drawing needs Ripieno's own renderer (ripieno_3d.dll / libripieno_3d.so / .dylib beside the program). Without it
/// nothing offers the 3D, an organ saved with it opens with the console it had before, and the keyboards in perspective
/// show their small pictures.
/// </summary>
public static class Console3DBuild
{
    public static bool Included => Rust3D.Available;
}
