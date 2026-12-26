namespace Ripieno.Player.Engine.Midi;

/// <summary>
/// Tells the keyboards of a hub apart, two of the same model too (24 Dec 2026). Each connected device gets a slot and a key
/// that is the same tomorrow: its product name and serial number. Many makers leave the serial out, or put the same one in
/// every piece: then the first plugged in is «Nome», the next «Nome (2)», and whoever calls must plug them in the order of
/// the hub's sockets. One unplugged and put back while the others stay takes the place left free, its own.
/// </summary>
public sealed class MidiPlaces
{
    private sealed record Place(string Key, string Product, string Serial, int Number);

    private readonly List<Place> _places = [];
    private readonly Dictionary<int, int> _connected = [];

    /// <summary>The device <paramref name="id"/> is there; its slot, the same for the same key as long as the program runs.</summary>
    public int Plug(int id, string product, string? serial)
    {
        if (_connected.TryGetValue(id, out int already)) return already;
        serial = serial?.Trim() ?? "";
        string name = serial.Length > 0 ? $"{product} #{serial}" : product;
        for (int number = 1; ; number++)
        {
            string key = number == 1 ? name : $"{name} ({number})";
            int slot = SlotOf(key);
            if (slot >= 0 && _connected.ContainsValue(slot)) continue;
            if (slot < 0) { slot = _places.Count; _places.Add(new Place(key, product, serial, number)); }
            return _connected[id] = slot;
        }
    }

    /// <summary>The device is gone; the slot it had, -1 when it was not there.</summary>
    public int Unplug(int id) => _connected.Remove(id, out int slot) ? slot : -1;

    /// <summary>Where a connected device is; -1 when it is not there.</summary>
    public int Slot(int id) => _connected.GetValueOrDefault(id, -1);

    public int Count => _connected.Count;
    public IEnumerable<int> Slots => _connected.Values.Order();

    /// <summary>What a choice is saved with.</summary>
    public string KeyOf(int slot) => _places[slot].Key;

    /// <summary>The slot of a key saved; -1 = never seen since the program started.</summary>
    public int SlotOf(string key) => _places.FindIndex(p => string.Equals(p.Key, key, StringComparison.OrdinalIgnoreCase));

    /// <summary>The name to show: the serial's end only when another of the same model is there to be confused with.</summary>
    public string TextOf(int slot)
    {
        var p = _places[slot];
        if (p.Serial.Length == 0 || _places.Count(o => o.Product == p.Product) == 1) return p.Number == 1 ? p.Product : $"{p.Product} ({p.Number})";
        return $"{p.Product} …{(p.Serial.Length > 4 ? p.Serial[^4..] : p.Serial)}" + (p.Number == 1 ? "" : $" ({p.Number})");
    }

    /// <summary>Two connected cannot be told apart but by the order of their sockets.</summary>
    public bool Twins => _connected.Values.Any(s => _places[s].Number > 1);
}
