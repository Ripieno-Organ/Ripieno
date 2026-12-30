//! The taps of a whole stretch of frames at once. Same sums in the same order as `Source::poly_mono`/`poly_stereo`
//! and `hermite`, so the same bits come out. Samples are read as `value << 16 | low << 8`, turned into float in one
//! go: 65536 times the value the frame-by-frame path uses, exactly; `SCALE` takes it back inside the gain.

/// Every processor has the stretches since 29 Dec 2026: an x86 one in its own vector instructions (`x86`), any other (the
/// phone's ARM) in plain Rust written sum for sum as those (`any`), which the compiler turns into the vector
/// instructions the processor has. Until then a phone worked every voice out one frame at a time, and none of what made
/// a voice cheap on a PC reached it.
pub const AVAILABLE: bool = true;

/// Tests: the plain lanes on an x86 processor too, to compare them bit for bit with its own and with frame by frame.
#[cfg(test)]
pub(crate) static PLAIN: std::sync::atomic::AtomicBool = std::sync::atomic::AtomicBool::new(false);

#[inline(always)]
#[allow(dead_code)] // asked only where the processor has lanes of its own
fn plain() -> bool {
    #[cfg(test)]
    {
        PLAIN.load(std::sync::atomic::Ordering::Relaxed)
    }
    #[cfg(not(test))]
    {
        false
    }
}
/// Frames worked out at a time (their scratch is on the stack of the mixing thread).
pub const CHUNK: usize = 64;
/// What the raw sums are multiplied by to be in 16-bit units.
pub const SCALE: f32 = 1.0 / 65536.0;

/// The most samples of a stretch turned into numbers at once (on the stack of the mixing thread): 64 frames of a
/// stereo voice three octaves up still fit; a longer reach is read tap by tap as before.
pub const WINDOW: usize = 1280;

/// Where every frame of a chunk reads: the first sample its taps touch, and its row of the table (or its fraction).
pub struct Where {
    pub first: [u32; CHUNK],
    pub row: [u32; CHUNK],
    pub t: [f32; CHUNK],
}

/// Raw left and right sums of `n` frames into `out` (interleaved; a mono sample fills both).
/// # Safety
/// For every frame `first .. first + taps * channels` lies inside `d` (and `lo` when not null), `row .. row + taps` inside `h`.
pub unsafe fn taps(d: *const i16, lo: *const u8, h: *const f32, taps: usize, channels: i32, w: &Where, n: usize, out: &mut [f32; 2 * CHUNK]) {
    #[cfg(target_arch = "x86_64")]
    if !plain() {
        return unsafe { taps_x86(d, lo, h, taps, channels, w, n, out) };
    }
    unsafe { any::taps(d, lo, h, taps, channels, w, n, out) }
}

#[cfg(target_arch = "x86_64")]
unsafe fn taps_x86(d: *const i16, lo: *const u8, h: *const f32, taps: usize, channels: i32, w: &Where, n: usize, out: &mut [f32; 2 * CHUNK]) {
    unsafe {
        let low = !lo.is_null();
        if taps == 4 {
            return if low { x86::hermite::<true>(d, lo, channels, w, n, out) } else { x86::hermite::<false>(d, lo, channels, w, n, out) };
        }
        let avx = std::is_x86_feature_detected!("avx");
        // The frames of a stretch read nearly the same samples one after the other: turned into numbers once for all
        // of them, when they fit (29 Dec 2026). The same numbers, the same sums.
        let (from, to) = (w.first[0] as usize, w.first[n - 1] as usize + taps * channels as usize);
        if n > 0 && to - from <= WINDOW && w.first[..n].iter().all(|f| *f as usize >= from && *f as usize + taps * channels as usize <= to) {
            let mut window = [0.0f32; WINDOW];
            x86::numbers(d.add(from), if low { lo.add(from) } else { lo }, low, to - from, &mut window);
            let win = window.as_ptr();
            macro_rules! window {
                ($f:ident) => {
                    match taps {
                        64 => x86::$f::<64>(win, from, h, w, n, out),
                        32 => x86::$f::<32>(win, from, h, w, n, out),
                        _ => x86::$f::<16>(win, from, h, w, n, out),
                    }
                };
            }
            return match (channels == 1, avx) {
                (true, true) => window!(mono_avx_window),
                (true, false) => window!(mono_window),
                (false, true) => window!(stereo_avx_window),
                (false, false) => window!(stereo_window),
            };
        }
        macro_rules! pick {
            ($f:ident) => {
                match (taps, low) {
                    (64, true) => x86::$f::<64, true>(d, lo, h, w, n, out),
                    (64, false) => x86::$f::<64, false>(d, lo, h, w, n, out),
                    (32, true) => x86::$f::<32, true>(d, lo, h, w, n, out),
                    (32, false) => x86::$f::<32, false>(d, lo, h, w, n, out),
                    (_, true) => x86::$f::<16, true>(d, lo, h, w, n, out),
                    (_, false) => x86::$f::<16, false>(d, lo, h, w, n, out),
                }
            };
        }
        match (channels == 1, avx) {
            (true, true) => pick!(mono_avx),
            (true, false) => pick!(mono),
            (false, true) => pick!(stereo_avx),
            (false, false) => pick!(stereo),
        }
    }
}

/// `n` frames in a row from sample `at`, as they are (interleaved; a mono sample fills both): what a voice plays when
/// every frame it sounds is a frame of its sample (27 Dec 2026). No table, no sums: the same value `taps` gives.
/// # Safety
/// `at .. at + n * channels` lies inside `d` (and `lo` when not null).
pub unsafe fn copy(d: *const i16, lo: *const u8, at: usize, channels: i32, n: usize, out: &mut [f32; 2 * CHUNK]) {
    #[cfg(target_arch = "x86_64")]
    if !plain() {
        return unsafe { if lo.is_null() { x86::copy::<false>(d, lo, at, channels, n, out) } else { x86::copy::<true>(d, lo, at, channels, n, out) } };
    }
    unsafe { any::copy(d, lo, at, channels, n, out) }
}

/// The `n` frames of `raw` times their `level`, a mono voice then by its `sides` (left and right of every frame), written
/// back into `raw`, added into `out`; returns `peak` raised to the loudest of them. The same products and sums, each on
/// its own, as the frames taken one by one give: the same bits.
/// # Safety
/// `out` holds `2 * n` floats; `n` <= CHUNK.
pub unsafe fn finish(raw: &mut [f32; 2 * CHUNK], level: &[f32; CHUNK], sides: Option<&([f32; CHUNK], [f32; CHUNK])>, out: *mut f32, n: usize, peak: f32) -> f32 {
    #[cfg(target_arch = "x86_64")]
    if !plain() {
        return unsafe { x86::finish(raw, level, sides, out, n, peak) };
    }
    unsafe { any::finish(raw, level, sides, out, n, peak) }
}

/// The lanes in plain Rust, for every processor: the same products and the same sums in the same order as `x86`, so the
/// same bits (the tests below compare the two). Written over fixed runs of four and eight so the compiler makes vectors
/// of them (NEON on a phone); nothing here is specific to a processor.
mod any {
    use super::{CHUNK, WINDOW, Where};

    /// `count` samples from `d` (and `lo` when not null) as numbers, 65536 times their value.
    #[inline(always)]
    unsafe fn numbers(d: *const i16, lo: *const u8, count: usize, to: &mut [f32]) {
        unsafe {
            let d = std::slice::from_raw_parts(d, count);
            let to = &mut to[..count];
            if lo.is_null() {
                for (y, x) in to.iter_mut().zip(d) {
                    *y = ((*x as i32) << 16) as f32;
                }
            } else {
                let lo = std::slice::from_raw_parts(lo, count);
                for ((y, x), l) in to.iter_mut().zip(d).zip(lo) {
                    *y = (((*x as i32) << 16) | ((*l as i32) << 8)) as f32;
                }
            }
        }
    }

    #[inline(always)]
    unsafe fn low_at(lo: *const u8, at: usize) -> *const u8 {
        if lo.is_null() { lo } else { unsafe { lo.add(at) } }
    }

    pub unsafe fn copy(d: *const i16, lo: *const u8, at: usize, channels: i32, n: usize, out: &mut [f32; 2 * CHUNK]) {
        unsafe {
            if channels == 2 {
                numbers(d.add(at), low_at(lo, at), 2 * n, &mut out[..]);
            } else {
                let mut mono = [0.0f32; CHUNK];
                numbers(d.add(at), low_at(lo, at), n, &mut mono);
                for (pair, x) in out.chunks_exact_mut(2).zip(&mono[..n]) {
                    pair[0] = *x;
                    pair[1] = *x;
                }
            }
        }
    }

    pub unsafe fn finish(raw: &mut [f32; 2 * CHUNK], level: &[f32; CHUNK], sides: Option<&([f32; CHUNK], [f32; CHUNK])>, out: *mut f32, n: usize, mut peak: f32) -> f32 {
        unsafe {
            let out = std::slice::from_raw_parts_mut(out, 2 * n);
            let raw = &mut raw[..2 * n];
            match sides {
                Some((left, right)) => {
                    for (((y, k), l), r) in raw.chunks_exact_mut(2).zip(&level[..n]).zip(&left[..n]).zip(&right[..n]) {
                        y[0] = y[0] * k * l;
                        y[1] = y[1] * k * r;
                    }
                }
                None => {
                    for (y, k) in raw.chunks_exact_mut(2).zip(&level[..n]) {
                        y[0] *= k;
                        y[1] *= k;
                    }
                }
            }
            for (s, y) in out.iter_mut().zip(raw.iter()) {
                *s += *y;
            }
            for y in raw.chunks_exact(2) {
                peak = peak.max(y[0].abs().max(y[1].abs()));
            }
            peak
        }
    }

    /// N taps of a mono sample: four partial sums, then (0 + 1) + (2 + 3).
    #[inline(always)]
    fn mono<const N: usize>(x: &[f32], h: &[f32]) -> f32 {
        let (x, h) = (&x[..N], &h[..N]);
        let mut acc = [0.0f32; 4];
        for q in 0..N / 4 {
            for j in 0..4 {
                acc[j] += x[4 * q + j] * h[4 * q + j];
            }
        }
        (acc[0] + acc[1]) + (acc[2] + acc[3])
    }

    /// N taps of a stereo sample (L R L R...): each coefficient for both channels, two frames added before they join the sum.
    #[inline(always)]
    fn stereo<const N: usize>(x: &[f32], h: &[f32]) -> (f32, f32) {
        let (x, h) = (&x[..2 * N], &h[..N]);
        let mut acc = [0.0f32; 4];
        for q in 0..N / 4 {
            let c = &h[4 * q..4 * q + 4];
            let coef = [c[0], c[0], c[1], c[1], c[2], c[2], c[3], c[3]];
            let x = &x[8 * q..8 * q + 8];
            for j in 0..4 {
                acc[j] += x[j] * coef[j] + x[4 + j] * coef[4 + j];
            }
        }
        (acc[0] + acc[2], acc[1] + acc[3])
    }

    #[inline(always)]
    fn hermite(xm1: f32, x0: f32, x1: f32, x2: f32, t: f32) -> f32 {
        let c = (x1 - xm1) * 0.5;
        let v = x0 - x1;
        let u = c + v;
        let a = (u + v) + (x2 - x0) * 0.5;
        let b = u + a;
        ((a * t - b) * t + c) * t + x0
    }

    #[inline(always)]
    unsafe fn lanes<const N: usize>(d: *const i16, lo: *const u8, h: *const f32, channels: usize, w: &Where, n: usize, out: &mut [f32; 2 * CHUNK]) {
        unsafe {
            let reach = N * channels;
            // The frames of a stretch read nearly the same samples: turned into numbers once for all of them when they fit
            let (from, to) = (w.first[0] as usize, w.first[n - 1] as usize + reach);
            let fits = to > from && to - from <= WINDOW && w.first[..n].iter().all(|f| *f as usize >= from && *f as usize + reach <= to);
            let mut window = [0.0f32; WINDOW];
            let mut own = [0.0f32; 128];
            if fits {
                numbers(d.add(from), low_at(lo, from), to - from, &mut window);
            }
            for f in 0..n {
                let at = w.first[f] as usize;
                let x: &[f32] = if fits {
                    &window[at - from..at - from + reach]
                } else {
                    numbers(d.add(at), low_at(lo, at), reach, &mut own);
                    &own[..reach]
                };
                let row = std::slice::from_raw_parts(h.add(w.row[f] as usize), N);
                if channels == 1 {
                    let y = mono::<N>(x, row);
                    out[2 * f] = y;
                    out[2 * f + 1] = y;
                } else {
                    (out[2 * f], out[2 * f + 1]) = stereo::<N>(x, row);
                }
            }
        }
    }

    pub unsafe fn taps(d: *const i16, lo: *const u8, h: *const f32, taps: usize, channels: i32, w: &Where, n: usize, out: &mut [f32; 2 * CHUNK]) {
        unsafe {
            if n == 0 {
                return;
            }
            let channels = channels as usize;
            match taps {
                4 => {
                    let mut x = [0.0f32; 8];
                    for f in 0..n {
                        let at = w.first[f] as usize;
                        numbers(d.add(at), low_at(lo, at), 4 * channels, &mut x);
                        if channels == 1 {
                            let y = hermite(x[0], x[1], x[2], x[3], w.t[f]);
                            out[2 * f] = y;
                            out[2 * f + 1] = y;
                        } else {
                            out[2 * f] = hermite(x[0], x[2], x[4], x[6], w.t[f]);
                            out[2 * f + 1] = hermite(x[1], x[3], x[5], x[7], w.t[f]);
                        }
                    }
                }
                64 => lanes::<64>(d, lo, h, channels, w, n, out),
                32 => lanes::<32>(d, lo, h, channels, w, n, out),
                _ => lanes::<16>(d, lo, h, channels, w, n, out),
            }
        }
    }
}

#[cfg(target_arch = "x86_64")]
mod x86 {
    use super::{CHUNK, Where};
    use std::arch::x86_64::*;

    pub unsafe fn copy<const LOW: bool>(d: *const i16, lo: *const u8, at: usize, channels: i32, n: usize, out: &mut [f32; 2 * CHUNK]) {
        unsafe {
            let one = |k: usize| (((*d.add(at + k) as i32) << 16) | if LOW { (*lo.add(at + k) as i32) << 8 } else { 0 }) as f32;
            let to = out.as_mut_ptr();
            if channels == 2 {
                let samples = 2 * n;
                let mut k = 0;
                while k + 8 <= samples {
                    let (a, b) = eight::<LOW>(d.add(at + k), low_at::<LOW>(lo, at + k));
                    _mm_storeu_ps(to.add(k), a);
                    _mm_storeu_ps(to.add(k + 4), b);
                    k += 8;
                }
                while k < samples {
                    *to.add(k) = one(k);
                    k += 1;
                }
            } else {
                let mut k = 0;
                while k + 8 <= n {
                    let (a, b) = eight::<LOW>(d.add(at + k), low_at::<LOW>(lo, at + k));
                    _mm_storeu_ps(to.add(2 * k), _mm_unpacklo_ps(a, a));
                    _mm_storeu_ps(to.add(2 * k + 4), _mm_unpackhi_ps(a, a));
                    _mm_storeu_ps(to.add(2 * k + 8), _mm_unpacklo_ps(b, b));
                    _mm_storeu_ps(to.add(2 * k + 12), _mm_unpackhi_ps(b, b));
                    k += 8;
                }
                while k < n {
                    let x = one(k);
                    *to.add(2 * k) = x;
                    *to.add(2 * k + 1) = x;
                    k += 1;
                }
            }
        }
    }

    pub unsafe fn finish(raw: &mut [f32; 2 * CHUNK], level: &[f32; CHUNK], sides: Option<&([f32; CHUNK], [f32; CHUNK])>, out: *mut f32, n: usize, peak: f32) -> f32 {
        unsafe {
            let r = raw.as_mut_ptr();
            let absolute = _mm_castsi128_ps(_mm_set1_epi32(0x7fff_ffff));
            let mut top = _mm_setzero_ps();
            let mut f = 0;
            while f + 4 <= n {
                let k = _mm_loadu_ps(level.as_ptr().add(f));
                let mut a = _mm_mul_ps(_mm_loadu_ps(r.add(2 * f)), _mm_unpacklo_ps(k, k));
                let mut b = _mm_mul_ps(_mm_loadu_ps(r.add(2 * f + 4)), _mm_unpackhi_ps(k, k));
                if let Some((left, right)) = sides {
                    let (l, r) = (_mm_loadu_ps(left.as_ptr().add(f)), _mm_loadu_ps(right.as_ptr().add(f)));
                    a = _mm_mul_ps(a, _mm_unpacklo_ps(l, r));
                    b = _mm_mul_ps(b, _mm_unpackhi_ps(l, r));
                }
                _mm_storeu_ps(r.add(2 * f), a);
                _mm_storeu_ps(r.add(2 * f + 4), b);
                _mm_storeu_ps(out.add(2 * f), _mm_add_ps(_mm_loadu_ps(out.add(2 * f)), a));
                _mm_storeu_ps(out.add(2 * f + 4), _mm_add_ps(_mm_loadu_ps(out.add(2 * f + 4)), b));
                // The frame's value first: one that is not a number leaves the peak as it was, as `f32::max` does
                top = _mm_max_ps(_mm_and_ps(a, absolute), top);
                top = _mm_max_ps(_mm_and_ps(b, absolute), top);
                f += 4;
            }
            let mut four = [0.0f32; 4];
            _mm_storeu_ps(four.as_mut_ptr(), top);
            let mut peak = peak.max(four[0]).max(four[1]).max(four[2]).max(four[3]);
            while f < n {
                let (mut l, mut r2) = (*r.add(2 * f) * level[f], *r.add(2 * f + 1) * level[f]);
                if let Some((left, right)) = sides {
                    l *= left[f];
                    r2 *= right[f];
                }
                (*r.add(2 * f), *r.add(2 * f + 1)) = (l, r2);
                *out.add(2 * f) += l;
                *out.add(2 * f + 1) += r2;
                peak = peak.max(l.abs().max(r2.abs()));
                f += 1;
            }
            peak
        }
    }

    /// Eight samples from `p` as two vectors of floats, 65536 times their value.
    #[inline(always)]
    unsafe fn eight<const LOW: bool>(d: *const i16, lo: *const u8) -> (__m128, __m128) {
        unsafe {
            let hi = _mm_loadu_si128(d as *const __m128i);
            // The low byte in the top half of a 16-bit word under each sample
            let under = if LOW { _mm_unpacklo_epi8(_mm_setzero_si128(), _mm_loadl_epi64(lo as *const __m128i)) } else { _mm_setzero_si128() };
            (_mm_cvtepi32_ps(_mm_unpacklo_epi16(under, hi)), _mm_cvtepi32_ps(_mm_unpackhi_epi16(under, hi)))
        }
    }

    #[inline(always)]
    unsafe fn low_at<const LOW: bool>(lo: *const u8, at: usize) -> *const u8 {
        if LOW { unsafe { lo.add(at) } } else { lo }
    }

    /// `count` samples from `d` (and `lo`) as numbers, 65536 times their value: what `eight` gives, eight at a time.
    pub unsafe fn numbers(d: *const i16, lo: *const u8, low: bool, count: usize, to: &mut [f32; super::WINDOW]) {
        unsafe {
            let out = to.as_mut_ptr();
            let mut k = 0;
            while k + 8 <= count {
                let (a, b) = if low { eight::<true>(d.add(k), lo.add(k)) } else { eight::<false>(d.add(k), lo) };
                _mm_storeu_ps(out.add(k), a);
                _mm_storeu_ps(out.add(k + 4), b);
                k += 8;
            }
            while k < count {
                *out.add(k) = (((*d.add(k) as i32) << 16) | if low { (*lo.add(k) as i32) << 8 } else { 0 }) as f32;
                k += 1;
            }
        }
    }

    pub unsafe fn stereo_window<const N: usize>(win: *const f32, from: usize, h: *const f32, w: &Where, n: usize, out: &mut [f32; 2 * CHUNK]) {
        unsafe {
            for f in 0..n {
                let (x, row) = (win.add(w.first[f] as usize - from), h.add(w.row[f] as usize));
                let mut acc = _mm_setzero_ps();
                for q in 0..N / 4 {
                    let (a, b) = (_mm_loadu_ps(x.add(8 * q)), _mm_loadu_ps(x.add(8 * q + 4)));
                    let c = _mm_loadu_ps(row.add(4 * q));
                    let pair = _mm_add_ps(_mm_mul_ps(a, _mm_unpacklo_ps(c, c)), _mm_mul_ps(b, _mm_unpackhi_ps(c, c)));
                    acc = _mm_add_ps(acc, pair);
                }
                _mm_storel_pd(out.as_mut_ptr().add(2 * f) as *mut f64, _mm_castps_pd(_mm_add_ps(acc, _mm_movehl_ps(acc, acc))));
            }
        }
    }

    #[target_feature(enable = "avx")]
    pub unsafe fn stereo_avx_window<const N: usize>(win: *const f32, from: usize, h: *const f32, w: &Where, n: usize, out: &mut [f32; 2 * CHUNK]) {
        unsafe {
            let twice = _mm256_setr_epi32(0, 0, 1, 1, 2, 2, 3, 3);
            for f in 0..n {
                let (x, row) = (win.add(w.first[f] as usize - from), h.add(w.row[f] as usize));
                let mut acc = _mm_setzero_ps();
                for q in 0..N / 4 {
                    // c0 c0 c1 c1 | c2 c2 c3 c3
                    let c = _mm256_permutevar_ps(four_twice(row.add(4 * q)), twice);
                    let p = _mm256_mul_ps(_mm256_loadu_ps(x.add(8 * q)), c);
                    acc = _mm_add_ps(acc, _mm_add_ps(_mm256_castps256_ps128(p), _mm256_extractf128_ps::<1>(p)));
                }
                _mm_storel_pd(out.as_mut_ptr().add(2 * f) as *mut f64, _mm_castps_pd(_mm_add_ps(acc, _mm_movehl_ps(acc, acc))));
            }
        }
    }

    pub unsafe fn mono_window<const N: usize>(win: *const f32, from: usize, h: *const f32, w: &Where, n: usize, out: &mut [f32; 2 * CHUNK]) {
        unsafe {
            for f in 0..n {
                let (x, row) = (win.add(w.first[f] as usize - from), h.add(w.row[f] as usize));
                let mut acc = _mm_setzero_ps();
                for q in 0..N / 8 {
                    acc = _mm_add_ps(acc, _mm_mul_ps(_mm_loadu_ps(x.add(8 * q)), _mm_loadu_ps(row.add(8 * q))));
                    acc = _mm_add_ps(acc, _mm_mul_ps(_mm_loadu_ps(x.add(8 * q + 4)), _mm_loadu_ps(row.add(8 * q + 4))));
                }
                both(acc, out.as_mut_ptr().add(2 * f));
            }
        }
    }

    #[target_feature(enable = "avx")]
    pub unsafe fn mono_avx_window<const N: usize>(win: *const f32, from: usize, h: *const f32, w: &Where, n: usize, out: &mut [f32; 2 * CHUNK]) {
        unsafe {
            for f in 0..n {
                let (x, row) = (win.add(w.first[f] as usize - from), h.add(w.row[f] as usize));
                let mut acc = _mm_setzero_ps();
                for q in 0..N / 8 {
                    let p = _mm256_mul_ps(_mm256_loadu_ps(x.add(8 * q)), _mm256_loadu_ps(row.add(8 * q)));
                    acc = _mm_add_ps(acc, _mm256_castps256_ps128(p));
                    acc = _mm_add_ps(acc, _mm256_extractf128_ps::<1>(p));
                }
                both(acc, out.as_mut_ptr().add(2 * f));
            }
        }
    }

    pub unsafe fn stereo<const N: usize, const LOW: bool>(d: *const i16, lo: *const u8, h: *const f32, w: &Where, n: usize, out: &mut [f32; 2 * CHUNK]) {
        unsafe {
            for f in 0..n {
                let (at, row) = (w.first[f] as usize, h.add(w.row[f] as usize));
                let mut acc = _mm_setzero_ps();
                for q in 0..N / 4 {
                    let (a, b) = eight::<LOW>(d.add(at + 8 * q), low_at::<LOW>(lo, at + 8 * q));
                    let c = _mm_loadu_ps(row.add(4 * q));
                    let pair = _mm_add_ps(_mm_mul_ps(a, _mm_unpacklo_ps(c, c)), _mm_mul_ps(b, _mm_unpackhi_ps(c, c)));
                    acc = _mm_add_ps(acc, pair);
                }
                _mm_storel_pd(out.as_mut_ptr().add(2 * f) as *mut f64, _mm_castps_pd(_mm_add_ps(acc, _mm_movehl_ps(acc, acc))));
            }
        }
    }

    #[target_feature(enable = "avx")]
    pub unsafe fn stereo_avx<const N: usize, const LOW: bool>(d: *const i16, lo: *const u8, h: *const f32, w: &Where, n: usize, out: &mut [f32; 2 * CHUNK]) {
        unsafe {
            for f in 0..n {
                let (at, row) = (w.first[f] as usize, h.add(w.row[f] as usize));
                let mut acc = _mm_setzero_ps();
                for q in 0..N / 4 {
                    let x = eight_avx::<LOW>(d.add(at + 8 * q), low_at::<LOW>(lo, at + 8 * q));
                    // c0 c0 c1 c1 | c2 c2 c3 c3
                    let c = _mm256_permutevar_ps(four_twice(row.add(4 * q)), _mm256_setr_epi32(0, 0, 1, 1, 2, 2, 3, 3));
                    let p = _mm256_mul_ps(x, c);
                    acc = _mm_add_ps(acc, _mm_add_ps(_mm256_castps256_ps128(p), _mm256_extractf128_ps::<1>(p)));
                }
                _mm_storel_pd(out.as_mut_ptr().add(2 * f) as *mut f64, _mm_castps_pd(_mm_add_ps(acc, _mm_movehl_ps(acc, acc))));
            }
        }
    }

    /// Four weights in both halves of a register, read from wherever they lie. `_mm256_broadcast_ps` wants a reference, that
    /// is a place aligned to 16 bytes, and the rows of the finest filter are made on the stack: aligned by luck on Windows,
    /// a crash on Linux (29 Dec 2026).
    #[inline]
    #[target_feature(enable = "avx")]
    unsafe fn four_twice(row: *const f32) -> __m256 {
        unsafe {
            let four = _mm_loadu_ps(row);
            _mm256_set_m128(four, four)
        }
    }

    #[inline]
    #[target_feature(enable = "avx")]
    unsafe fn eight_avx<const LOW: bool>(d: *const i16, lo: *const u8) -> __m256 {
        unsafe {
            let hi = _mm_loadu_si128(d as *const __m128i);
            let under = if LOW { _mm_unpacklo_epi8(_mm_setzero_si128(), _mm_loadl_epi64(lo as *const __m128i)) } else { _mm_setzero_si128() };
            _mm256_cvtepi32_ps(_mm256_insertf128_si256::<1>(_mm256_castsi128_si256(_mm_unpacklo_epi16(under, hi)), _mm_unpackhi_epi16(under, hi)))
        }
    }

    /// (a0 + a1) + (a2 + a3), written to both channels.
    #[inline(always)]
    unsafe fn both(acc: __m128, to: *mut f32) {
        unsafe {
            let pairs = _mm_add_ps(acc, _mm_shuffle_ps::<0b10_11_00_01>(acc, acc));
            let s = _mm_add_ss(pairs, _mm_movehl_ps(pairs, pairs));
            _mm_storel_pd(to as *mut f64, _mm_castps_pd(_mm_unpacklo_ps(s, s)));
        }
    }

    pub unsafe fn mono<const N: usize, const LOW: bool>(d: *const i16, lo: *const u8, h: *const f32, w: &Where, n: usize, out: &mut [f32; 2 * CHUNK]) {
        unsafe {
            for f in 0..n {
                let (at, row) = (w.first[f] as usize, h.add(w.row[f] as usize));
                let mut acc = _mm_setzero_ps();
                for q in 0..N / 8 {
                    let (a, b) = eight::<LOW>(d.add(at + 8 * q), low_at::<LOW>(lo, at + 8 * q));
                    acc = _mm_add_ps(acc, _mm_mul_ps(a, _mm_loadu_ps(row.add(8 * q))));
                    acc = _mm_add_ps(acc, _mm_mul_ps(b, _mm_loadu_ps(row.add(8 * q + 4))));
                }
                both(acc, out.as_mut_ptr().add(2 * f));
            }
        }
    }

    #[target_feature(enable = "avx")]
    pub unsafe fn mono_avx<const N: usize, const LOW: bool>(d: *const i16, lo: *const u8, h: *const f32, w: &Where, n: usize, out: &mut [f32; 2 * CHUNK]) {
        unsafe {
            for f in 0..n {
                let (at, row) = (w.first[f] as usize, h.add(w.row[f] as usize));
                let mut acc = _mm_setzero_ps();
                for q in 0..N / 8 {
                    let p = _mm256_mul_ps(eight_avx::<LOW>(d.add(at + 8 * q), low_at::<LOW>(lo, at + 8 * q)), _mm256_loadu_ps(row.add(8 * q)));
                    acc = _mm_add_ps(acc, _mm256_castps256_ps128(p));
                    acc = _mm_add_ps(acc, _mm256_extractf128_ps::<1>(p));
                }
                both(acc, out.as_mut_ptr().add(2 * f));
            }
        }
    }

    pub unsafe fn hermite<const LOW: bool>(d: *const i16, lo: *const u8, channels: i32, w: &Where, n: usize, out: &mut [f32; 2 * CHUNK]) {
        unsafe {
            let half = _mm_set1_ps(0.5);
            for f in 0..n {
                let at = w.first[f] as usize;
                let (xm1, x0, x1, x2);
                if channels == 1 {
                    // Only four samples may be read here
                    let hi = _mm_loadl_epi64(d.add(at) as *const __m128i);
                    let under = if LOW { _mm_unpacklo_epi8(_mm_setzero_si128(), _mm_cvtsi32_si128((lo.add(at) as *const i32).read_unaligned())) } else { _mm_setzero_si128() };
                    let x = _mm_cvtepi32_ps(_mm_unpacklo_epi16(under, hi));
                    xm1 = _mm_shuffle_ps::<0x00>(x, x);
                    x0 = _mm_shuffle_ps::<0x55>(x, x);
                    x1 = _mm_shuffle_ps::<0xAA>(x, x);
                    x2 = _mm_shuffle_ps::<0xFF>(x, x);
                } else {
                    let (a, b) = eight::<LOW>(d.add(at), low_at::<LOW>(lo, at));
                    xm1 = a;
                    x0 = _mm_movehl_ps(a, a);
                    x1 = b;
                    x2 = _mm_movehl_ps(b, b);
                }
                let t = _mm_set1_ps(w.t[f]);
                let c = _mm_mul_ps(_mm_sub_ps(x1, xm1), half);
                let v = _mm_sub_ps(x0, x1);
                let u = _mm_add_ps(c, v);
                let a = _mm_add_ps(_mm_add_ps(u, v), _mm_mul_ps(_mm_sub_ps(x2, x0), half));
                let b = _mm_add_ps(u, a);
                let y = _mm_add_ps(_mm_mul_ps(_mm_add_ps(_mm_mul_ps(_mm_sub_ps(_mm_mul_ps(a, t), b), t), c), t), x0);
                _mm_storel_pd(out.as_mut_ptr().add(2 * f) as *mut f64, _mm_castps_pd(y));
            }
        }
    }
}

#[cfg(all(test, target_arch = "x86_64"))]
mod tests {
    use super::*;

    /// A processor with AVX and one without must play the same bits.
    #[test]
    fn avx_and_sse2_give_the_same_bits() {
        if !std::is_x86_feature_detected!("avx") {
            return;
        }
        let d: Vec<i16> = (0..4000i32).map(|k| (k * 7919 % 65536 - 32768) as i16).collect();
        let lo: Vec<u8> = (0..4000u32).map(|k| (k * 151 % 256) as u8).collect();
        let h: Vec<f32> = (0..32 * 50).map(|k| (k as f32 * 0.37).sin() * 0.4).collect();
        let mut w = Where { first: [0; CHUNK], row: [0; CHUNK], t: [0.0; CHUNK] };
        for k in 0..CHUNK {
            w.first[k] = (k * 53) as u32;
            w.row[k] = (k % 49 * 32) as u32;
        }
        macro_rules! same {
            ($sse:ident, $avx:ident, $n:literal, $low:literal) => {{
                let (mut a, mut b) = ([0.0f32; 2 * CHUNK], [0.0f32; 2 * CHUNK]);
                unsafe {
                    x86::$sse::<$n, $low>(d.as_ptr(), lo.as_ptr(), h.as_ptr(), &w, CHUNK, &mut a);
                    x86::$avx::<$n, $low>(d.as_ptr(), lo.as_ptr(), h.as_ptr(), &w, CHUNK, &mut b);
                }
                assert!(a.iter().any(|x| *x != 0.0));
                assert_eq!(a.map(f32::to_bits), b.map(f32::to_bits));
            }};
        }
        same!(mono, mono_avx, 16, false);
        same!(mono, mono_avx, 16, true);
        same!(mono, mono_avx, 32, false);
        same!(mono, mono_avx, 32, true);
        same!(stereo, stereo_avx, 16, false);
        same!(stereo, stereo_avx, 16, true);
        same!(stereo, stereo_avx, 32, false);
        same!(stereo, stereo_avx, 32, true);
    }

    /// The plain lanes (what a phone plays) give the bits of this processor's own: every filter, mono and stereo, 16 and
    /// 24 bit, frames that fit a window and frames that do not, the copy and the last pass.
    #[test]
    fn the_plain_lanes_give_the_same_bits_as_the_processors_own() {
        let d: Vec<i16> = (0..9000i32).map(|k| (k * 7919 % 65536 - 32768) as i16).collect();
        let lo: Vec<u8> = (0..9000u32).map(|k| (k * 151 % 256) as u8).collect();
        let h: Vec<f32> = (0..64 * 50).map(|k| (k as f32 * 0.37).sin() * 0.4).collect();
        for taps_n in [4usize, 16, 32, 64] {
            for channels in [1i32, 2] {
                for low in [false, true] {
                    for spread in [3usize, 5, 131] {
                        for n in [1usize, 7, CHUNK] {
                            let mut w = Where { first: [0; CHUNK], row: [0; CHUNK], t: [0.0; CHUNK] };
                            for k in 0..CHUNK {
                                // 131 samples apart: the frames no longer fit one window
                                w.first[k] = (k * spread) as u32;
                                w.row[k] = if taps_n == 4 { 0 } else { (k % 49 * taps_n) as u32 };
                                w.t[k] = (k as f32 * 0.013).fract();
                            }
                            let (mut a, mut b) = ([0.0f32; 2 * CHUNK], [0.0f32; 2 * CHUNK]);
                            let l = if low { lo.as_ptr() } else { std::ptr::null() };
                            unsafe {
                                taps_x86(d.as_ptr(), l, h.as_ptr(), taps_n, channels, &w, n, &mut a);
                                any::taps(d.as_ptr(), l, h.as_ptr(), taps_n, channels, &w, n, &mut b);
                            }
                            assert!(a[..2 * n].iter().any(|x| *x != 0.0));
                            assert_eq!(a[..2 * n].iter().map(|x| x.to_bits()).collect::<Vec<_>>(), b[..2 * n].iter().map(|x| x.to_bits()).collect::<Vec<_>>(),
                                "taps {taps_n}, channels {channels}, 24 bit {low}, spread {spread}, frames {n}");

                            // The copy, and the last pass over what it gave
                            let (mut a, mut b) = ([0.0f32; 2 * CHUNK], [0.0f32; 2 * CHUNK]);
                            unsafe {
                                if low { x86::copy::<true>(d.as_ptr(), l, 37, channels, n, &mut a) } else { x86::copy::<false>(d.as_ptr(), l, 37, channels, n, &mut a) }
                                any::copy(d.as_ptr(), l, 37, channels, n, &mut b);
                            }
                            assert_eq!(a[..2 * n].iter().map(|x| x.to_bits()).collect::<Vec<_>>(), b[..2 * n].iter().map(|x| x.to_bits()).collect::<Vec<_>>());
                            let mut level = [0.0f32; CHUNK];
                            let mut sides = ([0.0f32; CHUNK], [0.0f32; CHUNK]);
                            for k in 0..CHUNK {
                                level[k] = 1e-9 * (1.0 + k as f32 * 0.01);
                                sides.0[k] = 0.7 + k as f32 * 0.001;
                                sides.1[k] = 0.8 - k as f32 * 0.001;
                            }
                            for with_sides in [false, true] {
                                let (mut ra, mut rb) = (a, b);
                                let (mut oa, mut ob) = ([0.25f32; 2 * CHUNK], [0.25f32; 2 * CHUNK]);
                                let s = with_sides.then_some(&sides);
                                let (pa, pb) = unsafe { (x86::finish(&mut ra, &level, s, oa.as_mut_ptr(), n, 1e-7), any::finish(&mut rb, &level, s, ob.as_mut_ptr(), n, 1e-7)) };
                                assert_eq!(pa.to_bits(), pb.to_bits());
                                assert_eq!(ra.map(f32::to_bits), rb.map(f32::to_bits));
                                assert_eq!(oa.map(f32::to_bits), ob.map(f32::to_bits));
                            }
                        }
                    }
                }
            }
        }
    }
}
