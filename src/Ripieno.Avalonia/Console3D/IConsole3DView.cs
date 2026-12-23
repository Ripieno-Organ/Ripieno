using Avalonia.Controls;

namespace Ripieno.Player.Controls.Organ3D;

/// <summary>What the keyboards screen needs from a 3D console view, whichever draws it.</summary>
public interface IConsole3DView
{
    Control Element { get; }
    ConsoleModel3D? Console { get; set; }

    /// <summary>0° = level with the keys, 90° = from straight above; the keyboards screen keeps it in range.</summary>
    double Tilt { get; set; }

    /// <summary>0 = the keys and the pedalboard fill the picture, 1 = the whole organ (see <see cref="Camera3D.Framed"/>).</summary>
    double Zoom { get; set; }

    /// <summary>Turned round the organ, degrees (0 = square on).</summary>
    double Yaw { get; set; }

    /// <summary>The middle of the picture moved off the framed box, millimetres (zoom towards a point, drag).</summary>
    Vector3D Pan { get; set; }

    /// <summary>The key under a point of <see cref="Element"/>, or null.</summary>
    (int Manual, int Midi)? KeyAt(global::Avalonia.Point point);

    /// <summary>The drawknob under a point of <see cref="Element"/> (<see cref="ConsoleModel3D.KnobOf"/>), or null.</summary>
    int? KnobAt(global::Avalonia.Point point);

    /// <summary>The point of the model under a point of <see cref="Element"/>, or null over the background.</summary>
    Point3D? PointAt(global::Avalonia.Point point);
}
