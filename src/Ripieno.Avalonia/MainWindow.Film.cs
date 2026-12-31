using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Ripieno.Player;
using Ripieno.Player.Services;
using Ripieno.Player.Themes;
using Ripieno.Player.Views;

namespace Ripieno.Avalonia;

/// <summary>
/// A demonstration film of one organ (22 Dec 2026, user: «avvii la cache… e suoni un brano ma che se vede tutto»): the real
/// window, away from the screen, taken from the library to the end of a piece as an organist would, and filmed by the same
/// grabber and recorder as «Registra» (<see cref="RecordingSession"/> owns the ordinary takes). The user's settings are neither read nor written.
///   Ripieno.exe --filma &lt;film.mp4&gt; &lt;pacchetto.ripienoCache&gt; &lt;brano&gt; "&lt;tastiera&gt;:&lt;registro&gt;,&lt;tastiera&gt;:&lt;registro&gt;…" [--speciale "&lt;tema&gt;" | --prospettiva "&lt;legno&gt;" | --tre-d "&lt;tema 3D&gt;"] [--pomelli "&lt;tema dei registri&gt;"] [--carattere Oswald] [--iniziale] [--lingua en] [--secondi N]
/// In place of the stops, a file «….json»: a guided film, the mouse seen doing every step (MainWindow.Film.Guided.cs).
/// Guided with --memoria "&lt;tastiera&gt;:&lt;registro&gt;,…": the film begins on the console, the organ loaded before the camera, these stops kept in memory 1 and all put in.
/// With --schermo the window stands on the screen, over everything, and the pictures are the screen's own (ScreenFrames): as smooth as when it is played, but the PC is taken.
/// With --mouse-grande a guided film has a larger arrow with a halo, and shows the shoe or the button of the MIDI console while a step «midi» moves it.
/// Keyboard 0 = pedal; a stop or a coupler is the beginning of its name. Beside the film: the sound alone (.wav) and its moments (.txt).
/// </summary>
public sealed partial class MainWindow
{
    /// <summary>How the session of the window is made: with the user's settings, or the film's own.</summary>
    private Func<OrganSession> _newSession = () => new OrganSession();

    /// <summary>The film records the sound by itself: «Registra» must not look as if the organist were recording.</summary>
    private bool _filming;

    internal static async Task<int> Film(string[] args)
    {
        string? Option(string name) => Array.IndexOf(args, name) is >= 0 and var i && i + 1 < args.Length ? args[i + 1] : null;
        int at = Array.IndexOf(args, "--filma");
        string film = Path.GetFullPath(args[at + 1]), package = Path.GetFullPath(args[at + 2]), piece = args[at + 3];
        var guide = args[at + 4].EndsWith(".json", StringComparison.OrdinalIgnoreCase) ? FilmGuide.Read(args[at + 4]) : null;
        var stops = guide != null ? [] : Stops(args[at + 4]);
        double seconds = Option("--secondi") is { } most ? double.Parse(most, System.Globalization.CultureInfo.InvariantCulture) : double.MaxValue;
        List<(int Manual, string Name)> Stops(string list) => [.. list.Split(',').Select(s => s.Split(':', 2)).Select(s => (int.Parse(s[0]), s[1].Trim()))];
        string? memory = Option("--memoria");
        const int width = 1920, height = 1080;
        PlayerSettings.ReadOnly = LibraryPrefs.ReadOnly = true;
        // The Liturgia of a film begins with no repertoire: the user's own (the parish's songs) are never seen nor written
        RepertoireStore.Folder = Path.Combine(Path.GetDirectoryName(film)!, "repertori");
        // Nor the memories of the stops: every film begins with all of them empty (24 Dec 2026, video 13)
        CombinationStore.Folder = Path.Combine(Path.GetDirectoryName(film)!, "memorie del film");
        foreach (string made in new[] { RepertoireStore.Folder, CombinationStore.Folder })
            if (Directory.Exists(made)) Directory.Delete(made, true);   // only ever made by a film
        L.Use(Option("--lingua") ?? "it");
        AppInfo.VersionHidden = true;
        AudioOutput.Filmed = L.Pick("Altoparlanti (USB Audio)", "Speakers (USB Audio)");   // no card: nothing heard while filming

        string folder = Path.GetDirectoryName(package)!;
        var settings = new PlayerSettings { PackagesFolder = folder, LibraryFolders = [folder], Driver = AudioDriver.WasapiShared };
        // A guided film: nothing chosen before, as an organ just imported, on its own console, the pieces from the piece's folder
        if (guide != null)
        {
            settings.SongsFolder = Path.GetDirectoryName(Path.GetFullPath(piece));
            // What the pages say of the recordings is a folder of the film's library; the metronome is heard in the film
            settings.Recording.Folder = Path.Combine(Ripieno.Core.Io.Disk.RootOf(settings.SongsFolder), L.Pick("Registrazioni", "Recordings"));
            settings.Metronome.IncludeInRecording = true;
        }
        if (guide == null || memory != null)
        {
            settings.KeepLoad(package, settings.LoadFor(package).Copy() with { Chosen = true });
            var view = settings.ViewFor(await Task.Run(() => OrganSession.OrganFileOf(package)));
            // A theme, not the console of the organ itself: a special set, or with --sfondo and --tastiere a themed console
            // or a kit in perspective (--prospettiva), or the 3D organ (--tre-d), called by the name of their wood
            string? kit = Option("--prospettiva"), solid = Option("--tre-d");
            ConsoleLookChoices.KeepMode(solid != null ? ConsoleMode.Solid3D : kit != null ? ConsoleMode.Perspective
                : Option("--sfondo") == null ? ConsoleMode.Special : ConsoleMode.Themed, view, hasOwn: false);
            if (kit != null) ConsoleLookChoices.KeepKit(kit, view);
            if (solid != null) view.Look3DName = solid;
            view.SpecialSetName = Option("--speciale") ?? SpecialSet.All[0].Name;
            view.GroundThemeName = Option("--sfondo");
            view.KeyboardThemeName = Option("--tastiere");
            view.PedalboardThemeName = Option("--pedaliera");
            if (Option("--pomelli") is { } knobs) view.ThemeName = knobs;
            view.StopLettering = Option("--carattere");
            view.RedInitial = args.Contains("--iniziale") ? true : null;
        }

        if (await Task.Run(Ffmpeg.Find) is not { } ffmpeg) { Console.WriteLine("ERRORE: FFmpeg non c'è"); return 2; }
        bool onScreen = args.Contains("--schermo") && OperatingSystem.IsWindows();
        var window = new MainWindow(settings)
        {
            WindowState = WindowState.Normal, Width = width, Height = height, ShowInTaskbar = false, ShowActivated = false,
            WindowStartupLocation = WindowStartupLocation.Manual, Position = onScreen ? default : new PixelPoint(-6000, -6000), Topmost = onScreen, WindowDecorations = global::Avalonia.Controls.WindowDecorations.None,
        };
        window._newSession = () => new OrganSession(touchUserFiles: false, settings);
        window._filming = true;
        window.Closing += (_, e) => Console.WriteLine($"finestra del film chiusa da fuori: {e.CloseReason}, dal programma {e.IsProgrammatic}");
        window.Show();
        await Task.Delay(6000);   // the card's picture is drawn in the background

        // The organ is ready before the camera starts (24 Dec 2026, user: «parti a registrare dalla pagina della console senza registri»)
        if (memory != null)
        {
            await window.LoadOrganAsync(package, fitChecked: true);
            for (var wait = Stopwatch.StartNew(); window._console == null && wait.Elapsed.TotalSeconds < 60;) await Task.Delay(50);
            if (window._session is not { Organ: { } loaded } ready || window._console == null) { Console.WriteLine("ERRORE: l'organo non si è aperto: " + window._session?.AudioError); return 2; }
            foreach (var (manual, name) in Stops(memory))
            {
                if (FilmStop(loaded, manual, name) is not { } stop) { Console.WriteLine($"ERRORE: registro «{name}» non trovato sulla tastiera {manual}"); return 2; }
                Console.WriteLine($"memoria 1: {manual} {stop.Name}");
                ready.Do(_ => stop.Engage(true));
            }
            // As the bar does: Set, 1, «Annulla gen.»
            ready.Do(o => { o.SetMode = true; o.SetterGenerals.Push(1); o.GeneralCancel(); });
            await Task.Delay(6000);   // the pages are drawn, the voices of the stops tried are gone
        }

        string silent = Path.ChangeExtension(film, ".muto.mp4"), wav = Path.ChangeExtension(film, ".wav");
        // Guided: the whole window with its layers, so the boxes and the panels over the page are filmed too, and the pointer drawn on top
        var hand = guide != null ? new FilmHand(window) { Large = args.Contains("--mouse-grande") } : null;
        hand?.Alone();
        if (onScreen && window.RenderScaling != 1) { Console.WriteLine($"ERRORE: con --schermo lo schermo deve essere al 100 %, è al {window.RenderScaling * 100:0} %"); return 2; }
        if (onScreen) hand?.Show();
        using var screen = onScreen ? await Controls.ScreenFrames.Start(silent, width, height, ffmpeg) : null;
        if (onScreen && screen == null) return 2;
        using var video = onScreen ? null : new VideoRecorder(silent, width, height, RecordingSession.VideoFps, ffmpeg);
        var clock = Stopwatch.StartNew();
        var moments = new List<string>();
        void Moment(string what)
        {
            moments.Add(string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{clock.Elapsed.TotalSeconds:0.00}\t{what}"));
            Console.WriteLine(moments[^1]);
        }
        Controls.IFilmPictures grabber = screen != null ? screen : new Controls.WindowFrameGrabber(() => guide != null ? window.FindDescendantOfType<global::Avalonia.Controls.Primitives.VisualLayerManager>() ?? window.Content as Visual : window._host, video!, width, height, hand == null ? null : hand.Draw);
        Moment("libreria");
        if (guide != null)
        {
            string? wrong = await window.PlayGuide(guide, hand!, piece, wav, Moment);
            if (wrong == null) return await End(window._session!);
            grabber.Dispose();
            Console.WriteLine("ERRORE: " + wrong);
            return 2;
        }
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
            Console.WriteLine("ERRORE: l'organo non si è aperto: " + window._session?.AudioError);
            return 2;
        }
        session.Recording.Audio.Start(engine.SampleRate, wav);
        Moment("console");
        await Task.Delay(3000);

        var drawn = new List<Ripieno.Player.Engine.Model.Drawstop>();
        foreach (var (manual, name) in stops)
        {
            // A stop of the keyboard, or one of its couplers («Unione II-I»)
            var stop = FilmStop(organ, manual, name);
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
        return await End(session);

        async Task<int> End(OrganSession session)
        {
            double length = clock.Elapsed.TotalSeconds;
            var audio = session.Recording.Audio;
            audio.Stop();
            string? wrong = screen == null ? null : await Task.Run(screen.Finish);
            grabber.Dispose();
            if (video != null && !await Task.Run(() => video.Finish(null, length))) wrong = video.Failure?.Message ?? "";
            bool made = wrong == null;
            Console.WriteLine(string.Create(System.Globalization.CultureInfo.InvariantCulture,
                $"film {(made ? "ok" : "ERRORE " + wrong)}, {length:0.0} s, immagini al secondo {grabber.FramesPerSecond:0.0} di {RecordingSession.VideoFps} (la più lunga ferma {grabber.LongestWait:0.00} s), fotogrammi saltati {video?.FramesSkipped ?? 0}, picco {audio.PeakDb:0.0} dB, saturati {audio.ClippedSamples}, mouse del PC ignorato {hand?.Ignored ?? 0} volte"));
            File.WriteAllLines(Path.ChangeExtension(film, ".txt"), moments);
            session.Unload();
            return made ? 0 : 1;
        }
    }

    /// <summary>A stop of a keyboard (0 = pedal), or one of its couplers, by the beginning of its name.</summary>
    private static Ripieno.Player.Engine.Model.Drawstop? FilmStop(Ripieno.Player.Engine.Model.OrganController organ, int manual, string name) =>
        manual >= organ.Manuals.Count ? null
            : organ.Manuals[manual].Stops.Where(s => !s.IsNoise).Concat<Ripieno.Player.Engine.Model.Drawstop>(organ.Manuals[manual].Couplers)
                .FirstOrDefault(s => s.Name.StartsWith(name, StringComparison.OrdinalIgnoreCase));
}
