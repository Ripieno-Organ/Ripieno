using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Ripieno.Player;
using Ripieno.Player.Engine.Liturgy;
using Ripieno.Player.Views;
using Shared = Ripieno.Player.Views.MomentsEditor;

namespace Ripieno.Avalonia.Pages;

/// <summary>
/// «Momenti…» (the WPF MomentsEditor): on the left the moments of the repertoire, on the right the moments its
/// celebration may have, by part of the Mass; a touch adds one at its liturgical place, ✕ takes one away, «Cambia
/// celebrazione…» turns the list into another celebration's keeping the songs chosen. The list always follows the liturgy.
/// What it offers and says is the shared <see cref="Shared"/> (LiturgyChoices.cs); here only the layout.
/// </summary>
internal static class MomentsBox
{
    /// <summary>Edits <paramref name="repertoire"/> in place; true when something changed. <paramref name="playing"/>: the item whose canto plays now, which cannot be taken away (Liturgia review #2).</summary>
    public static async Task<bool> Edit(Window owner, Repertoire repertoire, Func<RepertoireItem?>? playing = null)
    {
        bool changed = false;
        await TouchBox.Show<bool>(owner, done => Create(owner, repertoire, () => changed = true, () => done(true), playing), false);
        return changed;
    }

    /// <summary>The box (<paramref name="owner"/> null = drawn only, for the shots).</summary>
    public static Control Create(Window? owner, Repertoire repertoire, Action changed, Action close, Func<RepertoireItem?>? playing = null)
    {
        var celebration = Celebrations.Of(repertoire);
        // a list made by hand before is set right: moments of other celebrations or twice, the order of the liturgy
        if (Celebrations.Tidy(celebration, repertoire.Items)) changed();

        // Two columns of moments on the left: 20 moments at touch size without scrolling
        var list = new UniformGrid { Columns = 2, VerticalAlignment = VerticalAlignment.Top };
        var right = new ContentControl();
        var which = new TextBlock { FontSize = 17, FontWeight = FontWeight.SemiBold, Foreground = Look.Ink, VerticalAlignment = VerticalAlignment.Center };

        void Refill()
        {
            var items = repertoire.Items;
            which.Text = Shared.Which(celebration);
            list.Children.Clear();
            for (int i = 0; i < items.Count; i++) list.Children.Add(ListRow(owner, items, i, () => { changed(); Refill(); }, playing));
            if (items.Count == 0) list.Children.Add(Look.Text(Shared.NoneText, 15, Look.Muted));
            right.Content = Catalogue(owner, celebration, items, () => { changed(); Refill(); });
        }

        var change = Look.Button(Shared.ChangeText, clicked: async () =>
        {
            // Another celebration may drop the moment of the canto playing: not while it plays (Liturgia review #2)
            if (playing?.Invoke() != null)
            {
                await TouchChoice.Tell(owner, OrganistStand.HeldTitle, OrganistStand.HeldMessage);
                return;
            }
            if (await CelebrationBox.Ask(owner, Shared.ChangeTitle(repertoire), Shared.ChangeHint) is not { } chosen || playing?.Invoke() != null) return;
            var notice = Shared.ChangeTo(repertoire, ref celebration, chosen, out bool moved);
            if (!moved) return;
            changed();
            Refill();
            if (notice is { } n) await TouchChoice.Tell(owner, n.Title, n.Message);
        });
        change.Margin = new Thickness(16, 0, 0, 0);
        var top = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        DockPanel.SetDock(change, Dock.Right);
        top.Children.Add(change);
        top.Children.Add(which);

        var body = new Grid { ColumnDefinitions = new ColumnDefinitions("5*,20,7*"), RowDefinitions = new RowDefinitions("Auto,*") };
        // above the catalogue only: the list on the left keeps the whole height
        Grid.SetColumn(top, 2);
        body.Children.Add(top);
        var listScroll = new ScrollViewer { Content = list, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        Grid.SetRowSpan(listScroll, 2);
        body.Children.Add(listScroll);
        var rightScroll = new ScrollViewer { Content = right, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        Grid.SetRow(rightScroll, 1);
        Grid.SetColumn(rightScroll, 2);
        body.Children.Add(rightScroll);
        Refill();

        var done = Look.Button(L.T("Fatto"), primary: true, clicked: close);
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 4) };
        DockPanel.SetDock(done, Dock.Right);
        head.Children.Add(done);
        head.Children.Add(TouchBox.Title(Shared.Title(repertoire)));
        var page = new DockPanel();
        var heading = new StackPanel
        {
            Children = { head, new TextBlock { Text = Shared.Hint, FontSize = 14, Foreground = Look.Muted, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 14) } },
        };
        DockPanel.SetDock(heading, Dock.Top);
        page.Children.Add(heading);
        page.Children.Add(body);
        var frame = TouchBox.Frame(page, 1200);
        frame.Height = 700;
        frame.Padding = new Thickness(24, 18, 24, 16);
        return frame;
    }

    private static Control ListRow(Window? owner, List<RepertoireItem> items, int index, Action changed, Func<RepertoireItem?>? playing)
    {
        var item = items[index];
        var remove = Look.Button("✕", clicked: async () =>
        {
            if (ReferenceEquals(item, playing?.Invoke()))
            {
                await TouchChoice.Tell(owner, OrganistStand.HeldTitle, OrganistStand.HeldMomentMessage);
                return;
            }
            if (Shared.RemoveQuestion(item) is { } q && await TouchChoice.Ask(owner, q.Title, q.Message, q.Answers) != 0) return;
            if (ReferenceEquals(item, playing?.Invoke())) return;
            items.Remove(item);
            changed();
        });
        remove.MinWidth = Look.Touch;
        remove.Width = Look.Touch;
        remove.Padding = new Thickness(0);
        ToolTip.SetTip(remove, Shared.RemoveTip);
        DockPanel.SetDock(remove, Dock.Right);
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 4, 0) };
        text.Children.Add(new TextBlock { Text = L.T(item.Moment), FontSize = 15, FontWeight = FontWeight.SemiBold, Foreground = Look.Ink, TextTrimming = TextTrimming.CharacterEllipsis });
        if (!string.IsNullOrEmpty(item.Path))
            text.Children.Add(new TextBlock { Text = item.Title, FontSize = 12, Foreground = Look.Muted, TextTrimming = TextTrimming.CharacterEllipsis });
        var row = new DockPanel { Children = { remove, text } };
        ToolTip.SetTip(row, L.T(item.Moment));
        return new Border
        {
            Child = row, Background = Look.PanelHi, CornerRadius = new CornerRadius(6), Margin = new Thickness(0, 0, 6, 6),
            BorderBrush = Look.Line, BorderThickness = new Thickness(1), MinHeight = Look.Touch,
        };
    }

    /// <summary>The moments this celebration may have; one already in the list has a tick and cannot be added again.</summary>
    private static Control Catalogue(Window? owner, Celebration celebration, List<RepertoireItem> items, Action changed)
    {
        var stack = new StackPanel();
        foreach (var (title, offers) in Shared.Catalogue(celebration, items))
        {
            stack.Children.Add(new TextBlock { Text = title, FontSize = 15, FontWeight = FontWeight.SemiBold, Foreground = Look.Brass, Margin = new Thickness(0, 4, 0, 4) });
            var wrap = new WrapPanel();
            foreach (var offer in offers)
                wrap.Children.Add(AddButton(offer.Text, offer.Tip, offer.Can, () => { MassMoments.Insert(items, offer.Moment); changed(); }));
            stack.Children.Add(wrap);
        }
        // a moment of the parish's own custom, named by the organist: before the end
        stack.Children.Add(AddButton(Shared.OtherText, Shared.OtherTip, true, async () =>
        {
            if (Shared.AddOther(celebration, items, await TouchText.Ask(owner, Shared.OtherTitle, Shared.OtherMessage, ""))) changed();
        }));
        return stack;
    }

    private static Button AddButton(string text, string tip, bool can, Action add)
    {
        var b = Look.Button(text, clicked: add);
        b.FontSize = 15;
        b.MinWidth = 0;
        b.Padding = new Thickness(14, 4);
        b.Margin = new Thickness(0, 0, 6, 6);
        b.IsEnabled = can;
        ToolTip.SetTip(b, tip);
        ToolTip.SetShowOnDisabled(b, true);
        return b;
    }
}
