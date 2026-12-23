using System.Text.Json.Serialization;

namespace Ripieno.Player.Engine.Model;

/// <summary>Which list of the organ a combination element points into.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<CombinationElementKind>))]
public enum CombinationElementKind { Stop, Coupler, Tremulant, Switch }

/// <summary>
/// The combinations the organist stored, as the player saves them between runs (our .cmb).
/// Only stored combinations are listed: the others keep following the ODF.
/// </summary>
public sealed class CombinationSnapshot
{
    public List<StoredCombination> Combinations { get; set; } = new();

    // The setter's memories (GOSetter), saved only when they hold something. Files written before
    // they existed simply lack these lists and load as before.

    /// <summary>Sequencer frames: Number is the position 0..999.</summary>
    public List<StoredCombination> Sequencer { get; set; } = new();

    /// <summary>Banked setter generals: Number is bank * 50 + general (1..1000).</summary>
    public List<StoredCombination> SetterGenerals { get; set; } = new();

    /// <summary>The setter's divisionals («SetterNNNDivisionalNNN» buttons): Manual is the manual index, Number 1..10.</summary>
    public List<StoredCombination> SetterDivisionals { get; set; } = new();

    /// <summary>Crescendo steps: Number is bank * 32 + step (1..128).</summary>
    public List<StoredCombination> Crescendo { get; set; } = new();

    /// <summary>Per crescendo bank A..D: true replaces the registration, false adds to it.</summary>
    public List<bool> CrescendoOverride { get; set; } = new();

    /// <summary>Memory lock: Set does not store.</summary>
    public bool Locked { get; set; }
}

public sealed class StoredCombination
{
    /// <summary>-1 for a general, else the 0-based manual of a divisional (<see cref="OrganController.Manuals"/>).</summary>
    public int Manual { get; set; } = -1;

    /// <summary>1-based general or divisional number.</summary>
    public int Number { get; set; }

    /// <summary>Stored with Full (GO "IsFull"): drawstops kept out of combinations were stored too.</summary>
    public bool Full { get; set; }

    /// <summary>Stored with Scope/Scoped (GO "HasScope"): drawstops not listed are left alone on recall.</summary>
    public bool HasScope { get; set; }

    public List<StoredElement> Elements { get; set; } = new();
}

/// <summary>
/// One drawstop and its stored state. The name lets the import find it again when the organ was
/// reordered, as GOCombination::SetStatesFromYaml does.
/// </summary>
public sealed class StoredElement
{
    public CombinationElementKind Kind { get; set; }

    /// <summary>0-based manual, or -1 for the organ-wide tremulants and switches of a general.</summary>
    public int Manual { get; set; }

    /// <summary>1-based, in the manual (or organ) list the kind names.</summary>
    public int Index { get; set; }

    public string Name { get; set; } = "";
    public bool On { get; set; }
}
