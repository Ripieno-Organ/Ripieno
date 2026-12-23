using Ripieno.Player.Engine.Loading;
using Ripieno.Player.Engine.Sound;

namespace Ripieno.Player.Services;

/// <summary>
/// The automatic sound enrichment of the loaded organ (Engine.Sound.SoundEnrichment decides,
/// OrganAudio keeps the choice per organ): applied once at the first load, then only by hand.
/// </summary>
public sealed partial class OrganSession
{
    /// <summary>What the automatic sound enrichment turned on for the organ just loaded, or null.</summary>
    public string? EnrichmentNotice { get; private set; }

    /// <summary>
    /// The first time an organ is loaded, turns on what its analysis says it lacks: a church
    /// reverb for a dry set, simulated stereo for a mono one, longer releases where the set cuts
    /// them short, smooth loops where they click. A reverb already chosen by hand is left alone.
    /// </summary>
    private void ApplyEnrichment(LoadedOrgan loaded)
    {
        EnrichmentNotice = null;
        EnrichmentBypassed = false;
        var audio = Settings.AudioFor(loaded.OrganPath);
        if (!audio.RepairsAlwaysOn)
        {
            // Organs decided before the repairs became the default get them too, once
            audio.RepairsAlwaysOn = true;
            bool on = audio.EnrichmentLevel != EnrichmentLevel.Spento;
            audio.ReleaseExtensionOn |= on;
            audio.LoopSmoothingOn |= on;
        }
        if (!audio.StereoAlwaysOn)
        {
            // Simulated stereo became always on (it only touches mono samples): organs decided before get it too, once
            audio.StereoAlwaysOn = true;
            audio.SimulatedStereoOn |= audio.EnrichmentLevel != EnrichmentLevel.Spento;
        }
        if (audio.EnrichmentDecided) return;
        audio.EnrichmentDecided = true;
        var applied = Choose(audio, loaded.Analysis, EnrichmentLevel.Naturale, keepManualReverb: true);
        if (applied.Count > 0) EnrichmentNotice = L.T("Arricchimento applicato: ") + string.Join("; ", applied);
    }

    /// <summary>Sets every enrichment of <paramref name="audio"/> for a level; returns what it turned on, in words.</summary>
    private static List<string> Choose(OrganAudio audio, SampleSetAnalysis? analysis, EnrichmentLevel level, bool keepManualReverb)
    {
        var applied = new List<string>();
        bool rich = level == EnrichmentLevel.Ricco, off = level == EnrichmentLevel.Spento;
        audio.EnrichmentLevel = level;

        if (!(keepManualReverb && audio.ReverbOn))
        {
            var reverb = off ? null : SoundEnrichment.ChooseReverb(analysis, ImpulseResponseCatalog.Load(), evenWithItsOwnRoom: rich);
            audio.ReverbOn = reverb != null;
            if (reverb != null)
            {
                audio.ReverbRoom = reverb.Room;
                audio.ReverbWetDb = reverb.WetDb;
                applied.Add(reverb.Description);
            }
        }

        // Always on (it only touches mono samples); announced only where it is heard, on a mono set
        audio.SimulatedStereoOn = !off;
        if (!off)
        {
            audio.StereoWidth = rich ? 1.0 : SoundEnrichment.ChooseStereoWidth();
            if (analysis?.IsMono == true)
                applied.Add(L.T("stereo simulato (canne Do a sinistra, Do# a destra), perché il set è registrato in mono"));
        }

        // Repairs, not colour: they only touch releases cut short and loops that click, so they are
        // on whenever the enrichment is, and not announced (the user found the notice a nuisance)
        audio.ReleaseExtensionOn = !off;
        audio.LoopSmoothingOn = !off;
        return applied;
    }

    /// <summary>
    /// The level picked by hand (Impostazioni): sets reverb, simulated stereo, release extension
    /// and loop smoothing of the loaded organ at once, applies and saves them.
    /// </summary>
    public void SetEnrichmentLevel(EnrichmentLevel level)
    {
        var audio = OrganAudio;
        if (audio == null) return;
        EnrichmentBypassed = false;
        EnrichmentNotice = null;
        Choose(audio, Loaded?.Analysis, level, keepManualReverb: false);
        ApplyOrganAudio();
        Settings.Save();
    }

    /// <summary>A/B: true plays the set as recorded, without what the enrichment added; never saved.</summary>
    public bool EnrichmentBypassed
    {
        get => Engine?.EnrichmentBypassed ?? false;
        set { if (Engine != null) Engine.EnrichmentBypassed = value; }
    }

    /// <summary>Turns off what the enrichment turned on for the loaded organ, and remembers it.</summary>
    public void RemoveEnrichment() => SetEnrichmentLevel(EnrichmentLevel.Spento);
}
