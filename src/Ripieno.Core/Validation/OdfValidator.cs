using Ripieno.Core.Models.Go;

namespace Ripieno.Core.Validation;

public class OdfValidator
{
    public ValidationResult Validate(GoOrgan organ)
    {
        var result = new ValidationResult();

        if (string.IsNullOrWhiteSpace(organ.ChurchName))
            result.AddError("Organ", "ChurchName", "ChurchName is required");

        if (organ.WindchestGroups.Count == 0 && organ.Ranks.Count > 0)
            result.AddError("Organ", "WindchestGroups", "At least one WindchestGroup is required when Ranks exist");

        // Validate Manuals
        for (int i = 0; i < organ.Manuals.Count; i++)
        {
            var manual = organ.Manuals[i];
            string sec = $"Manual{i:D3}";

            if (manual.NumberOfLogicalKeys < 1 || manual.NumberOfLogicalKeys > 192)
                result.AddError(sec, "NumberOfLogicalKeys", $"Must be 1-192, got {manual.NumberOfLogicalKeys}");

            if (manual.FirstAccessibleKeyMIDINoteNumber < 0 || manual.FirstAccessibleKeyMIDINoteNumber > 127)
                result.AddError(sec, "FirstAccessibleKeyMIDINoteNumber", $"Must be 0-127, got {manual.FirstAccessibleKeyMIDINoteNumber}");

            // Validate stops
            foreach (var stop in manual.Stops)
            {
                foreach (var rr in stop.RankRefs)
                {
                    if (rr.RankNumber < 1 || rr.RankNumber > organ.Ranks.Count)
                        result.AddError(sec, "RankRef", $"Stop '{stop.Name}' references non-existent Rank {rr.RankNumber}");
                }
            }
        }

        // Validate Ranks
        for (int i = 0; i < organ.Ranks.Count; i++)
        {
            var rank = organ.Ranks[i];
            string sec = $"Rank{i + 1:D3}";

            if (rank.WindchestGroupIndex < 1 || rank.WindchestGroupIndex > organ.WindchestGroups.Count)
                result.AddError(sec, "WindchestGroup", $"References non-existent WindchestGroup {rank.WindchestGroupIndex}");

            if (rank.NumberOfLogicalPipes < 1)
                result.AddError(sec, "NumberOfLogicalPipes", $"Must be >= 1, got {rank.NumberOfLogicalPipes}");

            // Validate pipe pitch tuning range
            foreach (var pipe in rank.Pipes)
            {
                if (Math.Abs(pipe.PitchTuning) > 1800)
                    result.AddWarning(sec, $"Pipe{pipe.PipeNumber:D3}PitchTuning",
                        $"PitchTuning {pipe.PitchTuning} exceeds ±1800 cents");
            }
        }

        // Validate WindchestGroup references
        for (int i = 0; i < organ.WindchestGroups.Count; i++)
        {
            var wg = organ.WindchestGroups[i];
            string sec = $"WindchestGroup{i + 1:D3}";

            foreach (var encRef in wg.EnclosureRefs)
            {
                if (encRef < 1 || encRef > organ.Enclosures.Count)
                    result.AddError(sec, "EnclosureRef", $"References non-existent Enclosure {encRef}");
            }

            foreach (var tremRef in wg.TremulantRefs)
            {
                if (tremRef < 1 || tremRef > organ.Tremulants.Count)
                    result.AddError(sec, "TremulantRef", $"References non-existent Tremulant {tremRef}");
            }
        }

        return result;
    }
}
