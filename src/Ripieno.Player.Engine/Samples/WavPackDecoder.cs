// Lossless WavPack decoder, ported to C# from WavPack 5.7.0 (unpack.c, read_words.c,
// unpack_floats.c, decorr_utils.c, entropy_utils.c, open_utils.c).
//
// Copyright (c) 1998 - 2024 David Bryant. All rights reserved.
// Redistribution and use in source and binary forms, with or without modification, are
// permitted provided that the following conditions are met: redistributions of source code
// must retain the above copyright notice, this list of conditions and the following
// disclaimer; redistributions in binary form must reproduce the above copyright notice, this
// list of conditions and the following disclaimer in the documentation and/or other materials
// provided with the distribution; neither the name of Conifer Software nor the names of its
// contributors may be used to endorse or promote products derived from this software without
// specific prior written permission.
// THIS SOFTWARE IS PROVIDED BY THE COPYRIGHT HOLDERS AND CONTRIBUTORS "AS IS" AND ANY EXPRESS
// OR IMPLIED WARRANTIES, INCLUDING, BUT NOT LIMITED TO, THE IMPLIED WARRANTIES OF
// MERCHANTABILITY AND FITNESS FOR A PARTICULAR PURPOSE ARE DISCLAIMED. IN NO EVENT SHALL THE
// REGENTS OR CONTRIBUTORS BE LIABLE FOR ANY DIRECT, INDIRECT, INCIDENTAL, SPECIAL, EXEMPLARY,
// OR CONSEQUENTIAL DAMAGES (INCLUDING, BUT NOT LIMITED TO, PROCUREMENT OF SUBSTITUTE GOODS OR
// SERVICES; LOSS OF USE, DATA, OR PROFITS; OR BUSINESS INTERRUPTION) HOWEVER CAUSED AND ON ANY
// THEORY OF LIABILITY, WHETHER IN CONTRACT, STRICT LIABILITY, OR TORT (INCLUDING NEGLIGENCE OR
// OTHERWISE) ARISING IN ANY WAY OUT OF THE USE OF THIS SOFTWARE, EVEN IF ADVISED OF THE
// POSSIBILITY OF SUCH DAMAGE.

using System.Buffers.Binary;
using System.Numerics;

namespace Ripieno.Player.Engine.Samples;

/// <summary>
/// GrandOrgue sample sets may ship their WAVs compressed with WavPack ("wvpk" header): GO
/// stores the original RIFF header and trailer inside the file. This turns such a file back
/// into the exact original WAV bytes, so <see cref="WavLoader"/> reads loops and cues as usual.
/// Lossless only (hybrid/lossy and DSD files are refused); every block is CRC-checked.
/// </summary>
public static class WavPackDecoder
{
    private const int HeaderSize = 32;
    private const uint BytesStored = 3, MonoFlag = 4, HybridFlag = 8, JointStereo = 0x10;
    private const uint FloatData = 0x80, Int32Data = 0x100, InitialBlock = 0x800, FinalBlock = 0x1000;
    private const int ShiftLsb = 13, SrateLsb = 23;
    private const uint FalseStereo = 0x40000000, DsdFlag = 0x80000000, MonoData = MonoFlag | FalseStereo;
    private const int MaxTerm = 8, MaxNTerms = 16, LimitOnes = 16;

    private const int IdOptionalData = 0x20, IdOddSize = 0x40, IdLarge = 0x80;
    private const int IdDecorrTerms = 0x2, IdDecorrWeights = 0x3, IdDecorrSamples = 0x4, IdEntropyVars = 0x5;
    private const int IdHybridProfile = 0x6, IdShapingWeights = 0x7, IdFloatInfo = 0x8, IdInt32Info = 0x9;
    private const int IdWvBitstream = 0xa, IdWvcBitstream = 0xb, IdWvxBitstream = 0xc, IdChannelInfo = 0xd, IdDsdBlock = 0xe;
    private const int IdRiffHeader = IdOptionalData | 0x1, IdRiffTrailer = IdOptionalData | 0x2, IdSampleRate = IdOptionalData | 0x7;
    private const int IdWvxNewBitstream = IdOptionalData | IdWvxBitstream;

    private const int FloatShiftOnes = 1, FloatShiftSame = 2, FloatShiftSent = 4, FloatZerosSent = 8, FloatNegZeros = 0x10;

    private static readonly int[] SampleRates = [6000, 8000, 9600, 11025, 12000, 16000, 22050, 24000, 32000, 44100, 48000, 64000, 88200, 96000, 192000];

    public static bool IsWavPack(ReadOnlySpan<byte> data) =>
        data.Length > HeaderSize && data[0] == 'w' && data[1] == 'v' && data[2] == 'p' && data[3] == 'k';

    /// <summary>Decodes a whole .wv image into the WAV file it was made from.</summary>
    public static byte[] ToWav(byte[] file, string nameForErrors = "")
    {
        var header = new MemoryStream();
        var trailer = new MemoryStream();
        var pcm = new MemoryStream();
        int channels = 0, bytesPerSample = 0, sampleRate = 0;
        bool isFloat = false, channelsKnown = false;
        int groupChannels = 0, groupChannel = 0;
        long groupStart = -1;
        int[]? interleaved = null;

        int pos = 0;
        while (pos + HeaderSize <= file.Length)
        {
            if (!IsWavPack(file.AsSpan(pos)))
                throw new InvalidDataException(L.F("WavPack rovinato (blocco senza intestazione): {0}", nameForErrors));
            var block = new Block(file, pos);
            pos += (int)block.CkSize + 8;
            if (pos > file.Length) throw new InvalidDataException(L.F("WavPack troncato: {0}", nameForErrors));
            if (block.Version < 0x402 || block.Version > 0x410)
                throw new InvalidDataException(L.F("Versione WavPack {0:x} non supportata: {1}", block.Version, nameForErrors));

            var stream = new Stream(block, nameForErrors);
            stream.ReadMetadata(header, trailer, ref sampleRate);
            if (block.Samples == 0) continue;

            uint flags = block.Flags;
            if ((flags & DsdFlag) != 0) throw new InvalidDataException(L.F("WavPack DSD non supportato: {0}", nameForErrors));
            if ((flags & HybridFlag) != 0) throw new InvalidDataException(L.F("WavPack ibrido (con perdita) non supportato: {0}", nameForErrors));
            int blockChannels = (flags & MonoFlag) != 0 && (flags & FalseStereo) == 0 ? 1 : 2;

            if ((flags & InitialBlock) != 0)
            {
                if (!channelsKnown) groupChannels = 0;
                groupChannel = 0;
                groupStart = block.Index;
            }
            if (!channelsKnown)
            {
                groupChannels += blockChannels;
                if ((flags & FinalBlock) != 0)
                {
                    channels = groupChannels;
                    channelsKnown = true;
                }
            }
            bytesPerSample = (int)(flags & BytesStored) + 1;
            isFloat = (flags & FloatData) != 0;
            if (sampleRate == 0)
            {
                int srate = (int)((flags >> SrateLsb) & 0xf);
                if (srate < SampleRates.Length) sampleRate = SampleRates[srate];
            }

            int[] samples = stream.Unpack();
            if (block.Index != groupStart) throw new InvalidDataException(L.F("WavPack multicanale incoerente: {0}", nameForErrors));

            // Multichannel files spread their channels over several blocks of the same group:
            // gather the group, then interleave it once its final block arrives
            if ((flags & InitialBlock) != 0 && (flags & FinalBlock) != 0 && channelsKnown && channels == blockChannels)
            {
                WritePcm(pcm, samples, samples.Length, bytesPerSample, isFloat);
                continue;
            }
            if (!channelsKnown) throw new InvalidDataException(L.F("WavPack multicanale non supportato: {0}", nameForErrors));
            if ((flags & InitialBlock) != 0) interleaved = new int[block.Samples * channels];
            if (interleaved == null) throw new InvalidDataException(L.F("WavPack multicanale incoerente: {0}", nameForErrors));
            for (int i = 0; i < block.Samples; i++)
                for (int c = 0; c < blockChannels; c++)
                    interleaved[i * channels + groupChannel + c] = samples[i * blockChannels + c];
            groupChannel += blockChannels;
            if ((flags & FinalBlock) != 0)
            {
                WritePcm(pcm, interleaved, interleaved.Length, bytesPerSample, isFloat);
                interleaved = null;
            }
        }

        if (channels == 0) throw new InvalidDataException(L.F("WavPack senza campioni: {0}", nameForErrors));
        if (header.Length == 0) WriteRiffHeader(header, channels, sampleRate, bytesPerSample, isFloat, pcm.Length);

        var wav = new MemoryStream((int)(header.Length + pcm.Length + trailer.Length));
        header.WriteTo(wav);
        pcm.WriteTo(wav);
        trailer.WriteTo(wav);
        return wav.ToArray();
    }

    private static void WritePcm(MemoryStream pcm, int[] samples, int count, int bytesPerSample, bool isFloat)
    {
        Span<byte> b = stackalloc byte[4];
        for (int i = 0; i < count; i++)
        {
            int v = samples[i];
            if (isFloat || bytesPerSample == 4)
            {
                BinaryPrimitives.WriteInt32LittleEndian(b, v);
                pcm.Write(b);
            }
            else if (bytesPerSample == 1) pcm.WriteByte((byte)(v + 128));
            else
            {
                BinaryPrimitives.WriteInt32LittleEndian(b, v);
                pcm.Write(b[..bytesPerSample]);
            }
        }
    }

    /// <summary>A .wv made from raw audio carries no RIFF header: write a plain one.</summary>
    private static void WriteRiffHeader(MemoryStream s, int channels, int rate, int bytesPerSample, bool isFloat, long dataLength)
    {
        var w = new BinaryWriter(s);
        w.Write("RIFF"u8);
        w.Write((uint)(36 + dataLength));
        w.Write("WAVEfmt "u8);
        w.Write(16);
        w.Write((ushort)(isFloat ? 3 : 1));
        w.Write((ushort)channels);
        w.Write(rate);
        w.Write(rate * channels * bytesPerSample);
        w.Write((ushort)(channels * bytesPerSample));
        w.Write((ushort)(bytesPerSample * 8));
        w.Write("data"u8);
        w.Write((uint)dataLength);
        w.Flush();
    }

    // ------------------------------------------------------------------ one block

    private readonly struct Block
    {
        public readonly byte[] Data;
        public readonly int Start;
        public readonly uint CkSize, Samples, Flags, Crc;
        public readonly ushort Version;
        public readonly long Index;

        public Block(byte[] data, int start)
        {
            Data = data;
            Start = start;
            var h = data.AsSpan(start);
            CkSize = BinaryPrimitives.ReadUInt32LittleEndian(h[4..]);
            Version = BinaryPrimitives.ReadUInt16LittleEndian(h[8..]);
            Index = BinaryPrimitives.ReadUInt32LittleEndian(h[16..]) + ((long)h[10] << 32);
            Samples = BinaryPrimitives.ReadUInt32LittleEndian(h[20..]);
            Flags = BinaryPrimitives.ReadUInt32LittleEndian(h[24..]);
            Crc = BinaryPrimitives.ReadUInt32LittleEndian(h[28..]);
        }
    }

    private sealed class DecorrPass
    {
        public int Term, Delta, WeightA, WeightB;
        public readonly int[] SamplesA = new int[MaxTerm], SamplesB = new int[MaxTerm];
    }

    /// <summary>Entropy state of one channel: the three running medians.</summary>
    private sealed class Entropy
    {
        public readonly uint[] Median = new uint[3];
    }

    /// <summary>The decoding state of one block (WavPack resets it at every block).</summary>
    private sealed class Stream(Block block, string name)
    {
        private readonly DecorrPass[] _passes = Enumerable.Range(0, MaxNTerms).Select(_ => new DecorrPass()).ToArray();
        private readonly Entropy[] _c = [new Entropy(), new Entropy()];
        private int _numTerms;
        private BitReader? _wv, _wvx;
        private uint _crcWvx;
        private int _int32SentBits, _int32Zeros, _int32Ones, _int32Dups, _int32MaxWidth;
        private int _floatFlags, _floatShift, _floatMaxExp, _floatMinShiftedZeros, _floatMaxShiftedOnes;
        private uint _zerosAcc;
        private bool _holdingOne, _holdingZero;

        private bool Mono => (block.Flags & MonoData) != 0;

        private InvalidDataException Broken(string why) => new(L.F("WavPack rovinato ({0}): {1}", why, name));

        public void ReadMetadata(MemoryStream header, MemoryStream trailer, ref int sampleRate)
        {
            var data = block.Data;
            int pos = block.Start + HeaderSize, end = block.Start + (int)block.CkSize + 8;
            while (end - pos >= 2)
            {
                int id = data[pos++];
                int length = data[pos++] << 1;
                if ((id & IdLarge) != 0)
                {
                    id &= ~IdLarge;
                    if (end - pos < 2) throw Broken("metadati");
                    length += data[pos++] << 9;
                    length += data[pos++] << 17;
                }
                if ((id & IdOddSize) != 0)
                {
                    if (length == 0) throw Broken("metadati");
                    id &= ~IdOddSize;
                    length--;
                }
                if (end - pos < length + (length & 1)) throw Broken("metadati");
                var md = new ReadOnlySpan<byte>(data, pos, length);
                int mdStart = pos;
                pos += length + (length & 1);

                switch (id)
                {
                    case 0: break;
                    case IdDecorrTerms: ReadDecorrTerms(md); break;
                    case IdDecorrWeights: ReadDecorrWeights(md); break;
                    case IdDecorrSamples: ReadDecorrSamples(md); break;
                    case IdEntropyVars: ReadEntropyVars(md); break;
                    case IdHybridProfile: case IdShapingWeights: case IdWvcBitstream: break; // hybrid only: refused later
                    case IdFloatInfo:
                        if (length != 4) throw Broken("float info");
                        _floatFlags = (sbyte)md[0];
                        _floatShift = (sbyte)md[1];
                        _floatMaxExp = (sbyte)md[2];
                        break;
                    case IdInt32Info:
                        if (length != 4) throw Broken("int32 info");
                        _int32SentBits = (sbyte)md[0];
                        _int32Zeros = (sbyte)md[1];
                        _int32Ones = (sbyte)md[2];
                        _int32Dups = (sbyte)md[3];
                        break;
                    case IdChannelInfo: break;
                    case IdWvBitstream:
                        if (length == 0 || (length & 1) != 0) throw Broken("bitstream");
                        _wv = new BitReader(data, mdStart, mdStart + length);
                        break;
                    case IdWvxBitstream:
                    case IdWvxNewBitstream:
                        if (length <= 4 || (length & 1) != 0) throw Broken("bitstream wvx");
                        _crcWvx = BinaryPrimitives.ReadUInt32LittleEndian(md);
                        _wvx = new BitReader(data, mdStart + 4, mdStart + length);
                        if (id == IdWvxNewBitstream)
                        {
                            if ((block.Flags & FloatData) != 0)
                            {
                                _floatMinShiftedZeros = (int)_wvx.GetBits(5);
                                _floatMaxShiftedOnes = (int)_wvx.GetBits(5);
                            }
                            else _int32MaxWidth = (int)_wvx.GetBits(5);
                        }
                        break;
                    case IdDsdBlock: throw new InvalidDataException(L.F("WavPack DSD non supportato: {0}", name));
                    case IdRiffHeader: header.Write(md); break;
                    case IdRiffTrailer: trailer.Write(md); break;
                    case IdSampleRate:
                        if (length is 3 or 4)
                            sampleRate = md[0] | md[1] << 8 | md[2] << 16 | (length == 4 ? (md[3] & 0x7f) << 24 : 0);
                        break;
                    default:
                        if ((id & IdOptionalData) == 0) throw Broken($"metadato {id:x}");
                        break;
                }
            }
        }

        private void ReadDecorrTerms(ReadOnlySpan<byte> md)
        {
            if (md.Length > MaxNTerms) throw Broken("termini");
            _numTerms = md.Length;
            for (int i = 0; i < md.Length; i++)
            {
                var dpp = _passes[_numTerms - 1 - i];
                dpp.Term = (md[i] & 0x1f) - 5;
                dpp.Delta = (md[i] >> 5) & 0x7;
                if (dpp.Term == 0 || dpp.Term < -3 || (dpp.Term > MaxTerm && dpp.Term < 17) || dpp.Term > 18 || (Mono && dpp.Term < 0))
                    throw Broken("termini");
            }
        }

        private void ReadDecorrWeights(ReadOnlySpan<byte> md)
        {
            int termcnt = Mono ? md.Length : md.Length / 2;
            if (termcnt > _numTerms) throw Broken("pesi");
            for (int t = 0; t < _numTerms; t++) _passes[t].WeightA = _passes[t].WeightB = 0;
            int p = 0;
            for (int t = _numTerms - 1; t >= 0 && termcnt-- > 0; t--)
            {
                _passes[t].WeightA = RestoreWeight((sbyte)md[p++]);
                if (!Mono) _passes[t].WeightB = RestoreWeight((sbyte)md[p++]);
            }
        }

        private void ReadDecorrSamples(ReadOnlySpan<byte> md)
        {
            int p = 0;
            int Next(ReadOnlySpan<byte> m) { int v = Exp2s((short)(m[p] | m[p + 1] << 8)); p += 2; return v; }

            for (int t = 0; t < _numTerms; t++)
            {
                Array.Clear(_passes[t].SamplesA);
                Array.Clear(_passes[t].SamplesB);
            }
            for (int t = _numTerms - 1; t >= 0 && p < md.Length; t--)
            {
                var dpp = _passes[t];
                if (dpp.Term > MaxTerm)
                {
                    if (p + (Mono ? 4 : 8) > md.Length) throw Broken(L.T("campioni di decorrelazione"));
                    dpp.SamplesA[0] = Next(md);
                    dpp.SamplesA[1] = Next(md);
                    if (!Mono)
                    {
                        dpp.SamplesB[0] = Next(md);
                        dpp.SamplesB[1] = Next(md);
                    }
                }
                else if (dpp.Term < 0)
                {
                    if (p + 4 > md.Length) throw Broken(L.T("campioni di decorrelazione"));
                    dpp.SamplesA[0] = Next(md);
                    dpp.SamplesB[0] = Next(md);
                }
                else
                {
                    for (int m = 0; m < dpp.Term; m++)
                    {
                        if (p + (Mono ? 2 : 4) > md.Length) throw Broken(L.T("campioni di decorrelazione"));
                        dpp.SamplesA[m] = Next(md);
                        if (!Mono) dpp.SamplesB[m] = Next(md);
                    }
                }
            }
            if (p != md.Length) throw Broken(L.T("campioni di decorrelazione"));
        }

        private void ReadEntropyVars(ReadOnlySpan<byte> md)
        {
            if (md.Length != (Mono ? 6 : 12)) throw Broken(L.T("variabili entropiche"));
            for (int ch = 0; ch < (Mono ? 1 : 2); ch++)
                for (int k = 0; k < 3; k++)
                    _c[ch].Median[k] = (uint)Exp2s(md[ch * 6 + k * 2] | md[ch * 6 + k * 2 + 1] << 8);
        }

        // ------------------------------------------------------------------ unpacking

        /// <summary>The whole block, interleaved when stereo (FALSE_STEREO already doubled).</summary>
        public int[] Unpack()
        {
            uint flags = block.Flags;
            int count = (int)block.Samples;
            if (_wv == null) throw Broken(L.T("manca il bitstream"));
            bool mono = Mono;
            var buffer = new int[mono ? count : count * 2];

            if (GetWordsLossless(buffer, count) != count) throw Broken(L.T("fine dati inattesa"));

            uint crc = 0xffffffff;
            if (mono)
            {
                for (int t = 0; t < _numTerms; t++) DecorrMonoPass(_passes[t], buffer);
                foreach (int v in buffer) crc = crc * 3 + (uint)v;
            }
            else
            {
                for (int t = 0; t < _numTerms; t++) DecorrStereoPass(_passes[t], buffer);
                for (int i = 0; i < buffer.Length; i += 2)
                {
                    if ((flags & JointStereo) != 0)
                    {
                        buffer[i + 1] -= buffer[i] >> 1;
                        buffer[i] += buffer[i + 1];
                    }
                    crc += (crc << 3) + ((uint)buffer[i] << 1) + (uint)buffer[i] + (uint)buffer[i + 1];
                }
            }
            if (crc != block.Crc) throw Broken("CRC");

            uint crcX = 0xffffffff;
            Fixup(buffer, ref crcX);
            if (_wvx != null && crcX != _crcWvx) throw Broken("CRC wvx");

            if ((flags & FalseStereo) != 0)
            {
                var stereo = new int[count * 2];
                for (int i = 0; i < count; i++) stereo[2 * i] = stereo[2 * i + 1] = buffer[i];
                return stereo;
            }
            return buffer;
        }

        private int GetWordsLossless(int[] buffer, int nsamples)
        {
            var bs = _wv!;
            bool mono = Mono;
            if (!mono) nsamples *= 2;
            var c = _c[0];
            int cs;

            for (cs = 0; cs < nsamples; ++cs)
            {
                if (!mono) c = _c[cs & 1];

                if (_holdingZero)
                {
                    _holdingZero = false;
                    uint low0 = ReadCode(bs, GetMed(c, 0) - 1);
                    DecMed0(c);
                    buffer[cs] = bs.GetBit() ? (int)~low0 : (int)low0;
                    if (++cs == nsamples) break;
                    if (!mono) c = _c[cs & 1];
                }

                if (_c[0].Median[0] < 2 && !_holdingOne && _c[1].Median[0] < 2)
                {
                    if (_zerosAcc != 0)
                    {
                        if (--_zerosAcc != 0)
                        {
                            buffer[cs] = 0;
                            continue;
                        }
                    }
                    else
                    {
                        if (!ReadEscape(bs, out _zerosAcc)) break;
                        if (_zerosAcc != 0)
                        {
                            Array.Clear(_c[0].Median);
                            Array.Clear(_c[1].Median);
                            buffer[cs] = 0;
                            continue;
                        }
                    }
                }

                uint onesCount = 0;
                while (onesCount < LimitOnes + 1 && bs.GetBit()) ++onesCount;
                if (onesCount >= LimitOnes)
                {
                    if (onesCount == LimitOnes + 1) break;
                    if (!ReadEscape(bs, out onesCount)) break;
                    onesCount += LimitOnes;
                }

                uint held = _holdingOne ? 1u : 0u;
                _holdingOne = (onesCount & 1) != 0;
                _holdingZero = (onesCount & 1) == 0;
                onesCount = (onesCount >> 1) + held;

                uint low, high;
                if (onesCount == 0)
                {
                    low = 0;
                    high = GetMed(c, 0) - 1;
                    DecMed0(c);
                }
                else
                {
                    low = GetMed(c, 0);
                    IncMed0(c);
                    if (onesCount == 1)
                    {
                        high = low + GetMed(c, 1) - 1;
                        DecMed1(c);
                    }
                    else
                    {
                        low += GetMed(c, 1);
                        IncMed1(c);
                        if (onesCount == 2)
                        {
                            high = low + GetMed(c, 2) - 1;
                            DecMed2(c);
                        }
                        else
                        {
                            low += (onesCount - 2) * GetMed(c, 2);
                            high = low + GetMed(c, 2) - 1;
                            IncMed2(c);
                        }
                    }
                }

                low += ReadCode(bs, high - low);
                buffer[cs] = bs.GetBit() ? (int)~low : (int)low;
            }

            return mono ? cs : cs / 2;
        }

        /// <summary>WavPack's Elias-gamma-like escape: a run of 1s gives the bit count, then the bits.</summary>
        private static bool ReadEscape(BitReader bs, out uint value)
        {
            int cbits = 0;
            while (cbits < 33 && bs.GetBit()) ++cbits;
            value = 0;
            if (cbits == 33) return false;
            if (cbits < 2)
            {
                value = (uint)cbits;
                return true;
            }
            uint mask = 1;
            while (--cbits != 0)
            {
                if (bs.GetBit()) value |= mask;
                mask <<= 1;
            }
            value |= mask;
            return true;
        }

        private static uint ReadCode(BitReader bs, uint maxcode)
        {
            if (maxcode < 2) return maxcode != 0 ? (bs.GetBit() ? 1u : 0u) : 0;
            int bitcount = BitOperations.Log2(maxcode) + 1;
            uint extras = (1u << bitcount) - maxcode - 1;
            ulong window = bs.Peek(bitcount);
            uint code = (uint)(window & ((1u << (bitcount - 1)) - 1));
            if (code >= extras)
                code = (code << 1) - extras + (uint)((window >> (bitcount - 1)) & 1);
            else
                bitcount--;
            bs.Skip(bitcount);
            return code;
        }

        private static uint GetMed(Entropy c, int n) => (c.Median[n] >> 4) + 1;
        private static void IncMed0(Entropy c) => c.Median[0] += (c.Median[0] + 128) / 128 * 5;
        private static void DecMed0(Entropy c) => c.Median[0] -= (c.Median[0] + 126) / 128 * 2;
        private static void IncMed1(Entropy c) => c.Median[1] += (c.Median[1] + 64) / 64 * 5;
        private static void DecMed1(Entropy c) => c.Median[1] -= (c.Median[1] + 62) / 64 * 2;
        private static void IncMed2(Entropy c) => c.Median[2] += (c.Median[2] + 32) / 32 * 5;
        private static void DecMed2(Entropy c) => c.Median[2] -= (c.Median[2] + 30) / 32 * 2;

        private static void DecorrMonoPass(DecorrPass dpp, int[] buffer)
        {
            int delta = dpp.Delta, weight = dpp.WeightA;
            var a = dpp.SamplesA;
            switch (dpp.Term)
            {
                case 17:
                    for (int i = 0; i < buffer.Length; i++)
                    {
                        int sam = 2 * a[0] - a[1];
                        a[1] = a[0];
                        a[0] = ApplyWeight(weight, sam) + buffer[i];
                        UpdateWeight(ref weight, delta, sam, buffer[i]);
                        buffer[i] = a[0];
                    }
                    break;
                case 18:
                    for (int i = 0; i < buffer.Length; i++)
                    {
                        int sam = (3 * a[0] - a[1]) >> 1;
                        a[1] = a[0];
                        a[0] = ApplyWeight(weight, sam) + buffer[i];
                        UpdateWeight(ref weight, delta, sam, buffer[i]);
                        buffer[i] = a[0];
                    }
                    break;
                default:
                    for (int i = 0, m = 0, k = dpp.Term & (MaxTerm - 1); i < buffer.Length; i++)
                    {
                        int sam = a[m];
                        a[k] = ApplyWeight(weight, sam) + buffer[i];
                        UpdateWeight(ref weight, delta, sam, buffer[i]);
                        buffer[i] = a[k];
                        m = (m + 1) & (MaxTerm - 1);
                        k = (k + 1) & (MaxTerm - 1);
                    }
                    break;
            }
            dpp.WeightA = weight;
        }

        private static void DecorrStereoPass(DecorrPass dpp, int[] buffer)
        {
            var a = dpp.SamplesA;
            var b = dpp.SamplesB;
            int delta = dpp.Delta;
            switch (dpp.Term)
            {
                case 17:
                    for (int i = 0; i < buffer.Length; i += 2)
                    {
                        int sam = 2 * a[0] - a[1], tmp = buffer[i];
                        a[1] = a[0];
                        buffer[i] = a[0] = ApplyWeight(dpp.WeightA, sam) + tmp;
                        UpdateWeight(ref dpp.WeightA, delta, sam, tmp);
                        sam = 2 * b[0] - b[1];
                        tmp = buffer[i + 1];
                        b[1] = b[0];
                        buffer[i + 1] = b[0] = ApplyWeight(dpp.WeightB, sam) + tmp;
                        UpdateWeight(ref dpp.WeightB, delta, sam, tmp);
                    }
                    break;
                case 18:
                    for (int i = 0; i < buffer.Length; i += 2)
                    {
                        int sam = a[0] + ((a[0] - a[1]) >> 1), tmp = buffer[i];
                        a[1] = a[0];
                        buffer[i] = a[0] = ApplyWeight(dpp.WeightA, sam) + tmp;
                        UpdateWeight(ref dpp.WeightA, delta, sam, tmp);
                        sam = b[0] + ((b[0] - b[1]) >> 1);
                        tmp = buffer[i + 1];
                        b[1] = b[0];
                        buffer[i + 1] = b[0] = ApplyWeight(dpp.WeightB, sam) + tmp;
                        UpdateWeight(ref dpp.WeightB, delta, sam, tmp);
                    }
                    break;
                default:
                    for (int i = 0, m = 0, k = dpp.Term & (MaxTerm - 1); i < buffer.Length; i += 2)
                    {
                        int sam = a[m];
                        a[k] = ApplyWeight(dpp.WeightA, sam) + buffer[i];
                        UpdateWeight(ref dpp.WeightA, delta, sam, buffer[i]);
                        buffer[i] = a[k];
                        sam = b[m];
                        b[k] = ApplyWeight(dpp.WeightB, sam) + buffer[i + 1];
                        UpdateWeight(ref dpp.WeightB, delta, sam, buffer[i + 1]);
                        buffer[i + 1] = b[k];
                        m = (m + 1) & (MaxTerm - 1);
                        k = (k + 1) & (MaxTerm - 1);
                    }
                    break;
                case -1:
                    for (int i = 0; i < buffer.Length; i += 2)
                    {
                        int sam = buffer[i] + ApplyWeight(dpp.WeightA, a[0]);
                        UpdateWeightClip(ref dpp.WeightA, delta, a[0], buffer[i]);
                        buffer[i] = sam;
                        a[0] = buffer[i + 1] + ApplyWeight(dpp.WeightB, sam);
                        UpdateWeightClip(ref dpp.WeightB, delta, sam, buffer[i + 1]);
                        buffer[i + 1] = a[0];
                    }
                    break;
                case -2:
                    for (int i = 0; i < buffer.Length; i += 2)
                    {
                        int sam = buffer[i + 1] + ApplyWeight(dpp.WeightB, b[0]);
                        UpdateWeightClip(ref dpp.WeightB, delta, b[0], buffer[i + 1]);
                        buffer[i + 1] = sam;
                        b[0] = buffer[i] + ApplyWeight(dpp.WeightA, sam);
                        UpdateWeightClip(ref dpp.WeightA, delta, sam, buffer[i]);
                        buffer[i] = b[0];
                    }
                    break;
                case -3:
                    for (int i = 0; i < buffer.Length; i += 2)
                    {
                        int samA = buffer[i] + ApplyWeight(dpp.WeightA, a[0]);
                        UpdateWeightClip(ref dpp.WeightA, delta, a[0], buffer[i]);
                        int samB = buffer[i + 1] + ApplyWeight(dpp.WeightB, b[0]);
                        UpdateWeightClip(ref dpp.WeightB, delta, b[0], buffer[i + 1]);
                        buffer[i] = b[0] = samA;
                        buffer[i + 1] = a[0] = samB;
                    }
                    break;
            }
        }

        private static int ApplyWeight(int weight, int sample) => (int)(((long)weight * sample + 512) >> 10);

        private static void UpdateWeight(ref int weight, int delta, int source, int result)
        {
            if (source != 0 && result != 0) weight += (source ^ result) < 0 ? -delta : delta;
        }

        private static void UpdateWeightClip(ref int weight, int delta, int source, int result)
        {
            if (source == 0 || result == 0) return;
            int s = (source ^ result) >> 31;
            if ((weight = (weight ^ s) + (delta - s)) > 1024) weight = 1024;
            weight = (weight ^ s) - s;
        }

        // ------------------------------------------------------------------ final shifts, int32, float

        private void Fixup(int[] buffer, ref uint crcX)
        {
            uint flags = block.Flags;
            int shift = (int)((flags >> ShiftLsb) & 0x1f);

            if ((flags & FloatData) != 0)
            {
                FloatValues(buffer, ref crcX);
                return;
            }

            if ((flags & Int32Data) != 0)
            {
                int sentBits = _int32SentBits & 0x1f, zeros = _int32Zeros & 0x1f;
                int ones = _int32Ones & 0x1f, dups = _int32Dups & 0x1f;
                if (_wvx != null)
                {
                    uint mask = (1u << sentBits) - 1;
                    for (int i = 0; i < buffer.Length; i++)
                    {
                        int v = buffer[i];
                        if (sentBits != 0)
                        {
                            if (_int32MaxWidth != 0)
                            {
                                int pvalue = v < 0 ? ~v : v;
                                int width = (pvalue == 0 ? 0 : BitOperations.Log2((uint)pvalue) + 1) + sentBits;
                                int bitsToRead = sentBits;
                                if (width <= _int32MaxWidth || (bitsToRead -= width - _int32MaxWidth) > 0)
                                {
                                    uint data = _wvx.GetBits(bitsToRead) & ((1u << bitsToRead) - 1);
                                    v = (int)((((uint)v << bitsToRead) | data) << (sentBits - bitsToRead));
                                }
                                else v = (int)((uint)v << sentBits);
                            }
                            else v = (int)(((uint)v << sentBits) | (_wvx.GetBits(sentBits) & mask));
                        }
                        v = ExtendInt32(v, zeros, ones, dups);
                        crcX = crcX * 9 + (uint)(v & 0xffff) * 3 + (uint)((v >> 16) & 0xffff);
                        buffer[i] = v;
                    }
                }
                else if (sentBits == 0 && zeros + ones + dups != 0)
                {
                    for (int i = 0; i < buffer.Length; i++) buffer[i] = ExtendInt32(buffer[i], zeros, ones, dups);
                }
                else shift += zeros + sentBits + ones + dups;
            }

            shift &= 0x1f;
            if (shift != 0)
                for (int i = 0; i < buffer.Length; i++) buffer[i] = (int)((uint)buffer[i] << shift);
        }

        private static int ExtendInt32(int v, int zeros, int ones, int dups)
        {
            if (zeros != 0) return (int)((uint)v << zeros);
            if (ones != 0) return (int)(((uint)(v + 1) << ones) - 1);
            if (dups != 0) return (int)(((uint)(v + (v & 1)) << dups) - (uint)(v & 1));
            return v;
        }

        private void FloatValues(int[] values, ref uint crcX)
        {
            var wvx = _wvx;
            for (int i = 0; i < values.Length; i++)
            {
                int v = values[i];
                int shiftCount = 0, exp = _floatMaxExp;
                uint outval = 0;

                if (wvx == null)
                {
                    if (v != 0)
                    {
                        v = (int)((uint)v << (_floatShift & 0x1f));
                        if (v < 0)
                        {
                            v = -v;
                            outval = SetSign(outval, 1);
                        }
                        if (v >= 0x1000000)
                        {
                            while ((v & 0xf000000) != 0)
                            {
                                v >>= 1;
                                ++exp;
                            }
                        }
                        else if (exp != 0)
                        {
                            while ((v & 0x800000) == 0 && --exp != 0)
                            {
                                shiftCount++;
                                v = (int)((uint)v << 1);
                            }
                            if ((shiftCount &= 0x1f) != 0 && (_floatFlags & FloatShiftOnes) != 0)
                                v |= (int)((1u << shiftCount) - 1);
                        }
                        outval = SetMantissa(outval, (uint)v);
                        outval = SetExponent(outval, (uint)exp);
                    }
                    values[i] = (int)outval;
                    continue;
                }

                if (v == 0)
                {
                    if ((_floatFlags & FloatZerosSent) != 0)
                    {
                        if (wvx.GetBit())
                        {
                            outval = SetMantissa(outval, wvx.GetBits(23));
                            if (exp >= 25) outval = SetExponent(outval, wvx.GetBits(8));
                            outval = SetSign(outval, wvx.GetBit() ? 1u : 0u);
                        }
                        else if ((_floatFlags & FloatNegZeros) != 0)
                            outval = SetSign(outval, wvx.GetBit() ? 1u : 0u);
                    }
                }
                else
                {
                    v = (int)((uint)v << (_floatShift & 0x1f));
                    if (v < 0)
                    {
                        v = -v;
                        outval = SetSign(outval, 1);
                    }
                    if (v == 0x1000000)
                    {
                        if (wvx.GetBit()) outval = SetMantissa(outval, wvx.GetBits(23));
                        outval = SetExponent(outval, 255);
                    }
                    else
                    {
                        if (exp != 0)
                            while ((v & 0x800000) == 0 && --exp != 0)
                            {
                                shiftCount++;
                                v = (int)((uint)v << 1);
                            }

                        if ((shiftCount &= 0x1f) != 0)
                        {
                            if ((_floatFlags & FloatShiftOnes) != 0 || ((_floatFlags & FloatShiftSame) != 0 && wvx.GetBit()))
                                v |= (int)((1u << shiftCount) - 1);
                            else if ((_floatFlags & FloatShiftSent) != 0)
                            {
                                int mask = (int)((1u << shiftCount) - 1);
                                int numZeros = 0;
                                if (_floatMaxShiftedOnes != 0 && shiftCount > _floatMaxShiftedOnes)
                                    numZeros = shiftCount - _floatMaxShiftedOnes;
                                if (_floatMinShiftedZeros > numZeros)
                                    numZeros = _floatMinShiftedZeros > shiftCount ? shiftCount : _floatMinShiftedZeros;
                                if ((shiftCount -= numZeros) > 0)
                                    v |= (int)(wvx.GetBits(shiftCount) << numZeros) & mask;
                            }
                        }
                        outval = SetMantissa(outval, (uint)v);
                        outval = SetExponent(outval, (uint)exp);
                    }
                }

                crcX = crcX * 27 + (outval & 0x7fffff) * 9 + ((outval >> 23) & 0xff) * 3 + (outval >> 31);
                values[i] = (int)outval;
            }
        }

        private static uint SetMantissa(uint f, uint v) => f ^ ((f ^ v) & 0x7fffff);
        private static uint SetExponent(uint f, uint v) => f ^ ((f ^ (v << 23)) & 0x7f800000);
        private static uint SetSign(uint f, uint v) => f ^ ((f ^ (v << 31)) & 0x80000000);
    }

    private static int RestoreWeight(sbyte weight)
    {
        int result = weight * 8;
        if (result > 0) result += (result + 64) >> 7;
        return result;
    }

    /// <summary>Inverse of WavPack's 16-bit signed log2.</summary>
    internal static int Exp2s(int log)
    {
        if (log < 0) return (int)~((uint)Exp2s(-log) - 1);
        uint value = (uint)(Exp2Table[log & 0xff] | 0x100);
        return (log >>= 8) <= 9 ? (int)(value >> (9 - log)) : (int)(value << ((log - 9) & 0x1f));
    }

    private static readonly byte[] Exp2Table =
    [
        0x00, 0x01, 0x01, 0x02, 0x03, 0x03, 0x04, 0x05, 0x06, 0x06, 0x07, 0x08, 0x08, 0x09, 0x0a, 0x0b,
        0x0b, 0x0c, 0x0d, 0x0e, 0x0e, 0x0f, 0x10, 0x10, 0x11, 0x12, 0x13, 0x13, 0x14, 0x15, 0x16, 0x16,
        0x17, 0x18, 0x19, 0x19, 0x1a, 0x1b, 0x1c, 0x1d, 0x1d, 0x1e, 0x1f, 0x20, 0x20, 0x21, 0x22, 0x23,
        0x24, 0x24, 0x25, 0x26, 0x27, 0x28, 0x28, 0x29, 0x2a, 0x2b, 0x2c, 0x2c, 0x2d, 0x2e, 0x2f, 0x30,
        0x30, 0x31, 0x32, 0x33, 0x34, 0x35, 0x35, 0x36, 0x37, 0x38, 0x39, 0x3a, 0x3a, 0x3b, 0x3c, 0x3d,
        0x3e, 0x3f, 0x40, 0x41, 0x41, 0x42, 0x43, 0x44, 0x45, 0x46, 0x47, 0x48, 0x48, 0x49, 0x4a, 0x4b,
        0x4c, 0x4d, 0x4e, 0x4f, 0x50, 0x51, 0x51, 0x52, 0x53, 0x54, 0x55, 0x56, 0x57, 0x58, 0x59, 0x5a,
        0x5b, 0x5c, 0x5d, 0x5e, 0x5e, 0x5f, 0x60, 0x61, 0x62, 0x63, 0x64, 0x65, 0x66, 0x67, 0x68, 0x69,
        0x6a, 0x6b, 0x6c, 0x6d, 0x6e, 0x6f, 0x70, 0x71, 0x72, 0x73, 0x74, 0x75, 0x76, 0x77, 0x78, 0x79,
        0x7a, 0x7b, 0x7c, 0x7d, 0x7e, 0x7f, 0x80, 0x81, 0x82, 0x83, 0x84, 0x85, 0x87, 0x88, 0x89, 0x8a,
        0x8b, 0x8c, 0x8d, 0x8e, 0x8f, 0x90, 0x91, 0x92, 0x93, 0x95, 0x96, 0x97, 0x98, 0x99, 0x9a, 0x9b,
        0x9c, 0x9d, 0x9f, 0xa0, 0xa1, 0xa2, 0xa3, 0xa4, 0xa5, 0xa6, 0xa8, 0xa9, 0xaa, 0xab, 0xac, 0xad,
        0xaf, 0xb0, 0xb1, 0xb2, 0xb3, 0xb4, 0xb6, 0xb7, 0xb8, 0xb9, 0xba, 0xbc, 0xbd, 0xbe, 0xbf, 0xc0,
        0xc2, 0xc3, 0xc4, 0xc5, 0xc6, 0xc8, 0xc9, 0xca, 0xcb, 0xcd, 0xce, 0xcf, 0xd0, 0xd2, 0xd3, 0xd4,
        0xd6, 0xd7, 0xd8, 0xd9, 0xdb, 0xdc, 0xdd, 0xde, 0xe0, 0xe1, 0xe2, 0xe4, 0xe5, 0xe6, 0xe8, 0xe9,
        0xea, 0xec, 0xed, 0xee, 0xf0, 0xf1, 0xf2, 0xf4, 0xf5, 0xf6, 0xf8, 0xf9, 0xfa, 0xfc, 0xfd, 0xff,
    ];

    /// <summary>WavPack bitstreams are read least significant bit first, byte by byte.</summary>
    private sealed class BitReader(byte[] data, int start, int end)
    {
        private ulong _sr;
        private int _bc;
        private int _pos = start;

        private void Fill(int bits)
        {
            while (_bc < bits)
            {
                // Past the end WavPack reads garbage and the CRC rejects the block: zeros do the same
                ulong b = _pos < end ? data[_pos] : 0u;
                _pos++;
                _sr |= b << _bc;
                _bc += 8;
            }
        }

        public bool GetBit()
        {
            if (_bc == 0) Fill(1);
            bool bit = (_sr & 1) != 0;
            _sr >>= 1;
            _bc--;
            return bit;
        }

        public uint GetBits(int n)
        {
            if (n == 0) return 0;
            Fill(n);
            uint v = (uint)(_sr & ((1ul << n) - 1));
            _sr >>= n;
            _bc -= n;
            return v;
        }

        public ulong Peek(int n)
        {
            Fill(n);
            return _sr;
        }

        public void Skip(int n)
        {
            _sr >>= n;
            _bc -= n;
        }
    }
}
