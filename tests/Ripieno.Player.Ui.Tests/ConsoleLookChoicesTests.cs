using Ripieno.Player.Services;
using Ripieno.Player.Themes;
using Ripieno.Player.Views;
using Xunit;

namespace Ripieno.Player.Ui.Tests;

/// <summary>The theme gallery's choices (shared by the WPF and the Avalonia gallery, 18 Nov 2026): every picture offered, once kept, is the one in use.</summary>
public class ConsoleLookChoicesTests
{
    [Fact]
    public void Every_picture_of_every_part_once_kept_is_the_one_in_use()
    {
        var themes = ConsoleTheme.BuiltIn;
        foreach (var part in ConsoleLookChoices.Parts)
        {
            var choices = ConsoleLookChoices.Of(part, themes);
            Assert.NotEmpty(choices);
            foreach (var choice in choices)
            {
                var settings = new PlayerSettings();
                var view = new OrganView();
                ConsoleLookChoices.Keep(part, choice.Name, settings, view, themes);
                Assert.Equal(choice.Name, ConsoleLookChoices.Selected(part, view, themes));
            }
        }
    }

    [Fact]
    public void With_a_kit_every_wood_and_shape_once_kept_is_the_one_in_use_and_the_drawn_choices_stay()
    {
        var themes = ConsoleTheme.BuiltIn;
        foreach (var part in new[] { LookPart.Keys, LookPart.Pedals })
            foreach (var choice in ConsoleLookChoices.Of(part, themes, kit: true))
            {
                var view = new OrganView { ConsolePerspective = true, KeyboardThemeName = KeyboardTheme.Flat[1].Name, PedalboardThemeName = PedalboardTheme.Flat[1].Name };
                ConsoleLookChoices.Keep(part, choice.Name, new PlayerSettings(), view, themes);
                Assert.Equal(choice.Name, ConsoleLookChoices.Selected(part, view, themes));
                // the drawn keyboards and pedalboard keep their own choice for when the kit is turned off
                Assert.Equal(KeyboardTheme.Flat[1].Name, view.KeyboardThemeName);
                Assert.Equal(PedalboardTheme.Flat[1].Name, view.PedalboardThemeName);
            }
        Assert.Equal(KeyboardTheme.Kits.Count, ConsoleLookChoices.Of(LookPart.Keys, themes, kit: true).Count);
    }

    [Fact]
    public void Each_console_mode_once_kept_is_the_one_shown_and_a_theme_choice_turns_the_theme_on()
    {
        foreach (var mode in new[] { ConsoleMode.Original, ConsoleMode.Themed, ConsoleMode.Perspective, ConsoleMode.Themed })
        {
            var view = new OrganView();
            ConsoleLookChoices.KeepMode(mode, view, hasOwn: true);
            Assert.Equal(mode, ConsoleLookChoices.ModeOf(view, hasOwn: true));
        }
        // an organ without a console of its own is always themed
        var lone = new OrganView();
        ConsoleLookChoices.KeepMode(ConsoleMode.Original, lone, hasOwn: false);
        Assert.Equal(ConsoleMode.Themed, ConsoleLookChoices.ModeOf(lone, hasOwn: false));

        var original = new OrganView { Themed = false };
        ConsoleLookChoices.Keep(LookPart.Stops, ConsoleTheme.BuiltIn[0].Name, new PlayerSettings(), original, ConsoleTheme.BuiltIn);
        Assert.Equal(ConsoleMode.Themed, ConsoleLookChoices.ModeOf(original, hasOwn: true));
    }

    [Fact]
    public void The_stops_own_background_is_kept_as_no_background()
    {
        var themes = ConsoleTheme.BuiltIn;
        var view = new OrganView { GroundThemeName = themes[1].Name };
        ConsoleLookChoices.Keep(LookPart.Ground, ConsoleLookChoices.OwnGround, new PlayerSettings(), view, themes);
        Assert.Null(view.GroundThemeName);
        Assert.Equal(ConsoleLookChoices.OwnGround, ConsoleLookChoices.Selected(LookPart.Ground, view, themes));
    }
}
