using System.Collections.Concurrent;
using Avalonia.Threading;
using Ripieno.Player.Engine.Midi;

namespace Ripieno.Player.Services;

/// <summary>
/// A real shoe or knob on the general volume and on each division's (31 Dec 2026, asked on the MPS forum), as the shoes of
/// GrandOrgue's «Coupler Manuals and Volume»: over the volume set with the slider, which does not move. Open = that volume,
/// closed = silence, straight in amplitude (GOEnclosure::GetAttenuation). Here which controller moves which, per organ, and
/// where each shoe is now: not saved, an organ opens with all of them open, as in GrandOrgue the first time.
/// </summary>
public sealed partial class OrganSession
{
    /// <summary>The general volume, where a division (its index in the ODF's manuals) is asked for.</summary>
    public const int GeneralVolume = -1;

    private Dictionary<int, EnclosureMidiBinding> _volumeMidi = [];   // replaced whole: read on the MIDI thread
    private readonly ConcurrentDictionary<int, int> _volumeMoves = new();   // the last value of each, not yet carried out
    private int _volumeQueued;
    private Dictionary<int, float> _shoes = [];   // 0 closed .. 1 open, only those not open; UI thread

    /// <summary>A shoe moved, was connected or taken away (on the UI thread): what is written beside the sliders follows.</summary>
    public event Action? VolumeShoesMoved;

    /// <summary>Where the shoe of a volume is, 0 closed .. 1 open; 1 with none.</summary>
    public float VolumeShoe(int volume) => _shoes.GetValueOrDefault(volume, 1f);

    /// <summary>What moves a volume: <see cref="GeneralVolume"/> or a division.</summary>
    public EnclosureMidiBinding VolumeMidiFor(int volume) => _volumeMidi.GetValueOrDefault(volume) ?? EnclosureMidiBinding.None;

    public void SetVolumeMidi(int volume, EnclosureMidiBinding binding)
    {
        if (Loaded == null) return;
        TakeVolumeMidi(volume, binding);
        Settings.VolumeMidi[Loaded.OrganPath] = _volumeMidi;
        Settings.Save();
    }

    internal void TakeVolumeMidi(int volume, EnclosureMidiBinding binding)
    {
        var copy = new Dictionary<int, EnclosureMidiBinding>(_volumeMidi);
        if (binding.IsSet) copy[volume] = binding; else copy.Remove(volume);
        _volumeMidi = copy;
        VolumeShoesMoved?.Invoke();
        MoveShoe(volume, 1f);   // the new one has not said where it is, and none at all leaves the volume as set
    }

    private void LoadVolumeMidi(string organPath)
    {
        _volumeMidi = Settings.VolumeMidi.TryGetValue(organPath, out var saved) ? new(saved) : [];
        ForgetShoes();
        ApplyVolume();
    }

    /// <summary>All open: another organ takes the place of this one.</summary>
    private void ForgetShoes()
    {
        _volumeMoves.Clear();
        _shoes = [];
        VolumeShoesMoved?.Invoke();
    }

    /// <summary>On the MIDI thread. Carried out on the UI thread, where the sliders write too: of many values waiting only the last counts.</summary>
    internal void MoveVolumes(MidiMessage m)
    {
        bool any = false;
        foreach (var (volume, binding) in _volumeMidi)
            if (binding.Matches(m.Device, m.Channel, m.Data1)) { _volumeMoves[volume] = m.Data2; any = true; }
        if (any && Interlocked.Exchange(ref _volumeQueued, 1) == 0) Dispatcher.UIThread.Post(CarryOutVolumes);
    }

    internal void CarryOutVolumes()
    {
        Volatile.Write(ref _volumeQueued, 0);
        foreach (int volume in _volumeMoves.Keys)
        {
            if (!_volumeMoves.TryRemove(volume, out int value)) continue;
            if (_volumeMidi.ContainsKey(volume)) MoveShoe(volume, Math.Clamp(value, 0, 127) / 127f);
        }
    }

    private void MoveShoe(int volume, float open)
    {
        if (VolumeShoe(volume) == open) return;
        if (open >= 1f) _shoes.Remove(volume); else _shoes[volume] = open;
        if (volume == GeneralVolume) ApplyVolume(); else PushVoicing();
        VolumeShoesMoved?.Invoke();
    }

    /// <summary>The names of the shoes and volumes that move with the same controller, but for the one named.</summary>
    internal IReadOnlyList<string> MovedBy(EnclosureMidiBinding binding, Func<int, string> volumeName, string except)
    {
        bool Same(EnclosureMidiBinding b) => b.IsSet && b.Controller == binding.Controller
            && (b.Channel == 0 || binding.Channel == 0 || b.Channel == binding.Channel)
            && (b.Device == null || binding.Device == null || string.Equals(b.Device, binding.Device, StringComparison.OrdinalIgnoreCase));
        var names = new List<string>();
        for (int e = 0; Organ is { } organ && e < _enclosureMidi.Length && e < organ.EnclosureCount; e++)
            if (Same(_enclosureMidi[e])) names.Add(organ.EnclosureName(e));
        names.AddRange(_volumeMidi.Where(v => Same(v.Value)).Select(v => volumeName(v.Key)));
        return names.Where(n => n != except).ToList();
    }
}
