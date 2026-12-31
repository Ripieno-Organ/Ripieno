using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace Ripieno.Avalonia.Pages;

/// <summary>
/// How a box for the finger (question, text, file) is shown on Avalonia: over the window's page, on a darkened layer
/// that takes every touch, inside a <see cref="PageHost"/> so the box has the same size at every resolution as the pages
/// (17 Nov 2026, user rule: buttons always on the screen, never small). In the WPF program each box was a window of its
/// own (Views/TouchChoice.cs); here it is a layer of the same window, so it scales with it and cannot get lost behind.
/// With no window up yet (first start) the box gets a small window of its own, centred on the screen.
/// </summary>
internal static class TouchBox
{
    /// <summary>
    /// Shows the box <paramref name="make"/> builds over <paramref name="owner"/> and ends with the value it gives to its
    /// «done»; Esc, or closing the window it stands in, ends with <paramref name="cancelled"/>. <paramref name="whole"/> = the
    /// box fills the window (the scan page, a whole window of its own in the WPF program).
    /// </summary>
    public static Task<T> Show<T>(Window? owner, Func<Action<T>, Control> make, T cancelled, bool whole = false)
    {
        // A page not on the screen now (a canto left open, asked about from the home page) has no window: the box stands over
        // the main one, a small window of its own only when there is none (first start)
        owner ??= (Application.Current?.ApplicationLifetime as global::Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime)?.MainWindow is { IsVisible: true } main ? main : null;
        var finished = new TaskCompletionSource<T>();
        Control? layer = null;
        Window? own = null;
        bool ended = false;
        IInputElement? focusedBefore = owner?.FocusManager?.GetFocusedElement();
        void Done(T value)
        {
            if (ended) return;
            ended = true;
            if (layer?.Parent is Layers layers) layers.Children.Remove(layer);
            own?.Close();
            focusedBefore?.Focus();
            finished.TrySetResult(value);
        }
        layer = Layer(make(Done), whole);
        layer.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            e.Handled = true;
            Done(cancelled);
        };
        if (owner?.Content is Control content)
        {
            if (content is not Layers layers)
            {
                owner.Content = null;
                layers = new Layers();
                layers.Children.Add(content);
                owner.Content = layers;
            }
            layers.Children.Add(layer);
            // The window closed, or its page replaced, with the box open: the box ends too (30 Dec 2026: «collega al MIDI» left in
            // a closed window went on listening, and every keyboard was mute)
            layer.DetachedFromVisualTree += (_, _) => Done(cancelled);
        }
        else
        {
            own = new Window
            {
                Title = Ripieno.Player.AppInfo.Name, Width = 900, Height = 560, CanResize = false, Topmost = true,
                WindowStartupLocation = WindowStartupLocation.CenterScreen, Background = Look.Ground, Content = layer,
            };
            own.Closed += (_, _) => Done(cancelled);
            own.Show();
        }
        // The first thing that takes keys inside the box gets them (Enter, Esc, Tab stay in the box)
        Dispatcher.UIThread.Post(() => FirstFocusable(layer)?.Focus(), DispatcherPriority.Loaded);
        return finished.Task;
    }

    /// <summary>A box stands over the window's page now.</summary>
    public static bool IsOpenOver(Window window) => window.Content is Layers { Children.Count: > 1 };

    /// <summary>
    /// The layer with the box in the middle, or filling it when <paramref name="whole"/>: also what the shots draw. The page
    /// under it stays as it is, as under the WPF boxes (windows of their own over the page, 20 Nov 2026: «uguale al WPF»);
    /// the layer is see-through but takes every touch, so nothing under the box can be pressed.
    /// </summary>
    public static Control Layer(Control box, bool whole = false)
    {
        if (!whole)
        {
            box.HorizontalAlignment = HorizontalAlignment.Center;
            box.VerticalAlignment = VerticalAlignment.Center;
        }
        // At its own size, as the WPF boxes (windows of their own, never scaled): 19 Nov 2026, the file picker came out
        // half as big again on a full HD screen
        box.Classes.Add(PageHost.Unscaled);
        var layer = new Border
        {
            Background = Brushes.Transparent, Focusable = true,
            Child = new PageHost(box),
        };
        KeyboardNavigation.SetTabNavigation(layer, KeyboardNavigationMode.Cycle);
        return layer;
    }

    /// <summary>The frame of every box: the panel colour, a brass line, round corners.</summary>
    public static Border Frame(Control child, double width) => new()
    {
        Width = width, Background = Look.Panel, BorderBrush = Look.Brass, BorderThickness = new Thickness(1.5),
        CornerRadius = new CornerRadius(14), Padding = new Thickness(32, 28, 32, 18), Child = child,
    };

    /// <summary>The title of a box, in the display type.</summary>
    public static TextBlock Title(string text) => new()
    {
        Text = text, FontSize = 24, FontFamily = Look.Display, Foreground = Look.Ink, TextWrapping = TextWrapping.Wrap,
    };

    /// <summary>A button of a box: a whole row, as tall as a big page button.</summary>
    public static Button Row(string text, bool primary, Action clicked)
    {
        // As the WPF box buttons: the plain look (brass for the main answer), 17 type, 60 high
        var button = Look.Classic(text, primary, clicked);
        button.FontSize = 17;
        button.MinHeight = 60;
        button.HorizontalAlignment = HorizontalAlignment.Stretch;
        button.Margin = new Thickness(0, 0, 0, 12);
        return button;
    }

    private static IInputElement? FirstFocusable(Visual root)
    {
        foreach (var child in root.GetVisualDescendantsOf())
            if (child is InputElement { Focusable: true, IsEffectivelyVisible: true, IsEffectivelyEnabled: true } input && child is not Border)
                return input;
        return null;
    }

    private static IEnumerable<Visual> GetVisualDescendantsOf(this Visual root) => global::Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(root);

    /// <summary>The page of a window with the boxes standing over it: what a window's content becomes at its first box.</summary>
    /// <summary>
    /// The window's page with the boxes over it. A native window (the live 3D organ, its keyboards in the console) is
    /// drawn above everything of Avalonia: hidden while a box stands over the page, shown again when the last one goes
    /// (28 Nov 2026, user: the 3D pedalboard covered «L'organo smette di suonare»).
    /// </summary>
    private sealed class Layers : Grid
    {
        private readonly List<NativeControlHost> _hidden = [];

        public Layers() => Children.CollectionChanged += (_, _) =>
        {
            if (Children.Count > 1 && _hidden.Count == 0)
            {
                foreach (var host in global::Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(Children[0]).OfType<NativeControlHost>())
                    if (host.IsVisible) { host.IsVisible = false; _hidden.Add(host); }
            }
            else if (Children.Count <= 1)
            {
                foreach (var host in _hidden) host.IsVisible = true;
                _hidden.Clear();
            }
        };
    }
}
