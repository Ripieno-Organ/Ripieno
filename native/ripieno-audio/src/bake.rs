//! Baking (30 Dec 2026): the tuning of a pipe put into its sample once, when the organ is loaded, instead of into every
//! note while it plays. The baked sample is the original read at the pitch the pipe is tuned to, with the finest filter
//! a voice has (64 taps, two rows blended: «Massima qualità»); a note at that pitch then copies its frames (voice.rs,
//! `whole`) and can share a wind lane (windlane.rs). The sample says what it was baked by (`SampleDesc::baked_cents`),
//! so anything else that plays it - a pipe that borrows it, a tuning changed after the load - is filtered as ever, at
//! the right pitch. The measures that led here: docs/claude-memory/bake-at-load-study-29dec.md.
//!
//! The one owner of the filter and of where a sample's own points (loop, cue, release start) fall once baked: the
//! loader calls it for the samples whole in memory, the decoders for those read on demand.
//!
//! A loop must stay a whole number of frames. So the pitch is nudged to the nearest that makes it so, and a short loop
//! is written several times over until the nudge is under `NEAR_CENTS` (the study: 13 cents at worst with one turn, 0.04
//! with several, for 0.6 % more frames).

use crate::{FINEST_PHASES, FINEST_TAPS, finest_table};

/// The nudge of the pitch a loop may cost, in cents, and the most frames its turns may come to.
const NEAR_CENTS: f64 = 0.02;
const MOST_LOOP: usize = 40_000;

/// How a sample is baked: worked out before any frame is read, from what its header says. Same layout as NativeBakePlan in C#.
#[repr(C)]
#[derive(Clone, Copy, Debug, PartialEq)]
pub struct Plan {
    /// Frames of the source gone by for each frame baked: the pitch ratio, nudged for the loop.
    pub step: f64,
    /// The cents really baked (`step` in cents): what the sample must say of itself.
    pub cents: f64,
    /// Frames of the baked sample.
    pub frames: i32,
    /// Its loop, inclusive; -1 and -1 without.
    pub loop_start: i32,
    pub loop_end: i32,
    /// Times the source's loop is written (1 = as it is).
    pub turns: i32,
    /// The source: its frames and its loop (inclusive; -1 without).
    pub source_frames: i32,
    pub source_loop_start: i32,
    pub source_loop_end: i32,
    pub pad: i32,
}

impl Plan {
    /// For `frames` frames with the loop `looped` (inclusive), retuned by `cents`. None when there is nothing to bake.
    pub fn new(frames: i32, looped: Option<(i32, i32)>, cents: f64) -> Option<Plan> {
        let looped = looped.filter(|(a, e)| *a >= 0 && *e >= *a && *e < frames);
        if frames < 2 || cents == 0.0 || !cents.is_finite() || cents.abs() > 2400.0 {
            return None;
        }
        let wanted = 2f64.powf(cents / 1200.0);
        let (mut step, mut turns, mut period) = (wanted, 1usize, 0usize);
        if let Some((a, e)) = looped {
            let len = (e - a + 1) as usize;
            let mut best = f64::MAX;
            for m in 1.. {
                let x = (m * len) as f64;
                let per = (x / wanted).round().max(1.0);
                let nudge = (1200.0 * (x / per / wanted).log2()).abs();
                if nudge < best {
                    (best, step, turns, period) = (nudge, x / per, m, per as usize);
                }
                if best <= NEAR_CENTS || (m + 1) * len > MOST_LOOP {
                    break;
                }
            }
        }
        let extra = looped.map_or(0, |(a, e)| (turns - 1) * (e - a + 1) as usize);
        let all = frames as usize + extra;
        let mut baked = ((all - 1) as f64 / step) as usize + 1;
        let (mut loop_start, mut loop_end) = (-1, -1);
        if let Some((a, _)) = looped {
            // The loop begins on a whole frame, so it may end a frame past the source's last (a loop that ends with
            // its file): the sample is that much longer, and what the filter reads there is the loop's start
            let n0 = (a as f64 / step).ceil() as usize;
            baked = baked.max(n0 + period);
            (loop_start, loop_end) = (n0 as i32, (n0 + period - 1) as i32);
        }
        if baked > i32::MAX as usize / 4 {
            return None;
        }
        Some(Plan {
            step,
            cents: 1200.0 * step.log2(),
            frames: baked as i32,
            loop_start,
            loop_end,
            turns: turns as i32,
            source_frames: frames,
            source_loop_start: looped.map_or(-1, |l| l.0),
            source_loop_end: looped.map_or(-1, |l| l.1),
            pad: 0,
        })
    }

    fn source_loop(&self) -> Option<(usize, usize)> {
        (self.source_loop_start >= 0).then_some((self.source_loop_start as usize, self.source_loop_end as usize))
    }

    /// Frames added to the source by writing its loop `turns` times.
    fn extra(&self) -> usize {
        self.source_loop().map_or(0, |(a, e)| (self.turns.max(1) as usize - 1) * (e - a + 1))
    }

    /// Where frame `at` of the source (a cue point, the start of a release) is in the baked sample.
    pub fn place(&self, at: i32) -> i32 {
        let after = self.source_loop().is_some_and(|(_, e)| at as usize > e);
        let moved = at.max(0) as f64 + if after { self.extra() as f64 } else { 0.0 };
        // What comes after the loop stays after it (a release 6 frames past the loop's end, as the sets made for
        // GrandOrgue have it, could round back onto the loop's last frame, where the filter reads the loop's start)
        let least = if after { self.loop_end + 1 } else { 0 };
        ((moved / self.step).round() as i32).clamp(least.min(self.frames - 1), self.frames - 1)
    }
}

/// Bakes `data` (interleaved, `channels` 1 or 2, with the low bytes of 24-bit material in `low` or none) into `out`
/// (and `out_low` when `low` is given), which hold the plan's frames. False when it cannot (no table, a plan that is
/// not of this sample, room too small): nothing is to be played from `out` then.
pub fn bake(plan: &Plan, data: &[i16], low: Option<&[u8]>, channels: usize, out: &mut [i16], out_low: Option<&mut [u8]>) -> bool {
    let (frames, baked) = (plan.source_frames.max(0) as usize, plan.frames.max(0) as usize);
    if data.len() < frames * channels || out.len() < baked * channels {
        return false;
    }
    Stream::new().advance(plan, data, low, channels, frames, out, out_low) == baked && baked > 0
}

/// Baked frames worked at a time: the stretch of the source they read stays in the processor's cache.
const PIECE: usize = 2048;

/// The source as the filter reads it: its loop written `turns` times, silence before its start and after its end.
struct Source {
    frames: usize,
    /// The frame after the loop's end (the frames, without a loop), the loop's length, its start.
    split: usize,
    len: usize,
    start: usize,
    /// Frames the turns add, and where they end.
    extra: usize,
    end: usize,
}

impl Source {
    fn of(plan: &Plan) -> Source {
        let (frames, looped, extra) = (plan.source_frames.max(0) as usize, plan.source_loop(), plan.extra());
        let split = looped.map_or(frames, |(_, e)| e + 1);
        Source { frames, split, len: looped.map_or(0, |(a, e)| e - a + 1), start: looped.map_or(0, |(a, _)| a), extra, end: split + extra }
    }

    /// The source frame at `u` of the source with its turns written out; `turning`: past the loop's end comes the
    /// loop's own start, as a voice that turns there hears it (else what follows the loop in the file).
    #[inline(always)]
    fn at(&self, u: isize, turning: bool) -> Option<usize> {
        if u < 0 {
            return None;
        }
        let u = u as usize;
        if u < self.split {
            Some(u)
        } else if u < self.end {
            Some(self.split - self.len + (u - self.split) % self.len)
        } else if turning {
            Some(self.start + (u - self.end) % self.len)
        } else {
            Some(u - self.extra).filter(|f| *f < self.frames)
        }
    }

    /// Up to which baked frame (under `stop`) the first `have` frames of the source are all the filter reads.
    fn ready(&self, step: f64, have: usize, turning: bool, stop: usize) -> usize {
        if have >= if turning { self.split } else { self.frames } {
            return stop;
        }
        // Baked frame n reads up to floor(n * step) + half the taps of the source with its turns
        let back = if turning { 0 } else { self.extra };
        let ok = |n: usize| ((n as f64 * step) as usize + FINEST_TAPS / 2).saturating_sub(back) < have;
        let mut n = ((((have + back) as f64 - (FINEST_TAPS / 2) as f64) / step).floor().max(0.0) as usize).min(stop);
        while n > 0 && !ok(n - 1) {
            n -= 1;
        }
        while n < stop && ok(n) {
            n += 1;
        }
        n
    }
}

/// A sample baked a piece at a time, as its frames come (the decoders of the samples read on demand, decoders.rs):
/// every call writes the baked frames that the source frames there so far allow. All at once it is `bake`: the same
/// frames, bit for bit, however the source came.
pub struct Stream {
    done: usize,
    x: Vec<f32>,
    y: Vec<f32>,
}

impl Stream {
    pub fn new() -> Stream {
        Stream { done: 0, x: Vec::new(), y: vec![0f32; 2 * PIECE] }
    }

    /// The first `have` frames of the source are in `data` (and `low`) for good: bakes what they allow into `out`
    /// (and `out_low`), which hold the plan's frames - or only the first of them (the start of a sample read on
    /// demand: no frame is baked beyond their room) - and says how many baked frames are final. Nothing is done
    /// (the frames final before are returned) when the buffers are not the plan's.
    pub fn advance(&mut self, plan: &Plan, data: &[i16], low: Option<&[u8]>, channels: usize, have: usize, out: &mut [i16], out_low: Option<&mut [u8]>) -> usize {
        self.advance_by(plan, data, low, channels, have, out, out_low, usize::MAX)
    }

    /// `advance`, but `most` baked frames at most in this call: the decoders work a little at a time between two
    /// blocks of the audio, and a short loop written many times over is tens of thousands of frames ready at once.
    #[allow(clippy::too_many_arguments)]
    pub fn advance_by(&mut self, plan: &Plan, data: &[i16], low: Option<&[u8]>, channels: usize, have: usize, out: &mut [i16], mut out_low: Option<&mut [u8]>, most: usize) -> usize {
        let table = finest_table();
        let (frames, baked) = (plan.source_frames.max(0) as usize, plan.frames.max(0) as usize);
        let have = have.min(frames);
        if table.is_empty() || !(1..=2).contains(&channels) || data.len() < have * channels || !(plan.step > 0.0)
            || low.is_some_and(|l| l.len() < have * channels) || out_low.as_ref().is_some_and(|l| l.len() < out.len()) || low.is_some() != out_low.is_some()
        {
            return self.done;
        }
        let baked = baked.min(out.len() / channels).min(self.done.saturating_add(most));
        let source = Source::of(plan);
        // Up to the loop's end the filter reads the loop's own start past it
        let turns_until = if plan.loop_end >= 0 { (plan.loop_end as usize + 1).min(baked) } else { 0 };
        let half = (FINEST_TAPS / 2) as isize;
        loop {
            let turning = self.done < turns_until;
            let to = source.ready(plan.step, have, turning, if turning { turns_until.min(baked) } else { baked }).min(self.done + PIECE);
            if to <= self.done {
                break;
            }
            // The stretch of the source these frames read, as stereo floats in 16-bit units
            let first = (self.done as f64 * plan.step) as isize + 1 - half;
            let last = ((to - 1) as f64 * plan.step) as isize + half;
            fill(&mut self.x, &source, first, (last - first + 1) as usize, turning, 0, have, data, low, channels);
            let y = &mut self.y[..channels * (to - self.done)];
            run(table, &self.x, channels, first, plan.step, self.done, to, y);
            let range = self.done * channels..to * channels;
            store(y, &mut out[range.clone()], out_low.as_mut().map(|l| &mut l[range]));
            self.done = to;
        }
        self.done
    }
}

/// `count` frames of the source from `u` (of the source with its turns written out) into `x` as the filter reads
/// them: floats in 16-bit units, one stretch a channel, the left then the right (31 Dec 2026: side by side in pairs
/// the filter had to spread every row of the table over the pairs, and a mono sample was filtered twice, half of it
/// thrown away). `data` (and `low`) hold the source's frames from `base` up to `have`; anything else is silence.
#[allow(clippy::too_many_arguments)]
fn fill(x: &mut Vec<f32>, source: &Source, u: isize, count: usize, turning: bool, base: usize, have: usize, data: &[i16], low: Option<&[u8]>, channels: usize) {
    x.clear();
    x.resize(channels * count, 0.0);
    let value = |i: usize| data[i] as f32 + low.map_or(0.0, |l| l[i] as f32 * (1.0 / 256.0));
    // The straight stretch (most of a sample): frame after frame, no question asked of each
    let straight = u >= 0 && u as usize >= base && u as usize + count <= source.split.min(have);
    for (c, x) in x.chunks_exact_mut(count.max(1)).enumerate().take(channels) {
        if straight {
            let from = (u as usize - base) * channels + c;
            match low {
                Some(l) => x.iter_mut().zip(data[from..].iter().step_by(channels)).zip(l[from..].iter().step_by(channels))
                    .for_each(|((x, &d), &l)| *x = d as f32 + l as f32 * (1.0 / 256.0)),
                None => x.iter_mut().zip(data[from..].iter().step_by(channels)).for_each(|(x, &d)| *x = d as f32),
            }
            continue;
        }
        for (k, x) in x.iter_mut().enumerate() {
            let Some(f) = source.at(u + k as isize, turning).filter(|f| *f >= base && *f < have) else { continue };
            *x = value((f - base) * channels + c);
        }
    }
}

/// Baked frames (floats in 16-bit units, the channels side by side) as the samples keep them.
fn store(y: &[f32], out: &mut [i16], low: Option<&mut [u8]>) {
    match low {
        Some(l) => out.iter_mut().zip(l.iter_mut()).zip(y).for_each(|((o, l), &v)| {
            let q = near(v * 256.0).clamp(-8_388_608, 8_388_607);
            *o = (q >> 8) as i16;
            *l = q as u8;
        }),
        None => out.iter_mut().zip(y).for_each(|(o, &v)| *o = near(v).clamp(-32768, 32767) as i16),
    }
}

/// A stretch of the baked sample from a stretch of its source alone: `data` (and `low`) hold `count` frames of the
/// source from its frame `first` - the moments from the cue point of a sample read on demand, with a few frames
/// before it - and `out` gets the baked frames from `from` on, as many as those frames allow and `out` has room
/// for. Only past the loop (or without one: `data` may begin in the loop's last turn, the frames before a release that
/// follows it); what the filter reads before `first` is silence, so the baked frames are the whole baking's when
/// `data` begins half the filter's taps before what `from` reads. Returns the frames baked.
pub fn part(plan: &Plan, data: &[i16], low: Option<&[u8]>, channels: usize, first: usize, from: usize, out: &mut [i16], mut out_low: Option<&mut [u8]>) -> usize {
    let table = finest_table();
    let source = Source::of(plan);
    let (baked, half) = (plan.frames.max(0) as usize, (FINEST_TAPS / 2) as isize);
    if table.is_empty() || !(1..=2).contains(&channels) || !(plan.step > 0.0) || low.is_some_and(|l| l.len() < data.len()) || out_low.as_ref().is_some_and(|l| l.len() < out.len())
        || low.is_some() != out_low.is_some() || from >= baked || (plan.loop_end >= 0 && from <= plan.loop_end as usize) || (source.len > 0 && first + source.len < source.split)
    {
        return 0;
    }
    let have = (first + data.len() / channels).min(source.frames);
    let to = source.ready(plan.step, have, false, baked).min(from + out.len() / channels);
    let (mut x, mut y, mut at) = (Vec::new(), vec![0f32; 2 * PIECE], from);
    while at < to {
        let next = to.min(at + PIECE);
        let (start, last) = ((at as f64 * plan.step) as isize + 1 - half, ((next - 1) as f64 * plan.step) as isize + half);
        fill(&mut x, &source, start, (last - start + 1) as usize, false, first, have, data, low, channels);
        let y = &mut y[..channels * (next - at)];
        run(table, &x, channels, start, plan.step, at, next, y);
        let range = (at - from) * channels..(next - from) * channels;
        store(y, &mut out[range.clone()], out_low.as_mut().map(|l| &mut l[range]));
        at = next;
    }
    to.saturating_sub(from)
}

/// The nearest whole number, halves away from zero as `round` (which is a call on processors without SSE4.1).
#[inline(always)]
fn near(v: f32) -> i32 {
    (v + 0.5f32.copysign(v)) as i32
}

/// Frames `from..to` of the baked sample into `y` (its channels side by side, from its start), each read at
/// `n * step` from `x`: one stretch a channel, the left then the right, whose first frame is frame `origin` of the source.
#[allow(clippy::too_many_arguments)]
fn run(table: &[f32], x: &[f32], channels: usize, origin: isize, step: f64, from: usize, to: usize, y: &mut [f32]) {
    if to <= from {
        return;
    }
    // Every read and write is inside its slice: checked once here, not at every frame
    let half = (FINEST_TAPS / 2) as isize;
    let (first, last) = ((from as f64 * step) as isize + 1 - half - origin, ((to - 1) as f64 * step) as isize + 1 - half - origin);
    assert!((1..=2).contains(&channels) && first >= 0 && last as usize + FINEST_TAPS <= x.len() / channels && channels * (to - from) <= y.len()
        && table.len() >= (FINEST_PHASES + 1) * FINEST_TAPS);
    #[cfg(target_arch = "x86_64")]
    {
        if std::is_x86_feature_detected!("avx2") && std::is_x86_feature_detected!("fma") {
            // SAFETY: the processor has the instructions asked for, and every read and write is inside its slice
            return unsafe { run_wide(table, x, channels, origin, step, from, to, y) };
        }
        if std::is_x86_feature_detected!("avx") {
            // SAFETY: as above
            return unsafe { run_avx(table, x, channels, origin, step, from, to, y) };
        }
        // SAFETY: SSE2 is part of every x86_64, and every read and write is inside its slice
        return unsafe { run_sse(table, x, channels, origin, step, from, to, y) };
    }
    #[allow(unreachable_code)]
    run_plain(table, x, channels, origin, step, from, to, y)
}

/// Where frame `n` reads: the first of its 64 frames in a channel's stretch of `x`, the row of the table and how far
/// towards the next.
#[inline(always)]
fn reads(n: usize, step: f64, origin: isize) -> (usize, usize, f32) {
    let pos = n as f64 * step;
    let i = pos as usize;
    let place = (pos - i as f64) * FINEST_PHASES as f64;
    let p = (place as usize).min(FINEST_PHASES - 1);
    ((i as isize + 1 - (FINEST_TAPS / 2) as isize - origin) as usize, p * FINEST_TAPS, (place - p as f64) as f32)
}

/// Eight taps at a time: the two rows blended once, then summed against each channel. The sums of a channel go on
/// four accumulators: on one, every multiply-add waited for the one before.
#[cfg(target_arch = "x86_64")]
#[target_feature(enable = "avx2,fma")]
#[allow(clippy::too_many_arguments)]
unsafe fn run_wide(table: &[f32], x: &[f32], channels: usize, origin: isize, step: f64, from: usize, to: usize, y: &mut [f32]) {
    // SAFETY: `run` checked that every read and write below is inside its slice
    unsafe {
        use std::arch::x86_64::*;
        const { assert!(FINEST_TAPS == 64) };
        #[inline(always)]
        unsafe fn sum(s: [__m256; 4]) -> f32 {
            unsafe {
                let s = _mm256_add_ps(_mm256_add_ps(s[0], s[1]), _mm256_add_ps(s[2], s[3]));
                let s = _mm_add_ps(_mm256_castps256_ps128(s), _mm256_extractf128_ps(s, 1));
                let s = _mm_add_ps(s, _mm_movehl_ps(s, s));
                _mm_cvtss_f32(_mm_add_ss(s, _mm_shuffle_ps(s, s, 1)))
            }
        }
        let (table, left, y) = (table.as_ptr(), x.as_ptr(), y.as_mut_ptr());
        let right = left.add(x.len() / channels * (channels - 1));
        for n in from..to {
            let (first, row, t) = reads(n, step, origin);
            let (a, b, l, r, t) = (table.add(row), table.add(row + FINEST_TAPS), left.add(first), right.add(first), _mm256_set1_ps(t));
            let (mut sl, mut sr) = ([_mm256_setzero_ps(); 4], [_mm256_setzero_ps(); 4]);
            if channels == 2 {
                for k in 0..FINEST_TAPS / 8 {
                    let h = _mm256_loadu_ps(a.add(8 * k));
                    let h = _mm256_fmadd_ps(_mm256_sub_ps(_mm256_loadu_ps(b.add(8 * k)), h), t, h);
                    let j = k & 3;
                    sl[j] = _mm256_fmadd_ps(_mm256_loadu_ps(l.add(8 * k)), h, sl[j]);
                    sr[j] = _mm256_fmadd_ps(_mm256_loadu_ps(r.add(8 * k)), h, sr[j]);
                }
                *y.add(2 * (n - from)) = sum(sl);
                *y.add(2 * (n - from) + 1) = sum(sr);
            } else {
                for k in 0..FINEST_TAPS / 8 {
                    let h = _mm256_loadu_ps(a.add(8 * k));
                    let h = _mm256_fmadd_ps(_mm256_sub_ps(_mm256_loadu_ps(b.add(8 * k)), h), t, h);
                    sl[k & 3] = _mm256_fmadd_ps(_mm256_loadu_ps(l.add(8 * k)), h, sl[k & 3]);
                }
                *y.add(n - from) = sum(sl);
            }
        }
    }
}

/// The same for the processors with AVX and neither AVX2 nor FMA (2011-2013: the organ's Xeon E3-1230 V2): eight
/// taps at a time, multiply and add apart.
#[cfg(target_arch = "x86_64")]
#[target_feature(enable = "avx")]
#[allow(clippy::too_many_arguments)]
unsafe fn run_avx(table: &[f32], x: &[f32], channels: usize, origin: isize, step: f64, from: usize, to: usize, y: &mut [f32]) {
    // SAFETY: `run` checked that every read and write below is inside its slice
    unsafe {
        use std::arch::x86_64::*;
        const { assert!(FINEST_TAPS == 64) };
        #[inline(always)]
        unsafe fn sum(s: [__m256; 4]) -> f32 {
            unsafe {
                let s = _mm256_add_ps(_mm256_add_ps(s[0], s[1]), _mm256_add_ps(s[2], s[3]));
                let s = _mm_add_ps(_mm256_castps256_ps128(s), _mm256_extractf128_ps(s, 1));
                let s = _mm_add_ps(s, _mm_movehl_ps(s, s));
                _mm_cvtss_f32(_mm_add_ss(s, _mm_shuffle_ps(s, s, 1)))
            }
        }
        let (table, left, y) = (table.as_ptr(), x.as_ptr(), y.as_mut_ptr());
        let right = left.add(x.len() / channels * (channels - 1));
        for n in from..to {
            let (first, row, t) = reads(n, step, origin);
            let (a, b, l, r, t) = (table.add(row), table.add(row + FINEST_TAPS), left.add(first), right.add(first), _mm256_set1_ps(t));
            let (mut sl, mut sr) = ([_mm256_setzero_ps(); 4], [_mm256_setzero_ps(); 4]);
            for k in 0..FINEST_TAPS / 8 {
                let h = _mm256_loadu_ps(a.add(8 * k));
                let h = _mm256_add_ps(h, _mm256_mul_ps(_mm256_sub_ps(_mm256_loadu_ps(b.add(8 * k)), h), t));
                let j = k & 3;
                sl[j] = _mm256_add_ps(sl[j], _mm256_mul_ps(_mm256_loadu_ps(l.add(8 * k)), h));
                if channels == 2 {
                    sr[j] = _mm256_add_ps(sr[j], _mm256_mul_ps(_mm256_loadu_ps(r.add(8 * k)), h));
                }
            }
            *y.add(channels * (n - from)) = sum(sl);
            if channels == 2 {
                *y.add(2 * (n - from) + 1) = sum(sr);
            }
        }
    }
}

/// The same four taps at a time, for the processors without AVX.
#[cfg(target_arch = "x86_64")]
#[allow(clippy::too_many_arguments)]
unsafe fn run_sse(table: &[f32], x: &[f32], channels: usize, origin: isize, step: f64, from: usize, to: usize, y: &mut [f32]) {
    // SAFETY: `run` checked that every read and write below is inside its slice
    unsafe {
        use std::arch::x86_64::*;
        #[inline(always)]
        unsafe fn sum(s: [__m128; 4]) -> f32 {
            unsafe {
                let s = _mm_add_ps(_mm_add_ps(s[0], s[1]), _mm_add_ps(s[2], s[3]));
                let s = _mm_add_ps(s, _mm_movehl_ps(s, s));
                _mm_cvtss_f32(_mm_add_ss(s, _mm_shuffle_ps(s, s, 1)))
            }
        }
        let (table, left, y) = (table.as_ptr(), x.as_ptr(), y.as_mut_ptr());
        let right = left.add(x.len() / channels * (channels - 1));
        for n in from..to {
            let (first, row, t) = reads(n, step, origin);
            let (a, b, l, r, t) = (table.add(row), table.add(row + FINEST_TAPS), left.add(first), right.add(first), _mm_set1_ps(t));
            let (mut sl, mut sr) = ([_mm_setzero_ps(); 4], [_mm_setzero_ps(); 4]);
            for k in 0..FINEST_TAPS / 4 {
                let h = _mm_loadu_ps(a.add(4 * k));
                let h = _mm_add_ps(h, _mm_mul_ps(_mm_sub_ps(_mm_loadu_ps(b.add(4 * k)), h), t));
                let j = k & 3;
                sl[j] = _mm_add_ps(sl[j], _mm_mul_ps(_mm_loadu_ps(l.add(4 * k)), h));
                if channels == 2 {
                    sr[j] = _mm_add_ps(sr[j], _mm_mul_ps(_mm_loadu_ps(r.add(4 * k)), h));
                }
            }
            *y.add(channels * (n - from)) = sum(sl);
            if channels == 2 {
                *y.add(2 * (n - from) + 1) = sum(sr);
            }
        }
    }
}

#[inline(always)]
#[allow(clippy::too_many_arguments)]
fn run_plain(table: &[f32], x: &[f32], channels: usize, origin: isize, step: f64, from: usize, to: usize, y: &mut [f32]) {
    let mut row = [0.0f32; FINEST_TAPS];
    let len = x.len() / channels;
    for n in from..to {
        let (first, at, t) = reads(n, step, origin);
        let (a, b) = (&table[at..at + FINEST_TAPS], &table[at + FINEST_TAPS..at + 2 * FINEST_TAPS]);
        for ((r, a), b) in row.iter_mut().zip(a).zip(b) {
            *r = a + (b - a) * t;
        }
        for c in 0..channels {
            y[channels * (n - from) + c] = one(&x[c * len + first..c * len + first + FINEST_TAPS], &row);
        }
    }
}

/// The 64 taps of one channel's stretch, eight partial sums.
#[inline(always)]
fn one(x: &[f32], h: &[f32; FINEST_TAPS]) -> f32 {
    let mut acc = [0.0f32; 8];
    for q in 0..FINEST_TAPS / 8 {
        for j in 0..8 {
            acc[j] += x[8 * q + j] * h[8 * q + j];
        }
    }
    ((acc[0] + acc[1]) + (acc[2] + acc[3])) + ((acc[4] + acc[5]) + (acc[6] + acc[7]))
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::engine_tests::{init_table, sample_voice};

    const PAD: usize = FINEST_TAPS;

    /// A tone that turns a whole number of times in its loop (frames / 4 .. frames - 40), with the low bytes of 24 bits.
    fn tone(frames: usize, channels: usize) -> (Vec<i16>, Vec<u8>, (i32, i32)) {
        let (a, e) = (frames / 4, frames - 40);
        let turn = (e - a + 1) as f64;
        let (mut data, mut low) = (Vec::new(), Vec::new());
        for n in 0..frames {
            for c in 0..channels {
                let m = n as f64 - a as f64 + 5.0 * c as f64;
                let v = 9000.0 * (std::f64::consts::TAU * (turn / 41.0).round() / turn * m).sin() + 2500.0 * (std::f64::consts::TAU * (turn / 7.3).round() / turn * m).sin();
                let q = (v * 256.0).round() as i32;
                data.push((q >> 8) as i16);
                low.push(q as u8);
            }
        }
        (data, low, (a as i32, e as i32))
    }

    /// What a voice plays of a sample: `frames` frames at `step`, with the finest filter, from its start through its loop.
    fn played(data: &[i16], low: Option<&[u8]>, channels: usize, looped: (i32, i32), step: f64, frames: usize) -> Vec<f32> {
        let mut v = sample_voice(data, low, channels as i32, 1);
        (v.pos, v.step, v.polyphase, v.loop_start, v.loop_end, v.last_gain) = (0.0, step, 3, looped.0, looped.1, 1.0);
        let mut out = vec![0f32; 2 * frames];
        assert!(v.mix(&mut out, 1.0, 1.0, 1.0, 1.0, 0.0));
        out
    }

    /// The plan: the loop a whole number of frames, the pitch within the nudge allowed, the points where they belong.
    #[test]
    fn a_plan_keeps_the_loop_whole_and_the_pitch_near() {
        for (frames, looped, cents) in [(40_000, Some((10_000, 39_959)), 80.0), (40_000, Some((30_000, 30_062)), -31.7), (5_000, Some((100, 4_000)), 3.4), (9_000, None, -125.0), (40_000, Some((0, 39_999)), 204.0), (5_000, Some((100, 4_999)), -30.0), (5_000, Some((100, 4_999)), 7.0)] {
            let plan = Plan::new(frames, looped, cents).unwrap();
            assert!((plan.cents - cents).abs() <= if looped.is_some() { NEAR_CENTS.max(1200.0 * (1.0 + 0.5 / (MOST_LOOP as f64 / 2f64.powf(cents / 1200.0))).log2()) } else { 1e-9 }, "{frames} {looped:?} {cents}: {}", plan.cents);
            if let Some((a, e)) = looped {
                let turns = plan.turns as f64 * (e - a + 1) as f64;
                // As many source frames in the loop as the baked loop reads, to the frame
                assert!(((plan.loop_end - plan.loop_start + 1) as f64 * plan.step - turns).abs() < 1e-6);
                assert!(plan.loop_start >= 0 && plan.loop_end < plan.frames && plan.place(a) <= plan.loop_start);
                // What comes after the loop is placed after it, however near
                assert!(e + 1 >= frames || plan.place(e + 1) > plan.loop_end);
            } else {
                assert_eq!((plan.loop_start, plan.loop_end, plan.turns), (-1, -1, 1));
            }
            assert_eq!(plan.place(0), 0);
            assert!((plan.frames as f64 * plan.step - (frames as f64 + plan.extra() as f64)).abs() < 2.0 * plan.step.max(1.0));
        }
        assert_eq!(Plan::new(40_000, None, 0.0), None);
    }

    /// The baked sample copied is what the voice played filtering the original at that pitch: the same frames, through
    /// the loop and round it many times, mono and stereo, 16 and 24 bit. (16 bit: the rounding of the baked frames.)
    #[test]
    fn baked_and_copied_is_the_original_filtered_at_that_pitch() {
        init_table();
        for channels in [2usize, 1] {
            for fine in [true, false] {
                for cents in [80.0, -31.7, 3.4] {
                    let (data, low, looped) = tone(12_000, channels);
                    let low = fine.then_some(&low[..]);
                    let plan = Plan::new(12_000, Some(looped), cents).unwrap();
                    let mut out = vec![0i16; plan.frames as usize * channels];
                    let mut out_low = vec![0u8; out.len()];
                    assert!(bake(&plan, &data, low, channels, &mut out, fine.then_some(&mut out_low[..])));
                    let frames = 60_000;
                    let live = played(&data, low, channels, looped, plan.step, frames);
                    let copied = played(&out, fine.then_some(&out_low[..]), channels, (plan.loop_start, plan.loop_end), 1.0, frames);
                    let (mut error, mut power) = (0f64, 0f64);
                    for (a, b) in live.iter().zip(&copied) {
                        error += ((a - b) as f64).powi(2);
                        power += (*a as f64).powi(2);
                    }
                    let db = 10.0 * (error / power).log10();
                    assert!(db < if fine { -110.0 } else { -85.0 }, "{channels} channels, 24 bit {fine}, {cents} cents: {db:.1} dB");
                }
            }
        }
    }
    /// Baked a piece at a time, as the decoders give the source, it is the sample baked at once, bit for bit: with a
    /// loop, a short loop written several times, no loop; mono and stereo, 16 and 24 bit, pieces of every size.
    #[test]
    fn baked_in_pieces_is_baked_at_once() {
        init_table();
        for (frames, looped, cents) in [(12_000usize, true, 80.0), (12_000, true, -31.7), (9_000, false, -125.0), (9_000, false, 204.0), (3_000, true, 3.4)] {
            for channels in [2usize, 1] {
                for fine in [true, false] {
                    let (data, low, mut turn) = tone(frames, channels);
                    if frames == 3_000 {
                        // A loop of 63 frames: written many times over
                        turn = (2_000, 2_062);
                    }
                    let plan = Plan::new(frames as i32, looped.then_some(turn), cents).unwrap();
                    let low = fine.then_some(&low[..]);
                    let len = plan.frames as usize * channels;
                    let (mut whole, mut whole_low) = (vec![0i16; len], vec![0u8; len]);
                    assert!(bake(&plan, &data, low, channels, &mut whole, fine.then_some(&mut whole_low[..])));
                    for piece in [1usize, 17, 64, 700, 4800, 100_000] {
                        let (mut out, mut out_low) = (vec![0i16; len], vec![0u8; len]);
                        let (mut stream, mut have, mut done) = (Stream::new(), 0, 0);
                        while have < frames {
                            have = frames.min(have + piece);
                            let now = stream.advance(&plan, &data[..have * channels], low.map(|l| &l[..have * channels]), channels, have, &mut out, fine.then_some(&mut out_low[..]));
                            assert!(now >= done && now <= plan.frames as usize);
                            // What is final stays as it is, and is what the whole baking gives
                            assert!(out[..now * channels] == whole[..now * channels], "{frames} frames, loop {looped}, {cents} cents, pieces of {piece}: {have} frames in");
                            done = now;
                        }
                        assert_eq!(done, plan.frames as usize);
                        assert!(out == whole && out_low == whole_low, "{frames} frames, loop {looped}, {cents} cents, pieces of {piece}");
                    }
                }
            }
        }
    }

    /// What the load bakes of a sample read on demand - its start, and the moments from its cue point read with a few
    /// frames before them - are the very frames the whole baking gives there (the voice moves from one to the other).
    #[test]
    fn the_start_and_the_cue_window_baked_alone_are_the_whole_baking() {
        init_table();
        for channels in [2usize, 1] {
            for (looped, cents) in [(true, 41.0), (false, -73.0)] {
                let frames = 60_000usize;
                let (data, low, _) = tone(frames, channels);
                let plan = Plan::new(frames as i32, looped.then_some((20_000, 29_999)), cents).unwrap();
                let len = plan.frames as usize * channels;
                let (mut whole, mut whole_low) = (vec![0i16; len], vec![0u8; len]);
                assert!(bake(&plan, &data, Some(&low), channels, &mut whole, Some(&mut whole_low)));
                // The start: 24 000 frames of the source, into room for more than they give
                let head = 24_000usize;
                let (mut out, mut out_low) = (vec![0i16; head * 2 * channels], vec![0u8; head * 2 * channels]);
                let n = Stream::new().advance(&plan, &data[..head * channels], Some(&low[..head * channels]), channels, head, &mut out, Some(&mut out_low));
                assert!(n > 1000 && n * channels <= out.len() && n as f64 >= (head - 40) as f64 / plan.step - 1.0 || looped);
                assert!(out[..n * channels] == whole[..n * channels] && out_low[..n * channels] == whole_low[..n * channels], "{channels} channels, {cents}: the start");
                // And room for less than they give: no frame beyond it
                let mut small = vec![0i16; 500 * channels];
                assert_eq!(Stream::new().advance(&plan, &data[..head * channels], None, channels, head, &mut small, None), 500);
                // The cue window: 24 000 frames from frame 35 000, read from 40 frames before
                // (6 frames after the loop, as the sets made for GrandOrgue have it: the lead is the loop's end)
                let (cue, lead) = (if looped { 30_006usize } else { 35_000 }, 40usize);
                let from = plan.place(cue as i32) as usize;
                let range = (cue - lead) * channels..(cue + head) * channels;
                let (mut out, mut out_low) = (vec![0i16; head * 2 * channels], vec![0u8; head * 2 * channels]);
                let n = part(&plan, &data[range.clone()], Some(&low[range]), channels, cue - lead, from, &mut out, Some(&mut out_low));
                assert!(n as f64 >= (head - 40) as f64 / plan.step - 1.0, "{n}");
                assert!(out[..n * channels] == whole[from * channels..(from + n) * channels], "{channels} channels, {cents}: the cue window");
                assert!(out_low[..n * channels] == whole_low[from * channels..(from + n) * channels]);
            }
        }
    }

    /// The lanes written by hand for each kind of processor give the plain loop's frames (the order of the sums apart).
    #[cfg(target_arch = "x86_64")]
    #[test]
    fn every_lane_of_the_filter_gives_the_plain_frames() {
        init_table();
        let frames = 5000usize;
        let x: Vec<f32> = (0..2 * (frames + 4 * PAD)).map(|i| 9000.0 * (i as f32 * 0.031).sin() + 800.0 * (i as f32 * 0.37).cos()).collect();
        for channels in [1usize, 2] {
            let x = &x[..channels * (frames + 4 * PAD)];
            for step in [2f64.powf(13.7 / 1200.0), 2f64.powf(-80.0 / 1200.0), 1.000001] {
                let n = (frames as f64 / step.max(1.0)) as usize - 80;
                let mut plain = vec![0f32; channels * n];
                run_plain(finest_table(), x, channels, -(PAD as isize), step, 0, n, &mut plain);
                assert!(plain.iter().any(|v| v.abs() > 1000.0));
                let check = |name: &str, lane: &dyn Fn(&mut [f32])| {
                    let mut y = vec![0f32; channels * n];
                    lane(&mut y);
                    let worst = y.iter().zip(&plain).map(|(a, b)| (a - b).abs()).fold(0f32, f32::max);
                    assert!(worst < 0.02, "{name}, {channels} channels, at step {step}: {worst}");
                };
                check("SSE", &|y| unsafe { run_sse(finest_table(), x, channels, -(PAD as isize), step, 0, n, y) });
                if std::is_x86_feature_detected!("avx") {
                    check("AVX", &|y| unsafe { run_avx(finest_table(), x, channels, -(PAD as isize), step, 0, n, y) });
                }
                if std::is_x86_feature_detected!("avx2") && std::is_x86_feature_detected!("fma") {
                    check("AVX2", &|y| unsafe { run_wide(finest_table(), x, channels, -(PAD as isize), step, 0, n, y) });
                }
            }
        }
    }

    /// What a frame costs: `cargo test --release bake_cost -- --ignored --nocapture`.
    #[test]
    #[ignore]
    fn bake_cost() {
        init_table();
        let (data, low, looped) = tone(2_000_000, 2);
        let plan = Plan::new(2_000_000, Some(looped), 13.7).unwrap();
        let (mut out, mut out_low) = (vec![0i16; 2 * plan.frames as usize], vec![0u8; 2 * plan.frames as usize]);
        for _ in 0..2 {
            let t = std::time::Instant::now();
            assert!(bake(&plan, &data, Some(&low), 2, &mut out, Some(&mut out_low)));
            println!("bake, all of it: {:.1} ns a frame", t.elapsed().as_nanos() as f64 / plan.frames as f64);
        }
        let x = vec![0.25f32; 2 * (2_000_000 + 4 * PAD)];
        let mut y = vec![0f32; 2 * 1_900_000];
        // How much of it is the table (262 KB) going through the processor's cache: the rows a frame reads by its cents
        for cents in [0.01, 0.5, 3.0, 13.7, 80.0, -700.0] {
            let step = 2f64.powf(cents / 1200.0);
            let n = (1_900_000.0 / step.max(1.0)) as usize;
            let t = std::time::Instant::now();
            run(finest_table(), &x, 2, -(PAD as isize), step, 0, n, &mut y);
            println!("the filter at {cents} cents: {:.1} ns a frame", t.elapsed().as_nanos() as f64 / n as f64);
        }
        let t = std::time::Instant::now();
        run(finest_table(), &x, 2, -(PAD as isize), plan.step, 0, 1_900_000, &mut y);
        println!("the filter, as this processor runs it: {:.1} ns a frame", t.elapsed().as_nanos() as f64 / 1.9e6);
        let t = std::time::Instant::now();
        run(finest_table(), &x[..x.len() / 2], 1, -(PAD as isize), plan.step, 0, 1_900_000, &mut y);
        println!("the filter, a mono sample: {:.1} ns a frame", t.elapsed().as_nanos() as f64 / 1.9e6);
        let (mono, mono_low, looped) = tone(2_000_000, 1);
        let plan = Plan::new(2_000_000, Some(looped), 13.7).unwrap();
        let t = std::time::Instant::now();
        assert!(bake(&plan, &mono, Some(&mono_low), 1, &mut out, Some(&mut out_low)));
        println!("bake, all of it, a mono sample: {:.1} ns a frame", t.elapsed().as_nanos() as f64 / plan.frames as f64);
        let t = std::time::Instant::now();
        run_plain(finest_table(), &x, 2, -(PAD as isize), plan.step, 0, 1_900_000, &mut y);
        println!("the filter, plain: {:.1} ns a frame", t.elapsed().as_nanos() as f64 / 1.9e6);
        #[cfg(target_arch = "x86_64")]
        {
            let t = std::time::Instant::now();
            unsafe { run_sse(finest_table(), &x, 2, -(PAD as isize), plan.step, 0, 1_900_000, &mut y) };
            println!("the filter, SSE (no AVX): {:.1} ns a frame", t.elapsed().as_nanos() as f64 / 1.9e6);
            if std::is_x86_feature_detected!("avx") {
                let t = std::time::Instant::now();
                unsafe { run_avx(finest_table(), &x, 2, -(PAD as isize), plan.step, 0, 1_900_000, &mut y) };
                println!("the filter, AVX (no AVX2, no FMA): {:.1} ns a frame", t.elapsed().as_nanos() as f64 / 1.9e6);
            }
        }
    }
}
