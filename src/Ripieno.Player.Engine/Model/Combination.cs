namespace Ripieno.Player.Engine.Model;

/// <summary>
/// GO's setter types (GOSetterState::SetterType): what Set stores into a combination.
/// Regular stores every drawstop on or off; Scope stores only the drawstops that are on, the
/// others are left alone on recall; Scoped re-stores only the drawstops already in the scope.
/// </summary>
public enum SetterType { Regular, Scope, Scoped }

/// <summary>Bits of <see cref="Drawstop"/>'s layers: what a crescendo in add mode or the Tutti puts on top.</summary>
internal static class DrawstopLayers
{
    public const int None = 0;
    public const int Tutti = 1 << 4;
    public static int Crescendo(int bank) => 1 << bank;
}

/// <summary>One drawstop a combination can hold (GOCombinationDefinition::Element).</summary>
internal sealed record CombinationElement(Drawstop Control, CombinationElementKind Kind, int Manual, int Index, bool StoreUnconditional);

/// <summary>
/// GOCombination: one state per element of its template. Null is GO's BOOL3_DEFAULT: the
/// combination leaves that drawstop as it is.
/// </summary>
internal sealed class Combination(IReadOnlyList<CombinationElement> template, bool isProtected)
{
    public IReadOnlyList<CombinationElement> Template { get; } = template;
    public bool?[] States { get; } = new bool?[template.Count];
    public bool Protected { get; } = isProtected;
    public bool Full { get; set; }
    public bool HasScope { get; set; }

    public bool IsEmpty => Array.TrueForAll(States, s => s == null);

    public void Clear()
    {
        Array.Clear(States);
        Full = false;
        HasScope = false;
    }

    /// <summary>GOCombination::Copy (the flags too: an Insert/Delete must not turn a scope into a regular one).</summary>
    public void CopyFrom(Combination other)
    {
        Array.Copy(other.States, States, States.Length);
        Full = other.Full;
        HasScope = other.HasScope;
    }

    public int Find(CombinationElementKind kind, int manual, int index)
    {
        for (int i = 0; i < Template.Count; i++)
            if (Template[i].Kind == kind && Template[i].Manual == manual && Template[i].Index == index) return i;
        return -1;
    }

    public void SetLoaded(CombinationElementKind kind, int manual, int index, bool on)
    {
        int i = Find(kind, manual, index);
        if (i >= 0) States[i] = on;
    }

    /// <summary>GOCombination::FillWithCurrent. True when some drawstop is stored as on.</summary>
    public bool FillWithCurrent(SetterType type, bool storeInvisible)
    {
        bool used = false;
        Full = storeInvisible;
        HasScope = type != SetterType.Regular;
        for (int i = 0; i < Template.Count; i++)
        {
            var e = Template[i];
            bool on = e.Control.IsEngaged;
            if (type == SetterType.Scoped)
            {
                // Only what is already in the scope is stored again
                if (States[i] != null) States[i] = on;
            }
            else if (!storeInvisible && !e.StoreUnconditional) States[i] = null;
            else if (on) States[i] = true;
            else States[i] = type == SetterType.Regular ? false : null;
            used |= States[i] == true;
        }
        return used;
    }

    /// <summary>
    /// GOCombination::Push without Set. Layer 0 sets the organist's own state; a crescendo in add
    /// mode or the Tutti puts its states on their own layer.
    /// </summary>
    public void Recall(int layer = DrawstopLayers.None)
    {
        for (int i = 0; i < Template.Count; i++)
            if (States[i] is bool on)
            {
                if (layer == DrawstopLayers.None) Template[i].Control.SetUser(on);
                else Template[i].Control.SetLayer(layer, on);
            }
    }

    public StoredCombination Export(int manual, int number)
    {
        var stored = new StoredCombination { Manual = manual, Number = number, Full = Full, HasScope = HasScope };
        for (int i = 0; i < Template.Count; i++)
            if (States[i] is bool on)
            {
                var e = Template[i];
                stored.Elements.Add(new StoredElement { Kind = e.Kind, Manual = e.Manual, Index = e.Index, Name = e.Control.Name, On = on });
            }
        return stored;
    }

    /// <summary>GOCombination::FromYaml. Returns false on a protected combination, which keeps the ODF's.</summary>
    public bool Import(StoredCombination stored)
    {
        if (Protected) return false;
        Clear();
        Full = stored.Full;
        HasScope = stored.HasScope;
        foreach (var s in stored.Elements)
            if (Match(s) is int i) States[i] = s.On;
        CompleteLoaded();
        return true;
    }

    /// <summary>
    /// After a load: a drawstop the save does not mention (added to the organ since) is switched
    /// off, otherwise it would survive every recall of this combination. A scope means "leave it".
    /// </summary>
    public void CompleteLoaded()
    {
        if (HasScope) return;
        for (int i = 0; i < Template.Count; i++)
            if (States[i] == null && (Template[i].StoreUnconditional || Full)) States[i] = false;
    }

    /// <summary>GOCombination::SetStatesFromYaml: number and name agree, else the name wins, else the number.</summary>
    private int? Match(StoredElement s)
    {
        int byNumber = Find(s.Kind, s.Manual, s.Index);
        if (byNumber >= 0 && Template[byNumber].Control.Name == s.Name) return byNumber;
        for (int i = 0; i < Template.Count; i++)
            if (Template[i].Kind == s.Kind && Template[i].Manual == s.Manual && Template[i].Control.Name == s.Name) return i;
        return byNumber >= 0 ? byNumber : null;
    }
}
