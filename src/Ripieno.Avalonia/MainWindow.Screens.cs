using Ripieno.Avalonia.Pages;
using Ripieno.Player.Services;
using Ripieno.Player.Views;

namespace Ripieno.Avalonia;

/// <summary>
/// Second screens and free windows (WPF MainWindow.Screens): any view of the organ can go full screen on another screen or
/// in a window of its own. What each screen shows is remembered per organ and comes back when the organ is loaded again.
/// </summary>
public sealed partial class MainWindow : IScreensHost
{
    private readonly List<OrganWindow> _windows = [];

    /// <summary>
    /// How each window's view follows the organ after a change: read on the thread of the change (MIDI too), so it is a
    /// copy made again on the UI thread whenever the windows change, never the list itself.
    /// </summary>
    private Action[] _windowsChanged = [];

    private void WindowsChanged() => _windowsChanged = _windows.Select(w => ScreenViews.RefreshOf(w.Content as global::Avalonia.Controls.Control)).OfType<Action>().ToArray();
    private bool _closingWindows;

    void IScreensHost.ApplyScreens(IReadOnlyDictionary<string, string> choice)
    {
        if (_session?.Loaded?.OrganPath is not { } path) return;
        _session.Settings.ViewFor(path).Screens = new Dictionary<string, string>(choice, StringComparer.OrdinalIgnoreCase);
        _session.Settings.Save();
        CloseWindows(screensOnly: true);
        OpenScreens();
    }

    void IScreensHost.OpenFree(string choice)
    {
        if (_session != null) OpenWindow(_session, choice, null);
    }

    private void OpenWindow(OrganSession session, string choice, MonitorInfo? screen)
    {
        if (ScreenViews.Make(session, choice) is not { } view) return;
        var window = new OrganWindow(session, choice, ScreenChoices.TitleOf(ScreenViews.Options(session), choice), view, screen);
        window.Closed += (_, _) =>
        {
            _windows.Remove(window);
            WindowsChanged();
            // Closed by hand: that screen stays free next time too
            if (!_closingWindows && window.Device != null && session.Loaded?.OrganPath is { } path)
            {
                session.Settings.ViewFor(path).Screens.Remove(window.Device);
                session.Settings.Save();
            }
        };
        _windows.Add(window);
        WindowsChanged();
        window.Show(this);
    }

    /// <summary>Puts the remembered views on the screens connected now (never on the main window's).</summary>
    private void OpenScreens()
    {
        if (_session?.Loaded?.OrganPath is not { } path) return;
        var monitors = Monitors.All();
        string? main = TryGetPlatformHandle()?.Handle is { } handle ? Monitors.OfHandle(handle)?.Device : null;
        foreach (var (device, choice) in _session.Settings.ViewFor(path).Screens)
        {
            if (string.Equals(device, main, StringComparison.OrdinalIgnoreCase)) continue;
            if (monitors.FirstOrDefault(m => string.Equals(m.Device, device, StringComparison.OrdinalIgnoreCase)) is { } monitor)
                OpenWindow(_session, choice, monitor);
        }
    }

    /// <summary>The look of the organ changed: every other window shows its view again in the new look (WPF LookChanged).</summary>
    private void FollowLook(OrganSession session)
    {
        foreach (var window in _windows)
            if (ScreenViews.Make(session, window.ViewKey) is { } view) window.Content = view;
        WindowsChanged();
    }

    private void CloseWindows(bool screensOnly = false)
    {
        _closingWindows = true;
        foreach (var w in _windows.Where(w => !screensOnly || w.Device != null).ToList()) w.Close();
        _closingWindows = false;
    }
}
