//! The live generator of a synthetic pipe (21 Nov 2026): the sound is computed while it plays from the numbers of
//! the pipe, with no samples. Harmonics only for now; the breath (all that is not a harmonic) comes next.
//!
//! Same sound as `CopySynth.Make` (src/Ripieno.Core/Synthesis) without the breath, arranged for real time:
//! - every harmonic is a point turning on a circle, shared by all the output channels; its turn per sample is set
//!   once per control step (64 samples) and carries everything that moves the phase of the first channel: the pitch
//!   of the pipe with its slow sway, the glide of the attack, the sag of the release, the harmonic's own sway;
//! - every channel has a weight per harmonic (level, and phase against the first channel), which slides in a
//!   straight line over the control step;
//! - the slow movements are sums of slow sines, each a point turned once per control step: they need no table and
//!   never repeat unless their rates are chosen to (the WAV's 6 s loop is such a choice, made by who writes the table).
//!
//! Played by the engine (22 Nov 2026, ABI 13): a voice whose `synth` is set renders here (`Voice::mix_synth`).
#![allow(dead_code)]

use std::f64::consts::TAU;

/// Samples in a control step.
pub const CONTROL: usize = 64;
/// Harmonics computed together.
const LANES: usize = 8;
pub const MAX_CHANNELS: usize = 8;
const MAGIC: u32 = 0x3359_5352; // "RSY3", as LiveTable.cs
/// Control steps between two turns of the slowest sines (those under 2 Hz): in between their sum slides straight.
const DRIFT_EVERY: usize = 8;

/// The slow sines of the level and phase of the harmonics, in single precision and laid out to be turned many at a
/// time: `count` sines for each of the moving values, every array [sine][moving value]. A value with fewer sines has
/// the others at strength zero.
#[derive(Default)]
struct Tier {
    count: usize,
    cw: Vec<f32>,
    sw: Vec<f32>,
    c: Vec<f32>,
    s: Vec<f32>,
    amp: Vec<f32>,
}

impl Tier {
    /// Turns every sine once (`advance`) and adds them to `into`, one sum per moving value.
    #[inline(always)]
    fn sum(&self, c: &mut [f32], s: &mut [f32], into: &mut [f32], advance: bool) {
        let m = into.len();
        for j in 0..self.count {
            let at = j * m..(j + 1) * m;
            let (cw, sw, amp) = (&self.cw[at.clone()], &self.sw[at.clone()], &self.amp[at.clone()]);
            let (c, s) = (&mut c[at.clone()], &mut s[at]);
            for i in 0..m {
                if advance {
                    let (turned, raised) = (c[i] * cw[i] - s[i] * sw[i], s[i] * cw[i] + c[i] * sw[i]);
                    // Kept on the circle: single precision would let it grow or shrink over the minutes
                    let keep = 1.5 - 0.5 * (turned * turned + raised * raised);
                    c[i] = turned * keep;
                    s[i] = raised * keep;
                }
                into[i] += amp[i] * s[i];
            }
        }
    }
}

/// A slow sine: a point turned by (`cw`, `sw`) every control step from (`c`, `s`); its value is `amp` * s.
#[derive(Clone, Copy)]
struct Osc {
    cw: f64,
    sw: f64,
    c: f64,
    s: f64,
    amp: f64,
}

/// The numbers of one pipe, read-only while it sounds: any number of voices can play from one table.
/// Arrays are [channel][harmonic], flat; the curves in time [hop][channel][harmonic], so a control step reads two
/// rows side by side and not two numbers out of every harmonic's own curve (23 Nov 2026: with hundreds of pipes
/// sounding, each with a megabyte of curves, that was a walk through cold memory at every step of every attack).
/// The rows of the release get shorter as it dies from the top: each keeps its first `release_n` harmonics only, the
/// ones above are silent (LiveTable.ReleaseRows decides; 15 Dec 2026, Pibrac: 81 MB of release rows became 23).
pub struct PipeTable {
    pub rate: usize,
    pub channels: usize,
    pub harmonics: usize,
    attack_hop: usize,
    attack_hops: usize,
    attack_frames: usize,
    ease_frames: usize,
    release_hop: usize,
    release_hops: usize,
    release_window: usize,
    release_fade: usize,
    /// Radians per sample of the fundamental.
    turn: f64,
    amp: Vec<f32>,
    phase: Vec<f32>,
    attack_amp: Vec<f32>,
    attack_phase: Vec<f32>,
    release_amp: Vec<f32>,
    /// Where the row of each release hop begins in `release_amp`, and how many harmonics of each channel it holds.
    release_at: Vec<u32>,
    release_n: Vec<u32>,
    /// One over the first value of each release curve: the release starts from where the harmonic is.
    release_from: Vec<f32>,
    /// The note the pipe sounds, for `keys::scaled_release_gain`.
    midi_key: i32,
    release_pitch: Vec<f32>,
    pitch: Vec<Osc>,
    /// The values that sway, as indices into [channel][harmonic][0 = level, 1 = phase]: the weak harmonics can be
    /// left still. Their sines: `quick` turned at every control step, `drift` every `DRIFT_EVERY`.
    moving: Vec<u32>,
    quick: Tier,
    drift: Tier,
    /// The slow sines are the very ones of the WAV (it can be compared sample by sample), not the light endless ones.
    pub exact: bool,
    /// A weight under this is not made: `SILENT`, or `RELATIVE_SILENT` under the pipe's strongest harmonic if higher.
    silent: f32,
}

impl PipeTable {
    /// What a voice of this pipe costs the mixing, in voices on a sample (the governor counts by it): a low pipe with
    /// a hundred harmonics costs several, a high one about as much as a sample.
    /// Measured 22 Nov 2026 (i7-12700T, one mixing thread, light tables of 4 stand-in stereo pipes, whole engine): a
    /// voice on a stereo sample 25 ns a frame; a synthetic one 13 ns plus 0.11 ns per harmonic and channel (150
    /// harmonics at key 36: 46 ns, 18 at key 84: 17-18 ns). Rough: the governor needs the order of magnitude.
    pub fn weight(&self) -> i32 {
        Self::weight_of(self.harmonics, self.channels)
    }

    pub(crate) fn weight_of(harmonics: usize, channels: usize) -> i32 {
        const SAMPLE_VOICE_NS: f64 = 25.0;
        const SYNTH_FIXED_NS: f64 = 13.0;
        const SYNTH_NS_PER_HARMONIC: f64 = 0.11;
        (((SYNTH_FIXED_NS + SYNTH_NS_PER_HARMONIC * (harmonics * channels.max(1)) as f64) / SAMPLE_VOICE_NS).round() as i32).max(1)
    }
}

struct Reader<'a> {
    bytes: &'a [u8],
    at: usize,
}

impl Reader<'_> {
    fn take<const N: usize>(&mut self) -> Option<[u8; N]> {
        let part = self.bytes.get(self.at..self.at + N)?;
        self.at += N;
        part.try_into().ok()
    }
    fn count(&mut self) -> Option<usize> {
        let v = i32::from_le_bytes(self.take()?);
        if (0..1 << 24).contains(&v) { Some(v as usize) } else { None }
    }
    fn f64(&mut self) -> Option<f64> {
        Some(f64::from_le_bytes(self.take()?))
    }
    fn floats(&mut self, n: usize) -> Option<Vec<f32>> {
        let part = self.bytes.get(self.at..self.at.checked_add(n.checked_mul(4)?)?)?;
        self.at += n * 4;
        Some(part.chunks_exact(4).map(|b| f32::from_le_bytes([b[0], b[1], b[2], b[3]])).collect())
    }
    fn oscillators(&mut self, n: usize) -> Option<Vec<Osc>> {
        let mut all = Vec::with_capacity(n);
        for _ in 0..n {
            all.push(Osc { cw: self.f64()?, sw: self.f64()?, c: self.f64()?, s: self.f64()?, amp: self.f64()? });
        }
        Some(all)
    }
    fn tier(&mut self, count: usize, moving: usize) -> Option<Tier> {
        let n = count.checked_mul(moving)?;
        Some(Tier { count, cw: self.floats(n)?, sw: self.floats(n)?, c: self.floats(n)?, s: self.floats(n)?, amp: self.floats(n)? })
    }
}

impl PipeTable {
    /// Reads the layout written by `LiveTable.Make`; `None` when it is not one or is cut short. Not for the audio thread.
    pub fn parse(bytes: &[u8]) -> Option<PipeTable> {
        let mut r = Reader { bytes, at: 0 };
        if u32::from_le_bytes(r.take()?) != MAGIC {
            return None;
        }
        let (rate, channels, harmonics, control) = (r.count()?, r.count()?, r.count()?, r.count()?);
        let (attack_hop, attack_hops, attack_frames, ease_frames) = (r.count()?, r.count()?, r.count()?, r.count()?);
        let (release_hop, release_hops, release_window, release_fade) = (r.count()?, r.count()?, r.count()?, r.count()?);
        let (pitch_count, moving_count, quick_count, drift_count, exact) = (r.count()?, r.count()?, r.count()?, r.count()?, r.count()?);
        if control != CONTROL || channels == 0 || channels > MAX_CHANNELS || harmonics == 0 || attack_hop == 0 || release_hop == 0 || ease_frames == 0 {
            return None;
        }
        let turn = r.f64()?;
        let each = channels * harmonics;
        let (amp, phase) = (r.floats(each)?, r.floats(each)?);
        // The file has a curve per harmonic
        let (attack_amp, attack_phase) = (by_hop(&r.floats(each * attack_hops)?, each), by_hop(&r.floats(each * attack_hops)?, each));
        // The release is written by hop already, each row with the harmonics it keeps
        let (mut release_amp, mut release_at, mut release_n) = (Vec::new(), Vec::with_capacity(release_hops), Vec::with_capacity(release_hops));
        for _ in 0..release_hops {
            let n = r.count()?;
            if n > harmonics {
                return None;
            }
            release_at.push(release_amp.len() as u32);
            release_n.push(n as u32);
            release_amp.extend_from_slice(&r.floats(channels * n)?);
        }
        let release_pitch = r.floats(release_hops)?;
        let pitch = r.oscillators(pitch_count)?;
        let mut moving = Vec::with_capacity(moving_count);
        for _ in 0..moving_count {
            let v = r.count()?;
            if v >= each * 2 {
                return None;
            }
            moving.push(v as u32);
        }
        let (quick, drift) = (r.tier(quick_count, moving_count)?, r.tier(drift_count, moving_count)?);
        let mut table = PipeTable {
            rate, channels, harmonics, attack_hop, attack_hops, attack_frames, ease_frames, release_hop, release_hops, release_window, release_fade,
            turn, amp, phase, attack_amp, attack_phase, release_amp, release_at, release_n, release_from: Vec::new(), midi_key: 60, release_pitch, pitch, moving, quick, drift, exact: exact != 0,
            silent: SILENT,
        };
        table.finish();
        Some(table)
    }

    fn finish(&mut self) {
        let (hops, harmonics) = (self.release_hops, self.harmonics);
        if self.release_n.len() != hops {
            // Rows written whole, [hop][channel][harmonic]
            self.release_n = vec![harmonics as u32; hops];
            self.release_at = (0..hops).map(|h| (h * self.channels * harmonics) as u32).collect();
        }
        self.release_from = (0..self.channels * harmonics).map(|i| if hops == 0 { 1.0 } else { 1.0 / self.release_level(0, i / harmonics, i % harmonics).max(1e-6) }).collect();
        let hz = self.turn * self.rate as f64 / std::f64::consts::TAU;
        self.midi_key = if hz > 0.0 { (69.0 + 12.0 * (hz / 440.0).log2()).round() as i32 } else { 60 };
        // The table compared with the WAV sample by sample keeps the absolute floor alone
        let peak = self.amp.iter().fold(0f32, |m, a| m.max(a.abs()));
        self.silent = if self.exact { SILENT } else { SILENT.max(peak * RELATIVE_SILENT) };
    }

    /// The row of a release hop, [channel][harmonic], and how many harmonics of each channel it holds.
    #[inline(always)]
    fn release_row(&self, hop: usize) -> (&[f32], usize) {
        let (at, n) = (self.release_at[hop] as usize, self.release_n[hop] as usize);
        (&self.release_amp[at..at + self.channels * n], n)
    }

    /// The release level of one harmonic at a hop: nothing above the harmonics its row keeps.
    fn release_level(&self, hop: usize, channel: usize, harmonic: usize) -> f32 {
        let (row, n) = self.release_row(hop);
        if harmonic < n { row[channel * n + harmonic] } else { 0.0 }
    }

    /// The steady weight of a harmonic on a channel times `level`: turned by its phase against the first channel's.
    #[inline(always)]
    fn steady_weight(&self, ch: usize, k: usize, level: f32) -> (f32, f32) {
        let i = ch * self.harmonics + k;
        let (sin, cos) = sin_cos(wrap((self.phase[i] - self.phase[k]) as f64) as f32);
        (self.amp[i] * level * cos, self.amp[i] * level * sin)
    }

    /// Samples a release lasts.
    pub fn release_frames(&self) -> usize {
        if self.release_hops == 0 { 0 } else { self.release_hops * self.release_hop + self.release_window / 2 }
    }

    fn padded(&self) -> usize {
        self.harmonics.div_ceil(LANES) * LANES
    }
}

/// Curves written one after the other ([value][hop]) laid out by hop ([hop][value]); `each` = how many curves.
fn by_hop(curves: &[f32], each: usize) -> Vec<f32> {
    let hops = if each == 0 { 0 } else { curves.len() / each };
    let mut rows = vec![0f32; curves.len()];
    for i in 0..each {
        for h in 0..hops {
            rows[h * each + i] = curves[i * hops + h];
        }
    }
    rows
}

/// A curve at `pos` hops: a straight line between its points, its ends held (`Synth.Curve`).
fn curve(c: &[f32], pos: f64) -> f64 {
    if pos <= 0.0 {
        return c[0] as f64;
    }
    let i = pos as usize;
    if i >= c.len() - 1 {
        return c[c.len() - 1] as f64;
    }
    let t = pos - i as f64;
    c[i] as f64 * (1.0 - t) + c[i + 1] as f64 * t
}

/// Where `curve` reads a curve of `len` points at `pos` hops: c[lo] * (1 - frac) + c[hi] * frac gives the same value.
/// Worked out once per control step and used for every harmonic.
fn point(len: usize, pos: f64) -> (usize, usize, f64) {
    if pos <= 0.0 {
        return (0, 0, 0.0);
    }
    let i = pos as usize;
    if i >= len - 1 {
        return (len - 1, len - 1, 0.0);
    }
    (i, i + 1, pos - i as f64)
}

/// The angle brought back between -pi and pi. The nearest whole turn is found by adding and taking away 1.5 * 2^52
/// (no conversion to an integer, so a loop over it is a vector loop even on plain SSE2).
#[inline(always)]
fn wrap(x: f64) -> f64 {
    const ROUND: f64 = 6_755_399_441_055_744.0;
    x - TAU * ((x * (1.0 / TAU) + ROUND) - ROUND)
}

/// Sine and cosine of an angle between -2 pi and 2 pi, to about 1e-7: no call and no jump (the quarter of the
/// circle picks the result by selection, not by a branch the processor would guess wrong half the time), so a loop
/// over it is a vector loop.
#[inline(always)]
fn sin_cos(x: f32) -> (f32, f32) {
    // Adding 1.5 * 2^23 leaves the nearest whole quarter in the low bits of the sum
    const ROUND: f32 = 12_582_912.0;
    let big = x * std::f32::consts::FRAC_2_PI + ROUND;
    let q = big.to_bits();
    let r = x - (big - ROUND) * std::f32::consts::FRAC_PI_2;
    let r2 = r * r;
    let s = r * (1.0 + r2 * (-1.0 / 6.0 + r2 * (1.0 / 120.0 + r2 * (-1.0 / 5040.0 + r2 * (1.0 / 362880.0)))));
    let c = 1.0 + r2 * (-0.5 + r2 * (1.0 / 24.0 + r2 * (-1.0 / 720.0 + r2 * (1.0 / 40320.0))));
    // Quarter 0: (s, c), 1: (c, -s), 2: (-s, -c), 3: (-c, s)
    let (a, b) = if q & 1 != 0 { (c, s) } else { (s, c) };
    (f32::from_bits(a.to_bits() ^ ((q & 2) << 30)), f32::from_bits(b.to_bits() ^ ((q.wrapping_add(1) & 2) << 30)))
}

/// Whether this processor runs the code compiled for AVX2 + FMA (asked once per voice, on the control side).
fn wide() -> bool {
    // The tests can measure the plain code on a processor that has both
    #[cfg(test)]
    if std::env::var_os("RIPIENO_SYNTH_PLAIN").is_some() || std::env::var_os("RIPIENO_SYNTH_AVX").is_some() {
        return false;
    }
    #[cfg(target_arch = "x86_64")]
    {
        std::is_x86_feature_detected!("avx2") && std::is_x86_feature_detected!("fma")
    }
    #[cfg(not(target_arch = "x86_64"))]
    {
        false
    }
}

/// Whether this processor has AVX but not what `wide` asks for (AVX2 + FMA): the processors of 2011-2013, a Xeon
/// E3-1230 V2 among them. They run the plain sums compiled for AVX: 8 numbers per instruction, the same bits.
fn avx_only() -> bool {
    // The tests can measure the plain code, or the AVX one on a processor that has AVX2 and FMA too
    #[cfg(test)]
    if std::env::var_os("RIPIENO_SYNTH_PLAIN").is_some() {
        return false;
    }
    #[cfg(target_arch = "x86_64")]
    {
        !wide() && std::is_x86_feature_detected!("avx")
    }
    #[cfg(not(target_arch = "x86_64"))]
    {
        false
    }
}

/// One sounding pipe. All its memory is taken by `new` (control side); `start`, `release` and `render` take none.
pub struct SynthVoice {
    channels: usize,
    harmonics: usize,
    padded: usize,
    /// Samples made since the start, and since the key was let go.
    n: u64,
    since_release: u64,
    /// Samples left in the control step.
    left: usize,
    released: bool,
    /// Started from the release alone (the release WAV): its weights are already those of the curve's first point.
    born_released: bool,
    release_asked: bool,
    ended: bool,
    /// Phase of each harmonic on the first channel at the end of the control step, and its slow part alone.
    phase: Vec<f64>,
    slow: Vec<f64>,
    slow_next: Vec<f64>,
    slow_at_release: Vec<f64>,
    pitch_at_release: f64,
    /// The rules the sample voices follow for a note let go early (keys.rs, the one owner): its release is softer
    /// (`keys::scaled_release_gain`) and fades out within so many samples (`keys::staccato_decay_ms`; 0 = whole).
    release_gain: f64,
    decay_frames: f64,
    /// The turning points and their turn per sample, [harmonic].
    re: Vec<f32>,
    im: Vec<f32>,
    c: Vec<f32>,
    s: Vec<f32>,
    /// The turn of two samples.
    c2: Vec<f32>,
    s2: Vec<f32>,
    angle: Vec<f32>,
    /// The weights, their slide per sample, where they slide to, and what the release curves multiply (the weights at
    /// key up; the steady ones when the key went up during the attack): [channel][harmonic].
    wr: Vec<f32>,
    wi: Vec<f32>,
    dr: Vec<f32>,
    di: Vec<f32>,
    tr: Vec<f32>,
    ti: Vec<f32>,
    hr: Vec<f32>,
    hi: Vec<f32>,
    /// Key up during the attack: how far the weights were from the steady ones, given up within the landing.
    early: bool,
    er: Vec<f32>,
    ei: Vec<f32>,
    /// The slow sines as they stand, (c, s): of the pitch and of [channel][harmonic][level, phase].
    pitch_osc: Vec<[f64; 2]>,
    quick_c: Vec<f32>,
    quick_s: Vec<f32>,
    drift_c: Vec<f32>,
    drift_s: Vec<f32>,
    /// Per moving value: the sum of the slowest sines now, its slide per control step, and a scratch row.
    drift_now: Vec<f32>,
    drift_step: Vec<f32>,
    sums: Vec<f32>,
    /// Control steps before the slowest sines are turned again.
    drift_wait: usize,
    theta: f64,
    sway: Vec<f32>,
    /// The sums of each group of harmonics, [sample][channel].
    acc: Vec<[f32; LANES]>,
    /// 1, 2, 3 ... as many as the harmonics: what multiplies the fundamental's phase for each.
    order: Vec<f64>,
    /// The attack curves read at the control step, [channel][harmonic].
    attack_amp: Vec<f64>,
    attack_phase: Vec<f64>,
    /// The processor has AVX2 and FMA (x86-64): `render` takes the code compiled for them.
    wide: bool,
    /// The processor has AVX without AVX2 + FMA: `render` takes the plain sums compiled for AVX.
    avx: bool,
    /// Harmonics made in this control step (whole groups): those above are under `SILENT` on every channel, at its
    /// start and at its end. A release dies from the top, so most of a tail is a few low harmonics.
    active: usize,
    /// Release steps in a row with nothing to make: after `QUIET_STEPS` the voice has ended.
    quiet: usize,
    /// Asked to start (and whether from the release alone), not yet set up: `render` does it, on the thread that
    /// mixes the voice. A chord of the whole organ starts hundreds of pipes in one block, and set up one after the
    /// other by the thread that hands the work out they made that block late (23 Nov 2026, at home: the live organ
    /// took as long as the sampled one on the median block, 0.6 ms more on the worst).
    waiting: Option<bool>,
}

/// A harmonic weaker than this (full scale = 1, so -110 dB: under the noise of any sound card) is not made. On the
/// organ of 22 Nov 2026 a live voice cost 2.4 times a sample voice and most voices at any time are releases.
const SILENT: f32 = 3.0e-6;
/// And one this far under the strongest harmonic of its own pipe (-70 dB, CompactCopy.SilentDb): under the threshold
/// of hearing at any volume an organ is played at (80 dB at first: on the real pipes it left out next to nothing). On 23 Nov 2026 the live organ was still over the time of a block
/// (256 frames: 46 late blocks, the sampled organ 6): a tail is over 80 dB down, and until then loses its top first.
const RELATIVE_SILENT: f32 = 3.16e-4;
const QUIET_STEPS: usize = 32;

impl SynthVoice {
    pub fn new(t: &PipeTable) -> SynthVoice {
        let (padded, each) = (t.padded(), t.channels * t.padded());
        let v = SynthVoice {
            channels: t.channels, harmonics: t.harmonics, padded,
            n: 0, since_release: 0, left: 0, released: false, born_released: false, release_asked: false, ended: true,
            phase: vec![0.0; t.harmonics], slow: vec![0.0; t.harmonics], slow_next: vec![0.0; t.harmonics], slow_at_release: vec![0.0; t.harmonics],
            pitch_at_release: 0.0,
            release_gain: 1.0, decay_frames: 0.0,
            re: vec![0.0; padded], im: vec![0.0; padded], c: vec![0.0; padded], s: vec![0.0; padded],
            c2: vec![0.0; padded], s2: vec![0.0; padded], angle: vec![0.0; padded],
            wr: vec![0.0; each], wi: vec![0.0; each], dr: vec![0.0; each], di: vec![0.0; each],
            tr: vec![0.0; each], ti: vec![0.0; each], hr: vec![0.0; each], hi: vec![0.0; each],
            early: false, er: vec![0.0; each], ei: vec![0.0; each],
            pitch_osc: vec![[1.0, 0.0]; t.pitch.len()],
            quick_c: vec![0.0; t.quick.c.len()], quick_s: vec![0.0; t.quick.c.len()],
            drift_c: vec![0.0; t.drift.c.len()], drift_s: vec![0.0; t.drift.c.len()],
            drift_now: vec![0.0; t.moving.len()], drift_step: vec![0.0; t.moving.len()], sums: vec![0.0; t.moving.len()],
            drift_wait: 0,
            theta: 0.0, sway: vec![0.0; t.channels * t.harmonics * 2],
            acc: vec![[0.0; LANES]; t.channels * CONTROL],
            order: (1..=t.harmonics).map(|k| k as f64).collect(),
            attack_amp: vec![0.0; t.channels * t.harmonics], attack_phase: vec![0.0; t.channels * t.harmonics],
            wide: wide(),
            avx: avx_only(),
            active: padded,
            quiet: 0,
            waiting: None,
        };
        v
    }

    /// The pipe begins to speak; `released` = from the release alone, as the release WAV (no attack, nothing moving).
    /// `t` must be the table the voice was made for.
    /// Costs nothing here: the voice is set up by its first `render`.
    pub fn start(&mut self, t: &PipeTable, released: bool) {
        debug_assert!(t.channels == self.channels && t.harmonics == self.harmonics && t.quick.c.len() == self.quick_c.len() && t.drift.c.len() == self.drift_c.len());
        self.release_asked = false;
        // From the release alone with no release measured: there is nothing to play
        self.ended = released && t.release_hops == 0;
        self.waiting = if self.ended { None } else { Some(released) };
    }

    fn set_up(&mut self, t: &PipeTable, released: bool) {
        self.n = 0;
        self.since_release = 0;
        self.left = 0;
        self.released = false;
        self.active = self.padded;
        self.quiet = 0;
        for (st, o) in self.pitch_osc.iter_mut().zip(&t.pitch) {
            *st = [o.c, o.s];
        }
        self.quick_c.copy_from_slice(&t.quick.c);
        self.quick_s.copy_from_slice(&t.quick.s);
        self.drift_c.copy_from_slice(&t.drift.c);
        self.drift_s.copy_from_slice(&t.drift.s);
        let h = self.harmonics;
        if released && t.release_hops > 0 {
            // As it would be had it sounded steadily: the first point of each release curve, the release pitch
            let pitch = t.release_pitch[0] as f64;
            for ch in 0..self.channels {
                for k in 0..h {
                    (self.tr[ch * self.padded + k], self.ti[ch * self.padded + k]) = t.steady_weight(ch, k, t.release_level(0, ch, k));
                }
            }
            for k in 0..h {
                self.slow_next[k] = (k + 1) as f64 * pitch;
            }
        } else {
            self.slow_values(t, false);
            self.targets(t, 0);
        }
        self.wr.copy_from_slice(&self.tr);
        self.wi.copy_from_slice(&self.ti);
        for k in 0..h {
            self.slow[k] = self.slow_next[k];
            self.phase[k] = wrap(t.phase[k] as f64 + self.slow[k]);
        }
        self.born_released = released;
        if released {
            self.begin_release(t);
        }
    }

    /// The key is let go: from the next control step (1.3 ms at most) every harmonic dies along its release curve
    /// from where it is, in the same voice.
    pub fn release(&mut self) {
        self.release_asked = true;
    }

    pub fn ended(&self) -> bool {
        self.ended
    }

    /// Whether this voice was made for `t` (the engine checks it before playing a pair the control side handed over).
    pub fn fits(&self, t: &PipeTable) -> bool {
        t.channels == self.channels && t.harmonics == self.harmonics && t.quick.c.len() == self.quick_c.len() && t.drift.c.len() == self.drift_c.len()
            && t.pitch.len() == self.pitch_osc.len() && t.moving.len() == self.sums.len()
    }

    /// Adds `out.len() / channels` frames to `out` (interleaved, the table's channels). `pitch` multiplies the pitch
    /// of the pipe (wind, tremulant, temperament): 1 = as measured. Returns whether the voice goes on.
    pub fn render(&mut self, t: &PipeTable, out: &mut [f32], pitch: f64) -> bool {
        #[cfg(target_arch = "x86_64")]
        {
            // Numbers too small for the processor's fast path count as zero while the pipe is made (a weight sliding
            // to silence passes through them, and each multiplication then takes a hundred times longer on many
            // processors); the thread gets its own setting back, it may be one of .NET
            let mut kept = 0u32;
            // SAFETY: reads and writes the floating point control word of this thread, restored below
            unsafe { std::arch::asm!("stmxcsr [{}]", in(reg) &mut kept, options(nostack)) };
            let flush = kept | 0x8040;
            unsafe { std::arch::asm!("ldmxcsr [{}]", in(reg) &flush, options(nostack, readonly)) };
            let going = if self.wide {
                // SAFETY: `wide` is set by `new` only where the processor has AVX2 and FMA
                unsafe { self.render_wide(t, out, pitch) }
            } else if self.avx {
                // SAFETY: `avx` is set by `new` only where the processor has AVX
                unsafe { self.render_avx(t, out, pitch) }
            } else {
                self.render_with::<false>(t, out, pitch)
            };
            unsafe { std::arch::asm!("ldmxcsr [{}]", in(reg) &kept, options(nostack, readonly)) };
            return going;
        }
        // aarch64 always has a fused multiply-add; plain x86-64 has none (mul_add would be a library call there)
        #[cfg(not(target_arch = "x86_64"))]
        self.render_with::<{ cfg!(target_arch = "aarch64") }>(t, out, pitch)
    }

    /// The same, compiled for AVX2 + FMA: 8 numbers per instruction instead of 4, multiply and add in one.
    #[cfg(target_arch = "x86_64")]
    #[target_feature(enable = "avx2,fma")]
    unsafe fn render_wide(&mut self, t: &PipeTable, out: &mut [f32], pitch: f64) -> bool {
        self.render_with::<true>(t, out, pitch)
    }

    /// The plain sums compiled for AVX alone: 8 numbers per instruction instead of 4, and nothing fused, so the
    /// very bits of the plain code.
    #[cfg(target_arch = "x86_64")]
    #[target_feature(enable = "avx")]
    unsafe fn render_avx(&mut self, t: &PipeTable, out: &mut [f32], pitch: f64) -> bool {
        self.render_with::<false>(t, out, pitch)
    }

    #[inline(always)]
    fn render_with<const FMA: bool>(&mut self, t: &PipeTable, out: &mut [f32], pitch: f64) -> bool {
        let channels = self.channels;
        let mut at = 0;
        let frames = out.len() / channels;
        if let Some(released) = self.waiting.take() {
            self.set_up(t, released);
        }
        while at < frames && !self.ended {
            if self.left == 0 && !self.begin_step(t, pitch) {
                break;
            }
            let m = self.left.min(frames - at);
            self.run::<FMA>(m, &mut out[at * channels..(at + m) * channels]);
            self.left -= m;
            at += m;
        }
        !self.ended
    }

    fn begin_release(&mut self, t: &PipeTable) {
        self.released = true;
        self.release_asked = false;
        self.since_release = 0;
        self.hr.copy_from_slice(&self.wr);
        self.hi.copy_from_slice(&self.wi);
        // The release curves are measured against the steady sound, and so are the attack curves: during the attack
        // the weights are not the steady ones, and the two measures multiplied gave a harmonic weak in the steady
        // sound but there in both (a chiff, the room, a pipe measured badly) up to 16 times its level in the attack
        // (17 Dec 2026: on Pibrac the tail of a note of 0.1-1 s rose 10-24 dB over the note, a loud tone; 96 pipes of
        // 667). The tail is the one of the steady pipe, and the weights land on it from where they are.
        self.early = !self.born_released && t.attack_hops > 0 && (self.n as usize) < t.attack_frames;
        if self.early {
            let (h, p) = (self.harmonics, self.padded);
            for ch in 0..self.channels {
                for k in 0..h {
                    let at = ch * p + k;
                    (self.hr[at], self.hi[at]) = t.steady_weight(ch, k, 1.0);
                    self.er[at] = self.wr[at] - self.hr[at];
                    self.ei[at] = self.wi[at] - self.hi[at];
                }
            }
        }
        self.slow_at_release.copy_from_slice(&self.slow);
        self.pitch_at_release = t.release_pitch[0] as f64;
        let held_ms = (self.n.saturating_mul(1000) / t.rate.max(1) as u64).min(i32::MAX as u64) as i32;
        self.release_gain = if self.born_released { 1.0 } else { crate::keys::scaled_release_gain(t.midi_key, held_ms) as f64 };
        let decay_ms = if self.born_released { 0 } else { crate::keys::staccato_decay_ms(held_ms, t.release_frames().min(i32::MAX as usize) as i32, t.rate as i32) };
        self.decay_frames = decay_ms as f64 * t.rate as f64 / 1000.0;
    }

    /// How much of the measured release (that of a long note) a note let go early leaves, `since` samples after key
    /// up: what a sample voice leaves of its release WAV, by the same two rules of keys.rs. 1 for a long note.
    /// (15 Dec 2026 this was a model of the room's energy, set while the tails of short notes were too loud for
    /// another reason, see `begin_release`: with that mended it left them 2-7 dB under the sampled organ's, 17 Dec.)
    #[inline(always)]
    fn early_gain(&self, since: usize) -> f64 {
        self.release_gain * if self.decay_frames > 0.0 { (1.0 - since as f64 / self.decay_frames).max(0.0) } else { 1.0 }
    }

    /// Sets the control step that begins now: how long it is, where every weight must be at its end and how much
    /// every harmonic turns per sample to be in phase there. False when the voice has ended.
    #[inline(always)]
    fn begin_step(&mut self, t: &PipeTable, pitch: f64) -> bool {
        if self.release_asked && !self.released {
            if t.release_hops == 0 {
                self.ended = true;
                return false;
            }
            self.begin_release(t);
        }
        let len;
        if self.released {
            let (now, end) = (self.since_release as usize, t.release_frames());
            if now >= end {
                self.ended = true;
                return false;
            }
            len = Self::release_step(t, now, end);
            self.since_release += len as u64;
            self.release_targets(t, now + len, end);
        } else {
            len = CONTROL;
            self.n += len as u64;
            self.slow_values(t, true);
            self.targets(t, self.n);
        }
        self.left = len;
        self.active = self.loud(t.silent);
        if self.released && !self.born_released {
            // Nothing left to hear for a while: the tail is over, the voice is free for another note
            self.quiet = if self.active == 0 { self.quiet + 1 } else { 0 };
            if self.quiet >= QUIET_STEPS {
                self.ended = true;
                return false;
            }
        }
        let h = self.harmonics;
        let (inv, span) = (1.0 / len as f64, len as f64);
        let turn = t.turn * pitch;
        let (re, im, c, s, angle) = (&mut self.re[..h], &mut self.im[..h], &mut self.c[..h], &mut self.s[..h], &mut self.angle[..h]);
        let (phase, slow, slow_next, order) = (&mut self.phase[..h], &mut self.slow[..h], &self.slow_next[..h], &self.order[..h]);
        for k in 0..h {
            let a = order[k] * turn + (slow_next[k] - slow[k]) * inv;
            // The point is set again from the exact phase at every step: single precision never drifts
            re[k] = phase[k] as f32;
            angle[k] = a as f32;
            phase[k] = wrap(phase[k] + a * span);
            slow[k] = slow_next[k];
        }
        // Only for the harmonics that are made: the others keep their exact phase above and need no turning point
        let made = self.active.min(h);
        let (c2, s2) = (&mut self.c2[..h], &mut self.s2[..h]);
        for k in 0..made {
            let (sin, cos) = sin_cos(re[k]);
            let (sw, cw) = sin_cos(angle[k]);
            let (sw2, cw2) = sin_cos(2.0 * angle[k]);
            re[k] = cos;
            im[k] = sin;
            c[k] = cw;
            s[k] = sw;
            c2[k] = cw2;
            s2[k] = sw2;
        }
        let inv = inv as f32;
        for (((d, e), (target, target_i)), (w, wi)) in
            self.dr.iter_mut().zip(self.di.iter_mut()).zip(self.tr.iter().zip(&self.ti)).zip(self.wr.iter().zip(&self.wi))
        {
            *d = (target - w) * inv;
            *e = (target_i - wi) * inv;
        }
        // The harmonics not made do not slide: they are where the step ends at once
        let (p, active) = (self.padded, self.active);
        for ch in 0..self.channels {
            let at = ch * p + active..(ch + 1) * p;
            self.wr[at.clone()].copy_from_slice(&self.tr[at.clone()]);
            self.wi[at.clone()].copy_from_slice(&self.ti[at]);
        }
        true
    }

    /// How many harmonics (whole groups, from the first) have anything to be heard in the step that begins: the last
    /// group with a weight over `silent` now or at the end of the step, on any channel.
    #[inline(always)]
    fn loud(&self, silent: f32) -> usize {
        let p = self.padded;
        let mut groups = p / LANES;
        while groups > 0 {
            let from = (groups - 1) * LANES;
            let mut most = 0f32;
            for ch in 0..self.channels {
                let at = ch * p + from..ch * p + from + LANES;
                for v in [&self.wr, &self.wi, &self.tr, &self.ti] {
                    for x in &v[at.clone()] {
                        most = most.max(x.abs());
                    }
                }
            }
            if most >= silent {
                break;
            }
            groups -= 1;
        }
        groups * LANES
    }

    /// Length of the release step that begins at `now`: the curves bend every `release_hop` samples from half the
    /// measuring window on, and where the final fade begins; steps end on those points, so a straight slide is exact.
    fn release_step(t: &PipeTable, now: usize, end: usize) -> usize {
        let half = t.release_window / 2;
        let mut next = if now < half { half } else { half + ((now - half) / t.release_hop + 1) * t.release_hop };
        let fade = end.saturating_sub(t.release_fade);
        if fade > now {
            next = next.min(fade);
        }
        let distance = next.min(end) - now;
        distance.div_ceil(distance.div_ceil(CONTROL))
    }

    /// Turns the slow sines by one control step (`advance`) and adds them up: the sway of the pitch and of the level
    /// and phase of every harmonic of every channel.
    // Inside `render`: so it is compiled for the processor's wider instructions with the rest (no sum is fused: the same bits)
    #[inline(always)]
    fn slow_values(&mut self, t: &PipeTable, advance: bool) {
        #[inline(always)]
        fn sum(table: &[Osc], state: &mut [[f64; 2]], advance: bool) -> f64 {
            let mut total = 0.0;
            for (o, st) in table.iter().zip(state.iter_mut()) {
                if advance {
                    *st = [st[0] * o.cw - st[1] * o.sw, st[1] * o.cw + st[0] * o.sw];
                }
                total += o.amp * st[1];
            }
            total
        }
        self.theta = sum(&t.pitch, &mut self.pitch_osc, advance);
        if t.moving.is_empty() {
            return;
        }
        // The slowest sines: turned once every few steps to where they will be then, their sum sliding there
        if !advance {
            self.drift_now.fill(0.0);
            self.drift_step.fill(0.0);
            t.drift.sum(&mut self.drift_c, &mut self.drift_s, &mut self.drift_now, false);
            self.drift_wait = 0;
        } else {
            if self.drift_wait == 0 {
                self.sums.fill(0.0);
                t.drift.sum(&mut self.drift_c, &mut self.drift_s, &mut self.sums, true);
                for ((step, to), now) in self.drift_step.iter_mut().zip(&self.sums).zip(&self.drift_now) {
                    *step = (to - now) * (1.0 / DRIFT_EVERY as f32);
                }
                self.drift_wait = DRIFT_EVERY;
            }
            self.drift_wait -= 1;
            for (now, step) in self.drift_now.iter_mut().zip(&self.drift_step) {
                *now += step;
            }
        }
        self.sums.copy_from_slice(&self.drift_now);
        t.quick.sum(&mut self.quick_c, &mut self.quick_s, &mut self.sums, advance);
        for (v, sum) in t.moving.iter().zip(&self.sums) {
            self.sway[*v as usize] = *sum;
        }
    }

    /// Where the weights and the slow phase must be at sample `n`, attack or steady sound.
    #[inline(always)]
    fn targets(&mut self, t: &PipeTable, n: u64) {
        let h = self.harmonics;
        let n = n as usize;
        // The measured attack, eased into the steady sound over its last part
        let ease = if t.attack_hops == 0 || n >= t.attack_frames {
            1.0
        } else {
            ((n as f64 - (t.attack_frames - t.ease_frames) as f64) / t.ease_frames as f64).clamp(0.0, 1.0)
        };
        let (p, theta) = (self.padded, self.theta);
        // The first channel carries the slow phase itself; the others a weight with their phase against it
        let first = &t.phase[..h];
        // [channel][harmonic] of (level, phase): read in pairs, so a loop over the harmonics has no bound to check
        let sway_of = |ch: usize| &self.sway.as_chunks::<2>().0[ch * h..(ch + 1) * h];
        if ease >= 1.0 {
            // Steady sound: the pitch sway is the same on every channel, so against the first only the harmonics'
            // own phase sway is left
            let (sway0, slow_next) = (sway_of(0), &mut self.slow_next[..h]);
            let (tr, ti, order, amp) = (&mut self.tr[..h], &mut self.ti[..h], &self.order[..h], &t.amp[..h]);
            for k in 0..h {
                slow_next[k] = order[k] * theta + sway0[k][1] as f64;
                tr[k] = amp[k] * (1.0 + sway0[k][0] as f64).max(0.0) as f32;
                ti[k] = 0.0;
            }
            for ch in 1..self.channels {
                let (amp, phase, sway) = (&t.amp[ch * h..(ch + 1) * h], &t.phase[ch * h..(ch + 1) * h], sway_of(ch));
                let (tr, ti) = (&mut self.tr[ch * p..ch * p + h], &mut self.ti[ch * p..ch * p + h]);
                for k in 0..h {
                    let level = amp[k] * (1.0 + sway[k][0] as f64).max(0.0) as f32;
                    let against = (phase[k] - first[k]) as f64 + (sway[k][1] as f64 - sway0[k][1] as f64);
                    let (sin, cos) = sin_cos(wrap(against) as f32);
                    tr[k] = level * cos;
                    ti[k] = level * sin;
                }
            }
            return;
        }
        // The measured attack, eased into the steady sound: its curves read at the same point for every harmonic,
        // first gathered (each harmonic's curve is a row of its own), then mixed in a loop that is a vector loop
        let (lo, hi, frac) = point(t.attack_hops, n as f64 / t.attack_hop as f64);
        let (keep, each) = (1.0 - ease, self.channels * h);
        let (at_lo, at_hi) = (lo * each..(lo + 1) * each, hi * each..(hi + 1) * each);
        let (amp_lo, amp_hi, phase_lo, phase_hi) = (&t.attack_amp[at_lo.clone()], &t.attack_amp[at_hi.clone()], &t.attack_phase[at_lo], &t.attack_phase[at_hi]);
        let (into_amp, into_phase) = (&mut self.attack_amp[..each], &mut self.attack_phase[..each]);
        for i in 0..each {
            into_amp[i] = amp_lo[i] as f64 * (1.0 - frac) + amp_hi[i] as f64 * frac;
            into_phase[i] = phase_lo[i] as f64 * (1.0 - frac) + phase_hi[i] as f64 * frac;
        }
        let order = &self.order[..h];
        for ch in 0..self.channels {
            let (amp, phase, sway) = (&t.amp[ch * h..(ch + 1) * h], &t.phase[ch * h..(ch + 1) * h], sway_of(ch));
            let (attack_amp, attack_phase) = (&self.attack_amp[ch * h..(ch + 1) * h], &self.attack_phase[ch * h..(ch + 1) * h]);
            let (tr, ti, slow_next) = (&mut self.tr[ch * p..ch * p + h], &mut self.ti[ch * p..ch * p + h], &mut self.slow_next[..h]);
            for k in 0..h {
                let level = keep * attack_amp[k] + ease * (1.0 + sway[k][0] as f64).max(0.0);
                let slow = keep * attack_phase[k] + ease * (order[k] * theta + sway[k][1] as f64);
                let level = amp[k] * level as f32;
                if ch == 0 {
                    slow_next[k] = slow;
                    tr[k] = level;
                    ti[k] = 0.0;
                } else {
                    let (sin, cos) = sin_cos(wrap((phase[k] - first[k]) as f64 + slow - slow_next[k]) as f32);
                    tr[k] = level * cos;
                    ti[k] = level * sin;
                }
            }
        }
    }

    /// Where the weights and the slow phase must be `since` samples after key up.
    #[inline(always)]
    fn release_targets(&mut self, t: &PipeTable, since: usize, end: usize) {
        let (h, p, hops) = (self.harmonics, self.padded, t.release_hops);
        let hop = (since as f64 - (t.release_window / 2) as f64).max(0.0) / t.release_hop as f64;
        let fade = if since + t.release_fade > end { (end.saturating_sub(since)) as f64 / t.release_fade as f64 } else { 1.0 };
        let pitch = curve(&t.release_pitch, hop) - self.pitch_at_release;
        let (lo, hi, frac) = point(hops, hop);
        // 20 ms, about what a sample voice takes to cross from the held sample to its release
        let land = if self.born_released { 1.0 } else { (1.0 - since as f64 / (0.02 * t.rate as f64)).max(0.0) };
        // The softer release of a note let go early is reached within the same landing, from the sound as it was at
        // key up: never divided by its value at key up (16 Dec 2026, 0.9.137: up to 16 times too loud for 10 ms, a «beep»)
        let soft = 1.0 + (self.early_gain(since) - 1.0) * (1.0 - land);
        let ((row_lo, n_lo), (row_hi, n_hi)) = (t.release_row(lo), t.release_row(hi));
        // Above the harmonics either row keeps there is nothing left to hear
        let kept = n_lo.max(n_hi);
        for ch in 0..self.channels {
            let (tr, ti, hr, hi_) = (&mut self.tr[ch * p..ch * p + h], &mut self.ti[ch * p..ch * p + h], &self.hr[ch * p..ch * p + h], &self.hi[ch * p..ch * p + h]);
            let (c_lo, c_hi, from) = (&row_lo[ch * n_lo..(ch + 1) * n_lo], &row_hi[ch * n_hi..(ch + 1) * n_hi], &t.release_from[ch * h..(ch + 1) * h]);
            tr[kept..].fill(0.0);
            ti[kept..].fill(0.0);
            for k in 0..kept {
                let (c_lo, c_hi) = (if k < n_lo { c_lo[k] } else { 0.0 }, if k < n_hi { c_hi[k] } else { 0.0 });
                // The curve is measured against the steady level and may begin well below it (the release recording
                // begins after the key is up): from where the harmonic is, it lands on the curve within `land`
                let from = 1.0 + (from[k] as f64 - 1.0) * land;
                let c = c_lo as f64 * (1.0 - frac) + c_hi as f64 * frac;
                // The landing only joins the sound at key up to the curve: it never lifts a harmonic over both (a curve
                // that begins near zero and rises within the landing was multiplied by one over its first point)
                let level = if self.born_released { c * from } else { (c * from).min(c.max(1.0)) } * soft;
                let g = (level.min(16.0) * fade) as f32;
                tr[k] = hr[k] * g;
                ti[k] = hi_[k] * g;
            }
            if self.early && land > 0.0 {
                let (er, ei, left) = (&self.er[ch * p..ch * p + h], &self.ei[ch * p..ch * p + h], (land * fade) as f32);
                for k in 0..h {
                    tr[k] += er[k] * left;
                    ti[k] += ei[k] * left;
                }
            }
        }
        let (slow_next, held, order) = (&mut self.slow_next[..h], &self.slow_at_release[..h], &self.order[..h]);
        for k in 0..h {
            slow_next[k] = held[k] + order[k] * pitch;
        }
    }

    /// `m` samples of the control step, added to `out`. The number of channels is made a constant, so the weights
    /// of a group of harmonics stay in registers for the whole step.
    #[inline(always)]
    fn run<const FMA: bool>(&mut self, m: usize, out: &mut [f32]) {
        match self.channels {
            1 => self.run_body::<1, FMA>(m, out),
            2 => self.run_body::<2, FMA>(m, out),
            3 => self.run_body::<3, FMA>(m, out),
            4 => self.run_body::<4, FMA>(m, out),
            5 => self.run_body::<5, FMA>(m, out),
            6 => self.run_body::<6, FMA>(m, out),
            7 => self.run_body::<7, FMA>(m, out),
            _ => self.run_body::<8, FMA>(m, out),
        }
    }

    #[inline(always)]
    fn run_body<const C: usize, const FMA: bool>(&mut self, m: usize, out: &mut [f32]) {
        let p = self.active;
        self.acc[..m * C].fill([0.0; LANES]);
        for h in (0..p).step_by(LANES) {
            self.group::<C, FMA>(h, m);
        }
        let acc = &self.acc.as_chunks::<C>().0[..m];
        for (frame, a) in out.chunks_exact_mut(C).zip(acc.iter()) {
            for ch in 0..C {
                frame[ch] += a[ch].iter().sum::<f32>();
            }
        }
    }

    /// The LANES harmonics from `h` on, `m` samples, added into `acc`.
    #[inline(always)]
    fn group<const C: usize, const FMA: bool>(&mut self, h: usize, m: usize) {
        // 32-bit ARM: the compiler never makes vector loops of f32 there by itself (its NEON rounds denormals to zero)
        #[cfg(all(target_arch = "arm", target_feature = "neon"))]
        {
            // SAFETY: the target is compiled with NEON
            unsafe { self.group_neon::<C>(h, m) };
            return;
        }
        #[cfg(not(all(target_arch = "arm", target_feature = "neon")))]
        self.group_plain::<C, FMA>(h, m);
    }

    #[cfg(not(all(target_arch = "arm", target_feature = "neon")))]
    #[inline(always)]
    fn group_plain<const C: usize, const FMA: bool>(&mut self, h: usize, m: usize) {
        type Lanes = [f32; LANES];
        #[inline(always)]
        fn mad<const FMA: bool>(a: f32, b: f32, c: f32) -> f32 {
            if FMA { a.mul_add(b, c) } else { a * b + c }
        }
        /// One sample: every channel adds the points times its weights, and the weights slide.
        #[inline(always)]
        fn add<const C: usize, const FMA: bool>(a: &mut [Lanes; C], r: &Lanes, i: &Lanes, wr: &mut [Lanes; C], wi: &mut [Lanes; C], dr: &[Lanes; C], di: &[Lanes; C]) {
            // The first channel carries the phase of the harmonic itself: its weight has no second part, ever
            // (`targets`, `release_targets`, `set_up` all write a zero there), so half of its sums are not made
            for j in 0..LANES {
                a[0][j] = mad::<FMA>(r[j], wr[0][j], a[0][j]);
                wr[0][j] += dr[0][j];
            }
            for ch in 1..C {
                for j in 0..LANES {
                    a[ch][j] = mad::<FMA>(r[j], wr[ch][j], mad::<FMA>(-i[j], wi[ch][j], a[ch][j]));
                    wr[ch][j] += dr[ch][j];
                    wi[ch][j] += di[ch][j];
                }
            }
        }
        #[inline(always)]
        fn turn<const FMA: bool>(r: &mut Lanes, i: &mut Lanes, c: &Lanes, s: &Lanes) {
            for j in 0..LANES {
                let turned = mad::<FMA>(r[j], c[j], -(i[j] * s[j]));
                i[j] = mad::<FMA>(r[j], s[j], i[j] * c[j]);
                r[j] = turned;
            }
        }
        let p = self.padded;
        let lanes = h..h + LANES;
        let load = |v: &[f32]| -> Lanes { v[lanes.clone()].try_into().unwrap() };
        let (mut r, mut i, c, s, c2, s2) = (load(&self.re), load(&self.im), load(&self.c), load(&self.s), load(&self.c2), load(&self.s2));
        let (mut wr, mut wi, mut dr, mut di) = ([[0f32; LANES]; C], [[0f32; LANES]; C], [[0f32; LANES]; C], [[0f32; LANES]; C]);
        for ch in 0..C {
            let at = ch * p + h..ch * p + h + LANES;
            wr[ch].copy_from_slice(&self.wr[at.clone()]);
            wi[ch].copy_from_slice(&self.wi[at.clone()]);
            dr[ch].copy_from_slice(&self.dr[at.clone()]);
            di[ch].copy_from_slice(&self.di[at]);
        }
        // Even and odd samples on two points, each turned two samples at a time: a turn waits for the one before
        // (a multiply, then a multiply-add), and two independent chains keep the processor busy meanwhile
        let (mut r1, mut i1) = (r, i);
        turn::<FMA>(&mut r1, &mut i1, &c, &s);
        let (pairs, last) = self.acc.as_chunks_mut::<C>().0[..m].as_chunks_mut::<2>();
        for pair in pairs.iter_mut() {
            add::<C, FMA>(&mut pair[0], &r, &i, &mut wr, &mut wi, &dr, &di);
            add::<C, FMA>(&mut pair[1], &r1, &i1, &mut wr, &mut wi, &dr, &di);
            turn::<FMA>(&mut r, &mut i, &c2, &s2);
            turn::<FMA>(&mut r1, &mut i1, &c2, &s2);
        }
        if let Some(a) = last.first_mut() {
            add::<C, FMA>(a, &r, &i, &mut wr, &mut wi, &dr, &di);
            (r, i) = (r1, i1);
        }
        self.re[lanes.clone()].copy_from_slice(&r);
        self.im[lanes].copy_from_slice(&i);
        for ch in 0..C {
            let at = ch * p + h..ch * p + h + LANES;
            self.wr[at.clone()].copy_from_slice(&wr[ch]);
            self.wi[at].copy_from_slice(&wi[ch]);
        }
    }

    /// `group_plain` written with the NEON instructions of 32-bit phones (23 Dec 2026, Galaxy A13): the same sums, 4 numbers
    /// at a time, half of the LANES harmonics after the other so that everything stays in the 16 registers.
    #[cfg(all(target_arch = "arm", target_feature = "neon"))]
    #[inline(always)]
    unsafe fn group_neon<const C: usize>(&mut self, h: usize, m: usize) {
        use core::arch::arm::*;
        const { assert!(LANES == 8) };
        let p = self.padded;
        assert!(h + LANES <= p && self.re.len() >= p && self.im.len() >= p && self.c.len() >= p && self.s.len() >= p && self.c2.len() >= p && self.s2.len() >= p);
        assert!(self.wr.len() >= C * p && self.wi.len() >= C * p && self.dr.len() >= C * p && self.di.len() >= C * p && self.acc.len() >= m * C);
        // SAFETY: every index is under the lengths just checked
        unsafe {
            for half in [0, 4] {
                let k = h + half;
                let (mut r, mut i) = (vld1q_f32(self.re.as_ptr().add(k)), vld1q_f32(self.im.as_ptr().add(k)));
                let (c, s) = (vld1q_f32(self.c.as_ptr().add(k)), vld1q_f32(self.s.as_ptr().add(k)));
                let (c2, s2) = (vld1q_f32(self.c2.as_ptr().add(k)), vld1q_f32(self.s2.as_ptr().add(k)));
                let zero = vdupq_n_f32(0.0);
                let (mut wr, mut wi, mut dr, mut di) = ([zero; C], [zero; C], [zero; C], [zero; C]);
                for ch in 0..C {
                    wr[ch] = vld1q_f32(self.wr.as_ptr().add(ch * p + k));
                    wi[ch] = vld1q_f32(self.wi.as_ptr().add(ch * p + k));
                    dr[ch] = vld1q_f32(self.dr.as_ptr().add(ch * p + k));
                    di[ch] = vld1q_f32(self.di.as_ptr().add(ch * p + k));
                }
                let (mut r1, mut i1) = (vmlsq_f32(vmulq_f32(r, c), i, s), vmlaq_f32(vmulq_f32(i, c), r, s));
                let mut acc = self.acc.as_mut_ptr() as *mut f32;
                macro_rules! add {
                    ($r:expr, $i:expr) => {
                        for ch in 0..C {
                            let to = acc.add(ch * LANES + half);
                            let mut a = vmlaq_f32(vld1q_f32(to), $r, wr[ch]);
                            wr[ch] = vaddq_f32(wr[ch], dr[ch]);
                            if ch > 0 {
                                a = vmlsq_f32(a, $i, wi[ch]);
                                wi[ch] = vaddq_f32(wi[ch], di[ch]);
                            }
                            vst1q_f32(to, a);
                        }
                        acc = acc.add(C * LANES);
                    };
                }
                for _ in 0..m / 2 {
                    add!(r, i);
                    add!(r1, i1);
                    (r, i) = (vmlsq_f32(vmulq_f32(r, c2), i, s2), vmlaq_f32(vmulq_f32(i, c2), r, s2));
                    (r1, i1) = (vmlsq_f32(vmulq_f32(r1, c2), i1, s2), vmlaq_f32(vmulq_f32(i1, c2), r1, s2));
                }
                if m % 2 == 1 {
                    add!(r, i);
                    (r, i) = (r1, i1);
                }
                let _ = acc;
                vst1q_f32(self.re.as_mut_ptr().add(k), r);
                vst1q_f32(self.im.as_mut_ptr().add(k), i);
                for ch in 0..C {
                    vst1q_f32(self.wr.as_mut_ptr().add(ch * p + k), wr[ch]);
                    vst1q_f32(self.wi.as_mut_ptr().add(ch * p + k), wi[ch]);
                }
            }
        }
    }
}

#[cfg(test)]
pub(crate) mod tests {
    use super::*;
    use std::f64::consts::PI;

    struct Dice(u64);
    impl Dice {
        fn next(&mut self) -> f64 {
            self.0 = self.0.wrapping_mul(6364136223846793005).wrapping_add(1442695040888963407);
            (self.0 >> 11) as f64 / (1u64 << 53) as f64
        }
        fn osc(&mut self, hz: f64, amp: f64) -> Osc {
            let (step, at) = (TAU * hz * CONTROL as f64 / 48000.0, TAU * self.next());
            Osc { cw: step.cos(), sw: step.sin(), c: at.cos(), s: at.sin(), amp }
        }
    }

    impl Tier {
        /// One more sine for every moving value: `of` gives its rate (Hz) and strength; `steps` control steps per turn.
        fn add(&mut self, d: &mut Dice, moving: usize, steps: usize, mut of: impl FnMut(usize, &mut Dice) -> (f64, f64)) {
            self.count += 1;
            for i in 0..moving {
                let (hz, amp) = of(i, d);
                let o = d.osc(hz * steps as f64, amp);
                self.cw.push(o.cw as f32);
                self.sw.push(o.sw as f32);
                self.c.push(o.c as f32);
                self.s.push(o.s as f32);
                self.amp.push(o.amp as f32);
            }
        }
    }

    impl PipeTable {
        /// The same pipe with nothing swaying.
        fn still(mut self) -> PipeTable {
            self.pitch.clear();
            self.moving.clear();
            self.quick = Tier::default();
            self.drift = Tier::default();
            self
        }
        fn sines(&self) -> usize {
            self.pitch.len() + self.quick.amp.iter().chain(&self.drift.amp).filter(|a| **a != 0.0).count()
        }
    }

    /// A made-up pipe with everything a measured one has: a gliding attack, harmonics that sway each on its own on
    /// each channel, a pitch that sways, a release that sags.
    pub(crate) fn made_up(channels: usize, harmonics: usize) -> PipeTable {
        let mut d = Dice(7);
        let (attack_hops, release_hops, each) = (40, 60, channels * harmonics);
        let mut t = PipeTable {
            rate: 48000, channels, harmonics,
            attack_hop: 192, attack_hops, attack_frames: 192 * attack_hops, ease_frames: 192 * 10,
            release_hop: 480, release_hops, release_window: 4096, release_fade: 2400,
            turn: TAU * 220.0 / 48000.0,
            amp: vec![], phase: vec![], attack_amp: vec![], attack_phase: vec![], release_amp: vec![], release_at: vec![], release_n: vec![], release_from: vec![], midi_key: 60,
            release_pitch: (0..release_hops).map(|h| 0.01 - 0.02 * h as f32).collect(),
            pitch: (0..3).map(|j| d.osc(0.3 + 2.0 * j as f64, 0.3)).collect(),
            moving: (0..each as u32 * 2).collect(), quick: Tier::default(), drift: Tier::default(), exact: true, silent: SILENT,
        };
        // Level sways by 0.05, phase by 0.1 rad: three sines each, from 0.2 to 18 Hz
        for j in 0..3 {
            t.quick.add(&mut d, each * 2, 1, |v, d| (0.2 + 9.0 * j as f64 * d.next(), if v % 2 == 0 { 0.05 } else { 0.1 }));
        }
        for i in 0..each {
            let k = i % harmonics;
            t.amp.push((0.1 / ((k + 1) as f64).powf(1.2) * (0.7 + 0.6 * d.next())) as f32);
            t.phase.push((TAU * d.next() - PI) as f32);
            let (rise, glide, fall) = (3.0 + 8.0 * d.next(), 2.0 + 6.0 * d.next(), 6.0 + 30.0 * d.next() / (1.0 + k as f64 / 4.0));
            for h in 0..attack_hops {
                t.attack_amp.push((1.0 - (-(h as f64) / rise).exp()) as f32);
                t.attack_phase.push(((k + 1) as f64 * 1.5 * (-(h as f64) / glide).exp() + 0.2 * d.next()) as f32);
            }
            for h in 0..release_hops {
                t.release_amp.push((0.9 * (-(h as f64) / fall).exp()) as f32);
            }
        }
        (t.attack_amp, t.attack_phase, t.release_amp) = (by_hop(&t.attack_amp, each), by_hop(&t.attack_phase, each), by_hop(&t.release_amp, each));
        t.finish();
        t
    }

    /// The curve of value `i` out of curves laid out by hop.
    fn curve_of(rows: &[f32], each: usize, i: usize) -> Vec<f32> {
        rows.chunks_exact(each).map(|row| row[i]).collect()
    }

    /// The recipe as CopySynth writes it: sample by sample, double precision, the slow movements read off a table of
    /// one point per control step.
    fn recipe(t: &PipeTable, frames: usize) -> Vec<f32> {
        let points = frames / CONTROL + 2;
        let table = |o: &[Osc]| -> Vec<f64> {
            (0..points).map(|i| o.iter().map(|o| o.amp * (o.s.atan2(o.c) + i as f64 * o.sw.atan2(o.cw)).sin()).sum()).collect()
        };
        let pitch = table(&t.pitch);
        // Every sine as a quick one (a slow one turns 1 / DRIFT_EVERY of its turn per step): what the tiers must equal
        let mut sway = vec![vec![0f64; points]; t.channels * t.harmonics * 2];
        for (tier, every) in [(&t.quick, 1.0), (&t.drift, DRIFT_EVERY as f64)] {
            for j in 0..tier.count {
                for (i, v) in t.moving.iter().enumerate() {
                    let at = j * t.moving.len() + i;
                    let (start, step) = ((tier.s[at] as f64).atan2(tier.c[at] as f64), (tier.sw[at] as f64).atan2(tier.cw[at] as f64) / every);
                    for (p, row) in sway[*v as usize].iter_mut().enumerate() {
                        *row += tier.amp[at] as f64 * (start + p as f64 * step).sin();
                    }
                }
            }
        }
        let (h, each) = (t.harmonics, t.channels * t.harmonics);
        let attack_amp: Vec<Vec<f32>> = (0..each).map(|i| curve_of(&t.attack_amp, each, i)).collect();
        let attack_phase: Vec<Vec<f32>> = (0..each).map(|i| curve_of(&t.attack_phase, each, i)).collect();
        let mut out = vec![0f32; frames * t.channels];
        for n in 0..frames {
            let (si, st) = (n / CONTROL, (n % CONTROL) as f64 / CONTROL as f64);
            let at = |c: &[f64]| c[si] + (c[si + 1] - c[si]) * st;
            let ease = if n < t.attack_frames { ((n as f64 - (t.attack_frames - t.ease_frames) as f64) / t.ease_frames as f64).clamp(0.0, 1.0) } else { 1.0 };
            let hop = n as f64 / t.attack_hop as f64;
            for ch in 0..t.channels {
                let mut v = 0.0;
                for k in 0..h {
                    let i = ch * h + k;
                    let mut a = (1.0 + at(&sway[i * 2])).max(0.0);
                    let mut p = (k + 1) as f64 * at(&pitch) + at(&sway[i * 2 + 1]);
                    if ease < 1.0 {
                        a = (1.0 - ease) * curve(&attack_amp[i], hop) + ease * a;
                        p = (1.0 - ease) * curve(&attack_phase[i], hop) + ease * p;
                    }
                    v += t.amp[i] as f64 * a * ((k + 1) as f64 * t.turn * n as f64 + t.phase[i] as f64 + p).cos();
                }
                out[n * t.channels + ch] = v as f32;
            }
        }
        out
    }

    fn recipe_release(t: &PipeTable) -> Vec<f32> {
        let (h, each, length) = (t.harmonics, t.channels * t.harmonics, t.release_frames());
        let release_amp: Vec<Vec<f32>> = (0..each).map(|i| curve_of(&t.release_amp, each, i)).collect();
        let mut out = vec![0f32; length * t.channels];
        for n in 0..length {
            let hop = (n as f64 - (t.release_window / 2) as f64).max(0.0) / t.release_hop as f64;
            let arg = t.turn * n as f64 + curve(&t.release_pitch, hop);
            let fade = if n > length - t.release_fade { (length - n) as f64 / t.release_fade as f64 } else { 1.0 };
            for ch in 0..t.channels {
                let mut v = 0.0;
                for k in 0..h {
                    let i = ch * h + k;
                    v += t.amp[i] as f64 * curve(&release_amp[i], hop) * ((k + 1) as f64 * arg + t.phase[i] as f64).cos();
                }
                out[n * t.channels + ch] = (v * fade) as f32;
            }
        }
        out
    }

    fn play(t: &PipeTable, frames: usize, block: usize, released: bool) -> Vec<f32> {
        let mut voice = SynthVoice::new(t);
        voice.start(t, released);
        let mut out = vec![0f32; frames * t.channels];
        for part in out.chunks_mut(block * t.channels) {
            voice.render(t, part, 1.0);
        }
        out
    }

    /// The difference between the two against the first, in dB.
    fn apart(a: &[f32], b: &[f32]) -> f64 {
        let (mut all, mut diff) = (0f64, 0f64);
        for (x, y) in a.iter().zip(b) {
            all += (*x as f64).powi(2);
            diff += (*x as f64 - *y as f64).powi(2);
        }
        10.0 * (diff / all + 1e-30).log10()
    }

    /// A release whose rows keep only the harmonics still sounding plays the very samples of the rows written whole.
    #[test]
    fn release_rows_cut_short_play_the_same_samples() {
        let mut whole = made_up(2, 21);
        let (h, each) = (whole.harmonics, 2 * whole.harmonics);
        // From hop 10 on the release has lost everything above a harmonic that comes down hop by hop
        let kept = |hop: usize| if hop < 10 { h } else { h.saturating_sub(hop - 9).max(2) };
        for hop in 0..whole.release_hops {
            for i in 0..each {
                if i % h >= kept(hop) {
                    whole.release_amp[hop * each + i] = 0.0;
                }
            }
        }
        whole.finish();
        let mut short = made_up(2, 21);
        (short.release_amp, short.release_at, short.release_n) = (Vec::new(), Vec::new(), Vec::new());
        for hop in 0..whole.release_hops {
            short.release_at.push(short.release_amp.len() as u32);
            short.release_n.push(kept(hop) as u32);
            for ch in 0..2 {
                short.release_amp.extend_from_slice(&whole.release_amp[hop * each + ch * h..hop * each + ch * h + kept(hop)]);
            }
        }
        short.finish();
        assert!(short.release_amp.len() < whole.release_amp.len() / 2);
        for released in [false, true] {
            let sound = |t: &PipeTable| {
                let mut voice = SynthVoice::new(t);
                voice.start(t, released);
                let mut out = vec![0f32; 2 * (9600 + t.release_frames() + 256)];
                let (held, tail) = out.split_at_mut(2 * 9600);
                voice.render(t, held, 1.0);
                voice.release();
                for part in tail.chunks_mut(2 * 128) {
                    voice.render(t, part, 1.0);
                }
                out
            };
            assert!(sound(&whole) == sound(&short), "released {released}");
        }
    }

    #[test]
    fn sine_and_cosine_are_right() {
        let mut worst = 0f64;
        for i in -6283..=6283 {
            let x = i as f32 * 0.001;
            let (s, c) = sin_cos(x);
            worst = worst.max((s as f64 - (x as f64).sin()).abs()).max((c as f64 - (x as f64).cos()).abs());
        }
        assert!(worst < 5e-7, "{worst}");
    }

    #[test]
    fn same_sound_as_the_recipe() {
        for channels in [1, 2, 6] {
            let t = made_up(channels, 21);
            let want = recipe(&t, 48000);
            for block in [128, 100] {
                let db = apart(&want, &play(&t, 48000, block, false));
                println!("{channels} canali, blocchi da {block}: {db:.1} dB");
                assert!(db < -75.0, "{channels} channels, blocks of {block}: {db:.1} dB");
            }
            let want = recipe_release(&t);
            let db = apart(&want, &play(&t, t.release_frames(), 128, true));
            println!("{channels} canali, rilascio: {db:.1} dB");
            assert!(db < -75.0, "{channels} channels, release: {db:.1} dB");
        }
    }

    #[test]
    fn the_key_let_go_dies_in_the_same_voice_without_a_jump() {
        let t = made_up(2, 21);
        let mut voice = SynthVoice::new(&t);
        voice.start(&t, false);
        let mut out = vec![0f32; 2 * (24000 + t.release_frames() + 256)];
        let (held, tail) = out.split_at_mut(2 * 24000);
        assert!(voice.render(&t, held, 1.0));
        voice.release();
        let mut alive = true;
        for part in tail.chunks_mut(2 * 128) {
            alive = voice.render(&t, part, 1.0);
        }
        assert!(!alive && voice.ended());
        // No step from one sample to the next bigger than the steady sound ever makes
        let step = |range: std::ops::Range<usize>| range.map(|n| (out[2 * n] - out[2 * n - 2]).abs()).fold(0f32, f32::max);
        assert!(step(23000..25000) <= step(12000..23000) * 1.2);
        // It has died away, and the last samples are silence
        assert!(out[out.len() - 256..].iter().all(|v| *v == 0.0));
        let level = |range: std::ops::Range<usize>| range.map(|n| out[2 * n].abs()).fold(0f32, f32::max);
        assert!(level(24000 + t.release_frames() - 2400..24000 + t.release_frames()) < 0.05 * level(12000..23000));
    }

    /// A chord let go at once has a softer tail than one held, as a sample voice's, and still there.
    #[test]
    fn a_short_note_leaves_a_lower_tail() {
        let mut t = made_up(2, 21).still();
        // A wet room: every harmonic dies slowly, 80 hops to fall by 1 / e
        let each = 2 * 21;
        for h in 0..t.release_hops {
            for i in 0..each {
                t.release_amp[h * each + i] = (0.9 * (-(h as f64) / 80.0).exp()) as f32;
            }
        }
        t.finish();
        let tail = |held: usize| {
            let mut voice = SynthVoice::new(&t);
            voice.start(&t, false);
            let mut out = vec![0f32; 2 * (held + 9600)];
            let (before, after) = out.split_at_mut(2 * held);
            voice.render(&t, before, 1.0);
            voice.release();
            voice.render(&t, after, 1.0);
            // No jump at key up either way
            let step = |range: std::ops::Range<usize>| range.map(|n| (out[2 * n] - out[2 * n - 2]).abs()).fold(0f32, f32::max);
            assert!(step(held - 64..held + 1200) <= step(held / 2..held) * 1.2, "held {held}");
            (out[2 * (held + 4800)..].iter().map(|v| (*v as f64).powi(2)).sum::<f64>() / 9600.0).sqrt()
        };
        let (short, long) = (tail(2400), tail(48000));
        assert!(short > 0.2 * long && short < 0.8 * long, "short {short}, long {long}");
    }

    /// A note let go within its first hops never sounds louder than the pipe held (16 Dec 2026, 0.9.137: Litomysl's
    /// Toccata had a 9 ms «beep» 18 dB over the music at 24.18 s: the room of a note let go at once was near 0 at key
    /// up, it rose a few ms later and was multiplied by one over its value at key up, up to 16 times).
    #[test]
    fn a_note_let_go_at_once_never_beeps() {
        let mut t = made_up(2, 21).still();
        // The room holds for two hops and then dies (the room energy, never rising, is flat at first: near 0 at key
        // up for a short note); a short window, so the hops move on during the 20 ms landing
        let each = 2 * 21;
        t.release_window = 960;
        for h in 0..t.release_hops {
            for i in 0..each {
                t.release_amp[h * each + i] = if h < 2 { 0.9 } else { (0.9 * (-((h - 1) as f64) / 6.0).exp()) as f32 };
            }
        }
        t.finish();
        let peak = |out: &[f32]| out.iter().fold(0f32, |m, v| m.max(v.abs()));
        let mut voice = SynthVoice::new(&t);
        voice.start(&t, false);
        let mut held = vec![0f32; 2 * 48000];
        voice.render(&t, &mut held, 1.0);
        let steady = peak(&held[2 * 24000..]);
        for keep in [96, 240, 480, 720, 960, 1920] {
            let mut voice = SynthVoice::new(&t);
            voice.start(&t, false);
            let mut out = vec![0f32; 2 * (keep + t.release_frames() + 256)];
            let (before, after) = out.split_at_mut(2 * keep);
            voice.render(&t, before, 1.0);
            voice.release();
            for part in after.chunks_mut(2 * 128) {
                voice.render(&t, part, 1.0);
            }
            assert!(peak(after) <= steady, "held {keep} samples: tail peak {} over the held pipe's {steady}", peak(after));
        }
    }

    /// A note let go during its attack ends as the pipe held would, never louder (17 Dec 2026: the attack curve and the
    /// release curve of a harmonic, both measured against a steady level near zero, were multiplied: on Pibrac the
    /// tail of a pedal note of half a second came 24 dB over the note).
    #[test]
    fn a_note_let_go_in_its_attack_ends_as_the_pipe_held_would() {
        let mut t = made_up(2, 21).still();
        let (each, weak) = (2 * 21, 2);
        // The third harmonic is next to nothing in the steady sound, and 50 times that in the attack and in the release
        for ch in 0..2 {
            let i = ch * 21 + weak;
            t.amp[i] = 1.0e-3;
            for h in 0..t.attack_hops {
                t.attack_amp[h * each + i] = 50.0;
            }
            for h in 0..t.release_hops {
                t.release_amp[h * each + i] = (50.0 * (-(h as f64) / 20.0).exp()) as f32;
            }
        }
        t.finish();
        // From 40 ms after key up, when the landing is over
        let tail = |keep: usize| {
            let mut voice = SynthVoice::new(&t);
            voice.start(&t, false);
            let mut out = vec![0f32; 2 * (keep + t.release_frames() + 256)];
            let (before, after) = out.split_at_mut(2 * keep);
            voice.render(&t, before, 1.0);
            voice.release();
            for part in after.chunks_mut(2 * 128) {
                voice.render(&t, part, 1.0);
            }
            after[2 * 1920..].iter().fold(0f32, |m, v| m.max(v.abs()))
        };
        let held = tail(2 * 48000);
        for keep in [960, 2400, 4800, 7000] {
            assert!(keep < t.attack_frames);
            let short = tail(keep);
            assert!(short <= held * 1.05, "held {keep} samples: tail peak {short} over {held} of the pipe held");
        }
    }

    /// A processor with AVX alone plays the very bits of one without: whole pipes (attack, held, release, a note
    /// born released), one and two channels, blocks of every size, the pitch moving.
    #[cfg(target_arch = "x86_64")]
    #[test]
    fn avx_alone_gives_the_same_bits_as_plain() {
        if !std::is_x86_feature_detected!("avx") {
            return;
        }
        for (channels, harmonics) in [(1, 7), (1, 40), (2, 21), (2, 64)] {
            for still in [false, true] {
                let t = if still { made_up(channels, harmonics).still() } else { made_up(channels, harmonics) };
                for born_released in [false, true] {
                    let (mut plain, mut avx) = (SynthVoice::new(&t), SynthVoice::new(&t));
                    (plain.wide, plain.avx) = (false, false);
                    (avx.wide, avx.avx) = (false, true);
                    plain.start(&t, born_released);
                    avx.start(&t, born_released);
                    let held = t.attack_frames + 9000;
                    let (mut done, mut block, mut heard) = (0, 0, false);
                    loop {
                        let n = [256, 480, 7, 512, 1, 100][block % 6];
                        block += 1;
                        if !born_released && done < held && done + n >= held {
                            plain.release();
                            avx.release();
                        }
                        let pitch = 1.0 + 0.003 * (block % 5) as f64;
                        let (mut a, mut b) = (vec![0.25f32; n * channels], vec![0.25f32; n * channels]);
                        let (going_a, going_b) = (plain.render(&t, &mut a, pitch), avx.render(&t, &mut b, pitch));
                        assert_eq!(going_a, going_b, "{channels} channels, {harmonics} harmonics, block {block}: the end");
                        for k in 0..a.len() {
                            assert_eq!(a[k].to_bits(), b[k].to_bits(), "{channels} channels, {harmonics} harmonics, still {still}, block {block}, sample {k}: {} {}", a[k], b[k]);
                        }
                        heard |= a.iter().any(|x| *x != 0.25);
                        done += n;
                        if !going_a || done > held + t.release_frames() + 48000 {
                            break;
                        }
                    }
                    assert!(heard && done > 2000, "{channels} channels, {harmonics} harmonics: nothing was played ({done} frames)");
                }
            }
        }
    }

    /// TRIAL, nothing of it is in the engine (31 Dec 2026, user: «ok fourier più leggero»). A pipe's harmonics are whole
    /// multiples of one phase, with weights that move slowly: so one period can be drawn as a table every few control
    /// steps (an inverse FFT of the weights) and read at the pipe's phase, sliding from one table to the next, instead
    /// of turning every harmonic at every sample. This measures, on made-up pipes held, how far the trial is from the
    /// generator of today and what the two cost:
    /// `cargo test --release table_trial -- --ignored --nocapture`.
    #[test]
    #[ignore]
    fn table_trial() {
        // In-place inverse FFT (radix 2), unnormalised: what bin k holds comes out as its sum of e^{+i k 2 pi n / N}
        fn ifft(re: &mut [f32], im: &mut [f32]) {
            let n = re.len();
            let mut j = 0;
            for i in 1..n {
                let mut bit = n >> 1;
                while j & bit != 0 {
                    j ^= bit;
                    bit >>= 1;
                }
                j |= bit;
                if i < j {
                    re.swap(i, j);
                    im.swap(i, j);
                }
            }
            let mut len = 2;
            while len <= n {
                let ang = TAU / len as f64;
                for start in (0..n).step_by(len) {
                    for k in 0..len / 2 {
                        let (c, s) = ((ang * k as f64).cos() as f32, (ang * k as f64).sin() as f32);
                        let (a, b) = (start + k, start + k + len / 2);
                        let (xr, xi) = (re[b] * c - im[b] * s, re[b] * s + im[b] * c);
                        (re[b], im[b]) = (re[a] - xr, im[a] - xi);
                        (re[a], im[a]) = (re[a] + xr, im[a] + xi);
                    }
                }
                len <<= 1;
            }
        }
        // One period at `size` points from the weights of every harmonic (`size` + 3 values: the read reaches past the end)
        fn period(weights: &[(f32, f32)], size: usize, re: &mut Vec<f32>, im: &mut Vec<f32>, out: &mut Vec<f32>) {
            re.clear();
            re.resize(size, 0.0);
            im.clear();
            im.resize(size, 0.0);
            for (k, w) in weights.iter().enumerate() {
                (re[k + 1], im[k + 1]) = *w;
            }
            ifft(re, im);
            out.clear();
            out.extend_from_slice(re);
            out.extend_from_within(0..3);
        }
        // Four points, third order (Catmull-Rom), at `at` in 0..size
        #[inline(always)]
        fn read(t: &[f32], at: f64) -> f32 {
            let i = at as usize;
            let f = (at - i as f64) as f32;
            let (a, b, c, d) = (t[(i + t.len() - 4) % (t.len() - 3)], t[i], t[i + 1], t[i + 2]);
            b + 0.5 * f * (c - a + f * (2.0 * a - 5.0 * b + 4.0 * c - d + f * (3.0 * (b - c) + d - a)))
        }
        for (channels, harmonics, still) in [(2usize, 64usize, true), (2, 64, false), (2, 24, false), (1, 40, false)] {
            let t = if still { made_up(channels, harmonics).still() } else { made_up(channels, harmonics) };
            for (size, every) in [(1024usize, 4usize), (2048, 4), (2048, 2), (2048, 8)] {
                let mut v = SynthVoice::new(&t);
                v.start(&t, false);
                let mut step = vec![0f32; CONTROL * channels];
                for _ in 0..t.attack_frames / CONTROL + 8 {
                    step.fill(0.0);
                    v.render(&t, &mut step, 1.0);
                }
                // The weights of every harmonic against the pipe's own phase, at the end of the control step just made
                let weights = |v: &SynthVoice, phi: f64, ch: usize| -> Vec<(f32, f32)> {
                    (0..harmonics)
                        .map(|k| {
                            let (wr, wi) = (v.tr[ch * v.padded + k] as f64, v.ti[ch * v.padded + k] as f64);
                            let (s, c) = (v.phase[k] - (k + 1) as f64 * phi).sin_cos();
                            ((wr * c - wi * s) as f32, (wr * s + wi * c) as f32)
                        })
                        .collect()
                };
                let (blocks, span) = (60usize, every * CONTROL);
                let (mut phi, mut exact, mut tables) = (0f64, Vec::new(), Vec::new());
                let (mut re, mut im) = (Vec::new(), Vec::new());
                let table_at = |v: &SynthVoice, phi: f64, re: &mut Vec<f32>, im: &mut Vec<f32>| -> Vec<Vec<f32>> {
                    (0..channels)
                        .map(|ch| {
                            let mut out = Vec::new();
                            period(&weights(v, phi, ch), size, re, im, &mut out);
                            out
                        })
                        .collect()
                };
                tables.push(table_at(&v, phi, &mut re, &mut im));
                for _ in 0..blocks {
                    for _ in 0..every {
                        step.fill(0.0);
                        v.render(&t, &mut step, 1.0);
                        exact.extend_from_slice(&step);
                    }
                    phi += t.turn * span as f64;
                    tables.push(table_at(&v, phi, &mut re, &mut im));
                }
                // The trial: each stretch read off its two tables, sliding from the first to the second
                let mut trial = vec![0f32; exact.len()];
                let per = size as f64 / TAU;
                for b in 0..blocks {
                    let start = t.turn * (b * span) as f64;
                    for n in 0..span {
                        let at = ((start + t.turn * n as f64) * per).rem_euclid(size as f64);
                        let a = n as f32 / span as f32;
                        for ch in 0..channels {
                            trial[(b * span + n) * channels + ch] = (1.0 - a) * read(&tables[b][ch], at) + a * read(&tables[b + 1][ch], at);
                        }
                    }
                }
                let (mut error, mut power) = (0f64, 0f64);
                for (a, b) in exact.iter().zip(&trial) {
                    error += ((a - b) as f64).powi(2);
                    power += (*a as f64).powi(2);
                }
                // What they cost: the generator of today whole (its control steps too), and the trial's tables and reads
                let clock = std::time::Instant::now();
                for _ in 0..blocks * every {
                    v.render(&t, &mut step, 1.0);
                }
                let today = clock.elapsed().as_nanos() as f64 / (blocks * span) as f64;
                let clock = std::time::Instant::now();
                let mut sink = 0f32;
                for b in 0..blocks {
                    let made = table_at(&v, phi, &mut re, &mut im);
                    let start = t.turn * (b * span) as f64;
                    for n in 0..span {
                        let at = ((start + t.turn * n as f64) * per).rem_euclid(size as f64);
                        let a = n as f32 / span as f32;
                        for ch in 0..channels {
                            sink += (1.0 - a) * read(&tables[b][ch], at) + a * read(&made[ch], at);
                        }
                    }
                }
                let tried = clock.elapsed().as_nanos() as f64 / (blocks * span) as f64;
                println!(
                    "{channels} canali, {harmonics} armoniche{}: tavola di {size} punti ogni {span} campioni: {:.1} dB dal generatore di oggi; oggi {today:.1} ns a campione, la prova {tried:.1} (senza i passi di controllo) [{sink:.0}]",
                    if still { ", senza movimenti" } else { "" },
                    10.0 * (error / power).log10()
                );
            }
        }
    }

    /// How many of the harmonics a voice makes are really to be heard, on the tables of RIPIENO_SYNTH_CHECK (any file
    /// that parses): the generator makes every harmonic up to the last loud group, so the weak ones in between cost as
    /// the loud. Held, and 0.3 s and 1.5 s into the release. (31 Dec 2026: is there anything to win by skipping them?)
    #[test]
    fn harmonics_made_and_heard() {
        let Ok(folder) = std::env::var("RIPIENO_SYNTH_CHECK") else { return };
        let mut files: Vec<_> = std::fs::read_dir(&folder).unwrap().map(|e| e.unwrap().path()).collect();
        files.sort();
        let (mut made_all, mut heard_all) = ([0usize; 3], [0usize; 3]);
        for file in files {
            let Some(t) = std::fs::read(&file).ok().and_then(|b| PipeTable::parse(&b)) else { continue };
            let mut v = SynthVoice::new(&t);
            v.start(&t, false);
            let mut out = vec![0f32; CONTROL * t.channels];
            let mut line = format!("{}: {} armoniche, {} canali:", file.file_name().unwrap().to_string_lossy(), t.harmonics, t.channels);
            let heard = |v: &SynthVoice| {
                (0..v.harmonics).filter(|&k| (0..v.channels).any(|ch| [&v.wr, &v.wi, &v.tr, &v.ti].iter().any(|w| w[ch * v.padded + k].abs() >= t.silent))).count()
            };
            for (at, steps) in [(t.attack_frames / CONTROL + 40, 0usize), (0, 14400 / CONTROL), (0, 57600 / CONTROL)].into_iter().enumerate() {
                if at == 1 {
                    v.release();
                }
                for _ in 0..steps.0 + steps.1 {
                    v.render(&t, &mut out, 1.0);
                }
                let (made, loud) = (v.active.min(v.harmonics), heard(&v));
                made_all[at] += made;
                heard_all[at] += loud;
                line += &format!(" {} {made} fatte, {loud} udibili;", ["tenuta", "rilascio 0,3 s", "rilascio 1,5 s"][at]);
            }
            println!("{line}");
        }
        println!("in tutto: tenuta {} fatte {} udibili; rilascio 0,3 s {} e {}; rilascio 1,5 s {} e {}", made_all[0], heard_all[0], made_all[1], heard_all[1], made_all[2], heard_all[2]);
    }

    /// What the three ways cost on this processor, on a made-up pipe held (no file needed): plain, AVX alone, AVX2 + FMA.
    /// `cargo test --release cost_of_the_three_ways -- --ignored --nocapture`; the best of 9 runs each.
    #[cfg(target_arch = "x86_64")]
    #[test]
    #[ignore]
    fn cost_of_the_three_ways() {
        for (channels, harmonics, still) in [(2, 64, true), (2, 64, false), (2, 24, false), (1, 40, false)] {
            let t = if still { made_up(channels, harmonics).still() } else { made_up(channels, harmonics) };
            let mut line = format!("{channels} canali, {harmonics} armoniche{}:", if still { ", senza movimenti" } else { "" });
            for (name, wide, avx) in [("semplice", false, false), ("AVX", false, true), ("AVX2+FMA", true, false)] {
                if (avx && !std::is_x86_feature_detected!("avx")) || (wide && !super::wide()) {
                    continue;
                }
                let mut best = f64::MAX;
                for _ in 0..9 {
                    let mut v = SynthVoice::new(&t);
                    (v.wide, v.avx) = (wide, avx);
                    v.start(&t, false);
                    let mut out = vec![0f32; 512 * channels];
                    for _ in 0..(t.attack_frames / 512 + 2) {
                        v.render(&t, &mut out, 1.0);
                    }
                    let clock = std::time::Instant::now();
                    for _ in 0..200 {
                        v.render(&t, &mut out, 1.0);
                    }
                    best = best.min(clock.elapsed().as_nanos() as f64 / (200.0 * 512.0));
                }
                line += &format!(" {name} {best:.1}");
            }
            // The inner loop alone, plain: the rest of the plain figure is the control step (64 samples) of the pipe
            let mut inner = f64::MAX;
            for _ in 0..9 {
                let mut v = SynthVoice::new(&t);
                v.start(&t, false);
                let mut out = vec![0f32; CONTROL * channels];
                for _ in 0..(t.attack_frames / CONTROL + 20) {
                    v.render(&t, &mut out, 1.0);
                }
                let clock = std::time::Instant::now();
                for _ in 0..1600 {
                    v.run::<false>(CONTROL, &mut out);
                }
                inner = inner.min(clock.elapsed().as_nanos() as f64 / (1600.0 * CONTROL as f64));
            }
            line += &format!(" | solo il ciclo interno, semplice {inner:.1}");
            println!("{line} ns per campione");
        }
    }

    /// What the harmonics cost (nothing swaying), part by part, on the pipes of RIPIENO_SYNTH_CHECK: the attack, the
    /// steady sound, the release, and how much of it is the slow sines' own loop. The best of 7 runs, so a busy
    /// desktop disturbs it less than the single run of `same_sound_as_the_copy`.
    #[test]
    fn cost_part_by_part() {
        let Ok(folder) = std::env::var("RIPIENO_SYNTH_CHECK") else { return };
        let mut files: Vec<_> = std::fs::read_dir(&folder).unwrap().map(|e| e.unwrap().path()).filter(|p| p.extension().is_some_and(|e| e == "tavola")).collect();
        files.sort();
        for file in files {
            let t = PipeTable::parse(&std::fs::read(&file).unwrap()).unwrap().still();
            let attack = t.attack_frames.max(CONTROL) / CONTROL * CONTROL;
            let mut v = SynthVoice::new(&t);
            let mut out = vec![0f32; attack.max(t.release_frames()) * t.channels];
            let per = |clock: std::time::Instant, frames: usize| clock.elapsed().as_nanos() as f64 / frames as f64;
            let (mut a, mut b, mut r, mut slow) = (f64::MAX, f64::MAX, f64::MAX, f64::MAX);
            for _ in 0..7 {
                v.start(&t, false);
                let clock = std::time::Instant::now();
                v.render(&t, &mut out[..attack * t.channels], 1.0);
                a = a.min(per(clock, attack));
                let clock = std::time::Instant::now();
                v.render(&t, &mut out[..attack * t.channels], 1.0);
                b = b.min(per(clock, attack));
                v.release();
                let clock = std::time::Instant::now();
                v.render(&t, &mut out[..t.release_frames() * t.channels], 1.0);
                r = r.min(per(clock, t.release_frames()));
                let clock = std::time::Instant::now();
                for _ in 0..attack / CONTROL {
                    v.slow_values(&t, true);
                }
                slow = slow.min(per(clock, attack));
            }
            let name = file.file_stem().unwrap().to_string_lossy().into_owned();
            println!("tasto {name} ({} armoniche), senza movimenti: attacco {a:.1}, sostegno {b:.1}, rilascio {r:.1} ns per campione, di cui slow_values {slow:.1} (il migliore di 7)", t.harmonics);
        }
    }

    /// What a note costs at its very start, on the pipes of RIPIENO_SYNTH_CHECK: making the voice's state, starting
    /// it, its first block of 256 samples against a later one. A chord of the whole organ is hundreds of these in one block.
    #[test]
    fn cost_of_a_note_start() {
        let Ok(folder) = std::env::var("RIPIENO_SYNTH_CHECK") else { return };
        let mut files: Vec<_> = std::fs::read_dir(&folder).unwrap().map(|e| e.unwrap().path()).filter(|p| p.extension().is_some_and(|e| e == "tavola")).collect();
        files.sort();
        for file in files {
            let t = PipeTable::parse(&std::fs::read(&file).unwrap()).unwrap();
            let us = |clock: std::time::Instant| clock.elapsed().as_nanos() as f64 / 1000.0;
            let (mut make, mut start, mut first, mut later) = (f64::MAX, f64::MAX, f64::MAX, f64::MAX);
            let mut out = vec![0f32; 256 * t.channels];
            for _ in 0..50 {
                let clock = std::time::Instant::now();
                let mut v = SynthVoice::new(&t);
                make = make.min(us(clock));
                let clock = std::time::Instant::now();
                v.start(&t, false);
                start = start.min(us(clock));
                let clock = std::time::Instant::now();
                v.render(&t, &mut out, 1.0);
                first = first.min(us(clock));
                for _ in 0..20 {
                    let clock = std::time::Instant::now();
                    v.render(&t, &mut out, 1.0);
                    later = later.min(us(clock));
                }
            }
            let name = file.file_stem().unwrap().to_string_lossy().into_owned();
            println!("tasto {name}: stato nuovo {make:.1} us, avvio {start:.1} us, primo blocco di 256 {first:.1} us, uno dopo {later:.1} us");
        }
    }

    /// Harmonics too weak to be heard are not made, and a tail that has died frees the voice before the measured
    /// release is over.
    #[test]
    fn what_cannot_be_heard_is_not_made() {
        let mut t = made_up(2, 40).still();
        // A pipe as it is played, not the one compared with the WAV: the floor follows its strongest harmonic
        t.exact = false;
        let hops = t.release_hops;
        for i in 0..80 {
            if i % 40 >= 16 {
                // Over the absolute floor, more than 70 dB under the strongest harmonic (about 0.1)
                t.amp[i] = 5e-6;
            }
            // 6 dB less at every hop
            for h in 0..hops {
                t.release_amp[h * 80 + i] = 0.5f32.powi(h as i32);
            }
        }
        t.finish();
        let mut v = SynthVoice::new(&t);
        v.start(&t, false);
        let mut out = vec![0f32; 2 * 48000];
        assert!(v.render(&t, &mut out, 1.0));
        assert_eq!(v.active, 16);
        assert!(out[2 * 40000..].iter().any(|x| x.abs() > 0.01));
        v.release();
        let (mut frames, mut block) = (0, vec![0f32; 2 * 256]);
        while v.render(&t, &mut block, 1.0) {
            frames += 256;
            assert!(frames < t.release_frames(), "the voice never ended");
        }
        assert!(frames > 4800 && frames < t.release_frames() / 2, "ended after {frames} of {}", t.release_frames());
    }

    /// The sines under 2 Hz turned once every `DRIFT_EVERY` steps sound as if turned at every step.
    #[test]
    fn the_slowest_sines_can_be_turned_less_often() {
        let mut t = made_up(2, 21);
        let moving = t.moving.len();
        let mut d = Dice(11);
        for _ in 0..4 {
            t.drift.add(&mut d, moving, DRIFT_EVERY, |v, d| (0.08 + 1.9 * d.next(), if v % 2 == 0 { 0.1 } else { 0.3 }));
        }
        let db = apart(&recipe(&t, 96000), &play(&t, 96000, 128, false));
        println!("sinusoidi lentissime girate ogni {DRIFT_EVERY} passi: {db:.1} dB");
        assert!(db < -65.0, "{db:.1} dB");
    }

    #[test]
    fn a_table_cut_short_is_refused() {
        assert!(PipeTable::parse(&[]).is_none());
        assert!(PipeTable::parse(&MAGIC.to_le_bytes()).is_none());
    }

    /// Against the pipes made by CopySynth (`RipienoSintesi vivo`): set RIPIENO_SYNTH_CHECK to the folder it wrote.
    /// Prints, per pipe, how far the live sound is from the WAV's and what it costs.
    #[test]
    fn same_sound_as_the_copy() {
        let Ok(folder) = std::env::var("RIPIENO_SYNTH_CHECK") else {
            println!("RIPIENO_SYNTH_CHECK non impostata: confronto con la copia saltato");
            return;
        };
        let floats = |path: &std::path::Path| -> Vec<f32> {
            std::fs::read(path).map(|b| b.chunks_exact(4).map(|b| f32::from_le_bytes([b[0], b[1], b[2], b[3]])).collect()).unwrap_or_default()
        };
        let mut files: Vec<_> = std::fs::read_dir(&folder).unwrap().map(|e| e.unwrap().path()).filter(|p| p.extension().is_some_and(|e| e == "tavola")).collect();
        files.sort();
        assert!(!files.is_empty(), "nessuna tavola in {folder}");
        let mut worst = f64::MIN;
        for file in files {
            let t = PipeTable::parse(&std::fs::read(&file).unwrap()).expect("tavola non leggibile");
            let want = floats(&file.with_extension("f32"));
            let frames = want.len() / t.channels;
            let clock = std::time::Instant::now();
            let made = play(&t, frames, 128, false);
            let ns = clock.elapsed().as_nanos() as f64 / frames as f64;
            let sustain = apart(&want, &made);
            // What the harmonics alone cost: the same pipe with nothing swaying
            let still = PipeTable::parse(&std::fs::read(&file).unwrap()).unwrap().still();
            let clock = std::time::Instant::now();
            play(&still, frames, 128, false);
            let ns_still = clock.elapsed().as_nanos() as f64 / frames as f64;
            let name = file.file_stem().unwrap().to_string_lossy().into_owned();
            let want = floats(&file.with_file_name(format!("{name}-rilascio.f32")));
            let release = if want.is_empty() { f64::NAN } else { apart(&want, &play(&t, want.len() / t.channels, 128, true)) };
            println!(
                "tasto {name}: {} canali, {} armoniche, {} valori che si muovono, {} sinusoidi lente{} | sostegno {sustain:.1} dB, rilascio {release:.1} dB | {ns:.0} ns per campione, {ns_still:.0} senza movimenti",
                t.channels, t.harmonics, t.moving.len(), t.sines(), if t.exact { "" } else { " (leggere: il sostegno non è confrontabile)" }
            );
            if !t.exact {
                // Light endless sines are another movement by design: kept for `RipienoSintesi vivo --confronta`.
                // The release is not judged either: a light table leaves out what is 80 dB under the pipe's
                // strongest harmonic (`RELATIVE_SILENT`), the WAV does not
                let bytes: Vec<u8> = made.iter().flat_map(|v| v.to_le_bytes()).collect();
                std::fs::write(file.with_extension("vivo.f32"), bytes).unwrap();
                continue;
            }
            worst = worst.max(sustain).max(if release.is_nan() { f64::MIN } else { release });
        }
        assert!(worst < -70.0, "{worst:.1} dB");
    }
}
