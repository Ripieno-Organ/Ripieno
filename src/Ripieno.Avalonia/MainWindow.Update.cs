using Avalonia.Threading;
using Ripieno.Avalonia.Pages;
using Ripieno.Player.Services;

namespace Ripieno.Avalonia;

/// <summary>
/// «È uscita la versione X»: looked for once at the start, asked only on the home page with nothing else going on - never over
/// an organ being played, a Liturgia, a load (30 Dec 2026). What an update is belongs to <see cref="ProgramUpdate"/>.
/// </summary>
public sealed partial class MainWindow
{
    /// <summary>At the user's own start: silent when there is nothing newer, no internet, or the user does not want it.</summary>
    internal async Task LookForNewerAsync()
    {
        if (!_settings.LookForUpdates) return;
        NewerRipieno? newer;
        try { newer = await ProgramUpdate.LookAsync(); }
        catch (Exception ex)
        {
            AudioLoadLog.AppendNote("aggiornamenti", "ultima versione non letta: " + ex.Message);
            return;
        }
        if (newer == null || !ProgramUpdate.ToAsk(_settings, newer)) return;
        var waiting = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        waiting.Tick += (_, _) =>
        {
            if (!AtRest) return;
            waiting.Stop();
            _ = AskToUpdateAsync(newer);
        };
        waiting.Start();
        Closed += (_, _) => waiting.Stop();
    }

    /// <summary>The home page, with no box over it, nothing being loaded and no organ open.</summary>
    private bool AtRest => IsVisible && _host.Child == _home && !_loading && !_askingExit && !_filming && _session?.Organ == null && !TouchBox.IsOpenOver(this);

    /// <summary>«Cerca aggiornamenti…» of the settings: every answer is said, a version skipped is offered again.</summary>
    internal async Task LookForNewerNowAsync()
    {
        NewerRipieno? newer = null;
        try { await TouchChoice.WhileBusy(this, ProgramUpdate.Looking, _ => newer = ProgramUpdate.LookAsync().GetAwaiter().GetResult()); }
        catch (Exception ex)
        {
            AudioLoadLog.AppendError("aggiornamenti", ex);
            await TouchChoice.Tell(this, Ripieno.Player.AppInfo.Name, ProgramUpdate.NotAsked(ex.Message));
            return;
        }
        if (newer == null) await TouchChoice.Tell(this, Ripieno.Player.AppInfo.Name, ProgramUpdate.UpToDate);
        else await AskToUpdateAsync(newer);
    }

    private async Task AskToUpdateAsync(NewerRipieno newer)
    {
        try
        {
            bool can = ProgramUpdate.CanUpdate(newer);
            string[] answers = can ? [ProgramUpdate.Update, ProgramUpdate.News, ProgramUpdate.Later] : [ProgramUpdate.OpenPage, ProgramUpdate.Later];
            bool skip = _settings.SkippedVersion == newer.Version;
            while (true)
            {
                (int answer, skip) = await TouchChoice.AskWithTick(this, ProgramUpdate.Title(newer), ProgramUpdate.Question(newer), ProgramUpdate.SkipTick(newer), skip, answers);
                if (answer == (can ? 1 : 0))
                {
                    if (!SystemOpen.Try(newer.Page)) await TouchChoice.Tell(this, ProgramUpdate.Title(newer), newer.Page);
                    if (can) continue;   // read, then decided
                }
                if (can && answer == 0) { await UpdateAsync(newer); return; }
                if (skip) ProgramUpdate.Skip(_settings, newer);
                return;
            }
        }
        catch (Exception ex)
        {
            AudioLoadLog.AppendError("aggiornamento", ex);
            await TouchChoice.Tell(this, ProgramUpdate.Failed, ex.Message);
        }
    }

    private async Task UpdateAsync(NewerRipieno newer)
    {
        if (ProgramUpdate.Copy == RipienoCopy.BuiltHere)
        {
            ProgramUpdate.BuildHere(newer);
            await TouchChoice.Tell(this, ProgramUpdate.Title(newer), ProgramUpdate.Building);
            return;
        }
        var fetching = await ScoreImportFlow.Waited<string>(this, ProgramUpdate.Fetching, (progress, cancel) => ProgramUpdate.FetchAsync(newer, progress, cancel));
        if (fetching == null) return;   // «Annulla»
        string program = await fetching;
        if (ProgramUpdate.Copy == RipienoCopy.AppImage) { await RestartAsync(program); return; }
        if (!await MayLeaveWork()) { UpdateInstall.Clean(ProgramUpdate.ProgramFolder); return; }
        UpdateInstall.Start(program);
        SingleInstance.End();
    }
}
