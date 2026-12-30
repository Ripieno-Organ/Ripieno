using Ripieno.Core.Models.Go;

namespace Ripieno.Player.Engine.Model;

/// <summary>
/// The generals and divisionals of the organ (GOSetter + GOGeneralCombination/GODivisionalCombination):
/// they start from the ODF and are replaced by what the organist stores or what a saved snapshot brings.
/// </summary>
internal sealed class CombinationMemory
{
    // GOSetter: FRAME_GENERALS, GENERALS * GENERAL_BANKS, N_CRESCENDOS * CRESCENDO_STEPS
    public const int FrameCount = 1000;
    public const int SetterGeneralBanks = 20;
    public const int SetterGeneralsPerBank = 50;
    public const int CrescendoBanks = 4;
    public const int CrescendoSteps = 32;
    /// <summary>GOSetter divisionals (the «SetterNNNDivisionalNNN» panel buttons): this many per manual, holding that manual's stops only.</summary>
    public const int SetterDivisionalsPerManual = 10;

    private readonly Combination[] _generals;
    private readonly Combination[][] _divisionals;
    private readonly Combination[][] _setterDivisionals;
    // Stored in this run or imported: what the export saves. The rest keeps following the ODF.
    private readonly HashSet<Combination> _stored = new();

    public CombinationMemory(GoOrgan odf, OrganController organ)
    {
        var general = GeneralTemplate(odf, organ);
        // The setter's memories hold the whole organ whatever generals the ODF has (GOGeneralCombination with isSetter)
        Frames = NewSetterMemories(general, FrameCount);
        SetterGenerals = NewSetterMemories(general, SetterGeneralBanks * SetterGeneralsPerBank);
        CrescendoMemories = NewSetterMemories(general, CrescendoBanks * CrescendoSteps);
        // GOSetter::Load: OverrideMode defaults to true
        Array.Fill(CrescendoOverride, true);
        _generals = odf.Generals.Select(g =>
        {
            var c = new Combination(general, g.Protected);
            foreach (var r in g.StopRefs) c.SetLoaded(CombinationElementKind.Stop, organ.ManualIndexByOdfNumber(r.ManualIndex), r.Index, r.IsOn);
            foreach (var r in g.CouplerRefs) c.SetLoaded(CombinationElementKind.Coupler, organ.ManualIndexByOdfNumber(r.ManualIndex), r.Index, r.IsOn);
            foreach (var r in g.TremulantRefs) c.SetLoaded(CombinationElementKind.Tremulant, -1, r.Index, r.IsOn);
            foreach (var r in g.SwitchRefs) c.SetLoaded(CombinationElementKind.Switch, -1, r.Index, r.IsOn);
            return c;
        }).ToArray();

        _divisionals = new Combination[organ.Manuals.Count][];
        _setterDivisionals = new Combination[organ.Manuals.Count][];
        for (int mi = 0; mi < organ.Manuals.Count; mi++)
        {
            var template = DivisionalTemplate(odf, organ, mi);
            _setterDivisionals[mi] = NewSetterMemories(template, SetterDivisionalsPerManual);
            int manual = mi;
            _divisionals[mi] = odf.Manuals[mi].Divisionals.Select(d =>
            {
                var c = new Combination(template, d.Protected);
                foreach (var r in d.StopRefs) c.SetLoaded(CombinationElementKind.Stop, manual, r.Index, r.IsOn);
                foreach (var r in d.CouplerRefs) c.SetLoaded(CombinationElementKind.Coupler, manual, r.Index, r.IsOn);
                foreach (var r in d.TremulantRefs) c.SetLoaded(CombinationElementKind.Tremulant, manual, r.Index, r.IsOn);
                foreach (var r in d.SwitchRefs) c.SetLoaded(CombinationElementKind.Switch, manual, r.Index, r.IsOn);
                return c;
            }).ToArray();
        }
    }

    /// <summary>The sequencer's 1000 frames (GOSetter m_framegeneral), position 0..999.</summary>
    public Combination[] Frames { get; }

    /// <summary>The banked setter generals (m_general): bank * 50 + general - 1.</summary>
    public Combination[] SetterGenerals { get; }

    /// <summary>The crescendo steps (m_crescendo): bank * 32 + step - 1.</summary>
    public Combination[] CrescendoMemories { get; }

    /// <summary>Per crescendo bank: true replaces the registration, false adds to it (m_CrescendoOverrideMode).</summary>
    public bool[] CrescendoOverride { get; } = new bool[CrescendoBanks];

    /// <summary>The ODF's generals, in file order.</summary>
    public IReadOnlyList<Combination> Generals => _generals;

    /// <summary>The ODF's divisionals per manual (0-based like OrganController.Manuals).</summary>
    public IReadOnlyList<Combination[]> Divisionals => _divisionals;

    public Combination? General(int number) => _generals.ElementAtOrDefault(number - 1);

    /// <summary>The setter's own divisional of a manual (1-based number), the buttons «SetterNNNDivisionalNNN» of a panel.</summary>
    public Combination? SetterDivisional(int manualIndex, int number) =>
        (uint)manualIndex < (uint)_setterDivisionals.Length ? _setterDivisionals[manualIndex].ElementAtOrDefault(number - 1) : null;

    public Combination? Divisional(int manualIndex, int number) =>
        (uint)manualIndex < (uint)_divisionals.Length ? _divisionals[manualIndex].ElementAtOrDefault(number - 1) : null;

    /// <summary>GOCombination::Push with Set active. False when the combination is protected.</summary>
    public bool Store(Combination c, SetterType type, bool storeInvisible)
    {
        if (c.Protected) return false;
        c.FillWithCurrent(type, storeInvisible);
        _stored.Add(c);
        return true;
    }

    /// <summary>An ODF combination now holds what a file brought: the export saves it from now on.</summary>
    public void MarkStored(Combination c) => _stored.Add(c);

    public CombinationSnapshot Export()
    {
        var snapshot = new CombinationSnapshot();
        for (int g = 0; g < _generals.Length; g++)
            if (_stored.Contains(_generals[g])) snapshot.Combinations.Add(_generals[g].Export(-1, g + 1));
        for (int m = 0; m < _divisionals.Length; m++)
            for (int d = 0; d < _divisionals[m].Length; d++)
                if (_stored.Contains(_divisionals[m][d])) snapshot.Combinations.Add(_divisionals[m][d].Export(m, d + 1));
        ExportSetter(Frames, snapshot.Sequencer, 0);
        ExportSetter(SetterGenerals, snapshot.SetterGenerals, 1);
        ExportSetter(CrescendoMemories, snapshot.Crescendo, 1);
        for (int m = 0; m < _setterDivisionals.Length; m++)
            for (int d = 0; d < _setterDivisionals[m].Length; d++)
                if (!_setterDivisionals[m][d].IsEmpty) snapshot.SetterDivisionals.Add(_setterDivisionals[m][d].Export(m, d + 1));
        snapshot.CrescendoOverride = CrescendoOverride.ToList();
        return snapshot;
    }

    /// <summary>Entries for generals or divisionals the organ no longer has are dropped.</summary>
    public void Import(CombinationSnapshot snapshot)
    {
        foreach (var s in snapshot.Combinations)
        {
            var c = s.Manual < 0 ? General(s.Number) : Divisional(s.Manual, s.Number);
            if (c != null && c.Import(s)) _stored.Add(c);
        }
        ImportSetter(Frames, snapshot.Sequencer, 0);
        ImportSetter(SetterGenerals, snapshot.SetterGenerals, 1);
        ImportSetter(CrescendoMemories, snapshot.Crescendo, 1);
        foreach (var manual in _setterDivisionals) foreach (var c in manual) c.Clear();
        foreach (var s in snapshot.SetterDivisionals) SetterDivisional(s.Manual, s.Number)?.Import(s);
        for (int b = 0; b < CrescendoBanks && b < snapshot.CrescendoOverride.Count; b++)
            CrescendoOverride[b] = snapshot.CrescendoOverride[b];
    }

    private static Combination[] NewSetterMemories(IReadOnlyList<CombinationElement> template, int count)
    {
        var list = new Combination[count];
        for (int i = 0; i < count; i++) list[i] = new Combination(template, isProtected: false);
        return list;
    }

    // Only the memories that hold something are saved; Number is the position (frames from 0) or 1-based
    private static void ExportSetter(Combination[] memories, List<StoredCombination> into, int firstNumber)
    {
        for (int i = 0; i < memories.Length; i++)
            if (!memories[i].IsEmpty) into.Add(memories[i].Export(-1, i + firstNumber));
    }

    // A load replaces the setter memories as a whole: what the snapshot does not list is empty (GOCombination::Clear)
    private static void ImportSetter(Combination[] memories, List<StoredCombination> from, int firstNumber)
    {
        foreach (var c in memories) c.Clear();
        foreach (var s in from)
        {
            int i = s.Number - firstNumber;
            if ((uint)i < (uint)memories.Length) memories[i].Import(s);
        }
    }

    // ------------------------------------------------------------------ templates

    /// <summary>GOCombinationDefinition::InitGeneral (no divisional couplers: the player has none).</summary>
    private static List<CombinationElement> GeneralTemplate(GoOrgan odf, OrganController organ)
    {
        var list = new List<CombinationElement>();
        for (int mi = 0; mi < organ.Manuals.Count; mi++)
            for (int i = 0; i < organ.Manuals[mi].Stops.Count; i++)
                list.Add(InGeneral(odf, organ.Manuals[mi].Stops[i], CombinationElementKind.Stop, mi, i + 1));
        for (int mi = 0; mi < organ.Manuals.Count; mi++)
            for (int i = 0; i < organ.Manuals[mi].Couplers.Count; i++)
                list.Add(InGeneral(odf, organ.Manuals[mi].Couplers[i], CombinationElementKind.Coupler, mi, i + 1));
        foreach (var (coupler, manual, index) in organ.AddedCouplerElements)
            list.Add(InGeneral(odf, coupler, CombinationElementKind.Coupler, manual, index));
        for (int i = 0; i < organ.Tremulants.Count; i++)
            list.Add(InGeneral(odf, organ.Tremulants[i], CombinationElementKind.Tremulant, -1, i + 1));
        for (int i = 0; i < organ.Switches.Count; i++)
            list.Add(InGeneral(odf, organ.Switches[i], CombinationElementKind.Switch, -1, i + 1));
        return list;
    }

    /// <summary>GOCombinationDefinition::InitDivisional: tremulants and switches are numbered within the manual.</summary>
    private static List<CombinationElement> DivisionalTemplate(GoOrgan odf, OrganController organ, int mi)
    {
        var manual = organ.Manuals[mi];
        var list = new List<CombinationElement>();
        for (int i = 0; i < manual.Stops.Count; i++)
            list.Add(InDivisional(odf, manual.Stops[i], CombinationElementKind.Stop, mi, i + 1));
        for (int i = 0; i < manual.Couplers.Count; i++)
            list.Add(InDivisional(odf, manual.Couplers[i], CombinationElementKind.Coupler, mi, i + 1));
        foreach (var (coupler, on, index) in organ.AddedCouplerElements)
            if (on == mi) list.Add(InDivisional(odf, coupler, CombinationElementKind.Coupler, mi, index));
        for (int i = 0; i < manual.Tremulants.Count; i++)
            list.Add(InDivisional(odf, manual.Tremulants[i], CombinationElementKind.Tremulant, mi, i + 1));
        for (int i = 0; i < manual.Switches.Count; i++)
            list.Add(InDivisional(odf, manual.Switches[i], CombinationElementKind.Switch, mi, i + 1));
        return list;
    }

    // GODrawstop::SetupIsToStoreInCmb: logic drawstops only when CombinationsStoreNonDisplayedDrawstops.
    // GO lets an explicit StoreInGeneral/StoreInDivisional override the organ flags; our model
    // cannot tell an explicit Y from the default, so the two are ANDed (same result when absent;
    // an explicit Y only matters on read-only drawstops, which a recall cannot move anyway).
    private static bool Pullable(GoOrgan odf, Drawstop d) => odf.CombinationsStoreNonDisplayedDrawstops || !d.IsReadOnly;

    private static CombinationElement InGeneral(GoOrgan odf, Drawstop d, CombinationElementKind kind, int manual, int index) =>
        new(d, kind, manual, index, d.StoreInGeneral && Pullable(odf, d));

    // GOCoupler/GOTremulant::SetupIsToStoreInCmb add the DivisionalsStore* flags
    private static CombinationElement InDivisional(GoOrgan odf, Drawstop d, CombinationElementKind kind, int manual, int index)
    {
        bool store = d.StoreInDivisional && Pullable(odf, d) && d switch
        {
            CouplerControl c => c.IsIntermanual ? odf.DivisionalsStoreIntermanualCouplers : odf.DivisionalsStoreIntramanualCouplers,
            TremulantControl => odf.DivisionalsStoreTremulants,
            _ => true,
        };
        return new(d, kind, manual, index, store);
    }
}
