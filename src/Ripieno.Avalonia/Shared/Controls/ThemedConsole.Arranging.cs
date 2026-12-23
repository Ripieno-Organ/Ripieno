using Ripieno.Player.Engine.Layout;
using Ripieno.Player.Engine.Model;
using Ripieno.Player.Services;

namespace Ripieno.Player.Controls;

/// <summary>
/// «Disposizione registri» (19 Dec 2026, user: «a volte i registri sono disposti male … l'utente può premere un registro e
/// un altro e questi (solo per tastiera, non mischiati) si invertono … salva disposizione nel pc»): the places of the stops
/// changed by hand, two of the same division at a time, and kept in the organ's look on this PC
/// (<see cref="OrganView.StopOrders"/>). This console is the one owner of applying it: every themed console of the organ
/// (the console page, other screens, the 3D jambs, the previews) shows the stops where the user put them.
/// </summary>
public sealed partial class ThemedConsole
{
    private bool _arranging;
    private Drawstop? _picked;

    /// <summary>A touch on a stop picks it, a touch on another of its division swaps the two; nothing plays.</summary>
    public bool Arranging
    {
        get => _arranging;
        set
        {
            _arranging = value;
            _picked = null;
            Redraw();
        }
    }

    /// <summary>What the last touch did, to say under the console («Scelto …», «Scambiati …», «Solo nella stessa tastiera»).</summary>
    public event Action<string>? ArrangeNote;

    /// <summary>At least one swap made since the arrangement was read.</summary>
    public bool ArrangeChanged { get; private set; }

    /// <summary>The key of one division's order: the orientation lays the stops in other lines, so each has its own.</summary>
    private string OrderKey(string title) => _orientation + "|" + title;

    /// <summary>Puts each division's stops in the order kept for this organ, when one is kept (after the original panel's order).</summary>
    private void ApplySavedOrder()
    {
        if (_organPath == null || !_session.Settings.OrganViews.TryGetValue(_organPath, out var view) || view.StopOrders is not { } orders) return;
        foreach (var (_, stops, title) in _groups)
            if (orders.TryGetValue(OrderKey(title), out var names)) Reorder(stops, names);
    }

    /// <summary>
    /// <paramref name="stops"/> in the order of <paramref name="names"/> (a name twice = its stops in their order); stops the
    /// list does not name (an organ changed since) stay after the others, in the order they had.
    /// </summary>
    internal static void Reorder(List<Drawstop> stops, IReadOnlyList<string> names)
    {
        var left = new List<Drawstop>(stops);
        var ordered = new List<Drawstop>(stops.Count);
        foreach (var name in names)
        {
            int i = left.FindIndex(s => s.Name == name);
            if (i < 0) continue;
            ordered.Add(left[i]);
            left.RemoveAt(i);
        }
        ordered.AddRange(left);
        stops.Clear();
        stops.AddRange(ordered);
    }

    /// <summary>Keeps the stops where they are now in <paramref name="view"/> (for this orientation); the caller saves the settings.</summary>
    public void SaveOrder(OrganView view)
    {
        view.StopOrders ??= new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var (_, stops, title) in _groups) view.StopOrders[OrderKey(title)] = stops.Select(s => s.Name).ToList();
        ArrangeChanged = false;
    }

    /// <summary>Forgets the kept order of this orientation and puts the stops back as the organ's own panel has them.</summary>
    public void ForgetOrder(OrganView view)
    {
        if (view.StopOrders is { } orders)
        {
            foreach (var (_, _, title) in _groups) orders.Remove(OrderKey(title));
            if (orders.Count == 0) view.StopOrders = null;
        }
        FollowOriginalPanel();
        ApplySavedOrder();
        _picked = null;
        ArrangeChanged = false;
        Redraw();
    }

    /// <summary>A touch while arranging: true when it fell on a stop.</summary>
    private bool PressArranging(Point p)
    {
        var stop = _pieces.FirstOrDefault(x => x.Area.Contains(p)).Stop;
        if (stop == null) return false;
        int group = _groups.FindIndex(g => g.Stops.Contains(stop));
        if (_picked == null || _picked == stop)
        {
            _picked = _picked == stop ? null : stop;
            ArrangeNote?.Invoke(_picked == null ? L.T("Nessun registro scelto.") : L.F("Scelto «{0}»: ora tocca il registro della stessa tastiera con cui scambiarlo.", stop.Name));
        }
        else if (_groups.FindIndex(g => g.Stops.Contains(_picked)) != group)
        {
            // only within one division: the stops of a keyboard never go among another's
            _picked = stop;
            ArrangeNote?.Invoke(L.F("«{0}» è di un'altra tastiera: si scambiano solo registri della stessa. Ora è scelto «{0}».", stop.Name));
        }
        else
        {
            var stops = _groups[group].Stops;
            int a = stops.IndexOf(_picked), b = stops.IndexOf(stop);
            (stops[a], stops[b]) = (stops[b], stops[a]);
            ArrangeNote?.Invoke(L.F("Scambiati «{0}» e «{1}».", _picked.Name, stop.Name));
            _picked = null;
            ArrangeChanged = true;
        }
        Redraw();
        return true;
    }

    private static readonly Pen PickedFrame = Paint.Stroke(Color.FromRgb(0xE8, 0xC0, 0x60), 4);

    /// <summary>While arranging, a brass frame round the stop picked (drawn with the still part, only in this mode).</summary>
    private void DrawPicked(DrawingContext dc)
    {
        if (!_arranging || _picked == null) return;
        foreach (var (area, stop, _, _) in _pieces)
            if (stop == _picked) dc.DrawRectangle(null, PickedFrame, area.Inflate(2));
    }
}
