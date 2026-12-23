using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Ripieno.Player;
using Ripieno.Player.Services;
using Ripieno.Player.Themes;
using Ripieno.Player.Views;

namespace Ripieno.Avalonia.Pages;

/// <summary>
/// «Disposizione registri» from the «Aspetto» preview (19 Dec 2026, user: «sull'anteprima può premere un pulsante
/// disposizione registri e a schermo console intero modificare come li hai disposti … premendo un registro e un altro questi
/// si invertono … salva disposizione nel pc per solo questa postazione»). The console fills the screen in its arranging
/// mode; what a swap does and how the order is kept and applied: <see cref="Ripieno.Player.Controls.ThemedConsole"/>
/// (ThemedConsole.Arranging.cs), the one owner.
/// </summary>
internal static class StopArrangeBox
{
    /// <summary>Said once the console is up, with «Va bene» under it.</summary>
    public static string HowItWorks => L.T("Tocca un registro: si illumina. Poi tocca un altro registro della stessa tastiera: i due si scambiano di posto. "
        + "I registri di tastiere diverse non si mescolano. Quando la console ti piace premi «Salva disposizione»: resta su questo PC, per questo organo, "
        + "con qualunque stile di registri sceglierai. «Disposizione originale» rimette i registri come li dispone l'organo, «Annulla» esce senza salvare.");

    /// <summary>The console of <paramref name="look"/> full screen to arrange; true when a new order was saved (or the original one put back).</summary>
    public static async Task<bool> Show(Window owner, OrganSession session, OrganView view, ConsoleLook look)
    {
        var console = new Ripieno.Player.Controls.ThemedConsole(session, look.Drawn, look.Orientation)
            { ShowKeyboards = look.ShowKeyboards, KeyLook = look.Keys, Pedals = look.Pedals, Arranging = true };
        var note = new TextBlock
        {
            Text = L.T("Tocca il primo registro da spostare."), FontSize = 17, Foreground = Look.Ink, TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 16, 0),
        };
        console.ArrangeNote += text => note.Text = text;

        var state = owner.WindowState;
        owner.WindowState = WindowState.FullScreen;
        try
        {
            var shown = TouchBox.Show<bool>(owner, done =>
            {
                var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
                buttons.Children.Add(Look.Button(L.T("Salva disposizione"), primary: true, clicked: () =>
                {
                    console.SaveOrder(view);
                    session.Settings.Save();
                    done(true);
                }));
                buttons.Children.Add(Look.Button(L.T("Disposizione originale"), clicked: () =>
                {
                    console.ForgetOrder(view);
                    session.Settings.Save();
                    note.Text = L.T("I registri sono tornati come li dispone l'organo (già salvato).");
                }));
                buttons.Children.Add(Look.Button(L.T("Annulla"), clicked: () => done(false)));
                var bar = new DockPanel { Margin = new Thickness(16, 10) };
                DockPanel.SetDock(buttons, Dock.Right);
                bar.Children.Add(buttons);
                bar.Children.Add(note);
                var barFrame = new Border { Background = Look.Panel, BorderBrush = Look.Line, BorderThickness = new Thickness(0, 1, 0, 0), Child = bar };
                var page = new DockPanel { Background = Look.GroundDeep };
                DockPanel.SetDock(barFrame, Dock.Bottom);
                page.Children.Add(barFrame);
                page.Children.Add(console);
                return page;
            }, false, whole: true);
            await TouchChoice.Tell(owner, L.T("Disposizione dei registri"), HowItWorks);
            return await shown;
        }
        finally
        {
            owner.WindowState = state;
        }
    }
}
