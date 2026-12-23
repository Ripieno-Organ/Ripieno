using Ripieno.Player.Engine.Sound;

namespace Ripieno.Player.Services;

/// <summary>
/// The organ's blower: the one chosen for the organ (<see cref="OrganBlower"/>, 10 Dec 2026; in General Settings
/// before) and the preview of Ripieno's voices (9 Dec 2026). The sound of a voice is made once off the UI and audio threads (<see cref="SyntheticBlower"/>),
/// then the engine plays it as one looping pipe: no extra work while playing.
/// </summary>
public sealed partial class OrganSession
{
    private CancellationTokenSource? _blowerPreviewEnd;

    /// <summary>How long a preview plays when nobody stops it (9 Dec 2026, the user: 5 s, the blower starts for good with the organ).</summary>
    private static readonly TimeSpan BlowerPreviewLength = TimeSpan.FromSeconds(5);

    /// <summary>
    /// The loaded organ's blower (<see cref="OrganBlower.Choice"/>); the first time an organ is loaded it is decided and
    /// saved (<see cref="OrganBlower.Decide"/>). None without an organ.
    /// </summary>
    public string BlowerChoice
    {
        get
        {
            if (Loaded?.Sound is not { } sound || OrganAudio is not { } audio) return OrganBlower.Off;
            if (OrganBlower.Decide(audio, sound.OwnBlower, Settings)) Settings.Save();
            return OrganBlower.Choice(audio, sound.OwnBlower);
        }
    }

    /// <summary>True while the preview plays.</summary>
    public bool BlowerPreviewing => _blowerPreviewEnd != null;

    // The voice the organ's blower pipe has now (set when it is handed over); null = the one it was loaded with
    private (OrganSound Sound, string Key)? _blowerVoice;

    /// <summary>
    /// Gives the organ's blower pipe the voice in <paramref name="choice"/> when it has another (made off the UI thread;
    /// the loader builds every organ's pipe with the first voice). Not during a preview, which puts the choice back when it ends.
    /// </summary>
    private void KeepBlowerVoice(string choice)
    {
        if (_blowerPreviewEnd != null || OrganBlower.VoiceOf(choice) is not { } key || Playing is not { SyntheticBlower: >= 0 } sound) return;
        string now = _blowerVoice is { } given && given.Sound == sound ? given.Key : SyntheticBlower.Voices[0].Key;
        if (now != key) _ = GiveBlowerVoice(key);
    }

    /// <summary>
    /// Plays the voice <paramref name="key"/> alone for a few seconds on the organ loaded (its own recorded blower silent
    /// meanwhile), or on the stand-in organ when none is (<see cref="StandInOrgan"/>), then puts the chosen voice back.
    /// False when the sound card is not running.
    /// </summary>
    public async Task<bool> PreviewBlower(string key)
    {
        if (Engine is not { } engine) return false;
        await UseStandInWhenNoOrgan();
        StopBlowerPreview();
        var end = new CancellationTokenSource();
        _blowerPreviewEnd = end;
        await GiveBlowerVoice(key);
        if (end.IsCancellationRequested) return true;
        engine.SyntheticBlowerPreview = true;
        try { await Task.Delay(BlowerPreviewLength, end.Token); }
        catch (OperationCanceledException) { return true; }
        StopBlowerPreview();
        return true;
    }

    /// <summary>Ends the preview (if one plays) and puts the chosen voice back.</summary>
    public void StopBlowerPreview()
    {
        if (_blowerPreviewEnd is not { } end) return;
        _blowerPreviewEnd = null;
        end.Cancel();
        end.Dispose();
        if (Engine is { } engine) engine.SyntheticBlowerPreview = false;
        KeepBlowerVoice(BlowerChoice);   // the organ's voice back, made off the UI thread (no wait needed)
    }

    /// <summary>Hands the engine the organ's blower pipe in <paramref name="key"/>'s voice; its sound is made off the UI thread.</summary>
    private async Task GiveBlowerVoice(string? key)
    {
        if (Engine is not { } engine || Playing is not { SyntheticBlower: >= 0 } sound) return;
        int windchest = sound.Pipes[sound.SyntheticBlower]?.Windchest ?? sound.WindchestCount - 1;
        var given = (sound, SyntheticBlower.VoiceOf(key).Key);
        _blowerVoice = given;
        var pipe = await Task.Run(() => SyntheticBlower.Pipe(windchest, key));
        // a later voice asked meanwhile wins, whichever is made first
        if (Playing == sound && Engine == engine && _blowerVoice == given) engine.ChangeSyntheticBlower(sound, pipe);
    }

    /// <summary>The organ the engine was given: the loaded one, or the stand-in once a test asked for it.</summary>
    private OrganSound? Playing => Loaded?.Sound ?? (_standInGiven ? StandInOrgan.Sound : null);

    private bool _standInGiven;

    /// <summary>
    /// With no organ loaded, hands the engine the stand-in organ (made off the UI thread the first time) with the default
    /// organ settings, so the tests in General Settings sound before any organ is opened; a loaded organ replaces it.
    /// </summary>
    public async Task UseStandInWhenNoOrgan()
    {
        if (Loaded != null || Engine is not { } engine) return;
        var sound = await Task.Run(() => StandInOrgan.Sound);
        if (Loaded != null || Engine != engine) return;
        engine.SetOrgan(sound);
        _standInGiven = true;
        ApplyOrganAudio();
    }
}
