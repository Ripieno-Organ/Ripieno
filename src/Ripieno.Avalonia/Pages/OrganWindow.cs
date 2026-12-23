using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Ripieno.Player.Services;

namespace Ripieno.Avalonia.Pages;

/// <summary>
/// One more window with a view of the organ (WPF Views/OrganWindow): full screen on another screen, or a free window to
/// place by hand, as GrandOrgue opens its panels. It plays like the main window; Esc silences, F11 switches between full
/// screen and a normal window. The view scales itself (consoles, keyboards), so it is not put in a <see cref="PageHost"/>.
/// </summary>
internal sealed class OrganWindow : Window
{
    private readonly OrganSession _session;

    /// <summary>What it shows (a <see cref="Ripieno.Player.Views.ScreenChoices"/> choice), and on which screen (null = free window).</summary>
    public string ViewKey { get; }
    public string? Device { get; }

    public OrganWindow(OrganSession session, string viewKey, string title, Control view, MonitorInfo? screen)
    {
        _session = session;
        ViewKey = viewKey;
        Device = screen?.Device;
        Title = $"{title} · {Ripieno.Player.AppInfo.Name}";
        Icon = Look.AppIcon;
        Background = Look.GroundDeep;
        Content = view;
        if (screen == null)
        {
            Width = 1200;
            Height = 800;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            return;
        }
        // Lands on the chosen screen, then fills it
        WindowStartupLocation = WindowStartupLocation.Manual;
        Position = new PixelPoint(screen.Bounds.X + 40, screen.Bounds.Y + 40);
        Width = 800;
        Height = 600;
        Opened += (_, _) => WindowState = WindowState.FullScreen;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.F11)
        {
            WindowState = WindowState == WindowState.FullScreen ? WindowState.Normal : WindowState.FullScreen;
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            _session.Panic();
            e.Handled = true;
        }
        else base.OnKeyDown(e);
    }
}
