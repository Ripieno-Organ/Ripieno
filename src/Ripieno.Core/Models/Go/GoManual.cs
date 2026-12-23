using System.Collections.ObjectModel;

namespace Ripieno.Core.Models.Go;

public class GoManual
{
    public string Name { get; set; } = "Manual";
    public int NumberOfLogicalKeys { get; set; } = 61;
    public int FirstAccessibleKeyLogicalKeyNumber { get; set; } = 1;
    public int FirstAccessibleKeyMIDINoteNumber { get; set; } = 36;
    public int NumberOfAccessibleKeys { get; set; } = 61;
    public int MIDIInputNumber { get; set; } = 1;
    public bool Displayed { get; set; } = true;

    // Children
    public ObservableCollection<GoStop> Stops { get; } = new();
    public ObservableCollection<GoCoupler> Couplers { get; } = new();
    public ObservableCollection<GoDivisional> Divisionals { get; } = new();

    // References to tremulants and switches (by index in organ collections)
    public List<int> TremulantRefs { get; } = new();
    public List<int> SwitchRefs { get; } = new();

    // Display properties
    public int DisplayKeys { get; set; }
    public int PositionX { get; set; }
    public int PositionY { get; set; }
    public List<GoKeyDisplay> KeyDisplays { get; } = new();

    // MIDI key mapping overrides (key# -> MIDI note)
    public Dictionary<int, int> MidiKeyMap { get; } = new();
}

public class GoKeyDisplay
{
    public int KeyNumber { get; set; }
    public string? ImageOn { get; set; }
    public string? ImageOff { get; set; }
    public int Width { get; set; }
    public int Offset { get; set; }
    public int MouseRectLeft { get; set; }
    public int MouseRectTop { get; set; }
    public int MouseRectWidth { get; set; }
    public int MouseRectHeight { get; set; }
}
