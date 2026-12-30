using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Ripieno.Player.Services;

namespace Ripieno.Avalonia.Pages;

/// <summary>
/// «3 organi da importare» (27 Dec 2026): the files chosen together, one row per organ as Ripieno understood them. Rows
/// touched light up: they can be joined into one organ, or one of several files separated. The rules and the words are
/// <see cref="OrganImportFlow"/>'s.
/// </summary>
internal static class ImportListBox
{
    /// <summary>The organs to import, none when the box was left.</summary>
    public static Task<IReadOnlyList<IReadOnlyList<string>>> AskAsync(Window owner, IReadOnlyList<IReadOnlyList<string>> organs) =>
        TouchBox.Show<IReadOnlyList<IReadOnlyList<string>>>(owner, done => Content(organs, done), []);

    public static Control Content(IReadOnlyList<IReadOnlyList<string>> organs, Action<IReadOnlyList<IReadOnlyList<string>>> done)
    {
        var lit = new List<IReadOnlyList<string>>();
        var title = TouchBox.Title("");
        var rows = new StackPanel();
        Button? join = null, split = null, start = null;
        void Change(List<IReadOnlyList<string>> to)
        {
            organs = to;
            lit.Clear();
            Draw();
        }
        void Enable()
        {
            join!.IsEnabled = OrganImportFlow.CanJoin(lit);
            split!.IsEnabled = lit.Any(OrganImportFlow.CanSplit);
        }
        void Draw()
        {
            title.Text = OrganImportFlow.ListTitle(organs.Count);
            rows.Children.Clear();
            foreach (var organ in organs)
            {
                var row = TouchBox.Row("", primary: false, () => { });
                row.Content = new TextBlock { Text = OrganImportFlow.RowText(organ), TextWrapping = TextWrapping.Wrap };
                row.HorizontalContentAlignment = HorizontalAlignment.Left;
                row.Click += (_, _) =>
                {
                    bool on = !lit.Remove(organ);
                    if (on) lit.Add(organ);
                    Look.Lit(row, on);
                    Enable();
                };
                rows.Children.Add(row);
            }
            start!.Content = OrganImportFlow.StartText(organs.Count);
            Enable();
        }
        join = TouchBox.Row(OrganImportFlow.JoinText, primary: false, () => Change(OrganImportFlow.Join(organs, lit)));
        split = TouchBox.Row(OrganImportFlow.SplitText, primary: false, () => Change(OrganImportFlow.Split(organs, lit)));
        start = TouchBox.Row("", primary: true, () => done(organs));
        var pair = new UniformGrid { Columns = 2 };
        join.Margin = new Thickness(0, 0, 6, 12);
        split.Margin = new Thickness(6, 0, 0, 12);
        pair.Children.Add(join);
        pair.Children.Add(split);
        var stack = new StackPanel
        {
            Children =
            {
                title,
                new TextBlock { Text = OrganImportFlow.ListHint, FontSize = 15, Foreground = Look.Muted, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 16) },
                new ScrollViewer { MaxHeight = 300, Content = rows, Margin = new Thickness(0, 0, 0, 12) },
                pair, start, TouchBox.Row(L.T("Annulla"), primary: false, () => done([])),
            },
        };
        Draw();
        return TouchBox.Frame(stack, 680);
    }
}
