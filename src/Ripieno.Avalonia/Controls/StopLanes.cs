using Avalonia;
using Avalonia.Controls;

namespace Ripieno.Avalonia.Controls;

/// <summary>
/// The plain list's layout (<see cref="Pages.OrganPage.Stops"/>): one column per keyboard, its title on top, its buttons in
/// one or more lanes side by side. The number of rows is chosen from the room there is: the most rows that fit the height
/// (fewest lanes, widest buttons), so that every stop is on screen with no scrolling (13 Dec 2026, user: the plain list
/// pushed the stops out of the screen). Titles share one height, so the rows line up across the columns.
/// </summary>
internal sealed class StopLanes : Panel
{
    private const double ColumnGap = 12;
    private readonly List<(Control Title, List<Control> Items)> _groups = [];
    private int _rows = 1;

    public StopLanes() => ClipToBounds = true;

    public void Add(Control title, List<Control> items)
    {
        _groups.Add((title, items));
        Children.Add(title);
        foreach (var item in items) Children.Add(item);
    }

    private int LanesOf(int group, int rows) => Math.Max(1, (_groups[group].Items.Count + rows - 1) / rows);

    private double LaneWidth(double width, int rows)
    {
        int lanes = 0;
        for (int g = 0; g < _groups.Count; g++) lanes += LanesOf(g, rows);
        return Math.Max(1, (width - ColumnGap * _groups.Count) / Math.Max(1, lanes));
    }

    /// <summary>Measures every child for <paramref name="rows"/> and gives the title band and the row heights.</summary>
    private (double Title, double Row) MeasureFor(double width, int rows)
    {
        double lane = LaneWidth(width, rows), title = 0, row = 0;
        for (int g = 0; g < _groups.Count; g++)
        {
            var (head, items) = _groups[g];
            head.Measure(new Size(lane * LanesOf(g, rows), double.PositiveInfinity));
            title = Math.Max(title, head.DesiredSize.Height);
            foreach (var item in items)
            {
                item.Measure(new Size(lane, double.PositiveInfinity));
                row = Math.Max(row, item.DesiredSize.Height);
            }
        }
        return (title, row);
    }

    private int RowsUsed(int rows)
    {
        int used = 0;
        for (int g = 0; g < _groups.Count; g++)
            used = Math.Max(used, (_groups[g].Items.Count + LanesOf(g, rows) - 1) / LanesOf(g, rows));
        return used;
    }

    protected override Size MeasureOverride(Size available)
    {
        double width = double.IsInfinity(available.Width) ? 1280 : available.Width;
        int most = Math.Max(1, _groups.Count == 0 ? 1 : _groups.Max(g => g.Items.Count));
        // From one lane per keyboard down: the first count of rows whose buttons fit the height wins
        for (int rows = most; rows >= 1; rows--)
        {
            if (rows < most && rows > 1 && SameLanes(rows, rows + 1)) continue;
            var (title, row) = MeasureFor(width, rows);
            double need = title + RowsUsed(rows) * row;
            if (need <= available.Height || rows == 1)
            {
                _rows = rows;
                return new Size(width, Math.Min(need, available.Height));
            }
        }
        return new Size(width, 0);
    }

    /// <summary>True when two row counts give every keyboard the same lanes (nothing to measure again).</summary>
    private bool SameLanes(int a, int b)
    {
        for (int g = 0; g < _groups.Count; g++) if (LanesOf(g, a) != LanesOf(g, b)) return false;
        return true;
    }

    protected override Size ArrangeOverride(Size final)
    {
        var (title, row) = MeasureFor(final.Width, _rows);
        double lane = LaneWidth(final.Width, _rows), x = ColumnGap / 2;
        for (int g = 0; g < _groups.Count; g++)
        {
            var (head, items) = _groups[g];
            int lanes = LanesOf(g, _rows);
            head.Arrange(new Rect(x, 0, lane * lanes, title));
            for (int i = 0; i < items.Count; i++)
                items[i].Arrange(new Rect(x + i % lanes * lane, title + i / lanes * row, lane, row));
            x += lane * lanes + ColumnGap;
        }
        return final;
    }
}
