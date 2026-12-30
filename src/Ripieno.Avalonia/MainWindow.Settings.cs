using Avalonia.Threading;
using Ripieno.Avalonia.Pages;
using Ripieno.Player.Services;
using Ripieno.Player.Views;

namespace Ripieno.Avalonia;

/// <summary>«Impostazioni» from the home page (WPF SettingsView): the session is opened first, the page needs its card and MIDI.</summary>
public sealed partial class MainWindow
{
    private SettingsPage? _settingsPage;

    private async Task ShowSettingsAsync()
    {
        if (await SessionOrTellAsync() is not { } session) return;
        // Back to the home page, which reads the organ folders again (they may have changed)
        LastSession.Note(page: "Impostazioni");
        _settingsPage = new SettingsPage(session, () => ShowHome(), Refresh, makeAllCaches: () => _ = MakeAllCachesAsync());
        var page = _settingsPage.View;
        _host.Child = page;
        _escBack = (page, () => ShowHome());
    }

    /// <summary>
    /// The first start, after the credits (9 Dec 2026, the user): asked whether to set up the general settings now;
    /// yes opens them as a guided setup (sound card, keyboards, folders, can be skipped), no stays on the home page.
    /// The demo organ is offered after either, as the first window did before. Every step goes to the audio-log.
    /// </summary>
    internal void FirstSetupWhenOpen()
    {
        async void Ask(object? sender, EventArgs e)
        {
            Opened -= Ask;
            try
            {
                AudioLoadLog.AppendNote("primo avvio", "domanda sulla configurazione iniziale");
                bool now = await TouchChoice.Confirm(this, GeneralSettings.GuideAskTitle, GeneralSettings.GuideAskText, GeneralSettings.GuideAskNow, GeneralSettings.GuideAskLater);
                AudioLoadLog.AppendNote("primo avvio", now ? "configurazione scelta" : "configurazione rimandata");
                if (!now) { await OfferDemosAsync(); return; }
                if (await SessionOrTellAsync() is not { } session) return;
                void Done()
                {
                    AudioLoadLog.AppendNote("primo avvio", "configurazione finita o saltata");
                    ShowHome();
                    _ = OfferDemosAsync();
                }
                _settingsPage = new SettingsPage(session, Done, Refresh, makeAllCaches: () => _ = MakeAllCachesAsync(), guided: Done);
                var page = _settingsPage.View;
                _host.Child = page;
                _escBack = (page, Done);
                AudioLoadLog.AppendNote("primo avvio", "configurazione guidata aperta");
            }
            catch (Exception ex) { AudioLoadLog.AppendError("primo avvio", ex); }
        }
        // asked once the window is on screen, so the question has its window to stand on
        if (IsVisible) Dispatcher.UIThread.Post(() => Ask(null, EventArgs.Empty), DispatcherPriority.Background);
        else Opened += Ask;
    }

    /// <summary>The demo organs not prepared yet: asked, never made silently (their sounds are made on this PC).</summary>
    private async Task OfferDemosAsync()
    {
        if (DemoOrgans.Files().Count == 0) return;
        if (await TouchChoice.Confirm(this, DemoOrgans.FirstStartTitle, DemoOrgans.FirstStartText, DemoOrgans.PrepareNow, DemoOrgans.Later))
            PrepareDemosWhenOpen();
    }
}
