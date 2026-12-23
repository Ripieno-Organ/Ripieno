using Concentus;
using Concentus.Enums;

namespace Ripieno.Player.Engine.Samples;

/// <summary>
/// The release tail of a sample kept as Opus packets instead of PCM: the long, quiet part of a
/// recording that only plays once, from the key release on. The attack and the loops stay raw in
/// <see cref="SampleData.Data"/>; the tail follows from frame <see cref="RawFrames"/>.
/// The samples are fed to Opus as if they were 48 kHz whatever their real rate: the codec never
/// resamples, so pitch and length are untouched and only the band limit moves a little.
/// </summary>
public sealed class OpusTail
{
    /// <summary>Samples per Opus packet (20 ms at the 48 kHz Opus is told).</summary>
    public const int PacketFrames = 960;

    /// <summary>Raw frames kept before the compressed part, to start the tail without a splice (taps and codec warm-up).</summary>
    public const int Overlap = 4096;

    private const int CodecRate = 48000;
    private const int MaxPacketBytes = 4000;

    /// <summary>Frames [0, RawFrames) of the sample are in its raw Data; the tail covers [RawFrames, RawFrames + TailFrames).</summary>
    public int RawFrames { get; }
    public int TailFrames { get; }
    public int Channels { get; }

    /// <summary>Warm-up frames encoded (and thrown away on decoding) before the tail, taken from the raw end.</summary>
    private readonly int _primer;

    /// <summary>Decoder delay to skip at the start of the output.</summary>
    private readonly int _delay;

    private readonly byte[] _packets;
    private readonly int[] _offsets;   // packet i = _packets[_offsets[i] .. _offsets[i + 1]]

    /// <summary>The packets are <see cref="LosslessBlock"/>s, not Opus: the tail comes back exactly (and takes about half, not a tenth).</summary>
    public bool Lossless { get; }

    public int PacketCount => _offsets.Length - 1;
    public long MemoryBytes => _packets.Length + (long)_offsets.Length * sizeof(int);

    private OpusTail(int rawFrames, int tailFrames, int channels, int primer, int delay, byte[] packets, int[] offsets, bool lossless = false)
    {
        Lossless = lossless;
        RawFrames = rawFrames;
        TailFrames = tailFrames;
        Channels = channels;
        _primer = primer;
        _delay = delay;
        _packets = packets;
        _offsets = offsets;
    }

    /// <summary>First frame held by a voice's decoded buffer: the buffer starts <see cref="Overlap"/> frames before the tail.</summary>
    public int BufferBase => Math.Max(0, RawFrames - Overlap);

    /// <summary>Samples (interleaved) a decoded buffer needs: the overlap with the raw part plus the tail.</summary>
    public int BufferLength => (RawFrames - BufferBase + TailFrames) * Channels;

    /// <summary>Whether a sample can be split: mono or stereo, with a raw part long enough to prime the codec.</summary>
    public static bool CanEncode(int channels, int rawFrames) => channels is 1 or 2 && rawFrames >= Overlap;

    /// <summary>
    /// Encodes frames [<paramref name="rawFrames"/>, total) of an interleaved 16-bit signal; the frames before them
    /// prime the codec so the splice is continuous.
    /// </summary>
    /// <param name="bitrateKbps">Total bitrate, e.g. 192 for stereo.</param>
    public static OpusTail Encode(short[] pcm, int channels, int rawFrames, int bitrateKbps)
    {
        int total = pcm.Length / channels;
        int tailFrames = total - rawFrames;
        if (!CanEncode(channels, rawFrames) || tailFrames <= 0) throw new ArgumentException("Nothing to compress");

        var encoder = OpusCodecFactory.CreateEncoder(CodecRate, channels, OpusApplication.OPUS_APPLICATION_AUDIO);
        encoder.Bitrate = bitrateKbps * 1000;
        encoder.UseVBR = true;
        encoder.Complexity = 8;
        int delay = encoder.Lookahead;
        int primer = 2 * PacketFrames;

        // The signal fed to the encoder: primer, tail, then silence until the last packet is full and the delay is flushed
        int fed = primer + tailFrames + delay;
        int packets = (fed + PacketFrames - 1) / PacketFrames;
        var input = new short[packets * PacketFrames * channels];
        Array.Copy(pcm, (rawFrames - primer) * channels, input, 0, (primer + tailFrames) * channels);

        var bytes = new List<byte>(tailFrames / 8);
        var offsets = new int[packets + 1];
        var buffer = new byte[MaxPacketBytes];
        for (int p = 0; p < packets; p++)
        {
            int n = encoder.Encode(input.AsSpan(p * PacketFrames * channels, PacketFrames * channels), PacketFrames, buffer, buffer.Length);
            offsets[p] = bytes.Count;
            for (int i = 0; i < n; i++) bytes.Add(buffer[i]);
        }
        offsets[packets] = bytes.Count;
        return new OpusTail(rawFrames, tailFrames, channels, primer, delay, bytes.ToArray(), offsets);
    }

    /// <summary>
    /// Like <see cref="Encode"/> but lossless: blocks of <see cref="PacketFrames"/> frames in <see cref="LosslessBlock"/>,
    /// no priming and no codec delay, so the decoded tail is the original to the bit.
    /// </summary>
    public static OpusTail EncodeLossless(short[] pcm, int channels, int rawFrames)
    {
        int total = pcm.Length / channels;
        int tailFrames = total - rawFrames;
        if (!CanEncode(channels, rawFrames) || tailFrames <= 0) throw new ArgumentException("Nothing to compress");
        int packets = (tailFrames + PacketFrames - 1) / PacketFrames;
        var block = new short[PacketFrames * channels];
        var bytes = new List<byte>(tailFrames * channels);
        var offsets = new int[packets + 1];
        for (int p = 0; p < packets; p++)
        {
            int from = (rawFrames + p * PacketFrames) * channels, count = Math.Min(PacketFrames * channels, pcm.Length - from);
            Array.Clear(block);
            Array.Copy(pcm, from, block, 0, count);
            offsets[p] = bytes.Count;
            LosslessBlock.Encode(block, PacketFrames, channels, bytes);
        }
        offsets[packets] = bytes.Count;
        return new OpusTail(rawFrames, tailFrames, channels, 0, 0, bytes.ToArray(), offsets, lossless: true);
    }


    /// <summary>Serialises the tail exactly as encoded (used by the on-disk sample cache).</summary>
    internal void Write(BinaryWriter w)
    {
        w.Write(RawFrames);
        w.Write(TailFrames);
        w.Write(Channels);
        w.Write(Lossless ? -1 : _primer);   // -1 marks a lossless tail (an older reader refuses it: a cache miss, never a wrong sound)
        w.Write(_delay);
        w.Write(_offsets.Length);
        foreach (int o in _offsets) w.Write(o);
        w.Write(_packets.Length);
        w.Write(_packets);
    }

    /// <summary>Reads what <see cref="Write"/> wrote; throws <see cref="InvalidDataException"/> on anything inconsistent.</summary>
    internal static OpusTail Read(BinaryReader r)
    {
        int rawFrames = r.ReadInt32(), tailFrames = r.ReadInt32(), channels = r.ReadInt32(), primer = r.ReadInt32(), delay = r.ReadInt32();
        bool lossless = primer == -1;
        if (lossless) primer = 0;
        int offsetCount = r.ReadInt32();
        long remaining = r.BaseStream.Length - r.BaseStream.Position;
        if (rawFrames < 0 || tailFrames <= 0 || channels is not (1 or 2) || primer < 0 || delay < 0
            || offsetCount < 2 || (long)offsetCount * sizeof(int) > remaining)
            throw new InvalidDataException("Bad Opus tail header");
        var offsets = new int[offsetCount];
        for (int i = 0; i < offsetCount; i++) offsets[i] = r.ReadInt32();
        int length = r.ReadInt32();
        if (length < 0 || length > r.BaseStream.Length - r.BaseStream.Position || offsets[0] != 0 || offsets[^1] != length)
            throw new InvalidDataException("Bad Opus tail packets");
        for (int i = 1; i < offsets.Length; i++)
            if (offsets[i] < offsets[i - 1]) throw new InvalidDataException("Bad Opus tail offsets");
        var packets = r.ReadBytes(length);
        if (packets.Length != length) throw new InvalidDataException("Truncated Opus tail");
        return new OpusTail(rawFrames, tailFrames, channels, primer, delay, packets, offsets, lossless);
    }

    /// <summary>Makes a decoder for this tail's channel count (reuse it for tails of the same count: it holds big tables).</summary>
    public static IOpusDecoder CreateDecoder(int channels) => OpusCodecFactory.CreateDecoder(CodecRate, channels);

    /// <summary>Where a step-by-step decoding stands; one per tail being decoded.</summary>
    public struct Progress
    {
        public int Packet;
        public long Produced;
        public bool Started;
        public bool Done;
    }

    /// <summary>
    /// Decodes up to <paramref name="packets"/> more packets of the tail into <paramref name="buffer"/>, which starts at
    /// frame <see cref="BufferBase"/> of the sample: the first call copies the overlap from the end of the raw frames, the
    /// following ones continue where the last stopped. <paramref name="published"/> is told how many frames of the buffer
    /// are final. Stepping lets many tails take turns on the same threads, so none waits for the others to finish.
    /// </summary>
    /// <param name="raw">The sample's raw frames.</param>
    public void DecodeStep(IOpusDecoder decoder, short[] raw, short[] buffer, ref Progress progress, int packets, Action<int> published)
    {
        int ch = Channels;
        int overlap = RawFrames - BufferBase;
        if (!progress.Started)
        {
            Array.Copy(raw, BufferBase * ch, buffer, 0, overlap * ch);
            published(overlap);
            if (!Lossless) decoder.ResetState();
            progress.Started = true;
        }

        var pcm = new short[PacketFrames * ch];
        int skip = _delay + _primer;       // output frames before the tail's first frame
        for (int n = 0; n < packets && progress.Packet < PacketCount; n++, progress.Packet++)
        {
            int p = progress.Packet;
            if (Lossless) LosslessBlock.Decode(_packets.AsSpan(_offsets[p], _offsets[p + 1] - _offsets[p]), pcm, PacketFrames, ch);
            else decoder.Decode(_packets.AsSpan(_offsets[p], _offsets[p + 1] - _offsets[p]), pcm, PacketFrames, false);
            // Which part of this packet belongs to the tail
            long from = Math.Max(progress.Produced, skip), to = Math.Min(progress.Produced + PacketFrames, skip + TailFrames);
            if (to > from)
                Array.Copy(pcm, (int)(from - progress.Produced) * ch, buffer, (overlap + (int)(from - skip)) * ch, (int)(to - from) * ch);
            progress.Produced += PacketFrames;
            if (to > skip) published(overlap + (int)(to - skip));
        }
        if (progress.Packet >= PacketCount)
        {
            published(overlap + TailFrames);
            progress.Done = true;
        }
    }

    /// <summary>Decodes the whole tail at once (see <see cref="DecodeStep"/>); stops early when <paramref name="cancelled"/> says so.</summary>
    public void DecodeInto(IOpusDecoder decoder, short[] raw, short[] buffer, Action<int> published, Func<bool> cancelled)
    {
        var progress = new Progress();
        while (!progress.Done && !cancelled())
            DecodeStep(decoder, raw, buffer, ref progress, 8, published);
    }
}
