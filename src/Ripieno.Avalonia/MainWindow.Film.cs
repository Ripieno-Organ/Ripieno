using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using Ripieno.Player;
using Ripieno.Player.Services;
using Ripieno.Player.Themes;
using Ripieno.Player.Views;

namespace Ripieno.Avalonia;

/// <summary>
/// A demonstration film of one organ (22 Dec 2026, user: «avvii la cache… e suoni un brano ma che se vede tutto»): the real
/// window, away from the screen, taken from the library to the end of a piece as an organist would, and filmed by the same
/// grabber and recorder as «Registra» (<see cref="RecordingSession"/> owns the ordinary takes). The user's settings are neither read nor written.
///   Ripieno.exe --filma &lt;film.mp4&gt; &lt;pacchetto.ripienoCache&gt; &lt;brano&gt; "&lt;tastiera&gt;:&lt;registro&gt;,&lt;tastiera&gt;:&lt;registro&gt;…" [--speciale "&lt;tema&gt;"] [--pomelli "&lt;tema dei registri&gt;"] [--carattere Oswald] [--iniziale] [--lingua en] [--secondi N]
/// Keyboard 0 = pedal; a stop or a coupler is the beginning of its name. Beside the film: the sound alone (.wav) and its moments (.txt).
/// </summary>
public sealed partial class MainWindow
{
    /// <summary>How the session of the window is made: with the user's settings, or the film's own.</summary>
    private Func<OrganSession> _newSession = () => new OrganSession();

    internal static async Task<int> Film(string[] args)
    {
        string? Option(string name) => Array.IndexOf(args, name) is >= 0 and var i && i + 1 < args.Length ? args[i + 1] : null;
        int at = Array.IndexOf(args, "--filma");
        string film = Path.GetFullPath(args[at + 1]), package = Path.GetFullPath(args[at + 2]), piece = args[at + 3];
        var stops = args[at + 4].Split(',').Select(s => s.Split(':', 2)).Select(s => (Manual: int.Parse(s[0]), Name: s[1].Trim())).ToList();
        double seconds = Option("--secondi") is { } most ? double.Parse(most, System.Globalization.CultureInfo.InvariantCulture) : double.MaxValue;
        const int width = 1920, height = 1080;
        PlayerSettings.ReadOnly = LibraryPrefs.ReadOnly = true;
        L.Use(Option("--lingua") ?? "it");
        AppInfo.VersionHidden = true;

        string folder = Path.GetDirectoryName(package)!;
        var settings = new PlayerSettings { PackagesFolder = folder, LibraryFolders = [folder], Driver = AudioDriver.WasapiShared };
        settings.KeepLoad(package, settings.LoadFor(package).Copy() with { Chosen = true });
        var view = settings.ViewFor(await Task.Run(() => OrganSession.OrganFileOf(package)));
        view.Themed = view.ConsoleSpecial = true;   // the set, not the console of the organ itself
        view.SpecialSetName = Option("--speciale") ?? SpecialSet.All[0].Name;
        if (Option("--pomelli") is { } knobs) view.ThemeName = knobs;
        view.StopLettering = Option("--carattere");
        view.RedInitial = args.Contains("--iniziale") ? true : null;

        if (await Task.Run(Ffmpeg.Find) is not { } ffmpeg) { Console.WriteLine("ERRORE: FFmpeg non c'è"); return 2; }
        var window = new MainWindow(settings)
        {
            WindowState = WindowState.Normal, Width = width, Height = height, ShowInTaskbar = false, ShowActivated = false,
            WindowStartupLocation = WindowStartupLocation.Manual, Position = new PixelPoint(-6000, -6000), WindowDecorations = global::Avalonia.Controls.WindowDecorations.None,
        };
        window._newSession = () => new OrganSession(touchUserFiles: false, settings);
        window.Show();
        await Task.Delay(6000);   // the card's picture is drawn in the background

        string silent = Path.ChangeExtension(film, ".muto.mp4"), wav = Path.ChangeExtension(film, ".wav");
        using var video = new VideoRecorder(silent, width, height, RecordingSession.VideoFps, ffmpeg);
        var clock = Stopwatch.StartNew();
        var moments = new List<string>();
        void Moment(string what)
        {
            moments.Add(string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{clock.Elapsed.TotalSeconds:0.00}\t{what}"));
            Console.WriteLine(moments[^1]);
        }
        var grabber = new Controls.WindowFrameGrabber(() => window._host, video, width, height);
        Moment("libreria");
        await Task.Delay(2500);
        window.Choose(package);
        Moment("organo scelto");
        await Task.Delay(3000);
        Moment("carica");
        await window.LoadOrganAsync(package, fitChecked: true);
        var clockLimit = Stopwatch.StartNew();
        while (window._console == null && clockLimit.Elapsed.TotalSeconds < 30) await Task.Delay(50);
        if (window._session is not { Organ: { } organ, Engine: { } engine } session || window._console == null)
        {
            grabber.Dispose();
            Console.WriteLine("ERRORE: l'organo non si è aperto, o l'audio non è partito: " + window._session?.AudioError);
            return 2;
        }
        session.Recording.Audio.Start(engine.SampleRate, wav);
        Moment("console");
        await Task.Delay(3000);

        var drawn = new List<Ripieno.Player.Engine.Model.Drawstop>();
        foreach (var (manual, name) in stops)
        {
            // A stop of the keyboard, or one of its couplers («Unione II-I»)
            Ripieno.Player.Engine.Model.Drawstop? stop = manual >= organ.Manuals.Count ? null
                : organ.Manuals[manual].Stops.Where(s => !s.IsNoise).Concat<Ripieno.Player.Engine.Model.Drawstop>(organ.Manuals[manual].Couplers)
                    .FirstOrDefault(s => s.Name.StartsWith(name, StringComparison.OrdinalIgnoreCase));
            if (stop == null) { grabber.Dispose(); Console.WriteLine($"ERRORE: registro «{name}» non trovato sulla tastiera {manual}"); return 2; }
            session.Do(_ => stop.Engage(true));
            drawn.Add(stop);
            Moment("tirato " + stop.Name);
            await Task.Delay(800);
        }
        await Task.Delay(700);
        // Loaded and started as the console's bar does: a canto gives the hands and the feet their own keyboards (22 Dec
        // 2026: opened as a plain MIDI file the right hand went to the pedalboard and only part of the piece sounded)
        bool hymn = SongBarLogic.Load(session, piece, 1).Hymn;
        if (hymn) Moment("tastiere " + string.Join(" · ", session.HymnKeyboards));
        SongBarLogic.Start(session, hymn);
        Moment("brano");
        double started = clock.Elapsed.TotalSeconds;
        bool Playing() => session.Hymn is { } h ? h.Playing : session.Song is { Playing: true };
        while (Playing() && clock.Elapsed.TotalSeconds - started < seconds) await Task.Delay(100);
        if (Playing()) SongBarLogic.Stop(session);
        Moment("fine brano");
        await Task.Delay(4500);
        foreach (var stop in Enumerable.Reverse(drawn))
        {
            session.Do(_ => stop.Engage(false));
            await Task.Delay(250);
        }
        await Task.Delay(1500);
        Moment("fine");

        double length = clock.Elapsed.TotalSeconds;
        var audio = session.Recording.Audio;
        audio.Stop();
        grabber.Dispose();
        bool made = await Task.Run(() => video.Finish(null, length));
        Console.WriteLine(string.Create(System.Globalization.CultureInfo.InvariantCulture,
            $"film {(made ? "ok" : "ERRORE " + video.Failure?.Message)}, {length:0.0} s, fotogrammi saltati {video.FramesSkipped}, picco {audio.PeakDb:0.0} dB, saturati {audio.ClippedSamples}"));
        File.WriteAllLines(Path.ChangeExtension(film, ".txt"), moments);
        session.Unload();
        return made ? 0 : 1;
    }
}
