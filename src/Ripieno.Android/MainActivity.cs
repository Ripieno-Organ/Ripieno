using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Graphics;
using Android.OS;
using Android.Views;
using Android.Widget;
using Path = System.IO.Path;
using Phone = Android.OS.Build;

namespace Ripieno.Android;

/// <summary>The one screen of the trial: the pieces, play and stop, the stops, and what the phone makes of it in numbers.</summary>
[Activity(Label = "Ripieno", MainLauncher = true, Exported = true, LaunchMode = LaunchMode.SingleTask,
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.ScreenLayout | ConfigChanges.KeyboardHidden | ConfigChanges.UiMode)]
public sealed class MainActivity : Activity
{
    private static readonly Color Ground = Color.Rgb(0x24, 0x1A, 0x14), Ink = Color.Rgb(0xF3, 0xE9, 0xD8), Gold = Color.Rgb(0xD9, 0xB3, 0x6A), Dim = Color.Rgb(0xB8, 0xA8, 0x92);

    private static Task<LightOrgan>? s_loading;
    private static string s_step = "";

    private TextView _title = null!, _state = null!, _numbers = null!;
    private Button _stop = null!, _hard = null!, _stops = null!, _pace = null!, _share = null!;
    private ListView _list = null!;
    private EditText _search = null!;
    private readonly Handler _timer = new(Looper.MainLooper!);
    private List<string> _shown = [];
    private bool _ready, _visible;

    protected override void OnCreate(Bundle? saved)
    {
        base.OnCreate(saved);
        Window!.AddFlags(WindowManagerFlags.KeepScreenOn);
        VolumeControlStream = global::Android.Media.Stream.Music;
        SetContentView(Build());
        s_loading ??= Task.Run(() => LightOrgan.Current = LightOrgan.Load(ApplicationContext!, step => s_step = step));
    }

    private View Build()
    {
        int gap = Px(10);
        var page = new LinearLayout(this) { Orientation = Orientation.Vertical };
        page.SetBackgroundColor(Ground);
        page.SetPadding(gap, gap, gap, gap);
        page.SetFitsSystemWindows(true);
        _title = Text(20, Gold); _title.Text = "Ripieno";
        _state = Text(16, Ink);
        _numbers = Text(12, Dim);
        page.AddView(_title);
        page.AddView(_state);

        var row = new LinearLayout(this);
        _stop = Press("Ferma", () => LightOrgan.Current?.StopPlaying());
        _stops = Press("Registri", ChooseStops);
        _hard = Press("Prova pesante", () => LightOrgan.Current?.PlayHard());
        foreach (var b in new[] { _stop, _stops, _hard }) row.AddView(b, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1));
        page.AddView(row);
        var row2 = new LinearLayout(this);
        _pace = Press("", () => { if (LightOrgan.Current is { } o) { o.StopPlaying(); o.OpenCard(!o.Quick); } });
        _share = Press("Manda le misure", Share);
        foreach (var b in new[] { _pace, _share }) row2.AddView(b, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1));
        page.AddView(row2);

        var volume = new SeekBar(this) { Max = 100, Progress = 50, ContentDescription = "Volume dell'organo" };
        // 0..100 = -36..+12 dB around the player's usual -12 dB
        volume.ProgressChanged += (_, e) => { if (LightOrgan.Current is { } o) o.Volume = 0.25f * MathF.Pow(10, (e.Progress - 50) * 0.24f / 20 * (e.Progress < 50 ? 3 : 1)); };
        page.AddView(volume, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, Px(40)));

        _search = new EditText(this) { Hint = "Cerca un brano" };
        _search.SetTextColor(Ink);
        _search.SetHintTextColor(Dim);
        _search.SetSingleLine(true);
        _search.TextChanged += (_, _) => Fill();
        page.AddView(_search);
        _list = new ListView(this);
        _list.ItemClick += (_, e) => Start(_shown[e.Position]);
        page.AddView(_list, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, 0, 1));
        page.AddView(_numbers);
        Enable(false);
        return page;
    }

    private int Px(int dp) => (int)(dp * Resources!.DisplayMetrics!.Density);

    private TextView Text(int size, Color color)
    {
        var t = new TextView(this) { TextSize = size };
        t.SetTextColor(color);
        t.SetPadding(0, Px(2), 0, Px(4));
        return t;
    }

    private Button Press(string text, Action done)
    {
        var b = new Button(this) { Text = text };
        b.SetAllCaps(false);
        b.SetTextColor(Gold);
        b.Click += (_, _) => done();
        return b;
    }

    private void Enable(bool on)
    {
        foreach (var b in new[] { _stop, _stops, _hard, _pace, _share }) b.Enabled = on;
        _search.Enabled = on;
    }

    private void Fill()
    {
        if (LightOrgan.Current is not { } o) return;
        var words = (_search.Text ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
        _shown = o.Pieces.Where(p => words.All(w => Path.GetFileName(p).Contains(w, StringComparison.CurrentCultureIgnoreCase))).ToList();
        _list.Adapter = new ArrayAdapter<string>(this, global::Android.Resource.Layout.SimpleListItem1, _shown.Select(p => Path.GetFileNameWithoutExtension(p)!).ToList());
    }

    private void Start(string piece)
    {
        try { LightOrgan.Current?.Play(piece); }
        catch (Exception ex) { Toast.MakeText(this, "Il brano non si legge: " + ex.Message, ToastLength.Long)!.Show(); }
    }

    private void ChooseStops()
    {
        if (LightOrgan.Current is not { } o) return;
        var stops = o.Stops.ToList();
        new AlertDialog.Builder(this)
            .SetTitle("Registri")!
            .SetMultiChoiceItems(stops.Select(s => $"{o.Organ.Manuals[s.Manual].Name}: {s.Stop.Name}").ToArray(), stops.Select(s => s.Stop.IsEngaged).ToArray(),
                (_, e) => { lock (o.Organ.Sync) stops[e.Which].Stop.Set(e.IsChecked); })!
            .SetPositiveButton("Chiudi", (_, _) => { })!
            .Show();
    }

    private void Share()
    {
        if (LightOrgan.Current is not { } o) return;
        string text = $"Ripieno {VersionText()} · {Phone.Manufacturer} {Phone.Model}, Android {Phone.VERSION.Release}, {System.Environment.ProcessorCount} core\n"
            + (File.Exists(o.LogFile) ? File.ReadAllText(o.LogFile) : "nessuna misura ancora");
        var send = new Intent(Intent.ActionSend);
        send.SetType("text/plain");
        send.PutExtra(Intent.ExtraText, text);
        StartActivity(Intent.CreateChooser(send, "Manda le misure"));
    }

    private string VersionText() => PackageManager!.GetPackageInfo(PackageName!, 0)!.VersionName ?? "";

    protected override void OnResume()
    {
        base.OnResume();
        _visible = true;
        Tick();
    }

    protected override void OnPause()
    {
        base.OnPause();
        _visible = false;
    }

    private void Tick()
    {
        if (!_visible) return;
        if (s_loading is { IsFaulted: true } failed) _state.Text = "L'organo non si carica: " + failed.Exception!.GetBaseException();
        else if (LightOrgan.Current is not { } o) _state.Text = s_step;
        else
        {
            if (!_ready)
            {
                _ready = true;
                _title.Text = o.Organ.Name + " · organo di Lars Palo";
                Enable(true);
                Fill();
            }
            o.Watch();
            _state.Text = o.Error ?? (o.Playing is { } piece ? $"{piece}\n{Time(o.Position)} di {Time(o.Length)}" : "Pronto: tocca un brano. " + o.Timing);
            _numbers.Text = o.Measures;
            _pace.Text = o.Quick ? "Risposta: veloce" : "Risposta: sicura";
        }
        _timer.PostDelayed(Tick, 250);
    }

    private static string Time(double s) => $"{(int)s / 60}:{(int)s % 60:00}";
}
