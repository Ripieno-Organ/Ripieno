using System.IO;
using Ripieno.Player.Engine.Midi;
using Ripieno.Player.Engine.Sound;
using Ripieno.Player.Services;
using Ripieno.Player.Views;
using Xunit;

namespace Ripieno.Player.Ui.Tests;

/// <summary>
/// The general «Impostazioni», shared by the WPF SettingsView and the Avalonia SettingsPage (19 Nov 2026). Only what does
/// not save: <see cref="PlayerSettings.Save"/> writes the user's own file.
/// </summary>
public class GeneralSettingsTests
{
    private static readonly MidiBinding Pedal = new("Pedali", 3), Low = new("Tastiera", 1), High = new("Tastiera", 2);

    [Fact]
    public void A_new_layout_keeps_pedal_on_pedal_and_manuals_from_the_bottom()
    {
        var settings = new PlayerSettings();
        MidiBinding[] before = [Pedal, Low, High];
        // three manuals and pedal: the third manual is new, nothing on it
        Assert.Equal([Pedal, Low, High, MidiBinding.None], GeneralSettings.GlobalRows(settings, 3, true, before, carryPedal: true));
        // no pedal any more: the manuals keep their places from the bottom
        Assert.Equal([Low, High], GeneralSettings.GlobalRows(settings, 2, false, before, carryPedal: true));
        // a pedal added under two manuals: the pedal starts unconnected
        Assert.Equal([MidiBinding.None, Low, High], GeneralSettings.GlobalRows(settings, 2, true, [Low, High], carryPedal: false));
    }

    [Fact]
    public void The_layout_shown_is_the_console_kept()
    {
        var settings = new PlayerSettings();
        Assert.Equal((2, true), GeneralSettings.GlobalLayout(settings));
        settings.GlobalManualMidi[PlayerSettings.GlobalKey(4, true)] = [Pedal, Low, High, Low];
        Assert.Equal((3, true), GeneralSettings.GlobalLayout(settings));
        Assert.True(GeneralSettings.GlobalSaved(settings, 3, true));
        Assert.Equal([Pedal, Low, High, Low], GeneralSettings.GlobalRows(settings, 3, true, null, false));
        Assert.Equal("Pedaliera", GeneralSettings.GlobalRowName(0, pedal: true));
        Assert.Equal("Tastiera 1", GeneralSettings.GlobalRowName(1, pedal: true));
        Assert.Equal("Tastiera 1", GeneralSettings.GlobalRowName(0, pedal: false));
    }

    [Fact]
    public void A_saved_device_unplugged_now_stays_choosable()
    {
        var items = GeneralSettings.MidiDeviceItems(["Tastiera"], "Pedali");
        Assert.Equal([GeneralSettings.AnyDevice, "Tastiera", "Pedali"], items);
        Assert.Equal(2, GeneralSettings.MidiDeviceIndex(items, "pedali"));
        Assert.Equal(0, GeneralSettings.MidiDeviceIndex(items, null));
        Assert.Null(GeneralSettings.MidiDeviceOf(GeneralSettings.AnyDevice));
        Assert.Equal("Pedali", GeneralSettings.MidiDeviceOf("Pedali"));
        Assert.Equal(17, GeneralSettings.Channels("Nessuno").Count);
    }

    [Fact]
    public void A_saved_maximum_quality_is_read_as_automatic()
    {
        // 11 Dec 2026: «Massima qualità» (saved as 1) never reduced and crackled on heavy organs; that choice is gone
        var settings = System.Text.Json.JsonSerializer.Deserialize<PlayerSettings>("{\"Quality\": 1}")!;
        Assert.Equal(QualityMode.Automatic, settings.Quality);
        Assert.Equal(QualityMode.Automatic, new PlayerSettings { Quality = QualityMode.Exact }.Quality);
    }

    [Fact]
    public void Maximum_quality_can_be_chosen_and_is_kept()
    {
        // 29 Dec 2026: back as another thing, the finest filter while the PC has time to spare (it reduces as Automatic does)
        var settings = new PlayerSettings { Quality = QualityMode.Maximum };
        Assert.Equal(QualityMode.Maximum, settings.Quality);
        var again = System.Text.Json.JsonSerializer.Deserialize<PlayerSettings>(System.Text.Json.JsonSerializer.Serialize(settings))!;
        Assert.Equal(QualityMode.Maximum, again.Quality);
        string tag = GeneralSettings.Tag(GeneralSettings.AudioNow(settings).Quality);
        Assert.Equal(QualityMode.Maximum, GeneralSettings.QualityOf(GeneralSettings.Qualities[GeneralSettings.IndexOf(GeneralSettings.Qualities, tag)].Tag));
        Assert.Equal(3, GeneralSettings.Qualities.Count);
    }

    [Fact]
    public void Lists_give_back_what_the_settings_hold()
    {
        // ASIO is in the list on Windows only
        var driver = OperatingSystem.IsWindows() ? AudioDriver.Asio : AudioDriver.WasapiShared;
        var settings = new PlayerSettings { Driver = driver, Quality = QualityMode.Performance, BufferFrames = 512 };
        var now = GeneralSettings.AudioNow(settings);
        Assert.Equal(driver, GeneralSettings.DriverOf(GeneralSettings.Drivers[GeneralSettings.IndexOf(GeneralSettings.Drivers, GeneralSettings.Tag(now.Driver))].Tag));
        Assert.Equal(QualityMode.Performance, GeneralSettings.QualityOf(GeneralSettings.Qualities[GeneralSettings.IndexOf(GeneralSettings.Qualities, GeneralSettings.Tag(now.Quality))].Tag));
        Assert.Equal(512, GeneralSettings.IntOf(GeneralSettings.Buffers[GeneralSettings.IndexOf(GeneralSettings.Buffers, GeneralSettings.Tag(now.BufferFrames))].Tag, 0));
        // a value the list has not got shows the first entry, a tag that is not a number gives the fallback
        Assert.Equal(0, GeneralSettings.IndexOf(GeneralSettings.Rates, "12345"));
        Assert.Equal(48000, GeneralSettings.IntOf(null, 48000));
        settings.Recording.ScoreBpm = 92.4;
        settings.Recording.ScoreBeats = 6;
        settings.Recording.ScoreBeatUnit = 8;
        Assert.Equal(("92", "6/8"), GeneralSettings.RecordingTags(settings));
    }

    [Fact]
    public void Computer_keys_start_on_the_first_keyboard_when_the_organ_has_fewer()
    {
        var settings = new PlayerSettings { ComputerKeyboardManual = 4, ComputerKeyboardOctave = 1 };
        Assert.Equal((0, 3), GeneralSettings.ComputerKeysIndexes(settings, manuals: 3));
        settings.ComputerKeyboardManual = 1;
        Assert.Equal((2, 3), GeneralSettings.ComputerKeysIndexes(settings, manuals: 3));
    }

    [Fact]
    public void The_song_archive_says_only_when_it_cannot_be_reached()
    {
        Assert.Equal("", GeneralSettings.SongsFolderStatus(null));
        string root = Path.Combine(Path.GetTempPath(), "RipienoTest-moments-" + Guid.NewGuid().ToString("N"));
        Assert.NotEqual("", GeneralSettings.SongsFolderStatus(root));
        try
        {
            Directory.CreateDirectory(root);
            Assert.Equal("", GeneralSettings.SongsFolderStatus(root));   // one folder: no moment is missing in it
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    /// <summary>22 Dec 2026: the sounds several organs share were left out («2 cache, 0,0 GB»).</summary>
    [Fact]
    public void The_cache_folder_counts_the_shared_sounds_too()
    {
        string root = Path.Combine(Path.GetTempPath(), "RipienoTest-cache-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(root);
            void Make(string name, long bytes) { using var file = File.Create(Path.Combine(root, name)); file.SetLength(bytes); }
            Make("A" + Ripieno.Player.Engine.Loading.WholeOrganPack.Extension, 1000);
            Make("Set" + Ripieno.Player.Engine.Loading.WholeOrganPack.SoundsExtension, 200_000_000);
            Assert.Equal(L.F("1 cache, {0:0.0} GB.", 0.2), GeneralSettings.CacheSummary(root));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void A_key_played_lights_only_the_drawn_keyboard_its_row_connects()
    {
        // the console drawn over the rows: pedal first, then the manuals from the lowest, as the rows
        var drawn = GeneralSettings.GlobalDrawn(2, pedal: true);
        Assert.Equal(["Pedaliera", "Tastiera 1", "Tastiera 2"], drawn.Select(m => m.Name));
        Assert.Equal(32, drawn[0].AccessibleKeyCount);
        MidiBinding[] rows = [Pedal, Low, new(null, 2)];
        Assert.True(GeneralSettings.LightGlobalKey(new MidiMessage(MidiKind.NoteOn, 2, 60, 100, "Altro"), drawn, rows));
        Assert.True(drawn[2].IsKeyDown(60 - 36));
        Assert.False(drawn[1].IsKeyDown(60 - 36));
        // the wrong device, a channel nobody has, a control change: nothing
        Assert.False(GeneralSettings.LightGlobalKey(new MidiMessage(MidiKind.NoteOn, 1, 60, 100, "Altro"), drawn, rows));
        Assert.False(GeneralSettings.LightGlobalKey(new MidiMessage(MidiKind.NoteOn, 9, 60, 100, "Tastiera"), drawn, rows));
        Assert.False(GeneralSettings.LightGlobalKey(new MidiMessage(MidiKind.Controller, 2, 7, 100, "Altro"), drawn, rows));
        Assert.True(GeneralSettings.LightGlobalKey(new MidiMessage(MidiKind.NoteOff, 2, 60, 0, "Altro"), drawn, rows));
        Assert.False(drawn[2].IsKeyDown(60 - 36));
    }
}
