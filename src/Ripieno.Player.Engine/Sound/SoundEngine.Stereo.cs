using Ripieno.Core.Audio;
using Ripieno.Player.Engine.Samples;

namespace Ripieno.Player.Engine.Sound;

// Simulated stereo «with the room» for mono samples (StereoPlaces): each pipe gets a place and, for each side, the
// gain that keeps its loudness whatever the place's tail does to its harmonics. Worked out off the audio path, once
// per organ and again when the width or the tuning changes; the native engine does the rest (places.rs).
public sealed partial class SoundEngine
{
    /// <summary>
    /// Mono samples get the simulated stereo with the room (places, delay between the sides, a tail per side) instead
    /// of the plain pan of <see cref="SimulatedStereo"/>; <see cref="SimulatedStereoWidth"/> spreads the places.
    /// </summary>
    public bool SimulatedStereoRoom { get; set; }

    /// <summary>Pipes that have a place and a level of their own right now (0 while it is being worked out, or off).</summary>
    public int StereoRoomPipes => _blockSeats?.Place.Count(p => p != 0) ?? 0;

    private sealed class Seats
    {
        public required OrganSound Organ;
        public required float Width, Cents;
        public required float[] Temperament;
        /// <summary>The steady tones of each pipe's sample (Hz in the file, power): what does not change with the settings.</summary>
        public required (double[] Hz, double[] Power)?[] Tones;
        /// <summary>0 = no place (stereo sample, noise), else 1 + the place.</summary>
        public required byte[] Place;
        public required float[] Left, Right;
    }

    private Seats? _seats, _blockSeats;
    private Task? _seating;
    private nint _places;

    /// <summary>Control side, every block: the seats in use, and new ones asked for when the organ, the width or the tuning changed.</summary>
    private void UpdateSeats(OrganSound organ)
    {
        float width = Math.Clamp(SimulatedStereoWidth, 0f, 1f);
        var seats = Volatile.Read(ref _seats);
        bool mine = seats != null && ReferenceEquals(seats.Organ, organ);
        _blockSeats = SimulatedStereoRoom && width > 0f && mine && Volatile.Read(ref _places) != 0 ? seats : null;
        if (!SimulatedStereoRoom || width == 0f || _seating is { IsCompleted: false }) return;
        var temperament = Volatile.Read(ref _temperament);
        float cents = _appliedPitchCents;
        if (mine && seats!.Width == width && seats.Cents == cents && ReferenceEquals(seats.Temperament, temperament)) return;
        StartSeating(organ, width, cents, temperament, mine ? seats!.Tones : null);
    }

    /// <summary>Apart from <see cref="UpdateSeats"/>: what the task captures is allocated only when one starts (a block may not allocate).</summary>
    private void StartSeating(OrganSound organ, float width, float cents, float[] temperament, (double[] Hz, double[] Power)?[]? tones)
    {
        int rate = SampleRate;
        _seating = Task.Run(() =>
        {
            Seats made;
            try
            {
                if (Volatile.Read(ref _places) == 0) Volatile.Write(ref _places, NativeAudio.NewPlaces(rate));
                made = MakeSeats(organ, width, cents, temperament, tones, rate);
            }
            catch (Exception)
            {
                // Nothing to seat by (no DLL in a test, a sample gone): the plain pan goes on, and this is not tried at every block
                made = new Seats { Organ = organ, Width = width, Cents = cents, Temperament = temperament, Tones = [], Place = [], Left = [], Right = [] };
            }
            Volatile.Write(ref _seats, made);
        });
    }

    /// <summary>The seats being worked out, awaited (tests and offline renders: the first blocks would otherwise use the plain pan).</summary>
    public void WaitForStereoRoom() => _seating?.Wait();

    private void FreePlaces()
    {
        try { _seating?.Wait(); } catch (AggregateException) { }
        nint places = Interlocked.Exchange(ref _places, 0);
        if (places != 0) NativeAudio.ripieno_places_free(places);
    }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<int, (int Late, (int Delay, float Gain)[] Tail)[]> Sides = new();

    /// <summary>Late and tail of every place and side at a sample rate (place * 2 + side).</summary>
    internal static (int Late, (int Delay, float Gain)[] Tail)[] PlaceSides(int rate) => Sides.GetOrAdd(rate, r =>
        Enumerable.Range(0, StereoPlaces.Count * 2).Select(k => (StereoPlaces.Late(k / 2, k % 2, r), StereoPlaces.Tail(k / 2, k % 2, r))).ToArray());

    private static Seats MakeSeats(OrganSound organ, float width, float cents, float[] temperament, (double[] Hz, double[] Power)?[]? tones, int rate)
    {
        int n = organ.Pipes.Length;
        var sides = PlaceSides(rate);
        var pans = Enumerable.Range(0, StereoPlaces.Count).Select(StereoPlaces.Pan).ToArray();
        if (tones == null)
        {
            var found = tones = new (double[], double[])?[n];
            Parallel.For(0, n, () => new Fft(TonesWindow), (p, _, fft) =>
            {
                if (organ.Pipes[p] is { NoiseKind: Ripieno.Core.Models.Go.GoNoiseKind.None, Attacks.Length: > 0 } pipe) found[p] = Tones(pipe.Attacks[0].Sample, fft);
                return fft;
            }, _ => { });
        }
        var seats = new Seats { Organ = organ, Width = width, Cents = cents, Temperament = temperament, Tones = tones, Place = new byte[n], Left = new float[n], Right = new float[n] };
        Parallel.For(0, n, p =>
        {
            if (organ.Pipes[p] is not { } pipe || tones[p] is not { } t) return;
            double pipeCents = pipe.PitchCents + cents;
            if (temperament.Length == 12 && pipe.AcceptsRetuning) pipeCents += temperament[((pipe.MidiKey % 12) + 12) % 12];
            double ratio = Math.Pow(2, pipeCents / 1200.0);
            var hz = t.Hz.Select(f => f * ratio).ToArray();
            int place = StereoPlaces.Of(SimulatedStereo.PanOf(pipe) * width);
            seats.Place[p] = (byte)(place + 1);
            seats.Left[p] = (float)(pans[place][0] * StereoPlaces.Trim(sides[place * 2].Late, sides[place * 2].Tail, hz, t.Power, rate));
            seats.Right[p] = (float)(pans[place][1] * StereoPlaces.Trim(sides[place * 2 + 1].Late, sides[place * 2 + 1].Tail, hz, t.Power, rate));
        });
        return seats;
    }

    private const int TonesWindow = 16384, MostTones = 24;

    /// <summary>
    /// The strongest steady tones of a mono sample, from the part always in memory (the loop when it is there, else the
    /// end of the start): frequency in the file's own time, to a fraction of a Hz, and power. Null = not a mono sample,
    /// or too short to tell.
    /// </summary>
    private static (double[] Hz, double[] Power)? Tones(SampleData sample, Fft fft)
    {
        if (sample.Channels != 1) return null;
        var data = sample.HeadData;
        int size = fft.Size;
        if (data.Length < size) return null;
        int start = sample.Loops.Count > 0 ? Math.Clamp(sample.Loops[0].Start, 0, data.Length - size) : data.Length - size;
        var re = new float[size];
        var im = new float[size];
        for (int i = 0; i < size; i++) re[i] = data[start + i] * (float)(0.5 - 0.5 * Math.Cos(2 * Math.PI * i / size));
        fft.Forward(re, im);
        int half = size / 2;
        var power = new double[half];
        double top = 0;
        for (int k = 1; k < half; k++) top = Math.Max(top, power[k] = re[k] * (double)re[k] + im[k] * (double)im[k]);
        if (top <= 0) return null;
        var peaks = new List<(double Hz, double Power)>();
        for (int k = 2; k < half - 1; k++)
        {
            if (power[k] < top * 1e-4 || power[k] < power[k - 1] || power[k] <= power[k + 1]) continue;
            // The top of the peak between the bins, on the logarithm of the three around it
            double a = Math.Log(power[k - 1] + 1e-30), b = Math.Log(power[k]), c = Math.Log(power[k + 1] + 1e-30);
            double shift = a - 2 * b + c < 0 ? Math.Clamp(0.5 * (a - c) / (a - 2 * b + c), -0.5, 0.5) : 0;
            peaks.Add(((k + shift) * sample.SampleRate / size, power[k]));
        }
        var strongest = peaks.OrderByDescending(p => p.Power).Take(MostTones).ToArray();
        return strongest.Length == 0 ? null : (strongest.Select(p => p.Hz).ToArray(), strongest.Select(p => p.Power).ToArray());
    }
}
