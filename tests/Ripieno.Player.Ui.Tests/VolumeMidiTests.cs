using System.Reflection;
using System.Text.Json;
using Ripieno.Player.Engine.Midi;
using Ripieno.Player.Engine.Model;
using Ripieno.Player.Services;
using Ripieno.Player.Views;
using Xunit;

namespace Ripieno.Player.Ui.Tests;

/// <summary>The general volume and the divisions' moved by a MIDI shoe or knob (31 Dec 2026).</summary>
public class VolumeMidiTests
{
    private const int ControllerChannel1 = 0xB0;

    private static int Raw(int status, int number, int value) => status | number << 8 | value << 16;

    private static OrganSession Playing(out int division)
    {
        var odf = TestSupport.TestOrgan();
        var session = TestSupport.Session(new OrganController(odf, new TestSupport.Silent()));
        typeof(OrganSession).GetField("_voicingRanks", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(session, new OrganRanks(odf));
        division = session.Divisions()[0].Division;
        return session;
    }

    [Fact]
    public void A_shoe_closed_silences_its_division_open_gives_the_volume_set_and_no_slider_moves()
    {
        using var session = Playing(out int division);
        session.TakeVolumeMidi(division, new EnclosureMidiBinding(null, 1, 20));
        session.TakeVolumeMidi(OrganSession.GeneralVolume, new EnclosureMidiBinding(null, 1, 21));
        session.SetDivisionVolume(division, -6, save: false);
        double general = session.VolumeDb;
        int told = 0;

        session.Midi.Feed(0, Raw(ControllerChannel1, 20, 60));
        session.Midi.Feed(0, Raw(ControllerChannel1, 20, 0));
        Assert.True(SpinWait.SpinUntil(() => Pending(session, division) == 0, 5000), "the controller reached the session");
        session.VolumeShoesMoved += () => told++;
        session.CarryOutVolumes();
        Assert.Equal(1, told);   // of the values waiting only the last
        Assert.Equal(-6f, session.DivisionVolume(division));
        Assert.Equal(1f, session.VolumeShoe(OrganSession.GeneralVolume));
        Assert.All(session.Voicing.ToArrays(session.VoicingRanks!, session.VolumeShoe).Gain, g => Assert.Equal(0f, g));

        // half way: half the amplitude of the volume set, GrandOrgue's straight line
        session.Midi.Feed(0, Raw(ControllerChannel1, 20, 64));
        Assert.True(SpinWait.SpinUntil(() => Pending(session, division) == 64, 5000));
        session.CarryOutVolumes();
        Assert.Equal(0.5012f * 64 / 127, session.Voicing.ToArrays(session.VoicingRanks!, session.VolumeShoe).Gain[0], 3);

        session.Midi.Feed(0, Raw(ControllerChannel1, 21, 0));
        Assert.True(SpinWait.SpinUntil(() => Pending(session, OrganSession.GeneralVolume) == 0, 5000));
        session.CarryOutVolumes();
        Assert.Equal(0f, session.VolumeShoe(OrganSession.GeneralVolume));
        Assert.Equal(general, session.VolumeDb);

        // another controller or channel, and a volume disconnected, move nothing
        session.TakeVolumeMidi(division, EnclosureMidiBinding.None);
        Assert.Equal(1f, session.VolumeShoe(division));   // back to the volume set
        session.Midi.Feed(0, Raw(ControllerChannel1, 20, 127));
        session.Midi.Feed(0, Raw(ControllerChannel1 + 1, 21, 0));
        session.Midi.Feed(0, Raw(ControllerChannel1, 21, 100));   // the last one, to know when all have arrived
        Assert.True(SpinWait.SpinUntil(() => Pending(session, OrganSession.GeneralVolume) == 100, 5000));
        Assert.Equal(-1, Pending(session, division));
    }

    private static int Pending(OrganSession session, int volume) =>
        ((System.Collections.Concurrent.ConcurrentDictionary<int, int>)typeof(OrganSession).GetField("_volumeMoves", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(session)!)
            .TryGetValue(volume, out int value) ? value : -1;

    [Fact]
    public void The_box_learns_a_controller_and_says_what_else_moves_with_it()
    {
        using var session = Playing(out int division);
        session.TakeVolumeMidi(OrganSession.GeneralVolume, new EnclosureMidiBinding("Console", 1, 7));
        var box = MidiLearning.ForVolume(session, division)!;
        Assert.Equal(-1, box.ManualIndex);   // not a keyboard: no computer keys offered
        Assert.False(box.OffersOnOff);
        box.Heard(new MidiMessage(MidiKind.Controller, 1, 7, 64, "Console"));
        Assert.Equal(new EnclosureMidiBinding("Console", 1, 7), box.Learned());
        Assert.Contains(CouplerBarText.GeneralVolume, box.Warning());
        box.Heard(new MidiMessage(MidiKind.Controller, 1, 8, 64, "Console"));
        Assert.Equal("", box.Warning());
    }

    [Fact]
    public void The_connections_are_kept_with_the_settings_and_go_with_the_organs_midi()
    {
        var settings = new PlayerSettings();
        settings.VolumeMidi["a.organ"] = new() { [OrganSession.GeneralVolume] = new("Console", 1, 7), [2] = new(null, 0, 11) };
        settings.VolumeMidi["b.organ"] = new() { [0] = new(null, 0, 11) };
        var read = JsonSerializer.Deserialize<PlayerSettings>(JsonSerializer.Serialize(settings))!;
        Assert.Equal(settings.VolumeMidi["a.organ"], read.VolumeMidi["a.organ"]);
        OrganReset.Keep(settings, "a.organ", OrganReset.Choices.First(c => c.Groups.Midi).Groups);
        Assert.False(settings.VolumeMidi.ContainsKey("a.organ"));
        Assert.True(settings.VolumeMidi.ContainsKey("b.organ"));
    }
}
