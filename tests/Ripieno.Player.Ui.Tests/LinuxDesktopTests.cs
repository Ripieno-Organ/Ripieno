using Ripieno.Player.Services;

namespace Ripieno.Player.Ui.Tests;

/// <summary>What the first clean Ubuntu asked of Ripieno (28 Dec 2026): its icon, the system's volume, one Ripieno at a time.</summary>
public sealed class LinuxDesktopTests
{
    [Theory]
    [InlineData("/home/anna/Scaricati/Ripieno-0.9.220-x86_64.AppImage", "\"/home/anna/Scaricati/Ripieno-0.9.220-x86_64.AppImage\"")]
    [InlineData("/home/anna/I miei organi/Ripieno.AppImage", "\"/home/anna/I miei organi/Ripieno.AppImage\"")]
    [InlineData("/a/50% $HOME \"x\" `y`/R.AppImage", "\"/a/50%% \\\\$HOME \\\\\"x\\\\\" \\\\`y\\\\`/R.AppImage\"")]
    [InlineData(@"/a\b/R.AppImage", "\"/a\\\\\\\\b/R.AppImage\"")]
    public void The_launcher_starts_the_file_wherever_it_is(string appImage, string exec) =>
        Assert.Equal(exec, LinuxLauncher.Quoted(appImage));

    [Fact]
    public void The_launcher_is_a_desktop_entry_of_the_AppImage_itself()
    {
        string[] lines = LinuxLauncher.Entry("/home/anna/Ripieno.AppImage", "/home/anna/.local/share/icons/hicolor/256x256/apps/ripieno.png", "0.9.258").Split('\n');
        Assert.Equal("[Desktop Entry]", lines[0]);
        Assert.Contains("Type=Application", lines);
        Assert.Contains("Name=Ripieno", lines);
        Assert.Contains("Exec=\"/home/anna/Ripieno.AppImage\"", lines);   // never the /tmp/.mount_… of one run
        Assert.Contains("Icon=/home/anna/.local/share/icons/hicolor/256x256/apps/ripieno.png", lines);
        Assert.Contains("Terminal=false", lines);
    }

    [Fact]
    public void The_icons_go_to_the_newest_version_opened()
    {
        const string old = "/home/anna/Scaricati/Ripieno-0.9.9.AppImage", now = @"/home/anna/a\b/Ripieno-0.10.0.AppImage";
        var pointed = LinuxLauncher.Read(LinuxLauncher.Entry(now, "ripieno", "0.10.0").Split('\n'));
        Assert.Equal(("0.10.0", now), pointed);
        Assert.True(LinuxLauncher.Follows(LinuxLauncher.Read(LinuxLauncher.Entry(old, "ripieno", "0.9.9").Split('\n')), now, "0.10.0", _ => true));   // the new one opened
        Assert.False(LinuxLauncher.Follows(pointed, old, "0.9.9", _ => true));    // the old one opened again: the icons stay on the new
        Assert.True(LinuxLauncher.Follows(pointed, old, "0.9.9", _ => false));    // the new one thrown away
        Assert.True(LinuxLauncher.Follows(pointed, now, "0.9.9", _ => true));     // another version under the same name
        Assert.True(LinuxLauncher.Follows(pointed, old, "0.10.0", _ => true));    // the same version moved elsewhere
        Assert.True(LinuxLauncher.Follows((null, null), old, "0.9.9", _ => true));   // an entry made before 0.9.258
        Assert.True(LinuxLauncher.IsNewer("0.10.0", "0.9.9"));   // as numbers, not as letters
        Assert.False(LinuxLauncher.IsNewer("0.9.9", "0.9.9"));
        Assert.True(LinuxLauncher.IsNewer("0.9.258", null));
    }

    [Fact]
    public void The_icon_on_the_desktop_is_trusted_by_every_file_manager()
    {
        var marks = LinuxLauncher.TrustMarks("abc"u8.ToArray()).ToDictionary(m => m.Key, m => m.Value);
        Assert.Equal("true", marks["metadata::trusted"]);   // GNOME (Ubuntu)
        Assert.Equal("true", marks["metadata::trust"]);     // LXQt
        Assert.Equal("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad", marks["metadata::xfce-exe-checksum"]);   // small letters, as Xfce compares it
    }

    [Fact]
    public void No_icon_is_left_in_the_home_when_there_is_no_desktop_folder()
    {
        string home = Path.Combine(Path.GetTempPath(), "ripieno-casa-" + Guid.NewGuid().ToString("N")), desktop = Path.Combine(home, "Scrivania");
        Directory.CreateDirectory(home);
        try
        {
            Assert.Null(LinuxLauncher.DesktopFolder(desktop, home));   // not there
            Assert.Null(LinuxLauncher.DesktopFolder(home + Path.DirectorySeparatorChar, home));   // turned off: XDG_DESKTOP_DIR="$HOME/"
            Directory.CreateDirectory(desktop);
            Assert.Equal(desktop, LinuxLauncher.DesktopFolder(desktop, home));
        }
        finally { Directory.Delete(home, true); }
    }

    [Fact]
    public void The_systems_volume_is_read_as_wpctl_says_it()
    {
        Assert.Equal((false, 0.40), LinuxSystemVolume.Parse("Volume: 0.40\n"));
        Assert.Equal((true, 1.0), LinuxSystemVolume.Parse("Volume: 1.00 [MUTED]\n"));
        Assert.Null(LinuxSystemVolume.Parse("Translate ID error: '@DEFAULT_AUDIO_SINK@' is not a valid number"));
    }

    [Fact]
    public void A_low_or_muted_system_is_said_and_a_loud_one_is_not()
    {
        Assert.Contains("40%", LinuxSystemVolume.Text(false, 0.40));   // 28 Dec 2026: «il volume è un po' basso», Ubuntu at 40 %
        Assert.Contains("MUTO", LinuxSystemVolume.Text(true, 1.0));
        Assert.Null(LinuxSystemVolume.Text(false, 1.0));
        Assert.Null(LinuxSystemVolume.Text(false, 0.74));
    }

    [Fact]
    public void The_output_made_up_when_no_card_is_there_is_known()
    {
        Assert.True(LinuxSystemVolume.IsNoCard("auto_null\n"));
        Assert.False(LinuxSystemVolume.IsNoCard("alsa_output.usb-M-Audio_M-Track_Duo_HD-00.analog-stereo\n"));
    }

    [Fact]
    public void Without_pactl_the_card_is_read_from_what_wpctl_says_of_the_output()
    {
        // a clean Ubuntu 26.04 (28 Dec 2026) has no pactl: «NESSUNA SCHEDA AUDIO» never came
        const string none = "id 35, type PipeWire:Interface:Node\n    factory.id = \"18\"\n  * node.description = \"Uscita dummy\"\n  * node.name = \"auto_null\"\n";
        const string card = "id 52, type PipeWire:Interface:Node\n  * node.description = \"M-Track Duo HD Analog Stereo\"\n  * node.name = \"alsa_output.usb-M-Audio_M-Track_Duo_HD-00.analog-stereo\"\n    node.nick = \"M-Track Duo HD\"\n";
        Assert.True(LinuxSystemVolume.IsNoCard(LinuxSystemVolume.Property(none, "node.name")!));
        Assert.False(LinuxSystemVolume.IsNoCard(LinuxSystemVolume.Property(card, "node.name")!));
        Assert.Equal("M-Track Duo HD Analog Stereo", LinuxSystemVolume.Property(card, "node.description"));
        Assert.Null(LinuxSystemVolume.Property(card, "node.latency"));
    }

    [Fact]
    public void One_Ripieno_for_the_whole_computer_off_Windows()
    {
        // a plain name is seen only by the session that made it there: the menu and a terminal started two Ripieno
        Assert.Equal(!OperatingSystem.IsWindows(), Ripieno.Avalonia.SingleInstance.MutexName.StartsWith(@"Global\", StringComparison.Ordinal));
        Assert.Contains(Environment.UserName, Ripieno.Avalonia.SingleInstance.MutexName);
    }

    [Fact]
    public void A_disk_tile_says_its_name_and_its_room()
    {
        Assert.Equal(L.F("Disco {0}", "Volume") + L.F("  ·  {0} liberi", SizeText.Of(741_000_000_000)), Ripieno.Player.Views.PieceFolders.DiskText(false, "Volume", "", 741_000_000_000));
        Assert.Equal(L.F("Disco {0}", "C:") + " Dati", Ripieno.Player.Views.PieceFolders.DiskText(false, "C:", "Dati", -1));
        Assert.StartsWith(L.F("Rete {0}", "Z:"), Ripieno.Player.Views.PieceFolders.DiskText(true, "Z:", "", -1));
    }

    [Fact]
    public void One_folder_is_asked_about_only_when_the_organ_does_not_fit()
    {
        string[] one = ["/home/anna/Documenti/Ripieno/Organi"], two = [one[0], "/run/media/anna/Volume/Organi"];
        Assert.False(PackageFolderChoice.MustAsk(one, 2_800_000_000, _ => 741_000_000_000));
        Assert.True(PackageFolderChoice.MustAsk(one, 2_800_000_000, _ => 430_000_000));   // the small system partition of the Xeon
        Assert.False(PackageFolderChoice.MustAsk(one, 0, _ => 430_000_000));              // size not known: as before
        Assert.False(PackageFolderChoice.MustAsk(one, 2_800_000_000, _ => null));
        Assert.True(PackageFolderChoice.MustAsk(two, 0, _ => 741_000_000_000));
    }
}

/// <summary>The other points of the same report: old conversions, the short octave, the disk that fills up.</summary>
public sealed class CleanUbuntuReportTests
{
    private static readonly DateTime Dec11 = new(2026, 12, 11, 20, 0, 0, DateTimeKind.Utc), Dec27 = new(2026, 12, 27, 20, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void An_organ_converted_before_a_fix_of_the_converter_is_told()
    {
        string[] old = ["; Converted from Hauptwerk by Ripieno", "; Source: Azzio.Organ_Hauptwerk_xml"];
        Assert.True(Ripieno.Core.Models.Go.HwConversionLevel.IsOld(old, Dec11));    // Azzio's cache of 11 Dec: the keys one to the right
        Assert.True(Ripieno.Core.Models.Go.HwConversionLevel.IsOld(old, Dec27));    // no level written: older than the wind carried in the file (level 2)
        Assert.True(Ripieno.Core.Models.Go.HwConversionLevel.IsOld(["; Converted from Hauptwerk by Ripieno", "; RipienoConversion=1"], Dec27));
        var now = Ripieno.Core.Models.Go.HwConversionLevel.Header().ToList();
        Assert.False(Ripieno.Core.Models.Go.HwConversionLevel.IsOld(now, Dec11));
        Assert.True(Ripieno.Core.Models.Go.HwConversionLevel.IsOld(["; Converted from Hauptwerk by Ripieno", "; RipienoConversion=0"], Dec27));
        Assert.False(Ripieno.Core.Models.Go.HwConversionLevel.IsOld(["; An organ made for GrandOrgue"], Dec11));   // not a conversion: never old
    }

    [Fact]
    public void The_short_octave_is_no_fault_of_the_console()
    {
        Assert.True(Ripieno.Avalonia.ConsoleCheck.IsShortOctaveKey(2, drawnSharp: true, midiNote: 38));    // the «F sharp» that plays D
        Assert.True(Ripieno.Avalonia.ConsoleCheck.IsShortOctaveKey(4, drawnSharp: true, midiNote: 40));    // the «G sharp» that plays E
        Assert.False(Ripieno.Avalonia.ConsoleCheck.IsShortOctaveKey(14, drawnSharp: true, midiNote: 50));  // only in the first octave
        Assert.False(Ripieno.Avalonia.ConsoleCheck.IsShortOctaveKey(2, drawnSharp: true, midiNote: 36));   // Azzio's fault stays a fault
        Assert.False(Ripieno.Avalonia.ConsoleCheck.IsShortOctaveKey(2, drawnSharp: false, midiNote: 38));
    }

    [Fact]
    public void A_half_made_cache_follows_the_user_to_another_disk()
    {
        string root = Path.Combine(Path.GetTempPath(), "ripieno-pieno-" + Guid.NewGuid().ToString("N"));
        string full = Path.Combine(root, "pieno"), other = Path.Combine(root, "grande");
        try
        {
            Directory.CreateDirectory(full);
            File.WriteAllText(Path.Combine(full, "Azzio" + Ripieno.Player.Engine.Loading.Import.OrganImporter.PartialExtension), "a metà");
            File.WriteAllText(Path.Combine(full, "Giubiasco.ripienoCache"), "finita");
            PlayerSettings.ReadOnly = true;   // the folder taken is saved as an organ folder: never into the user's own settings
            var settings = new PlayerSettings { LibraryFolders = [full] };
            Assert.NotNull(OrganImportFlow.MoveHalfMade(settings, full, full));
            Assert.NotNull(OrganImportFlow.MoveHalfMade(settings, full, other, _ => 1));   // no room there either
            Assert.True(File.Exists(Path.Combine(full, "Azzio" + Ripieno.Player.Engine.Loading.Import.OrganImporter.PartialExtension)));
            Assert.Null(OrganImportFlow.MoveHalfMade(settings, full, other, _ => 1L << 40));
            Assert.Equal("a metà", File.ReadAllText(Path.Combine(other, "Azzio" + Ripieno.Player.Engine.Loading.Import.OrganImporter.PartialExtension)));
            Assert.True(File.Exists(Path.Combine(full, "Giubiasco.ripienoCache")));   // a finished cache stays where it is
            Assert.Contains(settings.LibraryFolders, f => string.Equals(Path.GetFullPath(f), Path.GetFullPath(other), StringComparison.OrdinalIgnoreCase));
        }
        finally { try { Directory.Delete(root, true); } catch (IOException) { } }
    }
}
