using System.Diagnostics;
using System.Globalization;
using Ripieno.Core.Io;

namespace Ripieno.OrganCheck;

/// <summary>
/// What a voice costs, measured while <see cref="PerfCheck"/> plays (27 Dec 2026, user: «serve di vedere bene il carico
/// per voce»; on the laptop the figure was a guess from two readings of the whole program). Three things no other
/// measure gives together: the processor time the whole process really took (every mixing thread, the decoders), the
/// voices that sounded frame by frame, and the speed the processor was going at meanwhile (<see cref="ProcessorClock"/>
/// = owner), so nanoseconds become cycles and two PCs, or one PC at two speeds, can be compared.
/// </summary>
internal sealed class VoiceCost
{
    /// <summary>The result of one run. Nanoseconds and cycles are per voice and per frame.</summary>
    public sealed record Result(double CoresUsed, double VoicesMean, double NotesMean, double BlockNs, double ProcessorNs,
        int ClockMin, int ClockMean, int ClockMax, int ClockTop, double Cycles, int Threads);

    private readonly Process _process = Process.GetCurrentProcess();
    private readonly TimeSpan _processor0;
    private readonly long _start = Stopwatch.GetTimestamp();
    private readonly Thread _watch;
    private volatile bool _stop;
    private long _voices, _notes, _frames, _spinTicks;
    private double _blockMicros;
    private long _clockSum, _clockLooks;
    private int _clockMin = int.MaxValue, _clockMax, _clockTop, _threads;

    public VoiceCost()
    {
        _process.Refresh();
        _processor0 = _process.TotalProcessorTime;
        // The clock twice a second, from a thread of its own below the others: reading it must not cost the card a block
        _watch = new Thread(() =>
        {
            while (!_stop)
            {
                if (ProcessorClock.Now() is { } now)
                {
                    _clockSum += now.CurrentMhz;
                    _clockLooks++;
                    _clockMin = Math.Min(_clockMin, now.CurrentMhz);
                    _clockMax = Math.Max(_clockMax, now.CurrentMhz);
                    _clockTop = now.MaxMhz;
                }
                Thread.Sleep(500);
            }
        }) { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = "velocita' del processore" };
        _watch.Start();
    }

    /// <summary>
    /// The voices and the notes that sound, the threads that mixed and how long a block takes, for the
    /// <paramref name="frames"/> the engine played since the last look (at its own rate). By the frames, not once a period: when the blocks are late the
    /// engine plays fewer than the clock says, the keys of several chords reach it together and it goes on playing
    /// after the last look by the clock, so a voice seemed to cost less than half (laptop, 28 Dec 2026: 20 ns said, 50 true).
    /// </summary>
    public void Look(int voices, int notes, int threads, long frames, double blockMicros)
    {
        if (frames <= 0) return;
        _voices += voices * frames;
        _notes += notes * frames;
        _frames += frames;
        _blockMicros += blockMicros * frames;
        _threads = Math.Max(_threads, threads);
    }

    /// <summary>Time this program spun waiting for the next block: its own, not the engine's, taken off the processor time.</summary>
    public void Spun(long stopwatchTicks) => _spinTicks += stopwatchTicks;

    /// <summary><paramref name="blockFrames"/> = the frames of the engine in one block of the card.</summary>
    public Result Stop(double blockFrames)
    {
        _stop = true;
        _watch.Join();
        double seconds = (Stopwatch.GetTimestamp() - _start) / (double)Stopwatch.Frequency;
        _process.Refresh();
        double processor = (_process.TotalProcessorTime - _processor0).TotalSeconds - _spinTicks / (double)Stopwatch.Frequency;
        double voices = _frames == 0 ? 0 : (double)_voices / _frames, notes = _frames == 0 ? 0 : (double)_notes / _frames;
        // The frames really played, not the seconds gone by: on a PC that cannot keep up the blocks take longer than their
        // sound, and by the clock a voice seemed to cost a third of what it did (laptop, 27 Dec 2026: 18.7 ns said, 50 true)
        double voiceFrames = _voices, meanBlockMicros = _frames == 0 ? 0 : _blockMicros / _frames;
        double processorNs = voiceFrames <= 0 ? 0 : processor * 1e9 / voiceFrames;
        int mean = _clockLooks == 0 ? 0 : (int)(_clockSum / _clockLooks);
        // Windows says the nominal speed, not the true one (seen on an i7-12700T: «1400 of 1400» while it ran near 4000,
        // and its count of cycles is nanoseconds by that same figure): there no cycles are given, only nanoseconds.
        bool trueClock = mean > 0 && !OperatingSystem.IsWindows();
        return new Result(processor / seconds, voices, notes, voices <= 0 ? 0 : meanBlockMicros * 1000 / (voices * blockFrames), processorNs,
            trueClock ? _clockMin : 0, trueClock ? mean : 0, trueClock ? _clockMax : 0, _clockTop, trueClock ? processorNs * mean / 1000 : 0, _threads);
    }

    public static string Header => "| buffer | fili | voci medie (note) | processore usato | ns per voce e campione (processore) | ns per voce e campione (durata del blocco) | velocità del processore MHz min/media/max (può dare) | cicli per voce e campione |";

    public static string Row(int frames, Result r) => string.Format(CultureInfo.InvariantCulture,
        "| {0} | {1} | {2:0} ({3:0}) | {4:0} % di un processore | {5:0.0} | {6:0.0} | {7} | {8} |",
        frames, r.Threads, r.VoicesMean, r.NotesMean, r.CoresUsed * 100, r.ProcessorNs, r.BlockNs,
        r.ClockMean == 0 ? "non si legge (Windows dà quella di targa)" : string.Create(CultureInfo.InvariantCulture, $"{r.ClockMin}/{r.ClockMean}/{r.ClockMax} ({r.ClockTop})"),
        r.Cycles <= 0 ? "-" : r.Cycles.ToString("0", CultureInfo.InvariantCulture));

    /// <summary>How to read the table, said once under it.</summary>
    public static IEnumerable<string> Notes =>
    [
        "",
        "Come leggere il costo per voce: «processore» = tempo di processore di TUTTO il programma (ogni filo che mescola, i decodificatori, il lato di controllo;",
        "tolta l'attesa della prova stessa) diviso per voci x campioni: comprende i fili che girano a vuoto aspettando gli altri, e due fili sullo stesso nucleo",
        "(hyperthreading) contano come due. «Durata del blocco» = quanto dura il blocco diviso per le stesse voci: con `--threads 1` è il costo puro di una voce,",
        "con più fili scende perché il lavoro è diviso. I cicli (ns del processore per la velocità media, letta due volte al secondo) confrontano due PC,",
        "o lo stesso PC frenato e no; su Windows non si danno: la velocità che Windows dichiara è quella di targa, non quella vera.",
        "Le voci contano anche code di rilascio e rumori; le note sono le voci che non sono rumori.",
    ];
}
