//! The taps of a whole stretch of frames at once. Same sums in the same order as `Source::poly_mono`/`poly_stereo`
//! and `hermite`, so the same bits come out. Samples are read as `value << 16 | low << 8`, turned into float in one
//! go: 65536 times the value the frame-by-frame path uses, exactly; `SCALE` takes it back inside the gain.

/// Whether this processor family has the stretches (elsewhere the voice goes frame by frame).
pub const AVAILABLE: bool = cfg!(target_arch = "x86_64");
/// Frames worked out at a time (their scratch is on the stack of the mixing thread).
pub const CHUNK: usize = 64;
/// What the raw sums are multiplied by to be in 16-bit units.
pub const SCALE: f32 = 1.0 / 65536.0;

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
    unsafe {
        let low = !lo.is_null();
        if taps == 4 {
            return if low { x86::hermite::<true>(d, lo, channels, w, n, out) } else { x86::hermite::<false>(d, lo, channels, w, n, out) };
        }
        let avx = std::is_x86_feature_detected!("avx");
        macro_rules! pick {
            ($f:ident) => {
                match (taps == 32, low) {
                    (true, true) => x86::$f::<32, true>(d, lo, h, w, n, out),
                    (true, false) => x86::$f::<32, false>(d, lo, h, w, n, out),
                    (false, true) => x86::$f::<16, true>(d, lo, h, w, n, out),
                    (false, false) => x86::$f::<16, false>(d, lo, h, w, n, out),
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
    #[cfg(not(target_arch = "x86_64"))]
    {
        let _ = (d, lo, h, taps, channels, w, n, out);
        unreachable!("no stretches on this processor (AVAILABLE)");
    }
}

#[cfg(target_arch = "x86_64")]
mod x86 {
    use super::{CHUNK, Where};
    use std::arch::x86_64::*;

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
                    let c = _mm256_permutevar_ps(_mm256_broadcast_ps(&*(row.add(4 * q) as *const __m128)), _mm256_setr_epi32(0, 0, 1, 1, 2, 2, 3, 3));
                    let p = _mm256_mul_ps(x, c);
                    acc = _mm_add_ps(acc, _mm_add_ps(_mm256_castps256_ps128(p), _mm256_extractf128_ps::<1>(p)));
                }
                _mm_storel_pd(out.as_mut_ptr().add(2 * f) as *mut f64, _mm_castps_pd(_mm_add_ps(acc, _mm_movehl_ps(acc, acc))));
            }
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
}
