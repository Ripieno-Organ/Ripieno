//! Decoding the samples of an organ's package (12 Dec 2026, step 5b of the control side in Rust). The one decoder:
//! the decoders of the samples read on demand use it here (decoders.rs), and the C# side calls it for everything
//! else it reads from a package (a whole load, the starts, the release windows). The coding stays in C#
//! (DeltaBlock.Encode, WholeOrganPack.Encode): it runs once, when the package is made.
//!
//! The codec (DeltaBlock): second-order prediction, and in each block of 64 samples every residual takes the same
//! number of bits, told by the block's first byte. A sample of the package is in the *split* layout - part 1 its
//! 16-bit mono part (the mid of a stereo pair), part 2 the side, part 3 the bits below 16 as signed bytes - or, the
//! rare one that does not fit it, *plain*: part 1 every channel one after the other, part 3 the low bytes unsigned.
//!
//! Damaged input ends in `Wrong::Damaged` or in wrong samples, never outside the slices.

pub const BLOCK: usize = 64;

#[derive(Debug, Clone, Copy, PartialEq)]
pub enum Wrong {
    Damaged,
    NoMemory,
    Disk,
}

/// Where a single-channel stream was left: byte position and the two last samples (DeltaBlock.Cursor in C#).
#[repr(C)]
#[derive(Clone, Copy, Default)]
pub struct Cursor {
    pub pos: i32,
    pub p1: i32,
    pub p2: i32,
}

/// The sample a residual stands for: `a` is the sample before, `d` its step from the one before that. The prediction
/// 2a - b is a + d, so the two sums follow each other with one addition each (as 2a - b + z the processor waited
/// three operations for every sample). The same numbers, wrapping as before.
#[inline(always)]
fn next(z: u32, a: &mut i32, d: &mut i32) -> i16 {
    *d = d.wrapping_add(((z >> 1) as i32) ^ -((z & 1) as i32));
    *a = a.wrapping_add(*d);
    *a as i16
}

/// One block of at most 64 samples from `pos`, written every `stride` places of `out`; the position after it.
///
/// 28 Dec 2026 (the load from an M.2 disk waited for this: 130 MB/s of cache a thread): the bytes of the block are
/// checked once, and each residual is taken from the eight bytes at its own bit, with no byte-by-byte refill and no
/// check for each byte. Bit for bit what `tests::block_as_before` gives.
#[inline]
fn block(encoded: &[u8], mut pos: usize, p1: &mut i32, p2: &mut i32, out: &mut [i16], stride: usize) -> Result<usize, Wrong> {
    let bits = *encoded.get(pos).ok_or(Wrong::Damaged)? as usize;
    pos += 1;
    // A residual of 16-bit audio takes 19 bits at most; the coder never writes more than 32
    if bits > 32 {
        return Err(Wrong::Damaged);
    }
    let count = out.len().div_ceil(stride.max(1));
    let total = (count * bits).div_ceil(8);
    let end = pos.checked_add(total).filter(|&e| e <= encoded.len()).ok_or(Wrong::Damaged)?;
    let (mut a, mut d) = (*p1, p1.wrapping_sub(*p2));
    if bits == 0 {
        // A block of silence, or of a straight line: no residual at all
        for place in out.iter_mut().step_by(stride.max(1)) {
            *place = next(0, &mut a, &mut d);
        }
    } else {
        let mask = (1u64 << bits) - 1;
        let from = &encoded[pos..];
        // The residuals whose eight bytes are all inside `encoded` (what follows the block is masked away)
        let whole = if from.len() >= 8 { count.min(((from.len() - 8) * 8) / bits + 1) } else { 0 };
        if stride == 1 {
            // The usual case (one channel in a row): every residual from its own place, nothing carried from one to the next
            // but the two sums. `whole` says that the eight bytes read for each of these are inside `from`.
            let (quick, last) = out.split_at_mut(whole);
            let source = from.as_ptr();
            for (i, place) in quick.iter_mut().enumerate() {
                let bit = i * bits;
                debug_assert!((bit >> 3) + 8 <= from.len());
                // SAFETY: i < whole, so (i * bits) / 8 + 8 <= from.len() (see `whole` above)
                let word = u64::from_le(unsafe { (source.add(bit >> 3) as *const u64).read_unaligned() });
                *place = next(((word >> (bit & 7)) & mask) as u32, &mut a, &mut d);
            }
            let mut bit = whole * bits;
            for place in last {
                let at = bit >> 3;
                let mut bytes = [0u8; 8];
                let have = (from.len() - at).min(8);
                bytes[..have].copy_from_slice(&from[at..at + have]);
                *place = next(((u64::from_le_bytes(bytes) >> (bit & 7)) & mask) as u32, &mut a, &mut d);
                bit += bits;
            }
            *p2 = a.wrapping_sub(d);
            *p1 = a;
            return Ok(end);
        }
        let mut places = out.iter_mut().step_by(stride.max(1));
        let mut bit = 0usize;
        for place in places.by_ref().take(whole) {
            let at = bit >> 3;
            let word = u64::from_le_bytes(from[at..at + 8].try_into().unwrap());
            *place = next(((word >> (bit & 7)) & mask) as u32, &mut a, &mut d);
            bit += bits;
        }
        // The last ones of the stream: the bytes that are there, the rest zero
        for place in places {
            let at = bit >> 3;
            let mut bytes = [0u8; 8];
            let have = (from.len() - at).min(8);
            bytes[..have].copy_from_slice(&from[at..at + have]);
            *place = next(((u64::from_le_bytes(bytes) >> (bit & 7)) & mask) as u32, &mut a, &mut d);
            bit += bits;
        }
    }
    *p2 = a.wrapping_sub(d);
    *p1 = a;
    Ok(end)
}

/// Decodes the next `out.len()` samples of a single-channel stream from where `cursor` was left: bit-exact with
/// `decode` when every call but the last asks for a multiple of 64 samples.
pub fn decode_next(encoded: &[u8], cursor: &mut Cursor, out: &mut [i16]) -> Result<(), Wrong> {
    let (mut pos, mut p1, mut p2) = (cursor.pos.max(0) as usize, cursor.p1, cursor.p2);
    for piece in out.chunks_mut(BLOCK) {
        pos = block(encoded, pos, &mut p1, &mut p2, piece, 1)?;
    }
    *cursor = Cursor { pos: pos as i32, p1, p2 };
    Ok(())
}

/// Fills `out` (interleaved) from a stream that holds its channels one after the other.
pub fn decode(encoded: &[u8], out: &mut [i16], channels: usize) -> Result<(), Wrong> {
    if channels == 0 {
        return Ok(());
    }
    let frames = out.len() / channels;
    let mut pos = 0;
    for c in 0..channels {
        let (mut p1, mut p2) = (0, 0);
        let mut at = 0;
        while at < frames {
            let n = BLOCK.min(frames - at);
            // The last place written is (at + n - 1) * channels + c: inside `out`
            let piece = &mut out[at * channels + c..(at + n - 1) * channels + c + 1];
            pos = block(encoded, pos, &mut p1, &mut p2, piece, channels)?;
            at += n;
        }
    }
    Ok(())
}

/// A stereo pair back from its mid and side (lossless: the side keeps the bit the mid lost).
#[inline]
fn unmix(mid: i32, side: i32) -> (i32, i32) {
    let sum = (mid << 1) | (side & 1);
    ((sum + side) >> 1, (sum - side) >> 1)
}

/// A sample in the split layout, as the bytes in hand hold it: the parts a quality does not read are 0 long.
#[derive(Clone, Copy)]
pub struct Split {
    /// Channels of the sample in the package (1 or 2).
    pub channels: usize,
    /// The bits below 16 are wanted (and part 3 is there).
    pub low: bool,
    pub mono: bool,
    pub part1: usize,
    pub part2: usize,
    pub part3: usize,
}

impl Split {
    /// Channels of what is decoded.
    pub fn out_channels(&self) -> usize {
        if self.channels == 2 && !self.mono { 2 } else { 1 }
    }
}

/// Decodes frames `from..to` of a split sample into `data` (and `low`, when wanted), both as long as the whole
/// sample: `to` is a multiple of 64 frames past `from` or the end, and the cursors are where the call before left
/// them. Part 3 starts at frame 0 of what `data` holds.
pub fn split_step(bytes: &[u8], s: &Split, first: &mut Cursor, second: &mut Cursor, from: usize, to: usize, data: &mut [i16], low: &mut [u8]) -> Result<(), Wrong> {
    let out = s.out_channels();
    if to < from || data.len() < to * out || (s.low && low.len() < to * out) {
        return Err(Wrong::Damaged);
    }
    let part1 = bytes.get(..s.part1).ok_or(Wrong::Damaged)?;
    let part2 = bytes.get(s.part1..s.part1 + s.part2).ok_or(Wrong::Damaged)?;
    let rest = bytes.get(s.part1 + s.part2..s.part1 + s.part2 + s.part3).ok_or(Wrong::Damaged)?;
    if s.low && rest.len() < to * s.channels {
        return Err(Wrong::Damaged);
    }
    if s.channels == 1 || (s.mono && !s.low) {
        decode_next(part1, first, &mut data[from..to])?;
        if s.low {
            for f in from..to {
                let v = data[f] as i32 * 256 + rest[f] as i8 as i32;
                data[f] = (v >> 8) as i16;
                low[f] = v as u8;
            }
        }
        return Ok(());
    }
    // Mid and side a piece at a time, on the stack: a multiple of 64, so the cursors stay on a block boundary
    const PIECE: usize = 4096;
    let (mut mid, mut side) = ([0i16; PIECE], [0i16; PIECE]);
    let mut at = from;
    while at < to {
        let n = PIECE.min(to - at);
        decode_next(part1, first, &mut mid[..n])?;
        decode_next(part2, second, &mut side[..n])?;
        // One loop for each quality, over slices of the same length: nothing is checked or chosen frame by frame
        let pairs = mid[..n].iter().zip(&side[..n]).map(|(&m, &s)| unmix(m as i32, s as i32));
        if !s.low {
            for (out, (l, r)) in data[2 * at..2 * (at + n)].chunks_exact_mut(2).zip(pairs) {
                out[0] = l as i16;
                out[1] = r as i16;
            }
        } else if s.mono {
            let fine = rest[2 * at..2 * (at + n)].chunks_exact(2);
            for (((out, lo), fine), (l, r)) in data[at..at + n].iter_mut().zip(&mut low[at..at + n]).zip(fine).zip(pairs) {
                let avg = (l * 256 + fine[0] as i8 as i32 + r * 256 + fine[1] as i8 as i32) >> 1;
                *out = (avg >> 8) as i16;
                *lo = avg as u8;
            }
        } else {
            let fine = rest[2 * at..2 * (at + n)].chunks_exact(2);
            let outs = data[2 * at..2 * (at + n)].chunks_exact_mut(2).zip(low[2 * at..2 * (at + n)].chunks_exact_mut(2));
            for (((out, lo), fine), (l, r)) in outs.zip(fine).zip(pairs) {
                let (vl, vr) = (l * 256 + fine[0] as i8 as i32, r * 256 + fine[1] as i8 as i32);
                out[0] = (vl >> 8) as i16;
                lo[0] = vl as u8;
                out[1] = (vr >> 8) as i16;
                lo[1] = vr as u8;
            }
        }
        at += n;
    }
    Ok(())
}

/// A sample in the plain layout.
#[derive(Clone, Copy)]
pub struct Plain {
    pub channels: usize,
    pub frames: usize,
    /// The package holds its low bytes (part 3).
    pub has_low: bool,
    /// They are wanted: else the 16 bits are the 24 rounded, as WavLoader rounds them.
    pub full: bool,
    pub mono: bool,
    pub part1: usize,
    pub part2: usize,
    pub part3: usize,
}

impl Plain {
    /// A stereo sample asked mono is mixed down (as WavLoader.DownmixToMono).
    pub fn downmix(&self) -> bool {
        self.mono && self.channels == 2
    }

    pub fn out_channels(&self) -> usize {
        if self.downmix() { 1 } else { self.channels }
    }

    pub fn low(&self) -> bool {
        self.full && self.has_low
    }
}

/// Decodes a whole plain sample into `data` (frames times `out_channels`) and, when `low()`, `low`.
pub fn plain(bytes: &[u8], p: &Plain, data: &mut [i16], low: &mut [u8]) -> Result<(), Wrong> {
    let (all, out) = (p.frames * p.channels, p.frames * p.out_channels());
    if data.len() < out || (p.low() && low.len() < out) {
        return Err(Wrong::Damaged);
    }
    let part1 = bytes.get(..p.part1).ok_or(Wrong::Damaged)?;
    let lo = if p.has_low { bytes.get(p.part1 + p.part2..p.part1 + p.part2 + p.part3).ok_or(Wrong::Damaged)? } else { &[] };
    if p.has_low && lo.len() < all {
        return Err(Wrong::Damaged);
    }
    // Mixed down to mono: the two channels are decoded apart from where the sample will stay
    let mut pair: Vec<i16> = Vec::new();
    let decoded: &mut [i16] = if p.downmix() {
        pair.try_reserve_exact(all).map_err(|_| Wrong::NoMemory)?;
        pair.resize(all, 0);
        &mut pair
    } else {
        &mut data[..all]
    };
    decode(part1, decoded, p.channels)?;
    if p.has_low && !p.full {
        for (v, &l) in decoded.iter_mut().zip(lo) {
            *v = ((((*v as i32) << 8 | l as i32) + 128) >> 8).clamp(i16::MIN as i32, i16::MAX as i32) as i16;
        }
    }
    if p.downmix() {
        for f in 0..p.frames {
            let (l, r) = (2 * f, 2 * f + 1);
            if !p.low() {
                data[f] = ((pair[l] as i32 + pair[r] as i32) >> 1) as i16;
            } else {
                let avg = ((((pair[l] as i32) << 8) | lo[l] as i32) + (((pair[r] as i32) << 8) | lo[r] as i32)) >> 1;
                data[f] = (avg >> 8) as i16;
                low[f] = avg as u8;
            }
        }
    } else if p.low() {
        low[..all].copy_from_slice(&lo[..all]);
    }
    Ok(())
}

#[cfg(test)]
pub(crate) mod tests {
    use super::*;

    /// DeltaBlock.Encode for one channel (the coder is C#'s: here only to have something to decode).
    pub(crate) fn encode(samples: &[i16]) -> Vec<u8> {
        let mut out = Vec::new();
        let (mut p1, mut p2) = (0i32, 0i32);
        for piece in samples.chunks(BLOCK) {
            let residuals: Vec<u32> = piece
                .iter()
                .map(|&x| {
                    let d = x as i32 - 2 * p1 + p2;
                    p2 = p1;
                    p1 = x as i32;
                    ((d << 1) ^ (d >> 31)) as u32
                })
                .collect();
            let bits = 32 - residuals.iter().fold(0, |a, &z| a | z).leading_zeros();
            out.push(bits as u8);
            let (mut word, mut have) = (0u64, 0u32);
            for z in residuals {
                word |= (z as u64) << have;
                have += bits;
                while have >= 8 {
                    out.push(word as u8);
                    word >>= 8;
                    have -= 8;
                }
            }
            if have > 0 {
                out.push(word as u8);
            }
        }
        out
    }

    pub(crate) fn noise(count: usize, seed: u32) -> Vec<i16> {
        let mut state = seed;
        (0..count)
            .map(|_| {
                state = state.wrapping_mul(1664525).wrapping_add(1013904223);
                (state >> 17) as i16 / 2
            })
            .collect()
    }

    /// The block decoder as it was until 28 Dec 2026, byte after byte: what the quick one must give, bit for bit.
    fn block_as_before(encoded: &[u8], mut pos: usize, p1: &mut i32, p2: &mut i32, out: &mut [i16], stride: usize) -> Result<usize, Wrong> {
        let bits = *encoded.get(pos).ok_or(Wrong::Damaged)? as u32;
        pos += 1;
        if bits > 32 {
            return Err(Wrong::Damaged);
        }
        let mask = (1u64 << bits) - 1;
        let (mut word, mut have) = (0u64, 0u32);
        let mut at = 0;
        while at < out.len() {
            while have < bits {
                word |= (*encoded.get(pos).ok_or(Wrong::Damaged)? as u64) << have;
                pos += 1;
                have += 8;
            }
            let z = (word & mask) as u32;
            word >>= bits;
            have -= bits;
            let x = (((z >> 1) as i32) ^ -((z & 1) as i32)).wrapping_add(p1.wrapping_mul(2)).wrapping_sub(*p2);
            *p2 = *p1;
            *p1 = x;
            out[at] = x as i16;
            at += stride;
        }
        Ok(pos)
    }

    #[test]
    fn the_quick_block_gives_what_the_old_one_gave_on_any_bytes() {
        // Any bytes at all, real streams or not: every width of residual, every length of block, one channel and two,
        // with the stream ending right after the block (the last residuals have fewer than eight bytes) and going on
        let mut state = 99u32;
        let mut next = move || {
            state = state.wrapping_mul(1664525).wrapping_add(1013904223);
            state >> 8
        };
        for round in 0..20000 {
            let bits = (next() % 34) as u8; // 33 is refused by both
            let count = 1 + (next() % 64) as usize;
            let stride = 1 + (round % 2) as usize;
            let more = [0usize, 0, 1, 3, 9, 40][(next() % 6) as usize];
            let short = if next() % 8 == 0 { 1 + (next() % 3) as usize } else { 0 };
            let need = (count * bits as usize).div_ceil(8);
            let mut encoded = vec![bits];
            encoded.extend((0..(need + more).saturating_sub(short)).map(|_| next() as u8));
            let len = (count - 1) * stride + 1;
            let (mut old, mut new) = (vec![0i16; len], vec![0i16; len]);
            let (start1, start2) = (next() as i32 >> 8, next() as i32 >> 8);
            let (mut a1, mut a2, mut b1, mut b2) = (start1, start2, start1, start2);
            let was = block_as_before(&encoded, 0, &mut a1, &mut a2, &mut old, stride);
            let is = block(&encoded, 0, &mut b1, &mut b2, &mut new, stride);
            assert_eq!(is, was, "bits {bits}, {count} samples, stride {stride}, {more} bytes after, {short} missing");
            if is.is_ok() {
                assert_eq!(new, old, "bits {bits}, {count} samples, stride {stride}");
                assert_eq!((b1, b2), (a1, a2));
            }
        }
    }

    /// How fast the block decoder is against the one before, on a sound like a pipe's (a tone with some noise):
    /// `cargo test --release pack::tests::speed -- --ignored --nocapture`.
    #[test]
    #[ignore]
    fn speed_of_the_block_decoder() {
        let frames = 4_000_000;
        let quiet = noise(frames, 5);
        let samples: Vec<i16> = (0..frames).map(|i| ((i as f64 * 0.05).sin() * 9000.0) as i16 + quiet[i] / 64).collect();
        let encoded = encode(&samples);
        let mut out = vec![0i16; frames];
        for (name, old) in [("before", true), ("now", false), ("before", true), ("now", false)] {
            let start = std::time::Instant::now();
            for _ in 0..5 {
                let (mut pos, mut p1, mut p2) = (0, 0, 0);
                for piece in out.chunks_mut(BLOCK) {
                    pos = if old { block_as_before(&encoded, pos, &mut p1, &mut p2, piece, 1) } else { block(&encoded, pos, &mut p1, &mut p2, piece, 1) }.unwrap();
                }
            }
            let seconds = start.elapsed().as_secs_f64() / 5.0;
            assert_eq!(out, samples);
            println!("{name}: {:.0} MB/s of cache, {:.0} MB/s of samples ({:.1} bits a sample)", encoded.len() as f64 / 1e6 / seconds, frames as f64 * 2.0 / 1e6 / seconds, encoded.len() as f64 * 8.0 / frames as f64);
        }
        // The same into memory never written before, as a load does: what the system takes to give the pages
        let start = std::time::Instant::now();
        for _ in 0..5 {
            let mut fresh = vec![0i16; frames];
            let (mut pos, mut p1, mut p2) = (0, 0, 0);
            for piece in fresh.chunks_mut(BLOCK) {
                pos = block(&encoded, pos, &mut p1, &mut p2, piece, 1).unwrap();
            }
            assert_eq!(fresh[frames - 1], samples[frames - 1]);
        }
        let seconds = start.elapsed().as_secs_f64() / 5.0;
        println!("now, into new memory: {:.0} MB/s of cache, {:.0} MB/s of samples", encoded.len() as f64 / 1e6 / seconds, frames as f64 * 2.0 / 1e6 / seconds);
    }

    #[test]
    fn a_stream_decoded_a_piece_at_a_time_is_the_whole_one() {
        let samples = noise(1000, 7);
        let encoded = encode(&samples);
        let mut whole = vec![0i16; 1000];
        decode(&encoded, &mut whole, 1).unwrap();
        assert_eq!(whole, samples);
        let mut pieces = vec![0i16; 1000];
        let mut cursor = Cursor::default();
        decode_next(&encoded, &mut cursor, &mut pieces[..128]).unwrap();
        decode_next(&encoded, &mut cursor, &mut pieces[128..960]).unwrap();
        decode_next(&encoded, &mut cursor, &mut pieces[960..]).unwrap();
        assert_eq!(pieces, samples);
        assert_eq!(cursor.pos as usize, encoded.len());
    }

    #[test]
    fn channels_one_after_the_other_come_back_interleaved() {
        let (left, right) = (noise(200, 1), noise(200, 2));
        let mut encoded = encode(&left);
        encoded.extend(encode(&right));
        let mut out = vec![0i16; 400];
        decode(&encoded, &mut out, 2).unwrap();
        for f in 0..200 {
            assert_eq!((out[2 * f], out[2 * f + 1]), (left[f], right[f]));
        }
    }

    #[test]
    fn a_stream_cut_short_is_refused_and_nothing_is_read_beyond_it() {
        let encoded = encode(&noise(300, 3));
        let mut out = vec![0i16; 300];
        assert_eq!(decode(&encoded[..encoded.len() - 5], &mut out, 1), Err(Wrong::Damaged));
        assert_eq!(decode(&[77], &mut out, 1), Err(Wrong::Damaged));
    }

    #[test]
    fn a_split_stereo_sample_comes_back_in_steps_at_every_quality() {
        // Mid and side as WholeOrganPack.Encode makes them, low bits as signed bytes
        let frames = 5000;
        let (l, r) = (noise(frames, 11), noise(frames, 12));
        let mid: Vec<i16> = (0..frames).map(|f| ((l[f] as i32 + r[f] as i32) >> 1) as i16).collect();
        let side: Vec<i16> = (0..frames).map(|f| (l[f] as i32 - r[f] as i32).clamp(-32768, 32767) as i16).collect();
        let (l, r): (Vec<i32>, Vec<i32>) = (0..frames).map(|f| unmix(mid[f] as i32, side[f] as i32)).unzip();
        let rest: Vec<u8> = noise(2 * frames, 13).iter().map(|&v| (v >> 8) as u8).collect();
        let (e1, e2) = (encode(&mid), encode(&side));
        let bytes: Vec<u8> = [e1.as_slice(), e2.as_slice(), rest.as_slice()].concat();
        for (low, mono) in [(false, false), (true, false), (true, true)] {
            let s = Split { channels: 2, low, mono, part1: e1.len(), part2: e2.len(), part3: if low { rest.len() } else { 0 } };
            let out = s.out_channels();
            let (mut data, mut lo) = (vec![0i16; frames * out], vec![0u8; frames * out]);
            let (mut a, mut b) = (Cursor::default(), Cursor::default());
            let mut at = 0;
            while at < frames {
                let to = frames.min(at + 4160);
                split_step(&bytes, &s, &mut a, &mut b, at, to, &mut data, &mut lo).unwrap();
                at = to;
            }
            for f in 0..frames {
                let (vl, vr) = (l[f] * 256 + rest[2 * f] as i8 as i32, r[f] * 256 + rest[2 * f + 1] as i8 as i32);
                if !low {
                    assert_eq!((data[2 * f] as i32, data[2 * f + 1] as i32), (l[f], r[f]));
                } else if mono {
                    let avg = (vl + vr) >> 1;
                    assert_eq!((data[f], lo[f]), ((avg >> 8) as i16, avg as u8));
                } else {
                    assert_eq!((data[2 * f], lo[2 * f], data[2 * f + 1], lo[2 * f + 1]), ((vl >> 8) as i16, vl as u8, (vr >> 8) as i16, vr as u8));
                }
            }
        }
        // 16 bit mono reads the mid alone
        let s = Split { channels: 2, low: false, mono: true, part1: e1.len(), part2: 0, part3: 0 };
        let mut data = vec![0i16; frames];
        split_step(&bytes, &s, &mut Cursor::default(), &mut Cursor::default(), 0, frames, &mut data, &mut []).unwrap();
        assert_eq!(data, mid);
    }

    #[test]
    fn a_plain_sample_is_rounded_and_mixed_down_as_the_wav_loader_does() {
        let frames = 300;
        let (l, r) = (noise(frames, 21), noise(frames, 22));
        let lo: Vec<u8> = noise(2 * frames, 23).iter().map(|&v| v as u8).collect();
        let mut bytes = encode(&l);
        bytes.extend(encode(&r));
        let part1 = bytes.len();
        bytes.extend(&lo);
        let p = Plain { channels: 2, frames, has_low: true, full: true, mono: false, part1, part2: 0, part3: lo.len() };
        let (mut data, mut low) = (vec![0i16; 2 * frames], vec![0u8; 2 * frames]);
        plain(&bytes, &p, &mut data, &mut low).unwrap();
        assert_eq!(low, lo);
        assert_eq!((data[10], data[11]), (l[5], r[5]));
        // 16 bit: rounded from the 24
        let mut rounded = vec![0i16; 2 * frames];
        plain(&bytes, &Plain { full: false, ..p }, &mut rounded, &mut []).unwrap();
        let want = (((l[5] as i32) << 8 | lo[10] as i32) + 128) >> 8;
        assert_eq!(rounded[10] as i32, want.clamp(-32768, 32767));
        // 24 bit mono: the average of the two 24-bit values
        let (mut mono, mut mono_low) = (vec![0i16; frames], vec![0u8; frames]);
        plain(&bytes, &Plain { mono: true, ..p }, &mut mono, &mut mono_low).unwrap();
        let avg = ((((l[5] as i32) << 8) | lo[10] as i32) + (((r[5] as i32) << 8) | lo[11] as i32)) >> 1;
        assert_eq!((mono[5], mono_low[5]), ((avg >> 8) as i16, avg as u8));
    }
}
