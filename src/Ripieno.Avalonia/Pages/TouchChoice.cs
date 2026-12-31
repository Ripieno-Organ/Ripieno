using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using Ripieno.Player;

namespace Ripieno.Avalonia.Pages;

/// <summary>
/// A question for a finger, as the WPF program asks it (Views/TouchChoice.cs, 29 Oct 2026): the question and one big
/// button per answer, stacked, the first one in brass. A notice, a yes/no, a choice among several, and a box that waits
/// for a task with its percentage. Shown by <see cref="TouchBox"/>; the contents are built apart so the shots draw them.
/// </summary>
internal static class TouchChoice
{
    private const double Width = 560;

    /// <summary>A notice with one «Va bene». <paramref name="owner"/> may be null when no window is up yet.</summary>
    public static Task Tell(Window? owner, string title, string message) => Ask(owner, title, message, L.T("Va bene"));

    /// <summary>
    /// A notice that can be told never to come back: «Va bene» and, over it, a tick. <paramref name="never"/> runs when it is
    /// left with the tick on. False when the box was left with Esc: nothing is kept, and what follows it does not start.
    /// </summary>
    public static async Task<bool> TellUntilTicked(Window? owner, string title, string message, Action never)
    {
        var tick = NeverAgain();
        bool on = await TouchBox.Show(owner, done => AskContent(title, message, [L.T("Va bene")], _ => done(true), tick: tick), false);
        if (on && tick.IsChecked == true) never();
        return on;
    }

    /// <summary>A question with a tick over its answers: the answer (-1 = Esc) and whether the tick was on when it was given.</summary>
    public static async Task<(int Answer, bool Ticked)> AskWithTick(Window? owner, string title, string message, string tickText, bool ticked, params string[] answers)
    {
        var tick = Tick(tickText, ticked);
        int answer = await TouchBox.Show(owner, done => AskContent(title, message, answers, done, tick: tick), -1);
        return (answer, tick.IsChecked == true);
    }

    /// <summary>The tick of <see cref="TellUntilTicked"/> (the shots draw it too).</summary>
    public static CheckBox NeverAgain() => Tick(L.T("Non dirmelo più"));

    /// <summary>A tick as a box holds it, over its answers.</summary>
    public static CheckBox Tick(string text, bool on = false) => new()
    {
        Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap }, IsChecked = on, FontSize = 15, Foreground = Look.Ink, MinHeight = 40, Margin = new Thickness(0, 0, 0, 14),
    };

    /// <summary>A yes/no question whose buttons say what they do; true only for the first one.</summary>
    public static async Task<bool> Confirm(Window? owner, string title, string message, string yes, string no) =>
        await Ask(owner, title, message, yes, no) == 0;

    /// <summary>Index of the answer touched, -1 when the box was left with Esc.</summary>
    public static Task<int> Ask(Window? owner, string title, string message, params string[] answers) =>
        TouchBox.Show(owner, done => AskContent(title, message, answers, done), -1);

    /// <summary>The same box for a setting: the answer lit is the one in use now (<paramref name="current"/>), not the first.</summary>
    public static Task<int> Choose(Window? owner, string title, string message, int current, params string[] answers) =>
        TouchBox.Show(owner, done => AskContent(title, message, answers, done, current), -1);

    /// <summary>
    /// A box with a percentage that closes by itself when <paramref name="task"/> ends; the button stops only the waiting.
    /// <paramref name="detail"/> = a line under the bar, read again with the percentage (what is being done now).
    /// </summary>
    public static Task Wait(Window owner, string title, Func<double> fraction, Task task, string? leave, Func<string>? detail = null) =>
        Counted(TouchBox.Show<bool>(owner, done =>
        {
            var (content, update) = WaitContent(title, leave, () => done(false), detail);
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
            timer.Tick += (_, _) =>
            {
                update(fraction());
                if (task.IsCompleted) done(true);
            };
            content.DetachedFromVisualTree += (_, _) => timer.Stop();
            timer.Start();
            update(fraction());
            return content;
        }, false));

    /// <summary><paramref name="wait"/> counted in <see cref="Busy"/> until it ends.</summary>
    private static async Task Counted(Task wait)
    {
        Busy++;
        try { await wait; }
        finally { Busy--; }
    }

    /// <summary>How many waits are under way, boxes with a bar and works of <see cref="WhileBusy"/> (screen's thread): the mouse of a film waits for them, as a hand does.</summary>
    internal static int Busy { get; private set; }

    /// <summary>Under this a wait shows nothing: the box would only flash.</summary>
    private static readonly TimeSpan ShortWait = TimeSpan.FromMilliseconds(250);

    /// <summary>
    /// The one way to do work the user would otherwise wait for with a still screen (6 Dec 2026, user: «tutte le volte
    /// che c'è da aspettare un po' per non dare l'impressione che sia bloccato il sistema, fa sempre la barra … dicendo
    /// all'utente che stai caricando»): <paramref name="work"/> runs off the screen's thread and tells its share done
    /// (0..1, NaN = not known); past a quarter of a second the box with <paramref name="title"/> and the bar comes up and
    /// closes by itself. Ends, on the caller's thread, when the work has ended (its exception thrown here).
    /// </summary>
    public static async Task WhileBusy(Window? owner, string title, Action<Action<double>> work, Func<string>? detail = null)
    {
        var share = new[] { double.NaN };
        var task = Task.Run(() => work(f => share[0] = f));
        Busy++;
        try
        {
            if (owner != null && await Task.WhenAny(task, Task.Delay(ShortWait)) != task)
                await Wait(owner, title, () => share[0], task, leave: null, detail);
            await task;
        }
        finally { Busy--; }
    }

    /// <summary>The question box: title, message, <paramref name="tick"/> if there is one, one big button per answer (the first one highlighted).</summary>
    public static Control AskContent(string title, string message, string[] answers, Action<int> chosen, int lit = 0, CheckBox? tick = null)
    {
        var stack = new StackPanel();
        stack.Children.Add(TouchBox.Title(title));
        // A long message scrolls inside the box: the answers stay on the screen
        stack.Children.Add(new ScrollViewer
        {
            MaxHeight = 300, Margin = new Thickness(0, 10, 0, 22),
            Content = new TextBlock { Text = message, FontSize = 15, Foreground = Look.Muted, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 18, 0) /* clear of the scroll bar */ },
        });
        if (tick != null) stack.Children.Add(tick);
        for (int i = 0; i < answers.Length; i++)
        {
            int index = i;
            var row = TouchBox.Row(answers[i], primary: i == lit, () => chosen(index));
            // A long answer (the file names of «Quale organo?») goes on a second line instead of being cut
            if (answers[i].Length > 48) row.Content = new TextBlock { Text = answers[i], TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center };
            stack.Children.Add(row);
        }
        return TouchBox.Frame(stack, Width);
    }

    /// <summary>The waiting box and how to move its bar (0..1): the title carries the percentage.</summary>
    public static (Control Content, Action<double> Update) WaitContent(string title, string? leave, Action left, Func<string>? detail = null)
    {
        var heading = TouchBox.Title(title);
        var bar = new ProgressBar
        {
            Height = 10, MinHeight = 10, Minimum = 0, Maximum = 1, Margin = new Thickness(0, 18, 0, 22),
            Foreground = Look.Brass, Background = Look.PanelHi,   // as the loading bar
        };
        var line = new TextBlock { FontSize = 15, Foreground = Look.Muted, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, -10, 0, 18) };
        var stack = new StackPanel { Children = { heading, bar } };
        if (detail != null) stack.Children.Add(line);
        if (leave != null) stack.Children.Add(TouchBox.Row(leave, primary: false, left));   // null = work that ends soon, nothing to leave
        return (TouchBox.Frame(stack, Width), f =>
        {
            // NaN = a step whose share is not known: the bar runs, no percentage
            bar.IsIndeterminate = double.IsNaN(f);
            if (!bar.IsIndeterminate) bar.Value = Math.Clamp(f, 0, 1);
            if (detail != null) line.Text = detail();
            heading.Text = double.IsNaN(f) ? title + "…" : $"{title}: {f * 100:0}%";
        });
    }
}
