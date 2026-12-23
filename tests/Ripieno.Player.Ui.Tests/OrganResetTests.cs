using Ripieno.Player.Services;
using Ripieno.Player.Views;
using Xunit;

namespace Ripieno.Player.Ui.Tests;

/// <summary>Impostazioni organo › «Memorie e ripristino», shared by the WPF and the Avalonia tab (18 Nov 2026).</summary>
public class OrganResetTests
{
    private const string Organ = @"C:\organi\prova.organ", Other = @"C:\organi\altro.organ";

    private static PlayerSettings Used()
    {
        var settings = new PlayerSettings();
        foreach (var path in new[] { Organ, Other })
        {
            settings.AudioFor(path);
            var view = settings.ViewFor(path);
            view.ThemeName = "Moderno";
            view.Themed = true;
            view.ConsolePerspective = true;
            settings.OrganLoads[path] = new OrganLoad();
            settings.ControlMidi[path] = [];
        }
        return settings;
    }

    [Fact]
    public void Each_button_puts_back_only_its_group_and_only_for_this_organ()
    {
        foreach (var choice in OrganReset.Choices)
        {
            var settings = Used();
            bool audioApplied = false;
            OrganReset.Keep(settings, Organ, choice.Groups, () => audioApplied = true);
            var g = choice.Groups;
            Assert.Equal(g.Audio, !settings.OrganAudios.ContainsKey(Organ));
            Assert.Equal(g.Audio, audioApplied);
            Assert.Equal(g.Look, settings.ViewFor(Organ).ThemeName == null && settings.ViewFor(Organ).Themed == null);
            Assert.Equal(g.Load, !settings.OrganLoads.ContainsKey(Organ));
            Assert.Equal(g.Midi, !settings.ControlMidi.ContainsKey(Organ));
            // the other organ keeps everything
            Assert.True(settings.OrganAudios.ContainsKey(Other) && settings.OrganLoads.ContainsKey(Other) && settings.ControlMidi.ContainsKey(Other));
            Assert.Equal("Moderno", settings.ViewFor(Other).ThemeName);
        }
    }

    [Fact]
    public void Memories_loading_and_midi_reload_the_organ_sound_and_look_do_not()
    {
        foreach (var choice in OrganReset.Choices)
        {
            var g = choice.Groups;
            Assert.Equal(g.Memories || g.Midi || g.Load, g.NeedsReload);
            var (_, warning) = OrganReset.Question(choice);
            Assert.Contains(g.NeedsReload ? "ricaricato" : "come all'inizio", warning);
        }
        Assert.Contains(OrganReset.Choices, c => c.Groups == new ResetGroups(true, true, true, true, true));
    }
}
