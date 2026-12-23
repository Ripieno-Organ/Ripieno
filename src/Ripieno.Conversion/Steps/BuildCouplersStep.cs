using Ripieno.Core.Models.Hw;
using Ripieno.Core.Models.Go;
using Ripieno.Conversion.Mapping;
using Ripieno.Conversion.Pipeline;

namespace Ripieno.Conversion.Steps;

/// <summary>
/// Hauptwerk has no Coupler object: a coupler is a KeyAction (keyboard -> division) that is
/// conditioned by a switch (ConditionSwitchID) and optionally transposed (MIDINoteNumberIncrement).
/// KeyActions without a condition switch are the fixed keyboard/division wiring and are skipped.
///
/// 18 Dec 2026 (audit of every server set): the action works on its own keys (MIDINoteNumOfFirstSourceKey, NumberOfKeys),
/// not the whole keyboard; ActionTypeCode 2/3 = bass/melody coupler; ConditionSwitchLinkIfEngaged=N = on while the switch
/// is off. An action from a keyboard to its own division at the same pitch is the keyboard's own sound wired through a
/// switch (Litomysl's «SW Unison Off», Costa Serina's short octave): it becomes a unison off on the keys no fixed action
/// covers, on while the action is not.
/// </summary>
public class BuildCouplersStep : IConversionStep
{
    public string Name => "Build Couplers";

    public Task ExecuteAsync(ConversionContext context, IProgress<string>? progress, CancellationToken ct)
    {
        if (!context.Options.ConvertCouplers) return Task.CompletedTask;

        var keyActions = context.HwGraph.GetObjectsByType("KeyAction")
            .OrderBy(k => k.Id)
            .ToList();

        // keys of each keyboard that reach a division with no switch in between (the fixed wiring), at their own pitch
        var fixedKeys = new Dictionary<(int Keyboard, int Division), HashSet<int>>();
        foreach (var ka in keyActions.Where(k => HwDisplayResolver.A(k, "ConditionSwitchID", "f") <= 0 && HwDisplayResolver.A(k, "MIDINoteNumberIncrement", "n") == 0))
        {
            var key = (HwDisplayResolver.A(ka, "SourceKeyboardID", "a"), HwDisplayResolver.A(ka, "DestDivisionID", "d"));
            if (!fixedKeys.TryGetValue(key, out var set)) fixedKeys[key] = set = new HashSet<int>();
            int from = HwDisplayResolver.A(ka, "MIDINoteNumOfFirstSourceKey", "l", 0), n = HwDisplayResolver.A(ka, "NumberOfKeys", "m", 128);
            for (int k = from; k < Math.Min(128, from + n); k++) set.Add(k);
        }

        foreach (var ka in keyActions)
        {
            int conditionSwitchId = HwDisplayResolver.A(ka, "ConditionSwitchID", "f");
            if (conditionSwitchId <= 0) continue;

            int srcKeyboardId = HwDisplayResolver.A(ka, "SourceKeyboardID", "a");
            int srcManualIdx = context.IdMapper.GetGoIndex(IdMapper.MakeHwUid("Keyboard", srcKeyboardId));

            // Destination: a division (usual) or another keyboard. Some sets (e.g. Strassburg) leave
            // DestIsKeyboardNotDivision out and only fill DestKeyboardID, so fall back to whichever ID is set.
            int destKeyboardId = HwDisplayResolver.A(ka, "DestKeyboardID", "c");
            int destDivisionId = HwDisplayResolver.A(ka, "DestDivisionID", "d");
            // The key actions of a bass / treble half (split point, microphone halves) are not couplers
            if (context.DivisionKeyRanges.ContainsKey(destDivisionId)) continue;
            bool toKeyboard = HwDisplayResolver.B(ka, "DestIsKeyboardNotDivision", "b")
                ? destKeyboardId > 0 || destDivisionId <= 0
                : destDivisionId <= 0 && destKeyboardId > 0;
            int destManualIdx = toKeyboard
                ? context.IdMapper.GetGoIndex(IdMapper.MakeHwUid("Keyboard", destKeyboardId))
                : context.IdMapper.GetGoIndex(IdMapper.MakeHwUid("Division", destDivisionId));

            string name = HwDisplayResolver.S(ka, "Name", "e") ?? "Coupler";
            if (srcManualIdx < 0 || destManualIdx < 0 || srcManualIdx >= context.GoOrgan.Manuals.Count)
            {
                context.LogWarning($"Coupler '{name}' references unknown keyboard/division, skipped");
                continue;
            }

            var srcManual = context.GoOrgan.Manuals[srcManualIdx];
            int keyshift = HwDisplayResolver.A(ka, "MIDINoteNumberIncrement", "n");
            int goSwitch = context.IdMapper.GetGoIndex(IdMapper.MakeHwUid("Switch", conditionSwitchId));
            // a compacted file writes «Y» and leaves the default «N» out (Great American's «Grt.uni»: on while the unison off is in)
            bool whenEngaged = HwDisplayResolver.ConditionOn(ka, "g");
            int manualFirst = srcManual.FirstAccessibleKeyMIDINoteNumber, manualLast = manualFirst + srcManual.NumberOfAccessibleKeys - 1;
            int first = Math.Max(manualFirst, HwDisplayResolver.A(ka, "MIDINoteNumOfFirstSourceKey", "l", manualFirst));
            int last = Math.Min(manualLast, first + HwDisplayResolver.A(ka, "NumberOfKeys", "m", srcManual.NumberOfAccessibleKeys) - 1);
            if (last < first) continue;

            int type = HwDisplayResolver.A(ka, "ActionTypeCode", "h", 1);
            GoCoupler coupler;
            // (a bass or melody action to the keyboard's own division stays a coupler: Big Burea's «Ped. Bass»)
            if (!toKeyboard && destManualIdx == srcManualIdx && keyshift == 0 && type is 0 or 1 && IsOwnKeyboard(context, srcKeyboardId, srcManualIdx, destDivisionId))
            {
                // the keyboard's own sound through a switch: silenced on the keys the fixed wiring leaves out while it is off
                fixedKeys.TryGetValue((srcKeyboardId, destDivisionId), out var wired);
                var open = Enumerable.Range(first, last - first + 1).Where(k => wired == null || !wired.Contains(k)).ToList();
                if (open.Count == 0) continue;
                // one unison off for each run of keys (Costa Serina: single keys of the short octave)
                foreach (var run in Runs(open))
                {
                    var off = new GoCoupler
                    {
                        Name = name,
                        UnisonOff = true,
                        DestinationManual = srcManualIdx,
                        FirstMIDINoteNumber = run.First,
                        NumberOfKeys = run.Count,
                        UnisonOffKeysOnly = run.First != manualFirst || run.Count != srcManual.NumberOfAccessibleKeys,
                        Displayed = goSwitch <= 0,
                    };
                    if (goSwitch > 0)
                    {
                        // the action sounds while (switch on) == whenEngaged: the unison off works the other way round
                        off.Function = whenEngaged ? "Not" : "And";
                        off.SwitchRefs.Add(goSwitch);
                    }
                    srcManual.Couplers.Add(off);
                }
                continue;
            }

            coupler = new GoCoupler
            {
                Name = name,
                DestinationManual = destManualIdx,
                DestinationKeyshift = Math.Clamp(keyshift, -24, 24),
                FirstMIDINoteNumber = first,
                NumberOfKeys = last - first + 1,
                UnisonOff = false,
                CouplerType = type == 2 ? "Bass" : type == 3 ? "Melody" : "Normal",
                Displayed = goSwitch <= 0, // drawn via its Switch element when available
            };
            // A Hauptwerk action to a keyboard presses its keys, so that keyboard's own actions follow. Kept to keyboards
            // with no stops, which only pass keys on (Costa Serina's «Terza mano»: the treble octave coupler went
            // through it and stopped there once the stops moved to the real manual); couplers to keyboards with stops
            // still end on them as before.
            if (toKeyboard && context.GoOrgan.Manuals[destManualIdx].Stops.Count == 0)
            {
                coupler.CoupleToSubsequentUnisonIntermanualCouplers = coupler.CoupleToSubsequentUpwardIntermanualCouplers =
                    coupler.CoupleToSubsequentDownwardIntermanualCouplers = coupler.CoupleToSubsequentUpwardIntramanualCouplers =
                    coupler.CoupleToSubsequentDownwardIntramanualCouplers = true;
            }
            if (goSwitch > 0)
            {
                coupler.Function = whenEngaged ? "And" : "Not";
                coupler.SwitchRefs.Add(goSwitch);
            }

            srcManual.Couplers.Add(coupler);
        }

        int totalCouplers = context.GoOrgan.Manuals.Sum(m => m.Couplers.Count);
        context.LogInfo($"Created {totalCouplers} Couplers");
        return Task.CompletedTask;
    }

    /// <summary>
    /// Is the keyboard the manual's own, not another one played on it (Costa Serina's «Terza mano», a second keyboard of the
    /// same division: its action through a switch is a coupler, a unison off there silenced the whole manual)? The manual
    /// is named after its keyboard; failing that, the keyboard points at the division and no other keyboard plays the manual.
    /// </summary>
    private static bool IsOwnKeyboard(ConversionContext context, int keyboardId, int manualIdx, int divisionId)
    {
        var keyboards = context.HwGraph.GetObjectsByType("Keyboard")
            .Where(k => context.IdMapper.GetGoIndex(IdMapper.MakeHwUid("Keyboard", k.Id)) == manualIdx).ToList();
        string manualName = context.GoOrgan.Manuals[manualIdx].Name.Trim();
        bool Named(HwObject k) => new[] { HwDisplayResolver.S(k, "Name", "b"), HwDisplayResolver.S(k, "ShortName", "c") }
            .Any(n => n != null && string.Equals(n.Trim(), manualName, StringComparison.OrdinalIgnoreCase));
        var named = keyboards.Where(Named).ToList();
        if (named.Count > 0) return named.Any(k => k.Id == keyboardId);
        var own = keyboards.FirstOrDefault(k => k.Id == keyboardId);
        return own != null && keyboards.Count == 1 && HwDisplayResolver.A(own, "Hint_PrimaryAssociatedDivisionID", "x", divisionId) == divisionId;
    }

    private static IEnumerable<(int First, int Count)> Runs(IReadOnlyList<int> keys)
    {
        for (int i = 0; i < keys.Count;)
        {
            int j = i;
            while (j + 1 < keys.Count && keys[j + 1] == keys[j] + 1) j++;
            yield return (keys[i], j - i + 1);
            i = j + 1;
        }
    }

}
