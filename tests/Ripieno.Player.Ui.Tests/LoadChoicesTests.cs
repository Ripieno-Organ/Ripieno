using Ripieno.Player.Engine.Loading;
using Ripieno.Player.Engine.Model;
using Ripieno.Player.Services;

namespace Ripieno.Player.Ui.Tests;

/// <summary>
/// The loading choices judged on a made-up organ shaped as Buckeburg (13 Dec 2026: four microphones at 24 bit, starts
/// about 4 GB, whole about 33 GB), with no file read: what is preselected, what fits, what is advised and said.
/// </summary>
public class LoadChoicesTests
{
    private const double Gb = 1073741824.0;
    private static readonly string[] Labels = ["Direct", "Diffuse", "Distant", "Rear"];

    /// <summary>Stops recorded with every microphone: <paramref name="pipes"/> files a microphone, 8 s stereo with the release after 5 s.</summary>
    private static MicrophonePlan Plan(bool deep = true, int pipes = 3800)
    {
        var shape = new SampleShape(Frames: 8 * 48000, Rate: 48000, Channels: 2, Cue: 5 * 48000, Deep: deep);
        var files = new List<PlannedFile>();
        for (int m = 0; m < Labels.Length; m++)
            for (int p = 0; p < pipes; p++) files.Add(new PlannedFile(shape, [m]));
        long disk = (long)pipes * shape.Frames * shape.Channels * (deep ? 3 : 2);
        var groups = new List<PerspectiveGroup> { new("Tutto", false, Labels.Select((l, i) => new PerspectiveMember(i, l)).ToList()) };
        return new MicrophonePlan(Labels, Labels.ToDictionary(l => l, _ => disk, StringComparer.Ordinal), 0, groups.Count)
        {
            Files = files,
            GroupList = groups,
            BytesPerSampleOnDisk = deep ? 3 : 2,
        };
    }

    /// <summary>RAM free before the reserve the loader keeps, so that the samples can have <paramref name="gb"/>.</summary>
    private static long FreeFor(double gb) => (long)(gb * Gb) + SampleCompression.DefaultReserve;

    private static OrganLoad EveryMicrophone(bool onDemand) => new()
    {
        OnDemand = onDemand, Chosen = true, Microphones = Labels.ToDictionary(l => l, _ => MicMode.Real),
    };

    [Fact]
    public void An_organ_never_set_up_opens_with_samples_on_demand_off()
    {
        var choices = new LoadChoices(Plan(), new PlayerSettings().LoadFor("new.organ"), FreeFor(9));

        Assert.False(choices.OnDemand);
        Assert.False(choices.Result.OnDemand);
    }

    [Fact]
    public void On_demand_loads_less_and_says_that_the_memory_grows_while_playing()
    {
        if (!DemandSamples.Possible) return;   // a PC with few cores cannot light it
        var whole = new LoadChoices(Plan(), EveryMicrophone(onDemand: false), FreeFor(40));
        var onDemand = new LoadChoices(Plan(), EveryMicrophone(onDemand: true), FreeFor(40));

        Assert.True(onDemand.CurrentBytes() < whole.CurrentBytes() / 4);
        Assert.Contains(LoadChoices.OnDemandRisk, onDemand.Estimate().Text);
        Assert.DoesNotContain(LoadChoices.OnDemandRisk, whole.Estimate().Text);
    }

    [Fact]
    public void A_16_bit_set_never_lights_24_bit()
    {
        var choices = new LoadChoices(Plan(deep: false), EveryMicrophone(onDemand: false) with { SampleBits = 24 }, FreeFor(40));

        Assert.False(choices.CanDeep);
        Assert.False(choices.Deep);
        choices.Deep = true;
        Assert.False(choices.Deep);
        Assert.Equal(16, choices.Result.SampleBits);
        Assert.True(new LoadChoices(Plan(), EveryMicrophone(onDemand: false), FreeFor(40)).CanDeep);
    }

    [Fact]
    public void Saved_choices_too_big_give_up_the_microphones_first_and_keep_24_bit()
    {
        // Whole, 12 GB for the samples: the four microphones take 33 GB, the main one alone at 24 bit 8
        var choices = new LoadChoices(Plan(), EveryMicrophone(onDemand: false), FreeFor(12));

        choices.ApplyAdvice();

        Assert.True(choices.IsReal(Labels[0]));
        Assert.All(Labels.Skip(1), label => Assert.False(choices.IsReal(label)));
        Assert.True(choices.Deep);
        Assert.True(choices.Stereo);
        Assert.Equal(LoadChoices.Tone.Good, choices.Estimate().Tone);
    }

    [Theory]
    [InlineData(3.0), InlineData(6.0), InlineData(9.0), InlineData(12.0)]
    public void The_first_load_and_the_advice_for_everything_saved_light_the_same_choice(double free)
    {
        var first = new LoadChoices(Plan(), new OrganLoad(), FreeFor(free));
        var advised = new LoadChoices(Plan(), EveryMicrophone(onDemand: false), FreeFor(free));
        advised.ApplyAdvice();

        Assert.Equal(first.Result.Microphones, advised.Result.Microphones);
        Assert.Equal(first.Deep, advised.Deep);
        Assert.Equal(first.Stereo, advised.Stereo);
    }

    [Fact]
    public void The_first_load_gives_up_the_microphones_before_24_bit_and_stereo_last()
    {
        // 48 GB: everything fits comfortably; 12 GB: the main microphone at 24 bit (8 of 12); 9 GB: at 24 bit it is at the limit, so 16 bit
        var all = new LoadChoices(Plan(), new OrganLoad(), FreeFor(48));
        Assert.All(Labels, label => Assert.True(all.IsReal(label)));
        Assert.True(all.Deep);

        var one = new LoadChoices(Plan(), new OrganLoad(), FreeFor(12));
        Assert.False(one.IsReal(Labels[1]));
        Assert.True(one.Deep);

        var less = new LoadChoices(Plan(), new OrganLoad(), FreeFor(9));
        Assert.False(less.IsReal(Labels[1]));
        Assert.False(less.Deep);
        Assert.True(less.Stereo);

        // 6 GB: stereo at 16 bit would only be at the limit (5.4 of 6); mono fits comfortably and is the one lit
        Assert.False(new LoadChoices(Plan(), new OrganLoad(), FreeFor(6)).Stereo);
    }

    [Fact]
    public void Choices_that_fit_are_left_alone_with_no_notice()
    {
        var choices = new LoadChoices(Plan(), EveryMicrophone(onDemand: false), FreeFor(40));

        Assert.Equal("", choices.ApplyAdvice());
        Assert.All(Labels, label => Assert.True(choices.IsReal(label)));
    }

    [Fact]
    public void The_notice_says_every_choice_the_advice_changed()
    {
        // Whole, 3 GB for the samples: only the main microphone at 16 bit mono fits
        var choices = new LoadChoices(Plan(), EveryMicrophone(onDemand: false), FreeFor(3));

        string notice = choices.ApplyAdvice();

        Assert.False(choices.Deep);
        Assert.False(choices.Stereo);
        Assert.Contains(L.T("16 bit invece di 24"), notice);
        Assert.Contains(L.T("mono invece di stereo"), notice);
    }

    [Fact]
    public void The_load_is_never_refused_only_warned_about()
    {
        var choices = new LoadChoices(Plan(), EveryMicrophone(onDemand: false), FreeFor(3));

        Assert.True(choices.Valid);
        Assert.Equal(LoadChoices.Tone.Danger, choices.Estimate().Tone);
        Assert.Contains(L.T("Puoi caricarlo lo stesso, ma l'audio rischia scatti."), choices.Estimate().Text);
    }

    [Fact]
    public void The_main_microphone_says_what_it_takes_alone_and_another_what_it_adds()
    {
        var choices = new LoadChoices(Plan(), EveryMicrophone(onDemand: false), FreeFor(40));
        double all = choices.CurrentBytes() / Gb;

        string one = (all / 4).ToString("0.0", System.Globalization.CultureInfo.CurrentCulture) + " GB";
        Assert.All(Labels, label => Assert.Equal(one, choices.MicrophoneSize(label)));
        choices.SetReal(Labels[3], false);
        Assert.Null(choices.MicrophoneSize(Labels[3]));
    }
}
