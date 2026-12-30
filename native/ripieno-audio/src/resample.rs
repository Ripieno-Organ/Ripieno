//! One resampling for everything that sounds (27 Dec 2026). The engine plays at the rate of the organ's samples, so a
//! pipe at its own pitch copies its frames (voice.rs, `whole`), and what the card gets is brought to the card's rate
//! here, once, on the finished mix: one stream worked out instead of every voice. Being one stream it can afford a
//! long filter (`TAPS`), longer than any voice could.
//!
//! The two rates are in a ratio of whole numbers (44100 to 48000 = 147 to 160): the position between two frames
//! takes exactly `den` values, each with its own row of coefficients worked out when the card is opened. No
//! position is rounded, so the pitch is exact and nothing drifts.

/// Taps of the filter when the rate goes up (more when it comes down, in proportion: the filter is as long in time).
/// Chosen by measure (27 Dec 2026, the test below, 44.1 <-> 48 kHz, tones from 220 Hz to 18 kHz): with 32 taps a tone
/// of 18 kHz comes out 0.27 dB low; with 48 it is 0.01 dB low; with 64 the level is exact and what is not the tone
/// lies 110 dB and more under it, under the noise of a 16-bit sample by far; 96 taps measure no better.
pub const TAPS: usize = 64;
const BETA: f64 = 10.0;
/// Where the filter is half way down, as a share of the lower of the two Nyquist frequencies: what lies above
/// (over 20.5 kHz at 44.1) is the transition, given up to keep the false tones out.
const CUTOFF: f64 = 0.93;
/// The most rows a table may have; a pair of rates that needs more is not resampled here (the caller plays as before).
const MOST_ROWS: usize = 2048;
const MOST_TAPS: usize = 512;
/// The most frames asked of it in one go (the caller cuts a longer buffer in pieces).
pub const PIECE: usize = 1024;

pub struct Resampler {
    /// Frames of the source gone by for every `den` frames given.
    num: usize,
    den: usize,
    taps: usize,
    channels: usize,
    /// `den` rows of `taps` coefficients.
    table: Box<[f32]>,
    /// Where the next frame given lies between two frames of the source, in `den`-ths.
    phase: usize,
    /// The source: the frames kept from the last time, then the new ones (interleaved).
    source: Box<[f32]>,
    /// Frames kept at the start of `source`.
    kept: usize,
}

fn gcd(a: usize, b: usize) -> usize {
    if b == 0 { a } else { gcd(b, a % b) }
}

fn bessel_i0(x: f64) -> f64 {
    let (mut sum, mut term, half) = (1.0, 1.0, x / 2.0);
    for k in 1..200 {
        term *= (half / k as f64) * (half / k as f64);
        sum += term;
        if term < sum * 1e-17 {
            break;
        }
    }
    sum
}

impl Resampler {
    /// From `from` Hz to `to` Hz for `channels` channels; None when the pair cannot be done here (the same rate, a
    /// rate that makes no sense, a ratio with too many steps).
    pub fn new(from: usize, to: usize, channels: usize) -> Option<Resampler> {
        if from == to || from < 8000 || to < 8000 || from > 400_000 || to > 400_000 || channels == 0 {
            return None;
        }
        let g = gcd(from, to);
        let (num, den) = (from / g, to / g);
        // Coming down, the filter stops at the lower Nyquist and is as much longer in frames of the source
        let scale = (to as f64 / from as f64).min(1.0);
        let taps = (((TAPS as f64 / scale).ceil() as usize) + 3) / 4 * 4;
        if den > MOST_ROWS || taps > MOST_TAPS {
            return None;
        }
        let fc = CUTOFF * scale;
        let centre = (taps / 2 - 1) as f64;
        let i0 = bessel_i0(BETA);
        let mut table = vec![0.0f32; den * taps];
        let mut row = vec![0.0f64; taps];
        for p in 0..den {
            let t = p as f64 / den as f64;
            let mut sum = 0.0;
            for (k, r) in row.iter_mut().enumerate() {
                let x = k as f64 - centre - t;
                let edge = x / (taps / 2) as f64;
                let window = if edge.abs() >= 1.0 { 0.0 } else { bessel_i0(BETA * (1.0 - edge * edge).sqrt()) / i0 };
                let a = std::f64::consts::PI * fc * x;
                *r = if a == 0.0 { 1.0 } else { a.sin() / a } * window;
                sum += *r;
            }
            for (k, r) in row.iter().enumerate() {
                table[p * taps + k] = (r / sum) as f32;
            }
        }
        let most_in = PIECE * num / den + 2;
        Some(Resampler {
            num,
            den,
            taps,
            channels,
            table: table.into_boxed_slice(),
            phase: 0,
            source: vec![0.0; (taps + most_in) * channels].into_boxed_slice(),
            kept: taps - 1,
        })
    }

    pub fn channels(&self) -> usize {
        self.channels
    }

    /// New frames of the source needed to give `frames` frames (at most `PIECE`).
    pub fn needs(&self, frames: usize) -> usize {
        debug_assert!(frames >= 1 && frames <= PIECE);
        ((self.phase + (frames - 1) * self.num) / self.den + self.taps).saturating_sub(self.kept)
    }

    /// Where the caller writes the `needs(frames)` new frames of the source, before `give`.
    pub fn room(&mut self, new: usize) -> &mut [f32] {
        let at = self.kept * self.channels;
        &mut self.source[at..at + new * self.channels]
    }

    /// Gives `out.len() / channels` frames from what is kept and the `new` frames just written in `room`.
    pub fn give(&mut self, new: usize, out: &mut [f32]) {
        let (ch, taps) = (self.channels, self.taps);
        let have = self.kept + new;
        let mut phase = self.phase;
        let mut at = 0usize;
        for frame in out.chunks_exact_mut(ch) {
            debug_assert!(at + taps <= have);
            let h = &self.table[phase * taps..(phase + 1) * taps];
            let x = &self.source[at * ch..(at + taps) * ch];
            if ch == 2 {
                let (mut l, mut r) = (0.0f32, 0.0f32);
                for (c, s) in h.iter().zip(x.chunks_exact(2)) {
                    l += c * s[0];
                    r += c * s[1];
                }
                frame[0] = l;
                frame[1] = r;
            } else {
                for (c, o) in frame.iter_mut().enumerate() {
                    let mut sum = 0.0f32;
                    for (k, coef) in h.iter().enumerate() {
                        sum += coef * x[k * ch + c];
                    }
                    *o = sum;
                }
            }
            phase += self.num;
            at += phase / self.den;
            phase %= self.den;
        }
        // What the next frames still read stays, at the start
        let keep = have - at.min(have);
        self.source.copy_within(at.min(have) * ch..have * ch, 0);
        self.kept = keep;
        self.phase = phase;
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    /// `seconds` of a tone of `hz` at `from` Hz, resampled to `to` in buffers of odd sizes.
    fn tone(from: usize, to: usize, hz: f64, seconds: f64) -> Vec<f32> {
        let mut r = Resampler::new(from, to, 2).unwrap();
        let mut out = Vec::new();
        let mut fed = 0usize;
        let sizes = [512usize, 100, 1024, 7, 480, 441];
        let mut turn = 0;
        while out.len() < (seconds * to as f64) as usize * 2 {
            let frames = sizes[turn % sizes.len()];
            turn += 1;
            let new = r.needs(frames);
            for (k, x) in r.room(new).chunks_exact_mut(2).enumerate() {
                let v = (std::f64::consts::TAU * hz * (fed + k) as f64 / from as f64).sin() as f32 * 0.5;
                x[0] = v;
                x[1] = -v;
            }
            fed += new;
            let mut piece = vec![0.0f32; 2 * frames];
            r.give(new, &mut piece);
            out.extend_from_slice(&piece);
        }
        out
    }

    /// The level of the tone found in the left channel and of everything else, in dB under full scale (the first
    /// and last moments left out: the filter filling up).
    fn tone_and_rest(out: &[f32], to: usize, hz: f64) -> (f64, f64) {
        let left: Vec<f64> = out.chunks_exact(2).skip(2000).map(|f| f[0] as f64).collect();
        let n = left.len() as f64;
        let w = std::f64::consts::TAU * hz / to as f64;
        // The tone that fits best (least squares: over a stretch that is not a whole number of periods the sine and
        // the cosine are not at right angles, and a plain projection would leave a false rest)
        let (mut ss, mut cc, mut sc, mut xs, mut xc) = (0.0, 0.0, 0.0, 0.0, 0.0);
        for (k, x) in left.iter().enumerate() {
            let (sin, cos) = (w * k as f64).sin_cos();
            ss += sin * sin;
            cc += cos * cos;
            sc += sin * cos;
            xs += x * sin;
            xc += x * cos;
        }
        let det = ss * cc - sc * sc;
        let (a, b) = ((xs * cc - xc * sc) / det, (xc * ss - xs * sc) / det);
        let mut rest = 0.0;
        for (k, x) in left.iter().enumerate() {
            let d = x - a * (w * k as f64).sin() - b * (w * k as f64).cos();
            rest += d * d;
        }
        let amplitude = (a * a + b * b).sqrt();
        (20.0 * amplitude.log10(), 10.0 * (2.0 * rest / n).log10())
    }

    #[test]
    fn a_tone_comes_out_at_its_pitch_and_level_with_nothing_false_beside_it() {
        // The level fed is 0.5 = -6.02 dB
        for (from, to) in [(44100usize, 48000usize), (48000, 44100), (96000, 48000), (44100, 96000)] {
            for hz in [220.0, 1000.0, 7000.0, 12000.0, 18000.0] {
                let out = tone(from, to, hz, 1.0);
                let (level, rest) = tone_and_rest(&out, to, hz);
                println!("{from} -> {to}, {hz} Hz: livello {level:.3} dB, il resto {rest:.1} dB, {:.1} dB sotto il tono", level - rest);
                assert!((level + 6.0206).abs() < 0.1, "{from} -> {to}, {hz} Hz: level {level}");
                assert!(level - rest > 96.0, "{from} -> {to}, {hz} Hz: what is not the tone is only {:.1} dB under it", level - rest);
            }
        }
    }

    #[test]
    fn the_right_channel_is_its_own() {
        let out = tone(44100, 48000, 1000.0, 0.2);
        assert!(out.chunks_exact(2).skip(2000).all(|f| (f[0] + f[1]).abs() < 1e-6));
    }

    #[test]
    fn it_takes_as_many_frames_as_the_rates_say() {
        let mut r = Resampler::new(44100, 48000, 2).unwrap();
        let mut fed = 0;
        for _ in 0..1000 {
            let new = r.needs(480);
            r.room(new).fill(0.0);
            let mut out = [0.0f32; 960];
            r.give(new, &mut out);
            fed += new;
        }
        // 480000 frames given = 441000 of the source, but for the filter's own length taken at the start
        assert!((fed as i64 - 441_000).abs() <= TAPS as i64, "{fed}");
    }

    #[test]
    fn pairs_it_cannot_do_are_refused() {
        assert!(Resampler::new(48000, 48000, 2).is_none());
        assert!(Resampler::new(44100, 47999, 2).is_none());
        assert!(Resampler::new(0, 48000, 2).is_none());
        assert!(Resampler::new(44100, 48000, 6).is_some());
    }
}
