using System.Text.Json;

namespace Ripieno.Player.Services;

/// <summary>
/// The sound and the look of an organ as they were when its settings page opened: «Annulla» puts them back (both
/// programs: WPF MainWindow.OrganSettings, Avalonia MainWindow.Play).
/// </summary>
public sealed class OrganSettingsSnapshot
{
    private readonly string _path, _audio, _view;
    private readonly double _volumeDb;

    private OrganSettingsSnapshot(string path, string audio, string view, double volumeDb) => (_path, _audio, _view, _volumeDb) = (path, audio, view, volumeDb);

    public static OrganSettingsSnapshot Take(PlayerSettings settings, string path) =>
        new(path, JsonSerializer.Serialize(settings.AudioFor(path)), JsonSerializer.Serialize(settings.ViewFor(path)), settings.VolumeFor(path));

    /// <summary>Writes the old values back into <paramref name="settings"/>; the caller applies the sound and the look again.</summary>
    public void Restore(PlayerSettings settings)
    {
        if (JsonSerializer.Deserialize<OrganAudio>(_audio) is { } audio) settings.OrganAudios[_path] = audio;
        // The volume as heard (also the starting volume of other organs, which the page may have moved)
        settings.SetVolume(_path, _volumeDb);
        if (JsonSerializer.Deserialize<OrganView>(_view) is not { } old) return;
        var live = settings.ViewFor(_path);
        live.ThemeName = old.ThemeName;
        live.ThemeOrientation = old.ThemeOrientation;
        live.ConsoleKeyboards = old.ConsoleKeyboards;
        live.KeyboardScale = old.KeyboardScale;
        live.KeyboardThemeName = old.KeyboardThemeName;
        live.PedalboardThemeName = old.PedalboardThemeName;
        live.GroundThemeName = old.GroundThemeName;
        live.StopLettering = old.StopLettering;
        live.RedInitial = old.RedInitial;
        live.Console3D = old.Console3D;
        live.Look3DName = old.Look3DName;
        live.Pedals3DName = old.Pedals3DName;
        live.ConsolePerspective = old.ConsolePerspective;
        live.KitName = old.KitName;
        live.KitPedalShape = old.KitPedalShape;
        live.ConsoleSpecial = old.ConsoleSpecial;
        live.SpecialSetName = old.SpecialSetName;
        live.Themed = old.Themed;
        live.MainConsole = old.MainConsole;
        live.HomeShowsLastUse = old.HomeShowsLastUse;
        live.CouplerBar = old.CouplerBar;
    }
}
