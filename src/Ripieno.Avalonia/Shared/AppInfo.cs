using System.Reflection;

namespace Ripieno.Player;

/// <summary>
/// The player's name, shown in titles, message boxes and recording file names. Changing it here
/// renames the program everywhere except AssemblyName/AssemblyTitle in the .csproj and Themes\LEGGIMI.txt.
/// Settings live in %AppData%\{FolderName}, Canti/Organi/Registrazioni in Documenti\{FolderName}
/// (12 Nov 2026, user: no more «Virtual Organ Studio»; the old folders are renamed by DataFolderMove).
/// </summary>
public static class AppInfo
{
    public const string Name = "Ripieno";
    public const string FolderName = Name;

    /// <summary>What Ripieno is, under its name (12 Nov 2026, user's wording).</summary>
    public const string Subtitle = "organo a canne virtuale e canti per la liturgia";
    public const string SubtitleEnglish = "virtual pipe organ and music for the liturgy";
    public const string SubtitleHungarian = "virtuális orgona és énekek a liturgiához";

    /// <summary>Name and subtitle, for the program's description.</summary>
    public const string FullName = Name + " — " + Subtitle;

    /// <summary>Set for the pictures of the demonstration videos (22 Dec 2026, the user): with no version shown a video never grows old.</summary>
    public static bool VersionHidden { get; set; }

    /// <summary>The release number, from &lt;Version&gt; in the .csproj (the build hash the SDK appends is cut off).</summary>
    public static string Version { get; } =
        (typeof(AppInfo).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0.0.0").Split('+')[0];

    /// <summary>Name and version, for the window title.</summary>
    public static string Title => Name + " " + Version;
}
