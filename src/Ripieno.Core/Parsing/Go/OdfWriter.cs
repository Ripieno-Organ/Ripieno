using System.Globalization;
using System.Text;
using Ripieno.Core.Models.Go;

namespace Ripieno.Core.Parsing.Go;

public class OdfWriter
{
    public void Write(GoOrgan organ, string filePath)
    {
        using var writer = new StreamWriter(Ripieno.Core.Io.OrganFiles.Create(filePath), Encoding.GetEncoding("iso-8859-1"));

        WriteHeader(writer, organ);
        WriteOrganSection(writer, organ);

        for (int i = 0; i < organ.Panels.Count; i++)
            WritePanelSection(writer, organ.Panels[i], i);

        int globalStopNum = 0;
        int globalCouplerNum = 0;
        int globalDivisionalNum = 0;
        for (int i = 0; i < organ.Manuals.Count; i++)
            WriteManualSection(writer, organ.Manuals[i], organ.HasPedals ? i : i + 1,
                ref globalStopNum, ref globalCouplerNum, ref globalDivisionalNum);

        for (int i = 0; i < organ.WindchestGroups.Count; i++)
            WriteWindchestSection(writer, organ.WindchestGroups[i], i + 1);

        for (int i = 0; i < organ.Enclosures.Count; i++)
            WriteEnclosureSection(writer, organ.Enclosures[i], i + 1);

        for (int i = 0; i < organ.Tremulants.Count; i++)
            WriteTremulantSection(writer, organ.Tremulants[i], i + 1);

        for (int i = 0; i < organ.Switches.Count; i++)
            WriteSwitchSection(writer, organ.Switches[i], i + 1);

        for (int i = 0; i < organ.Ranks.Count; i++)
            WriteRankSection(writer, organ.Ranks[i], i + 1);

        for (int i = 0; i < organ.Generals.Count; i++)
            WriteGeneralSection(writer, organ.Generals[i], i + 1, organ.GeneralsStoreDivisionalCouplers);

        for (int i = 0; i < organ.DivisionalCouplers.Count; i++)
            WriteDivisionalCouplerSection(writer, organ.DivisionalCouplers[i], i + 1);

        for (int i = 0; i < organ.ReversiblePistons.Count; i++)
            WriteReversiblePistonSection(writer, organ.ReversiblePistons[i], i + 1);
    }

    private void WriteHeader(StreamWriter w, GoOrgan organ)
    {
        foreach (var comment in organ.HeaderComments)
            w.WriteLine(comment.StartsWith(";") ? comment : $"; {comment}");
        if (organ.HeaderComments.Count > 0)
            w.WriteLine();
    }

    private void WriteOrganSection(StreamWriter w, GoOrgan organ)
    {
        w.WriteLine("[Organ]");
        W(w, "ChurchName", organ.ChurchName);
        W(w, "ChurchAddress", organ.ChurchAddress);
        W(w, "OrganBuilder", organ.OrganBuilder);
        W(w, "OrganBuildDate", organ.OrganBuildDate);
        W(w, "OrganComments", organ.OrganComments);
        W(w, "RecordingDetails", organ.RecordingDetails);
        if (!string.IsNullOrEmpty(organ.InfoFilename))
            W(w, "InfoFilename", organ.InfoFilename);
        W(w, "HasPedals", organ.HasPedals);
        W(w, "NumberOfManuals", organ.Manuals.Count > 0 ? organ.Manuals.Count - (organ.HasPedals ? 1 : 0) : 0);
        W(w, "NumberOfEnclosures", organ.Enclosures.Count);
        W(w, "NumberOfTremulants", organ.Tremulants.Count);
        W(w, "NumberOfWindchestGroups", organ.WindchestGroups.Count);
        W(w, "NumberOfSwitches", organ.Switches.Count);
        W(w, "NumberOfRanks", organ.Ranks.Count);
        W(w, "NumberOfReversiblePistons", organ.ReversiblePistons.Count);
        W(w, "NumberOfGenerals", organ.Generals.Count);
        W(w, "NumberOfDivisionalCouplers", organ.DivisionalCouplers.Count);
        W(w, "NumberOfPanels", Math.Max(0, organ.Panels.Count - 1)); // Panel000 doesn't count
        W(w, "DivisionalsStoreIntermanualCouplers", organ.DivisionalsStoreIntermanualCouplers);
        W(w, "DivisionalsStoreIntramanualCouplers", organ.DivisionalsStoreIntramanualCouplers);
        W(w, "DivisionalsStoreTremulants", organ.DivisionalsStoreTremulants);
        W(w, "GeneralsStoreDivisionalCouplers", organ.GeneralsStoreDivisionalCouplers);
        W(w, "CombinationsStoreNonDisplayedDrawstops", organ.CombinationsStoreNonDisplayedDrawstops);
        if (organ.AmplitudeLevel != 100f) WF(w, "AmplitudeLevel", organ.AmplitudeLevel);
        WF(w, "Gain", organ.Gain);
        if (organ.PitchTuning != 0) WF(w, "PitchTuning", organ.PitchTuning);
        if (organ.PitchCorrection != 0) WF(w, "PitchCorrection", organ.PitchCorrection);
        if (organ.TrackerDelay != 0) W(w, "TrackerDelay", organ.TrackerDelay);
        // Ripieno's own, as comments GrandOrgue ignores
        if (organ.Wind is { } wind)
            foreach (string line in wind.Lines()) w.WriteLine(line);
        w.WriteLine();
    }

    /// <param name="index">GrandOrgue section number: Manual000 is the pedal; without one the manuals start at 001.</param>
    private void WriteManualSection(StreamWriter w, GoManual manual, int index,
        ref int globalStopNum, ref int globalCouplerNum, ref int globalDivisionalNum)
    {
        w.WriteLine($"[Manual{index:D3}]");
        W(w, "Name", manual.Name);
        W(w, "NumberOfLogicalKeys", manual.NumberOfLogicalKeys);
        W(w, "FirstAccessibleKeyLogicalKeyNumber", manual.FirstAccessibleKeyLogicalKeyNumber);
        W(w, "FirstAccessibleKeyMIDINoteNumber", manual.FirstAccessibleKeyMIDINoteNumber);
        W(w, "NumberOfAccessibleKeys", manual.NumberOfAccessibleKeys);
        W(w, "MIDIInputNumber", manual.MIDIInputNumber);
        W(w, "Displayed", manual.Displayed);

        W(w, "NumberOfStops", manual.Stops.Count);
        // Stop references: Stop001=<globalIndex>, Stop002=<globalIndex>, ...
        for (int i = 0; i < manual.Stops.Count; i++)
            W(w, $"Stop{i + 1:D3}", globalStopNum + i + 1);

        W(w, "NumberOfCouplers", manual.Couplers.Count);
        // Coupler references: Coupler001=<globalIndex>, ...
        for (int i = 0; i < manual.Couplers.Count; i++)
            W(w, $"Coupler{i + 1:D3}", globalCouplerNum + i + 1);

        W(w, "NumberOfDivisionals", manual.Divisionals.Count);
        // Divisional references, numbered globally across the manuals like stops and couplers
        for (int i = 0; i < manual.Divisionals.Count; i++)
            W(w, $"Divisional{i + 1:D3}", globalDivisionalNum + i + 1);
        W(w, "NumberOfTremulants", manual.TremulantRefs.Count);
        for (int i = 0; i < manual.TremulantRefs.Count; i++)
            W(w, $"Tremulant{i + 1:D3}", manual.TremulantRefs[i]);
        W(w, "NumberOfSwitches", manual.SwitchRefs.Count);
        for (int i = 0; i < manual.SwitchRefs.Count; i++)
            W(w, $"Switch{i + 1:D3}", manual.SwitchRefs[i]);

        // MIDI key map
        foreach (var kvp in manual.MidiKeyMap)
            W(w, $"MIDIKey{kvp.Key:D3}", kvp.Value);

        w.WriteLine();

        // Write stop sections with globally unique numbering
        for (int i = 0; i < manual.Stops.Count; i++)
        {
            globalStopNum++;
            WriteStopSection(w, manual.Stops[i], index, globalStopNum);
        }

        // Write coupler sections with globally unique numbering
        for (int i = 0; i < manual.Couplers.Count; i++)
        {
            globalCouplerNum++;
            WriteCouplerSection(w, manual.Couplers[i], index, globalCouplerNum);
        }

        // Write divisional sections with globally unique numbering
        for (int i = 0; i < manual.Divisionals.Count; i++)
        {
            globalDivisionalNum++;
            WriteDivisionalSection(w, manual.Divisionals[i], globalDivisionalNum);
        }
    }

    private void WriteStopSection(StreamWriter w, GoStop stop, int manualIndex, int stopIndex)
    {
        w.WriteLine($"[Stop{stopIndex:D3}]");
        if (stop.NoiseKind != GoNoiseKind.None) w.WriteLine(GoNoise.Marker(stop.NoiseKind));
        W(w, "Name", stop.Name);
        W(w, "FirstAccessiblePipeLogicalKeyNumber", stop.FirstAccessiblePipeLogicalKeyNumber);
        W(w, "NumberOfAccessiblePipes", stop.NumberOfAccessiblePipes);
        if (stop.FirstAccessiblePipeLogicalPipeNumber != 1)
            W(w, "FirstAccessiblePipeLogicalPipeNumber", stop.FirstAccessiblePipeLogicalPipeNumber);

        if (stop.InlineRank != null)
        {
            WriteRankBody(w, stop.InlineRank);
        }
        else if (stop.RankRefs.Count > 0)
        {
            W(w, "NumberOfRanks", stop.RankRefs.Count);
            for (int i = 0; i < stop.RankRefs.Count; i++)
            {
                var rr = stop.RankRefs[i];
                W(w, $"Rank{i + 1:D3}", rr.RankNumber);
                // Where the rank is mapped: which of its pipes the stop starts from, how many of
                // them, and at which key. GrandOrgue defaults both offsets to 1 and the count to
                // "all the pipes that are left", so only a real offset has to be written.
                if (rr.FirstPipeNumber != 1)
                    W(w, $"Rank{i + 1:D3}FirstPipeNumber", rr.FirstPipeNumber);
                if (rr.PipeCount > 0)
                    W(w, $"Rank{i + 1:D3}PipeCount", rr.PipeCount);
                if (rr.FirstAccessibleKeyNumber != 1)
                    W(w, $"Rank{i + 1:D3}FirstAccessibleKeyNumber", rr.FirstAccessibleKeyNumber);
            }
        }

        if (stop.Function == "Input") W(w, "DefaultToEngaged", stop.DefaultToEngaged);
        WriteCombinationFlags(w, stop.GcState, stop.StoreInGeneral, stop.StoreInDivisional);
        W(w, "Displayed", stop.Displayed);

        // Like OdfEdit: Function=And + SwitchCount if controlled by switch
        if (stop.Function != "Input") W(w, "Function", stop.Function);
        if (stop.SwitchCount > 0) WriteSwitchRefs(w, stop.Function, stop.SwitchRefs);

        w.WriteLine();
    }

    private void WriteRankSection(StreamWriter w, GoRank rank, int index)
    {
        w.WriteLine($"[Rank{index:D3}]");
        W(w, "Name", rank.Name);
        W(w, "FirstMidiNoteNumber", rank.FirstMidiNoteNumber);
        WriteRankBody(w, rank);
        w.WriteLine();
    }

    /// <summary>
    /// Everything of a rank but its name and first MIDI note: also what a stop with its own pipes
    /// (no NumberOfRanks) carries in its [Stop] section, where GrandOrgue derives the MIDI note.
    /// </summary>
    private void WriteRankBody(StreamWriter w, GoRank rank)
    {
        W(w, "NumberOfLogicalPipes", rank.NumberOfLogicalPipes);
        W(w, "WindchestGroup", rank.WindchestGroupIndex);
        if (GoWind.PipesLine(rank.Pipes) is { } windOfPipes) w.WriteLine(windOfPipes);
        if (rank.AmplitudeLevel != 100f) WF(w, "AmplitudeLevel", Math.Max(0, rank.AmplitudeLevel));
        if (rank.Gain != 0) WF(w, "Gain", rank.Gain);
        if (rank.PitchTuning != 0) WF(w, "PitchTuning", rank.PitchTuning);
        if (rank.PitchCorrection != 0) WF(w, "PitchCorrection", rank.PitchCorrection);
        if (rank.TrackerDelay != 0) W(w, "TrackerDelay", rank.TrackerDelay);
        W(w, "HarmonicNumber", rank.HarmonicNumber);
        W(w, "Percussive", rank.IsPercussive);
        if (rank.HasIndependentRelease) W(w, "HasIndependentRelease", true);
        W(w, "AcceptsRetuning", rank.AcceptsRetuning);
        if (rank.MinVelocityVolume != 100f) WF(w, "MinVelocityVolume", rank.MinVelocityVolume);
        if (rank.MaxVelocityVolume != 100f) WF(w, "MaxVelocityVolume", rank.MaxVelocityVolume);

        // Pipes
        for (int i = 0; i < rank.Pipes.Count; i++)
        {
            var pipe = rank.Pipes[i];
            int pn = pipe.PipeNumber;
            string prefix = $"Pipe{pn:D3}";

            // Silent pipes: GrandOrgue requires the literal DUMMY (an empty value is a load error)
            if (pipe.IsDummy)
            {
                W(w, prefix, "DUMMY");
                continue;
            }

            // Gain first (like OdfEdit), then sample path
            if (pipe.Gain != 0) WF(w, $"{prefix}Gain", pipe.Gain);
            W(w, prefix, pipe.SamplePath);

            // LoadRelease: N with explicit releases, or Y (default)
            if (!pipe.LoadRelease)
                W(w, $"{prefix}LoadRelease", false);

            if (pipe.PitchTuning != 0) WF(w, $"{prefix}PitchTuning", pipe.PitchTuning);
            if (pipe.PitchCorrection != 0) WF(w, $"{prefix}PitchCorrection", pipe.PitchCorrection);
            if (pipe.HarmonicNumber != 0) W(w, $"{prefix}HarmonicNumber", pipe.HarmonicNumber);
            if (pipe.AmplitudeLevel != 0) WF(w, $"{prefix}AmplitudeLevel", Math.Max(0, pipe.AmplitudeLevel));
            if (pipe.IsTremulant != 0) W(w, $"{prefix}IsTremulant", pipe.IsTremulant);
            if (pipe.MidiKeyNumber != 0) W(w, $"{prefix}MIDIKeyNumber", pipe.MidiKeyNumber);
            if (pipe.TrackerDelay != 0) W(w, $"{prefix}TrackerDelay", pipe.TrackerDelay);

            // Explicit releases (like OdfEdit: ReleaseCount + Release001, Release002, ...)
            if (pipe.Releases.Count > 0)
            {
                W(w, $"{prefix}ReleaseCount", pipe.Releases.Count);
                for (int r = 0; r < pipe.Releases.Count; r++)
                {
                    var rel = pipe.Releases[r];
                    string rp = $"{prefix}Release{r + 1:D3}";
                    W(w, rp, rel.SamplePath);
                    if (rel.IsTremulant != 0) W(w, $"{rp}IsTremulant", rel.IsTremulant);
                    if (rel.MaxKeyPressTime >= 0) W(w, $"{rp}MaxKeyPressTime", rel.MaxKeyPressTime);
                    if (rel.ReleaseCrossfadeLength > 0) W(w, $"{rp}ReleaseCrossfadeLength", rel.ReleaseCrossfadeLength);
                }
            }

            // Additional attacks
            if (pipe.Attacks.Count > 0)
            {
                W(w, $"{prefix}AttackCount", pipe.Attacks.Count);
                for (int a = 0; a < pipe.Attacks.Count; a++)
                {
                    var atk = pipe.Attacks[a];
                    string ap = $"{prefix}Attack{a + 1:D3}";
                    W(w, ap, atk.SamplePath);
                    if (atk.IsTremulant != 0) W(w, $"{ap}IsTremulant", atk.IsTremulant);
                    if (atk.AttackVelocity != 0) W(w, $"{ap}AttackVelocity", atk.AttackVelocity);
                    if (atk.MaxKeyPressTime >= 0) W(w, $"{ap}MaxKeyPressTime", atk.MaxKeyPressTime);
                    if (atk.LoopCrossfadeLength > 0) W(w, $"{ap}LoopCrossfadeLength", atk.LoopCrossfadeLength);
                    if (atk.ReleaseCrossfadeLength > 0) W(w, $"{ap}ReleaseCrossfadeLength", atk.ReleaseCrossfadeLength);
                }
            }
        }
    }

    /// <summary>The [PanelNNN] section with its images and elements, as it would appear in the file.</summary>
    public string FormatPanel(GoPanel panel, int index)
    {
        var encoding = Encoding.GetEncoding("iso-8859-1");
        using var buffer = new MemoryStream();
        using (var w = new StreamWriter(buffer, encoding, leaveOpen: true))
            WritePanelSection(w, panel, index);
        return encoding.GetString(buffer.ToArray());
    }

    private void WritePanelSection(StreamWriter w, GoPanel panel, int index)
    {
        w.WriteLine($"[Panel{index:D3}]");
        W(w, "Name", panel.Name);
        if (!string.IsNullOrEmpty(panel.Group)) W(w, "Group", panel.Group);
        W(w, "HasPedals", panel.HasPedals);
        W(w, "DispScreenSizeHoriz", panel.ScreenWidth);
        W(w, "DispScreenSizeVert", panel.ScreenHeight);
        W(w, "DispDrawstopBackgroundImageNum", panel.DrawstopBackgroundImageNum);
        W(w, "DispDrawstopInsetBackgroundImageNum", 1);
        W(w, "DispConsoleBackgroundImageNum", panel.ConsoleBackgroundImageNum);
        W(w, "DispKeyHorizBackgroundImageNum", panel.KeyHorizBackgroundImageNum);
        W(w, "DispKeyVertBackgroundImageNum", panel.KeyVertBackgroundImageNum);
        W(w, "DispControlLabelFont", panel.ControlLabelFont);
        W(w, "DispShortcutKeyLabelFont", "Arial");
        W(w, "DispShortcutKeyLabelColour", "Black");
        W(w, "DispGroupLabelFont", panel.GroupLabelFont);
        W(w, "DispDrawstopCols", panel.DrawstopCols);
        W(w, "DispDrawstopRows", panel.DrawstopRows);
        W(w, "DispDrawstopColsOffset", false);
        W(w, "DispPairDrawstopCols", false);
        W(w, "DispExtraDrawstopRows", 0);
        W(w, "DispExtraDrawstopCols", 0);
        W(w, "DispButtonCols", panel.ButtonCols);
        W(w, "DispExtraButtonRows", 0);
        W(w, "DispExtraPedalButtonRow", false);
        W(w, "DispButtonsAboveManuals", false);
        W(w, "DispExtraDrawstopRowsAboveExtraButtonRows", false);
        W(w, "DispTrimAboveManuals", false);
        W(w, "DispTrimBelowManuals", false);
        W(w, "DispTrimAboveExtraRows", false);

        W(w, "NumberOfImages", panel.Images.Count);

        W(w, "NumberOfGUIElements", panel.Elements.Count);
        w.WriteLine();

        // Images as separate sub-sections [PanelXXXImageYYY]
        for (int i = 0; i < panel.Images.Count; i++)
        {
            var img = panel.Images[i];
            w.WriteLine($"[Panel{index:D3}Image{i + 1:D3}]");
            W(w, "Image", img.ImagePath);
            if (!string.IsNullOrEmpty(img.MaskPath)) W(w, "Mask", img.MaskPath);
            W(w, "PositionX", img.PositionX);
            W(w, "PositionY", img.PositionY);
            if (img.Width > 0) W(w, "Width", img.Width);
            if (img.Height > 0) W(w, "Height", img.Height);
            w.WriteLine();
        }

        // GUI Elements as separate sub-sections [PanelXXXElementYYY]
        for (int i = 0; i < panel.Elements.Count; i++)
            WritePanelElement(w, panel.Elements[i], index, i + 1);
    }

    private void WritePanelElement(StreamWriter w, GoPanelElement el, int panelIndex, int elementNumber)
    {
        w.WriteLine($"[Panel{panelIndex:D3}Element{elementNumber:D3}]");
        W(w, "Type", el.CustomType ?? el.ElementType.ToString());

        // Object reference keys (names and numbering as read by GOGUIPanel::Load)
        switch (el.CustomType != null ? (PanelElementType?)null : el.ElementType)
        {
            case null:
                // A built-in GrandOrgue button (Set, GC, ...): it refers to no organ object
                break;
            case PanelElementType.Stop:
            case PanelElementType.Coupler:
            case PanelElementType.Divisional:
                W(w, "Manual", el.ManualIndex);
                W(w, el.ElementType.ToString(), el.ElementIndex);
                break;
            case PanelElementType.Manual:
                W(w, "Manual", el.ManualIndex);
                break;
            case PanelElementType.Label:
                break;
            default:
                // Switch, Tremulant, Enclosure, General, DivisionalCoupler, ReversiblePiston
                W(w, el.ElementType.ToString(), el.ElementIndex);
                break;
        }

        W(w, "PositionX", el.PositionX);
        W(w, "PositionY", el.PositionY);
        if (el.Width > 0) W(w, "Width", el.Width);
        if (el.Height > 0) W(w, "Height", el.Height);

        if (el.ElementType == PanelElementType.Label)
        {
            // GrandOrgue reads the label text from "Name"
            W(w, "Name", el.LabelText ?? string.Empty);
            W(w, "DispLabelColour", el.LabelColour);
            W(w, "DispLabelFontSize", el.LabelFontSize);
            if (!string.IsNullOrEmpty(el.LabelFontName)) W(w, "DispLabelFontName", el.LabelFontName);
            // The plate (Image, Mask, DispImageNum) and the text box of the label
            foreach (var kv in el.ExtraSettings) W(w, kv.Key, kv.Value);
            w.WriteLine();
            return;
        }

        if (el.ElementType == PanelElementType.Manual)
        {
            // Per-key bitmaps and spacings taken from the Hauptwerk KeyImageSet
            foreach (var kv in el.ExtraSettings) W(w, kv.Key, kv.Value);
            w.WriteLine();
            return;
        }

        if (el.ElementType == PanelElementType.Enclosure)
        {
            if (el.Bitmaps.Count > 0)
            {
                W(w, "BitmapCount", el.Bitmaps.Count);
                for (int b = 0; b < el.Bitmaps.Count; b++)
                {
                    W(w, $"Bitmap{b + 1:D3}", el.Bitmaps[b]);
                    if (!string.IsNullOrEmpty(el.MaskOn)) W(w, $"Mask{b + 1:D3}", el.MaskOn);
                }
            }
        }
        else
        {
            // Button-like elements (Switch, Stop, Coupler, Tremulant, ...)
            if (!string.IsNullOrEmpty(el.ImageOn)) W(w, "ImageOn", el.ImageOn);
            if (!string.IsNullOrEmpty(el.ImageOff)) W(w, "ImageOff", el.ImageOff);
            if (!string.IsNullOrEmpty(el.MaskOn)) W(w, "MaskOn", el.MaskOn);
            if (!string.IsNullOrEmpty(el.MaskOff)) W(w, "MaskOff", el.MaskOff);
            if (el.DisplayAsPiston) W(w, "DisplayAsPiston", true);
            // GrandOrgue's own drawstop or piston style (drawstop01..07, piston01..05)
            if (el.DispImageNum > 0) W(w, "DispImageNum", el.DispImageNum);
        }
        // Keys the model has no property for: MouseRadius=0 (rectangular click area), TextBreakWidth=0 (no label)
        foreach (var kv in el.ExtraSettings) W(w, kv.Key, kv.Value);
        if (el.HasMouseRect)
            WriteInnerRect(w, "MouseRect", el.MouseRectLeft, el.MouseRectTop, el.MouseRectWidth, el.MouseRectHeight, el);
        if (el.LabelText != null)
        {
            W(w, "DispLabelText", el.LabelText);
            if (el.LabelText.Length > 0)
            {
                W(w, "DispLabelColour", el.LabelColour);
                W(w, "DispLabelFontSize", el.LabelFontSize);
                if (!string.IsNullOrEmpty(el.LabelFontName)) W(w, "DispLabelFontName", el.LabelFontName);
                if (el.HasTextRect)
                {
                    int textWidth = WriteInnerRect(w, "TextRect", el.TextRectLeft, el.TextRectTop,
                        el.TextRectWidth, el.TextRectHeight, el);
                    W(w, "TextBreakWidth", textWidth);
                }
            }
        }
        else
        {
            // GrandOrgue prints the object's name: keep the style the ODF gave it
            string type = el.CustomType ?? el.ElementType.ToString();
            if (!string.Equals(el.LabelColour, OdfReader.DefaultLabelColour(type), StringComparison.OrdinalIgnoreCase))
                W(w, "DispLabelColour", el.LabelColour);
            if (el.LabelFontSize != 7) W(w, "DispLabelFontSize", el.LabelFontSize);
            if (!string.IsNullOrEmpty(el.LabelFontName)) W(w, "DispLabelFontName", el.LabelFontName);
            if (el.HasTextRect)
            {
                int textWidth = WriteInnerRect(w, "TextRect", el.TextRectLeft, el.TextRectTop, el.TextRectWidth, el.TextRectHeight, el);
                if (!el.ExtraSettings.ContainsKey("TextBreakWidth")) W(w, "TextBreakWidth", textWidth);
            }
        }
        w.WriteLine();
    }

    private void WriteCouplerSection(StreamWriter w, GoCoupler coupler, int manualIndex, int couplerIndex)
    {
        w.WriteLine($"[Coupler{couplerIndex:D3}]");
        W(w, "Name", coupler.Name);
        W(w, "Displayed", coupler.Displayed);
        W(w, "UnisonOff", coupler.UnisonOff);
        W(w, "DestinationManual", coupler.DestinationManual);
        W(w, "DestinationKeyshift", coupler.DestinationKeyshift);
        W(w, "FirstMIDINoteNumber", coupler.FirstMIDINoteNumber);
        W(w, "NumberOfKeys", coupler.NumberOfKeys);
        if (coupler.IsBass || coupler.IsMelody) W(w, "CouplerType", coupler.IsBass ? "Bass" : "Melody");
        if (coupler.UnisonOff && coupler.UnisonOffKeysOnly) w.WriteLine(GoCoupler.KeysOnlyComment);
        // Required by GrandOrgue when CouplerType is not given
        W(w, "CoupleToSubsequentUnisonIntermanualCouplers", coupler.CoupleToSubsequentUnisonIntermanualCouplers);
        W(w, "CoupleToSubsequentUpwardIntermanualCouplers", coupler.CoupleToSubsequentUpwardIntermanualCouplers);
        W(w, "CoupleToSubsequentDownwardIntermanualCouplers", coupler.CoupleToSubsequentDownwardIntermanualCouplers);
        W(w, "CoupleToSubsequentUpwardIntramanualCouplers", coupler.CoupleToSubsequentUpwardIntramanualCouplers);
        W(w, "CoupleToSubsequentDownwardIntramanualCouplers", coupler.CoupleToSubsequentDownwardIntramanualCouplers);
        if (coupler.Function != "Input") W(w, "Function", coupler.Function);
        else W(w, "DefaultToEngaged", coupler.DefaultToEngaged);
        WriteCombinationFlags(w, coupler.GcState, coupler.StoreInGeneral, coupler.StoreInDivisional);
        WriteSwitchRefs(w, coupler.Function, coupler.SwitchRefs);
        w.WriteLine();
    }

    private void WriteTremulantSection(StreamWriter w, GoTremulant trem, int index)
    {
        w.WriteLine($"[Tremulant{index:D3}]");
        W(w, "Name", trem.Name);
        W(w, "TremulantType", trem.TremType == TremulantType.Wave ? "Wave" : "Synth");
        W(w, "Period", trem.Period);
        W(w, "StartRate", trem.StartRate);
        W(w, "StopRate", trem.StopRate);
        W(w, "AmpModDepth", trem.AmpModDepth);
        if (trem.Function == "Input") W(w, "DefaultToEngaged", trem.DefaultToEngaged);
        WriteCombinationFlags(w, trem.GcState, trem.StoreInGeneral, trem.StoreInDivisional);
        W(w, "Displayed", trem.Displayed);
        if (trem.Function != "Input") W(w, "Function", trem.Function);
        WriteSwitchRefs(w, trem.Function, trem.SwitchRefs);
        w.WriteLine();
    }

    private void WriteWindchestSection(StreamWriter w, GoWindchestGroup wg, int index)
    {
        w.WriteLine($"[WindchestGroup{index:D3}]");
        W(w, "Name", wg.Name);
        W(w, "NumberOfEnclosures", wg.EnclosureRefs.Count);
        for (int i = 0; i < wg.EnclosureRefs.Count; i++)
            W(w, $"Enclosure{i + 1:D3}", wg.EnclosureRefs[i]);
        W(w, "NumberOfTremulants", wg.TremulantRefs.Count);
        for (int i = 0; i < wg.TremulantRefs.Count; i++)
            W(w, $"Tremulant{i + 1:D3}", wg.TremulantRefs[i]);
        w.WriteLine();
    }

    private void WriteEnclosureSection(StreamWriter w, GoEnclosure enc, int index)
    {
        w.WriteLine($"[Enclosure{index:D3}]");
        W(w, "Name", enc.Name);
        W(w, "AmpMinimumLevel", enc.AmpMinimumLevel);
        if (enc.MIDIInputNumber > 0) W(w, "MIDIInputNumber", enc.MIDIInputNumber);
        w.WriteLine();
    }

    private void WriteSwitchSection(StreamWriter w, GoSwitch sw, int index)
    {
        w.WriteLine($"[Switch{index:D3}]");
        if (sw.Excludes.Count > 0) w.WriteLine(GoSwitch.ExcludesPrefix + string.Join(",", sw.Excludes));
        W(w, "Name", sw.Name);
        if (sw.Function != "Input") W(w, "Function", sw.Function);
        else W(w, "DefaultToEngaged", sw.DefaultToEngaged);
        WriteCombinationFlags(w, sw.GcState, sw.StoreInGeneral, sw.StoreInDivisional);
        W(w, "Displayed", sw.Displayed);
        WriteSwitchRefs(w, sw.Function, sw.SwitchRefs);
        w.WriteLine();
    }

    /// <summary>
    /// GCState and StoreInGeneral/StoreInDivisional (GODrawstop::Load), only when they are not
    /// GrandOrgue's defaults, so organs that do not use them are written as before.
    /// </summary>
    private static void WriteCombinationFlags(StreamWriter w, int gcState, bool storeInGeneral, bool storeInDivisional)
    {
        if (gcState != 0) W(w, "GCState", gcState);
        if (!storeInGeneral) W(w, "StoreInGeneral", false);
        if (!storeInDivisional) W(w, "StoreInDivisional", false);
    }

    /// <summary>
    /// The switches a logic drawstop follows. Function=Not reads only Switch001: GrandOrgue
    /// flags a SwitchCount there as an unused ODF entry.
    /// </summary>
    private static void WriteSwitchRefs(StreamWriter w, string function, List<int> refs)
    {
        if (refs.Count == 0) return;
        bool isNot = string.Equals(function, "Not", StringComparison.OrdinalIgnoreCase);
        if (!isNot) W(w, "SwitchCount", refs.Count);
        for (int i = 0; i < (isNot ? 1 : refs.Count); i++)
            W(w, $"Switch{i + 1:D3}", refs[i]);
    }

    /// <summary>
    /// A general combination. GrandOrgue requires the element counts even when the combination
    /// is empty (GOCombination::ReadNumberOfStops asserts on a missing NumberOfStops), and reads
    /// NumberOfDivisionalCouplers only when the organ stores them in its generals.
    /// An empty combination is the faithful conversion of a Hauptwerk one: Hauptwerk keeps the
    /// captured registrations outside the ODF too, so the player captures them with Set.
    /// </summary>
    private void WriteGeneralSection(StreamWriter w, GoGeneral gen, int index, bool storeDivisionalCouplers)
    {
        w.WriteLine($"[General{index:D3}]");
        W(w, "Name", gen.Name);
        W(w, "Protected", gen.Protected);
        W(w, "NumberOfStops", gen.StopRefs.Count);
        WriteCombinationRefs(w, "Stop", gen.StopRefs, withManual: true, numberSuffix: true);
        W(w, "NumberOfCouplers", gen.CouplerRefs.Count);
        WriteCombinationRefs(w, "Coupler", gen.CouplerRefs, withManual: true, numberSuffix: true);
        W(w, "NumberOfTremulants", gen.TremulantRefs.Count);
        WriteCombinationRefs(w, "Tremulant", gen.TremulantRefs, withManual: false, numberSuffix: true);
        W(w, "NumberOfSwitches", gen.SwitchRefs.Count);
        WriteCombinationRefs(w, "Switch", gen.SwitchRefs, withManual: false, numberSuffix: true);
        if (storeDivisionalCouplers)
        {
            W(w, "NumberOfDivisionalCouplers", gen.DivisionalCouplerRefs.Count);
            WriteCombinationRefs(w, "DivisionalCoupler", gen.DivisionalCouplerRefs, withManual: false, numberSuffix: true);
        }
        w.WriteLine();
    }

    /// <summary>A divisional combination; same rules as a general, but scoped to one manual.</summary>
    private void WriteDivisionalSection(StreamWriter w, GoDivisional div, int index)
    {
        w.WriteLine($"[Divisional{index:D3}]");
        W(w, "Name", div.Name);
        W(w, "Protected", div.Protected);
        W(w, "NumberOfStops", div.StopRefs.Count);
        WriteCombinationRefs(w, "Stop", div.StopRefs, withManual: false, numberSuffix: false);
        W(w, "NumberOfCouplers", div.CouplerRefs.Count);
        WriteCombinationRefs(w, "Coupler", div.CouplerRefs, withManual: false, numberSuffix: false);
        W(w, "NumberOfTremulants", div.TremulantRefs.Count);
        WriteCombinationRefs(w, "Tremulant", div.TremulantRefs, withManual: false, numberSuffix: false);
        W(w, "NumberOfSwitches", div.SwitchRefs.Count);
        WriteCombinationRefs(w, "Switch", div.SwitchRefs, withManual: false, numberSuffix: false);
        w.WriteLine();
    }

    /// <summary>
    /// The stored state of one combination element: a negative number means "off", a positive one
    /// "on". Generals also say which manual each stop or coupler belongs to.
    ///
    /// GrandOrgue does not use the same key names in the two kinds of combination: a general reads
    /// "StopNumber001"/"SwitchNumber001" (GOGeneralCombination::Load) while a divisional reads
    /// "Stop001"/"Switch001" (GODivisionalCombination::Load). Writing the general spelling inside a
    /// divisional makes GrandOrgue fail the load with "missing required value ... Switch001".
    /// </summary>
    private static void WriteCombinationRefs(StreamWriter w, string kind, List<GoGeneralRef> refs,
        bool withManual, bool numberSuffix)
    {
        for (int i = 0; i < refs.Count; i++)
        {
            if (withManual) W(w, $"{kind}Manual{i + 1:D3}", refs[i].ManualIndex);
            string key = numberSuffix ? $"{kind}Number{i + 1:D3}" : $"{kind}{i + 1:D3}";
            W(w, key, refs[i].IsOn ? refs[i].Index : -refs[i].Index);
        }
    }

    private void WriteDivisionalCouplerSection(StreamWriter w, GoDivisionalCoupler dc, int index)
    {
        w.WriteLine($"[DivisionalCoupler{index:D3}]");
        W(w, "Name", dc.Name);
        W(w, "BiDirectionalCoupling", dc.BiDirectionalCoupling);
        W(w, "NumberOfManuals", dc.ManualRefs.Count);
        for (int i = 0; i < dc.ManualRefs.Count; i++)
            W(w, $"Manual{i + 1:D3}", dc.ManualRefs[i]);
        w.WriteLine();
    }

    private void WriteReversiblePistonSection(StreamWriter w, GoReversiblePiston rp, int index)
    {
        w.WriteLine($"[ReversiblePiston{index:D3}]");
        W(w, "Name", rp.Name);
        W(w, "ObjectType", rp.ObjectType);
        W(w, "ObjectNumber", rp.ObjectNumber);
        if (rp.ManualNumber > 0) W(w, "ManualNumber", rp.ManualNumber);
        w.WriteLine();
    }

    // Helper write methods
    /// <summary>
    /// Writes a MouseRect/TextRect clipped to the element: GrandOrgue refuses to load the whole
    /// organ when Left/Top reach Width/Height or Left+Width goes past it ("Out of range value").
    /// An element without Width/Height takes the bitmap size, unknown here, so it is left as is.
    /// Returns the width actually written.
    /// </summary>
    private static int WriteInnerRect(StreamWriter w, string prefix, int left, int top, int width, int height,
        GoPanelElement el)
    {
        left = Math.Max(0, left);
        top = Math.Max(0, top);
        if (el.Width > 0)
        {
            left = Math.Min(left, el.Width - 1);
            width = Math.Min(width, el.Width - left);
        }
        if (el.Height > 0)
        {
            top = Math.Min(top, el.Height - 1);
            height = Math.Min(height, el.Height - top);
        }
        width = Math.Max(1, width);
        height = Math.Max(1, height);

        W(w, prefix + "Left", left);
        W(w, prefix + "Top", top);
        W(w, prefix + "Width", width);
        W(w, prefix + "Height", height);
        return width;
    }

    private static void W(StreamWriter w, string key, string value) =>
        w.WriteLine($"{key}={value}");

    private static void W(StreamWriter w, string key, int value) =>
        w.WriteLine($"{key}={value}");

    private static void W(StreamWriter w, string key, bool value) =>
        w.WriteLine($"{key}={(value ? "Y" : "N")}");

    private static void WF(StreamWriter w, string key, float value)
    {
        // GrandOrgue refuses to load a file holding "-Infinity" or "NaN": fail here with the key
        // name instead of handing the user an organ that does not open
        if (!float.IsFinite(value))
            throw new InvalidOperationException($"ODF value {key}={value} is not a number");
        w.WriteLine($"{key}={value.ToString(CultureInfo.InvariantCulture)}");
    }
}
