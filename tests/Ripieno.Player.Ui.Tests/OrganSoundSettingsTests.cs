using Ripieno.Core.Models.Go;
using Ripieno.Player.Services;
using Ripieno.Player.Views;
using Xunit;

namespace Ripieno.Player.Ui.Tests;

/// <summary>Impostazioni organo › «Suono», shared by the WPF SettingsView and the Avalonia OrganSoundPage (19 Nov 2026).</summary>
public class OrganSoundSettingsTests
{
    [Fact]
    public void The_organ_tail_follows_the_general_one_until_chosen()
    {
        var audio = new OrganAudio();
        Assert.Equal("", OrganSoundSettings.TailTag(audio));
        Assert.Equal("", OrganSoundSettings.Tails[0].Tag);
        Assert.Null(OrganSoundSettings.TailOf(""));
        audio.ReleaseTailMs = OrganSoundSettings.TailOf("1500");
        Assert.Equal("1500", OrganSoundSettings.TailTag(audio));
        Assert.Equal(GeneralSettings.Tails.Count + 1, OrganSoundSettings.Tails.Count);
    }

    [Fact]
    public void Each_noise_keeps_its_own_switch_and_level()
    {
        var audio = new OrganAudio();
        OrganSoundSettings.SetNoise(audio, GoNoiseKind.StopAction, true, -6);
        OrganSoundSettings.SetNoise(audio, GoNoiseKind.KeyAction, false, 3);
        Assert.Equal((true, -6.0), OrganSoundSettings.NoiseOf(audio, GoNoiseKind.StopAction));
        Assert.Equal((false, 3.0), OrganSoundSettings.NoiseOf(audio, GoNoiseKind.KeyAction));
    }

    [Fact]
    public void Microphone_levels_are_kept_by_name_and_shown_inside_the_range()
    {
        var audio = new OrganAudio();
        Assert.Equal(0, OrganSoundSettings.MicrophoneDb(audio, "Diffuse"));
        OrganSoundSettings.SetMicrophone(audio, "Diffuse", 40);
        Assert.Equal(OrganSoundSettings.MicMax, OrganSoundSettings.MicrophoneDb(audio, "Diffuse"));
        Assert.Equal(0, OrganSoundSettings.MicrophoneDb(audio, "Direct"));
    }

    [Fact]
    public void One_volume_for_every_organ_with_the_same_level_and_each_its_own_without()
    {
        var s = new PlayerSettings { SameLevelForAll = true };
        Assert.Equal(-6, s.SetVolume("a.organ", -6));
        // The general volume: organ b has it too, and nothing is kept with organ a
        Assert.Equal(-6, s.VolumeFor("b.organ"));
        Assert.Null(s.AudioFor("a.organ").VolumeDb);
        Assert.Equal(PlayerSettings.VolumeMaxDb, s.SetVolume("a.organ", 40));

        // The older way: each organ keeps its own, the others start from the last one used
        s.SameLevelForAll = false;
        s.SetVolume("a.organ", -20);
        s.SetVolume("b.organ", -3);
        Assert.Equal(-20, s.VolumeFor("a.organ"));
        Assert.Equal(-3, s.VolumeFor("c.organ"));
        // Back to one volume: the organs' own are kept aside, not heard
        s.SameLevelForAll = true;
        Assert.Equal(-3, s.VolumeFor("a.organ"));
        // A volume kept from the days of +18 comes back inside the range
        s.MasterVolumeDb = 18;
        Assert.Equal(PlayerSettings.VolumeMaxDb, s.VolumeFor(null));
    }

    [Fact]
    public void Texts_of_values_and_presets()
    {
        Assert.Equal("+3 dB", OrganSoundSettings.Db(3));
        Assert.Equal("-12 cent", OrganSoundSettings.Cents(-12));
        Assert.Equal("2 cent", OrganSoundSettings.Detune(2));
        Assert.All(OrganSoundSettings.PitchPresets.Skip(1), p => Assert.True(int.TryParse(p.Tag, out _)));
        var audio = new OrganAudio { MeasuredTrimDb = -2.9 };
        Assert.EndsWith(" dB)", OrganSoundSettings.AutoLevelText(audio, -2.9));
    }
}
