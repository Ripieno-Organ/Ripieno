//! One sample being played (ported from the C# Voice.MixInto, removed on 21 Nov 2026).
//! A sample read on demand plays its start while the rest arrives: the block moves `data`, `offset` and `read_end`
//! as the decoders publish (demand.rs), and the voice fades or holds at the end of what it has (`pending`).

use crate::stretch::{self, CHUNK, Where};
use crate::synth::{PipeTable, SynthVoice};
use crate::{FINE_TAPS, FINEST_PHASES, FINEST_TAPS, PHASES, TAPS, fine_table, finest_table, table};

/// The state of a voice, owned by the caller. Same layout as NativeVoice in C# (8-byte fields first, then 4-byte
/// ones, an even number of them): change both together and raise ABI_VERSION.
#[repr(C)]
#[derive(Clone, Copy)]
pub struct Voice {
    /// Top 16 bits of every sample, interleaved when stereo; the first one is frame `offset`.
    pub data: *const i16,
    /// Low 8 bits of 24-bit material (unsigned), or null.
    pub low: *const u8,
    pub pos: f64,
    pub step: f64,
    /// Pitch ratio applied at the end of the previous block (wind, tremulant).
    pub last_pitch: f64,
    /// Where a note held on its start turns forward again; -1 = not reading backwards.
    pub hold_low: f64,
    /// Frames played silent because the rest of the sample had not come (counts up, never reset here).
    pub missed_frames: i64,
    /// Frames of held notes played on the start of their sample while the rest was late.
    pub held_frames: i64,
    /// A synthetic pipe instead of a sample (null = a sample voice): its sounding state, made by the control side for
    /// this voice alone, and the pipe's table. `data` is then null, `step` is the table's rate over the engine's
    /// (times any tuning) and the pan is used only when the table is mono, as for samples.
    pub synth: *mut SynthVoice,
    pub synth_table: *const PipeTable,
    /// The engine's frame the voice started at (a synthetic voice: the frame its key went up, once it has).
    pub start_frame: i64,

    pub channels: i32,
    pub loop_start: i32,
    /// Inclusive; -1 = plays once.
    pub loop_end: i32,
    /// Exclusive end when not looping.
    pub end: i32,
    /// Sample frame `data` starts at.
    pub offset: i32,
    /// First frame not readable.
    pub read_end: i32,
    /// Release extension: past `end` the voice plays [ext_start, end) back and forth; -1 = ends at `end`.
    pub ext_start: i32,
    /// Loop smoothing: frames before loop_end that fade into those before loop_start; 0 = none.
    pub loop_crossfade: i32,
    pub smooth_loop: i32,
    /// 3 = 64 taps, two rows blended (finest), 2 = 32-tap windowed sinc (fine), 1 = 16-tap, 0 = 4-point Hermite.
    pub polyphase: i32,
    pub ext_active: i32,
    pub direction: i32,
    pub shade_live: i32,
    /// Only the start (or a cue window) of a sample read on demand is in memory: the rest is on its way.
    pub pending: i32,
    pub is_release: i32,
    /// Rate of the sample (how long a held note stays on its start).
    pub sample_rate: i32,
    /// Releases that ended early because their rest did not come in time (counts up).
    pub cut_releases: i32,
    /// Which voice this slot holds (the engine's bookkeeping; the mixing does not read it).
    pub generation: u32,
    /// A synthetic voice: 1 = the key is up, the pipe dies along its release in this same voice.
    pub key_up: i32,
    /// What the voice plays, for the control side that only learns of it afterwards (keys.rs): the pipe, which of
    /// its attacks or releases (`born`: 0 = an attack, 1 = a release, 2 = the synthetic pipe itself), and the
    /// releases the key up may play (-1 = none) - kept in memory by the control side while the note is held.
    pub pipe: i32,
    pub section: i32,
    pub born: i32,
    pub ready0: i32,
    pub ready1: i32,
    pub tremulant_state: i32,
    pub release_crossfade_ms: i32,
    /// The organ it belongs to (`Published::epoch` when it started).
    pub epoch: u32,
    /// 1 = fading out fast because the load governor needed the CPU it costs (governor.rs).
    pub stolen: i32,

    pub last_gain: f32,
    pub fade: f32,
    pub fade_delta: f32,
    pub decay: f32,
    pub decay_delta: f32,
    /// NaN = not mixed yet.
    pub last_pan_l: f32,
    pub last_pan_r: f32,
    /// NaN = not mixed yet.
    pub last_shade: f32,
    pub shade_coefficient: f32,
    pub shade_l: f32,
    pub shade_r: f32,
    pub ext_decay: f32,
    pub ext_gain: f32,
    pub last_peak: f32,
    pub life_peak: f32,
    pub end_level: f32,
    pub envelope: f32,
    /// Down to 0 at the end of what is in memory of a pending sample, back to 1 when the rest has come.
    pub demand_gain: f32,
    /// The pipe's own gain (a release after a short note: scaled), before windchest, master and the rest.
    pub gain: f32,
    pub pad_f: f32,
}

/// How the frames of the voices were made, counted only while someone asks (RipienoCheck `perf`): for attacks and for
/// releases apart, the frames copied, those filtered in stretches, those worked out one by one, and the frames in
/// stretches whose level stood still; then the nanoseconds of the blocks and those of them spent on the voices (engine.rs).
/// Says where the cost of a block goes before anything is changed (29 Dec 2026).
pub(crate) struct Tally {
    pub on: std::sync::atomic::AtomicBool,
    pub frames: [std::sync::atomic::AtomicU64; 10],
}

pub(crate) static TALLY: Tally = Tally { on: std::sync::atomic::AtomicBool::new(false), frames: [const { std::sync::atomic::AtomicU64::new(0) }; 10] };

/// A voice on a start whose rest is late fades over this many frames (about 5 ms); a release over about 85 ms.
const DEMAND_FADE_FRAMES: i32 = 256;
const DEMAND_RELEASE_FADE_FRAMES: i32 = 4096;
/// How long of the start a held note is read back and forth on, and the frames kept before the end of what is in memory.
const HOLD_SECONDS: f64 = 0.15;
const HOLD_MARGIN: i32 = 320;

/// What the voice reads this block.
struct Source<'a> {
    d: &'a [i16],
    lo: &'a [u8], // empty for 16-bit material
    channels: i32,
    offset: i32,
    read_end: i32,
    end: i32,
    loop_start: i32,
    loop_end: i32,
    ext_start: i32,
}

impl Source<'_> {
    #[inline(always)]
    fn fine(&self) -> bool {
        !self.lo.is_empty()
    }

    /// A 24-bit sample in 16-bit units.
    #[inline(always)]
    fn s24(&self, at: usize) -> f32 {
        self.d[at] as f32 + self.lo[at] as f32 * (1.0 / 256.0)
    }

    #[inline(always)]
    fn sample(&self, at: usize) -> f32 {
        if self.fine() { self.s24(at) } else { self.d[at] as f32 }
    }

    /// One sample with bounds and loop handling, in full-scale units.
    #[inline(always)]
    fn fetch(&self, mut frame: i32, channel: i32) -> f32 {
        if self.loop_end >= 0 && frame > self.loop_end {
            frame -= self.loop_end - self.loop_start + 1;
        } else if self.ext_start >= 0 && frame >= self.end {
            frame = 2 * (self.end - 1) - frame; // mirrored, like the playback
        }
        if frame < self.offset || frame >= self.read_end {
            return 0.0;
        }
        let at = ((frame - self.offset) * self.channels + channel) as usize;
        self.sample(at) * (1.0 / 32768.0)
    }

    /// The taps of one phase (`h`: 16 or 32 of them) around frame `i`, fetched one by one.
    fn poly_slow(&self, h: &[f32], i: i32, channel: i32) -> f32 {
        let before = (h.len() / 2 - 1) as i32;
        let mut s = 0.0f32;
        for (k, c) in h.iter().enumerate() {
            s += c * self.fetch(i + k as i32 - before, channel);
        }
        s
    }

    #[inline(always)]
    fn hermite_slow(&self, i: i32, channel: i32, t: f32) -> f32 {
        hermite(self.fetch(i - 1, channel), self.fetch(i, channel), self.fetch(i + 1, channel), self.fetch(i + 2, channel), t)
    }

    /// The N taps (16, or the fine 32) around frame `i` (relative to `offset`) of a mono sample, four at a time: with
    /// 16 the four partial sums and their order are those of the C# Voice.PolyMono (Vector128) this was ported from.
    #[inline(always)]
    fn poly_mono<const N: usize>(&self, h: &[f32], i: usize) -> f32 {
        let first = i - (N / 2 - 1);
        let d = &self.d[first..first + N];
        let h = &h[..N];
        let mut x = [0.0f32; N];
        for k in 0..N {
            x[k] = d[k] as f32;
        }
        if self.fine() {
            let lo = &self.lo[first..first + N];
            for k in 0..N {
                x[k] += lo[k] as f32 * (1.0 / 256.0);
            }
        }
        let mut acc = [0.0f32; 4];
        for q in 0..N / 4 {
            for j in 0..4 {
                acc[j] += x[4 * q + j] * h[4 * q + j];
            }
        }
        (acc[0] + acc[1]) + (acc[2] + acc[3])
    }

    /// The same for a stereo sample (`at` = index of the left sample of frame i): left and right sums, as
    /// Voice.PolyStereo adds them.
    #[inline(always)]
    fn poly_stereo<const N: usize>(&self, h: &[f32], at: usize) -> (f32, f32) {
        let first = at - 2 * (N / 2 - 1);
        let d = &self.d[first..first + 2 * N];
        let h = &h[..N];
        let fine = self.fine();
        let mut acc = [0.0f32; 4];
        for q in 0..N / 4 {
            // Eight samples = four frames L R L R L R L R, against four coefficients each used for both channels
            let mut x = [0.0f32; 8];
            for k in 0..8 {
                x[k] = d[8 * q + k] as f32;
            }
            if fine {
                let lo = &self.lo[first + 8 * q..first + 8 * q + 8];
                for k in 0..8 {
                    x[k] += lo[k] as f32 * (1.0 / 256.0);
                }
            }
            let k = &h[4 * q..4 * q + 4];
            let coef = [k[0], k[0], k[1], k[1], k[2], k[2], k[3], k[3]];
            for j in 0..4 {
                acc[j] += x[j] * coef[j] + x[4 + j] * coef[4 + j];
            }
        }
        // L R L R: the two halves added give the channel sums
        (acc[0] + acc[2], acc[1] + acc[3])
    }
}

/// The row of the finest filter for a place between two frames: rows `p` and `p + 1` of its table, `t` of the way from
/// one to the other. The one owner of that blend: the stretches and the frames one by one both take their rows here.
/// # Safety
/// `to` holds `FINEST_TAPS` floats.
#[inline(always)]
unsafe fn blend(h: &[f32], p: usize, t: f32, to: *mut f32) {
    let (a, b) = (&h[p * FINEST_TAPS..(p + 1) * FINEST_TAPS], &h[(p + 1) * FINEST_TAPS..(p + 2) * FINEST_TAPS]);
    let to = unsafe { std::slice::from_raw_parts_mut(to, FINEST_TAPS) };
    for ((y, a), b) in to.iter_mut().zip(a).zip(b) {
        *y = a + (b - a) * t;
    }
}

#[inline(always)]
fn hermite(xm1: f32, x0: f32, x1: f32, x2: f32, t: f32) -> f32 {
    let c = (x1 - xm1) * 0.5;
    let v = x0 - x1;
    let w = c + v;
    let a = w + v + (x2 - x0) * 0.5;
    let b = w + a;
    ((a * t - b) * t + c) * t + x0
}

impl Voice {
    #[inline(always)]
    fn is_looping(&self) -> bool {
        self.loop_end >= 0
    }

    /// Adds this voice into an interleaved stereo buffer; false when the voice has ended.
    pub fn mix(&mut self, stereo: &mut [f32], target_gain: f32, target_pitch: f64, target_pan_l: f32, target_pan_r: f32, target_shade: f32) -> bool {
        self.mix_as::<{ stretch::AVAILABLE }>(stereo, target_gain, target_pitch, target_pan_l, target_pan_r, target_shade)
    }

    /// `STRETCHES` false = every frame one by one: what a processor without `stretch` plays, and what the tests compare
    /// the stretches with, bit for bit.
    pub(crate) fn mix_as<const STRETCHES: bool>(&mut self, stereo: &mut [f32], target_gain: f32, target_pitch: f64, target_pan_l: f32, target_pan_r: f32, target_shade: f32) -> bool {
        let frames = stereo.len() / 2;
        let frames_f = frames as f32;
        let mut shade = Shade::begin(self, target_shade, frames_f);
        let mut pan = Pan::begin(self, target_pan_l, target_pan_r, frames_f);
        let mut gain = self.last_gain;
        let gain_step = (target_gain - self.last_gain) / frames_f;
        let mut pitch = self.last_pitch;
        let pitch_step = (target_pitch - self.last_pitch) / frames as f64;
        let step = self.step;
        let mut pos = self.pos;
        let mut fade = self.fade;
        let mut fade_delta = self.fade_delta;
        let mut decay = self.decay;
        let decay_delta = self.decay_delta;
        let looping = self.is_looping();
        let loop_len = self.loop_end - self.loop_start + 1;
        let limit = if looping { self.loop_end + 1 } else { self.end };
        let mut alive = true;
        let poly = self.polyphase != 0;
        // The fine filter only when its table was given: a voice asking for it without one plays with the 16 taps
        // The finest likewise: without its table the 32 taps
        let finest = self.polyphase == 3 && !finest_table().is_empty();
        let fine = (self.polyphase == 2 || self.polyphase == 3 && !finest) && !fine_table().is_empty();
        let (h, taps) = if finest { (finest_table(), FINEST_TAPS) } else if fine { (fine_table(), FINE_TAPS) } else { (table(), TAPS) };
        // The rows of the finest filter are made for each frame (`blend`): those of a stretch, and that of one frame
        let mut blended = std::mem::MaybeUninit::<[f32; CHUNK * FINEST_TAPS]>::uninit();
        let rows = blended.as_mut_ptr() as *mut f32;
        let mut own = [0.0f32; FINEST_TAPS];
        let (before, after) = if poly { ((taps / 2 - 1) as i32, (taps / 2) as i32) } else { (1, 2) }; // taps needed around frame i
        let channels = self.channels;
        let samples = ((self.read_end - self.offset).max(0) * channels) as usize;
        // SAFETY: the caller guarantees data (and low) cover read_end - offset frames
        let src = Source {
            d: unsafe { std::slice::from_raw_parts(self.data, samples) },
            lo: if self.low.is_null() { &[] } else { unsafe { std::slice::from_raw_parts(self.low, samples) } },
            channels,
            offset: self.offset,
            read_end: self.read_end,
            end: self.end,
            loop_start: self.loop_start,
            loop_end: self.loop_end,
            ext_start: self.ext_start,
        };
        let (off, read_end) = (self.offset, self.read_end);
        let mut peak = 0.0f32;
        let mut envelope = self.envelope;
        let mut direction = self.direction;
        let mut ext_active = self.ext_active != 0;
        let mut ext_gain = self.ext_gain;
        let ext_decay = self.ext_decay;
        let ext_start = self.ext_start;
        let ext_step = (-ext_decay * step as f32).exp();
        let crossfade = if looping && self.smooth_loop != 0 { self.loop_crossfade } else { 0 };
        let fade_from = (self.loop_end + 1 - crossfade) as f64;
        // A release, or an attack fading away after key up: it can end where what is in memory ends, nobody waits for it
        let leaving = self.is_release != 0 || self.fade_delta < 0.0;
        let pending = self.pending != 0;
        let mut demand_gain = self.demand_gain;
        let demand_fade = if leaving { DEMAND_RELEASE_FADE_FRAMES } else { DEMAND_FADE_FRAMES };
        // A note held on a start whose rest is late goes on sounding on its last moments, read back and forth
        let hold_high = (read_end - after - 1 - HOLD_MARGIN) as f64;
        let mut hold_low = self.hold_low;
        let hold_frames = if pending { (HOLD_SECONDS * self.sample_rate as f64) as i32 } else { 0 };
        let holding = pending && !leaving && hold_high - hold_frames as f64 > (off + before + 1) as f64;
        let mut held_on_start = false;
        // The rest has come (or the key went up): forward again from here, the wave goes on whole
        if direction < 0 && hold_low >= 0.0 && (!holding || hold_high - pos > (hold_frames + 64) as f64) {
            direction = 1;
            hold_low = -1.0;
        }

        // Where nothing happens (no loop end, crossfade, hold, extension) the frames are worked out in stretches: half the
        // cost of one by one, the same bits. Any other frame goes the long way below, which stays the owner of the rules
        let fastest = step * self.last_pitch.max(target_pitch) * (1.0 + 1e-6);
        let end_of_plain = {
            let last = (limit.min(read_end) - after - 1) as f64;
            let last = if crossfade > 0 { last.min(fade_from - 1.0) } else { last };
            // A sample whose rest is on its way: in stretches too while it is far from the end of what is in memory, where
            // nothing fades and nothing turns back yet (29 Dec 2026: until then one frame at a time, twice the cost)
            if pending { last - (demand_fade + 1) as f64 * fastest - (HOLD_MARGIN + 64) as f64 } else { last }
        };
        let plain_voice = STRETCHES && !h.is_empty() && step > 0.0 && self.last_pitch > 0.0 && target_pitch > 0.0 && (channels == 1 || channels == 2);
        // Every frame it sounds is a frame of the sample (the pitch written in the sample, or a set played as recorded, and
        // the wind still): on a whole position there is nothing to work out, the frame is copied. A filter would give the
        // same value (its row for a whole position is the frame itself, but for crumbs 300 dB down).
        let whole = step == 1.0 && self.last_pitch == 1.0 && target_pitch == 1.0;
        let mut at = Where { first: [0; CHUNK], row: [0; CHUNK], t: [0.0; CHUNK] };
        let mut raw = [0.0f32; 2 * CHUNK];
        let mut level = [0.0f32; CHUNK];
        let mut sides = ([0.0f32; CHUNK], [0.0f32; CHUNK]);
        let (mut copied, mut filtered, mut still) = (0usize, 0usize, 0usize);
        let mut f = 0;
        while f < frames {
            if plain_voice && direction > 0 && hold_low < 0.0 && !ext_active && demand_gain >= 1.0 && pos >= (off + before) as f64 && pos < end_of_plain {
                let mut n = (frames - f).min(CHUNK).min(((end_of_plain - pos) / fastest) as usize);
                // A fade or a decay that would end inside is left to the frames one by one
                if fade_delta != 0.0 {
                    n = n.min((((if fade_delta > 0.0 { 1.0 - fade } else { fade }) - 1e-4) / fade_delta.abs()).max(0.0) as usize);
                }
                if decay_delta != 0.0 {
                    n = n.min(((decay - 1e-4) / decay_delta.abs()).max(0.0) as usize);
                }
                if n >= 4 {
                    let lead = before * channels;
                    // How many frames of the stretch are still far from the end (see `ENVELOPE_REACH`)
                    let mut far = n;
                    if whole && pos == pos as i32 as f64 {
                        if !looping {
                            far = ((limit as f64 - ENVELOPE_REACH - pos).ceil().max(0.0) as usize).min(n);
                        }
                        // SAFETY: the frames of the stretch lie between `off` and `limit.min(read_end)`
                        unsafe { stretch::copy(self.data, self.low, ((pos as i32 - off) * channels) as usize, channels, n, &mut raw) };
                        pos += n as f64;
                        copied += n;
                    } else {
                    filtered += n;
                    for k in 0..n {
                        if far == n && !looping && limit as f64 - pos <= ENVELOPE_REACH {
                            far = k;
                        }
                        let i = pos as i32;
                        let part = pos - i as f64;
                        at.first[k] = ((i - off) * channels - lead) as u32;
                        if finest {
                            let place = part * FINEST_PHASES as f64;
                            let p = place as i32 as usize;
                            // SAFETY: `rows` holds a row for each of the CHUNK frames of a stretch
                            unsafe { blend(h, p, (place - p as f64) as f32, rows.add(k * FINEST_TAPS)) };
                            at.row[k] = (k * FINEST_TAPS) as u32;
                        } else {
                            at.row[k] = (part * PHASES as f64) as i32 as u32 * taps as u32;
                        }
                        at.t[k] = part as f32;
                        debug_assert!(i - before >= off && i + after < limit.min(read_end) && pos < end_of_plain, "a stretch reads past what it may");
                        debug_assert!(at.first[k] as usize + (before + after + 1) as usize * channels as usize <= samples);
                        debug_assert!(!poly || finest || at.row[k] as usize + taps <= h.len());
                        pos += step * pitch;
                        pitch += pitch_step;
                    }
                    // SAFETY: the taps of every frame of the stretch lie between `off` and `limit.min(read_end)`
                    unsafe { stretch::taps(self.data, self.low, if finest { rows as *const f32 } else { h.as_ptr() }, if poly { taps } else { 4 }, channels, &at, n, &mut raw) };
                    }
                    // The level of every frame: the same products and the same sums one after the other as frame by frame
                    if gain_step == 0.0 && fade_delta == 0.0 && decay_delta == 0.0 && gain > 0.0 && fade > 0.0 && decay > 0.0 {
                        level[..n].fill(gain * fade * decay * (1.0 / 32768.0) * stretch::SCALE);
                        still += n;
                    } else {
                        for k in level[..n].iter_mut() {
                            *k = gain * fade * decay * (1.0 / 32768.0) * stretch::SCALE;
                            gain += gain_step;
                            fade += fade_delta;
                            decay += decay_delta;
                        }
                    }
                    if shade.on {
                        for (y, k) in raw[..2 * n].chunks_exact_mut(2).zip(&level) {
                            let (mut l, mut r) = (y[0] * k, y[1] * k);
                            shade.apply(&mut l, &mut r);
                            if channels == 1 {
                                pan.apply(&mut l, &mut r);
                            }
                            (y[0], y[1]) = (l, r);
                        }
                        for (s, y) in stereo[2 * f..2 * (f + n)].iter_mut().zip(&raw) {
                            *s += *y;
                        }
                        for y in raw[..2 * n].chunks_exact(2) {
                            peak = peak.max(y[0].abs().max(y[1].abs()));
                        }
                    } else {
                        if channels == 1 {
                            for k in 0..n {
                                (sides.0[k], sides.1[k]) = (pan.l, pan.r);
                                pan.l += pan.step_l;
                                pan.r += pan.step_r;
                            }
                        }
                        // Level, pan, into the block and the peak in one go, four frames at a time
                        // SAFETY: `n` frames of `raw`, `level`, `sides` and of the block from frame `f`
                        peak = unsafe { stretch::finish(&mut raw, &level, if channels == 1 { Some(&sides) } else { None }, stereo.as_mut_ptr().add(2 * f), n, peak) };
                    }
                    // The envelope only where it is read: near the end of a sample that plays once (`ENVELOPE_REACH`)
                    for y in raw[2 * far.min(n)..2 * n].chunks_exact(2) {
                        envelope = y[0].abs().max(y[1].abs()).max(envelope * ENVELOPE_FALL);
                    }
                    f += n;
                    continue;
                }
            }
            if hold_low >= 0.0 {
                if pos <= hold_low {
                    pos = 2.0 * hold_low - pos;
                    direction = 1;
                    hold_low = -1.0;
                }
            } else if holding && pos >= hold_high && pos - hold_high < 64.0 {
                pos = 2.0 * hold_high - pos;
                direction = -1;
                hold_low = hold_high - hold_frames as f64;
                held_on_start = true;
            }
            if pos >= limit as f64 {
                if looping {
                    pos -= loop_len as f64;
                } else if ext_start >= 0 {
                    pos = 2.0 * (limit - 1) as f64 - pos;
                    direction = -1;
                    ext_active = true;
                } else {
                    alive = false;
                    self.end_level = envelope;
                    break;
                }
            } else if direction < 0 && pos <= ext_start as f64 {
                pos = 2.0 * ext_start as f64 - pos;
                direction = 1;
            }

            let i = pos as i32;
            let t = (pos - i as f64) as f32;
            // Phase from the double: (pos - i) as f32 can round up to 1.0 and overrun the table
            let hc: &[f32] = if finest {
                let place = (pos - i as f64) * FINEST_PHASES as f64;
                let p = place as i32 as usize;
                // SAFETY: `own` is one row
                unsafe { blend(h, p, (place - p as f64) as f32, own.as_mut_ptr()) };
                &own
            } else {
                let c = ((pos - i as f64) * PHASES as f64) as i32 as usize * taps;
                &h[c..c + taps]
            };
            let mut g = gain * fade * decay;
            if pending {
                if !holding || pos > hold_high {
                    // Down to silence over the last frames of the start, so the taps never reach past what is in
                    // memory; never faster than over 5 ms
                    let room = ((read_end - after - 1) as f64 - pos) / (step * pitch);
                    let wanted = ((room / demand_fade as f64) as f32).clamp(0.0, 1.0);
                    demand_gain = demand_gain.min(wanted.max(demand_gain - 1.0 / DEMAND_FADE_FRAMES as f32));
                }
                g *= demand_gain;
            } else if demand_gain < 1.0 {
                demand_gain = (demand_gain + 1.0 / DEMAND_FADE_FRAMES as f32).min(1.0);
                g *= demand_gain;
            }            // Flattened to the level of the last frame, then dying away from there
            if ext_active {
                g *= ext_gain * (-ext_decay * ((limit - 1) as f64 - pos) as f32).exp();
            }
            let (mut l, mut r);
            if whole && pos == i as f64 {
                // The frame itself (see `whole`): the owner of what `stretch::copy` plays
                l = src.fetch(i, 0) * g;
                r = if channels == 1 { l } else { src.fetch(i, 1) * g };
            } else if i - before >= off && i + after < limit && i + after < read_end {
                // Fast path: the whole tap window lies inside the data, no wrapping or bounds to check
                let ii = (i - off) as usize;
                let k = g * (1.0 / 32768.0);
                if poly {
                    if channels == 1 {
                        l = (if finest { src.poly_mono::<FINEST_TAPS>(hc, ii) } else if fine { src.poly_mono::<FINE_TAPS>(hc, ii) } else { src.poly_mono::<TAPS>(hc, ii) }) * k;
                        r = l;
                    } else {
                        let (bl, br) = if finest {
                            src.poly_stereo::<FINEST_TAPS>(hc, 2 * ii)
                        } else if fine {
                            src.poly_stereo::<FINE_TAPS>(hc, 2 * ii)
                        } else {
                            src.poly_stereo::<TAPS>(hc, 2 * ii)
                        };
                        l = bl * k;
                        r = br * k;
                    }
                } else if channels == 1 {
                    l = hermite(src.sample(ii - 1), src.sample(ii), src.sample(ii + 1), src.sample(ii + 2), t) * k;
                    r = l;
                } else {
                    let b = 2 * ii;
                    l = hermite(src.sample(b - 2), src.sample(b), src.sample(b + 2), src.sample(b + 4), t) * k;
                    r = hermite(src.sample(b - 1), src.sample(b + 1), src.sample(b + 3), src.sample(b + 5), t) * k;
                }
            } else {
                // Edges and loop wrap: fetch tap by tap with bounds and loop handling
                l = (if poly { src.poly_slow(hc, i, 0) } else { src.hermite_slow(i, 0, t) }) * g;
                r = if channels == 1 { l } else { (if poly { src.poly_slow(hc, i, 1) } else { src.hermite_slow(i, 1, t) }) * g };
            }
            if crossfade > 0 && pos >= fade_from {
                // The same point one loop earlier, before loop_start: at the jump the two are one
                let w = ((pos - fade_from) / crossfade as f64) as f32;
                let j = i - loop_len;
                let exact = whole && pos == i as f64;
                let l2 = (if exact { src.fetch(j, 0) } else if poly { src.poly_slow(hc, j, 0) } else { src.hermite_slow(j, 0, t) }) * g;
                let r2 = if channels == 1 { l2 } else { (if exact { src.fetch(j, 1) } else if poly { src.poly_slow(hc, j, 1) } else { src.hermite_slow(j, 1, t) }) * g };
                l += (l2 - l) * w;
                r += (r2 - r) * w;
            }
            if shade.on {
                shade.apply(&mut l, &mut r);
            }
            pan.apply(&mut l, &mut r);
            stereo[2 * f] += l;
            stereo[2 * f + 1] += r;
            let level = l.abs().max(r.abs());
            peak = peak.max(level);
            if looping || limit as f64 - pos > ENVELOPE_REACH {
                // Far from an end: nobody reads the envelope there (`ENVELOPE_REACH`)
            } else {
                envelope = level.max(envelope * ENVELOPE_FALL);
            }

            pos += direction as f64 * step * pitch;
            pitch += pitch_step;
            if ext_active {
                ext_gain *= ext_step;
                if ext_gain < 0.001 {
                    alive = false; // -60 dB
                    break;
                }
            }
            gain += gain_step;
            if fade_delta != 0.0 {
                fade += fade_delta;
                if fade <= 0.0 {
                    alive = false;
                    break;
                }
                if fade > 1.0 {
                    fade = 1.0;
                    fade_delta = 0.0;
                }
            }
            if decay_delta != 0.0 {
                decay += decay_delta;
                if decay <= 0.0 {
                    alive = false;
                    break;
                }
            }
            f += 1;
        }

        if TALLY.on.load(std::sync::atomic::Ordering::Relaxed) {
            let at = if self.is_release != 0 { 4 } else { 0 };
            for (k, n) in [copied, filtered, f - copied - filtered, still].into_iter().enumerate() {
                TALLY.frames[at + k].fetch_add(n as u64, std::sync::atomic::Ordering::Relaxed);
            }
        }
        if pending && pos >= read_end as f64 {
            if leaving {
                // A release (or an attack already fading away) whose rest did not come in time has died away over
                // its last moments in memory: it ends there
                alive = false;
                if self.is_release != 0 {
                    self.cut_releases += 1;
                }
            } else {
                self.missed_frames += frames as i64;
            }
        }
        if held_on_start || (holding && direction < 0) {
            self.held_frames += frames as i64;
        }
        self.hold_low = hold_low;
        self.demand_gain = demand_gain;
        self.pos = pos;
        self.fade = fade;
        self.fade_delta = fade_delta;
        self.decay = decay;
        self.direction = direction;
        self.ext_active = ext_active as i32;
        self.ext_gain = ext_gain;
        self.last_gain = target_gain;
        self.last_pitch = target_pitch;
        pan.end(self);
        shade.end(self, target_shade);
        self.last_peak = peak;
        self.life_peak = self.life_peak.max(peak);
        self.envelope = envelope;
        alive
    }

    /// The same for a synthetic pipe (`synth` not null): the pipe renders into a scratch block, then gain, fade,
    /// swell box and pan as for a sample, and the peaks the governor reads. Allocates nothing.
    pub fn mix_synth(&mut self, stereo: &mut [f32], target_gain: f32, target_pitch: f64, target_pan_l: f32, target_pan_r: f32, target_shade: f32) -> bool {
        if self.synth.is_null() || self.synth_table.is_null() {
            return false;
        }
        // SAFETY: the control side keeps the table and the voice alive while a plan names them, the voice in one slot only
        let (synth, table) = unsafe { (&mut *self.synth, &*self.synth_table) };
        if self.key_up != 0 {
            synth.release(); // acts once: a voice already dying is left as it is
        }
        let frames = stereo.len() / 2;
        let frames_f = frames as f32;
        let mut shade = Shade::begin(self, target_shade, frames_f);
        let mut pan = Pan::begin(self, target_pan_l, target_pan_r, frames_f);
        let mut gain = self.last_gain;
        let gain_step = (target_gain - self.last_gain) / frames_f;
        let (mut fade, mut fade_delta, mut decay, decay_delta) = (self.fade, self.fade_delta, self.decay, self.decay_delta);
        let mono = table.channels == 1;
        let mut peak = 0.0f32;
        let mut envelope = self.envelope;
        let mut alive = true;
        let mut scratch = [0.0f32; 2 * SYNTH_CHUNK];
        let mut at = 0;
        'block: while at < frames {
            let n = (frames - at).min(SYNTH_CHUNK);
            // The pipe takes its pitch at the start of each control step: the glide of the block, read where the part starts
            let pitch = self.last_pitch + (target_pitch - self.last_pitch) * at as f64 / frames as f64;
            let part = &mut scratch[..n * table.channels];
            part.fill(0.0);
            let going = synth.render(table, part, self.step * pitch);
            for f in 0..n {
                let g = gain * fade * decay;
                let (mut l, mut r) = if mono { (part[f] * g, part[f] * g) } else { (part[2 * f] * g, part[2 * f + 1] * g) };
                if shade.on {
                    shade.apply(&mut l, &mut r);
                }
                pan.apply(&mut l, &mut r);
                stereo[2 * (at + f)] += l;
                stereo[2 * (at + f) + 1] += r;
                let level = l.abs().max(r.abs());
                peak = peak.max(level);
                envelope = level.max(envelope * ENVELOPE_FALL);
                gain += gain_step;
                if fade_delta != 0.0 {
                    fade += fade_delta;
                    if fade <= 0.0 {
                        alive = false;
                        break 'block;
                    }
                    if fade > 1.0 {
                        fade = 1.0;
                        fade_delta = 0.0;
                    }
                }
                if decay_delta != 0.0 {
                    decay += decay_delta;
                    if decay <= 0.0 {
                        alive = false;
                        break 'block;
                    }
                }
            }
            at += n;
            if !going {
                alive = false;
                self.end_level = envelope;
                break;
            }
        }
        self.fade = fade;
        self.fade_delta = fade_delta;
        self.decay = decay;
        self.last_gain = target_gain;
        self.last_pitch = target_pitch;
        pan.end(self);
        shade.end(self, target_shade);
        self.last_peak = peak;
        self.life_peak = self.life_peak.max(peak);
        self.envelope = envelope;
        alive
    }

    /// A synthetic voice that has just been given its slot begins to speak; false when its state was not made for
    /// its table (the voice is then not played).
    pub fn start_synth(&mut self) -> bool {
        if self.synth.is_null() || self.synth_table.is_null() {
            return false;
        }
        // SAFETY: as in `mix_synth`
        let (synth, table) = unsafe { (&mut *self.synth, &*self.synth_table) };
        if !synth.fits(table) || (table.channels != 1 && table.channels != 2) {
            return false;
        }
        synth.start(table, false);
        true
    }
}

/// Frames a synthetic pipe renders at a time into its scratch block (on the stack of the mixing thread, 8 KB).
const SYNTH_CHUNK: usize = 1024;

/// How fast the envelope the governor reads falls: about 1.5 ms at 48 kHz, half a period of a 32' C.
const ENVELOPE_FALL: f32 = 0.986;
/// The envelope is read in one place only: where a sample that plays once runs out (`end_level`, the abrupt ends told to
/// the control side). So it is followed over the last frames of such a sample alone, this many of the sample's own: what
/// came before has fallen by then to less than a millionth (0.986 to the 1000th and more), far under any threshold. A voice
/// that loops, or one still far from its end, leaves it as it was: following it frame by frame was a third of the cost
/// of a voice that copies (29 Dec 2026).
const ENVELOPE_REACH: f64 = 4096.0;

/// The swell box on one voice, sample or synthetic: each channel leans on its own low-passed copy, the more the
/// shutters are closed, gliding to the block's target.
struct Shade {
    on: bool,
    live: bool,
    l: f32,
    r: f32,
    coefficient: f32,
    now: f32,
    step: f32,
}

impl Shade {
    #[inline(always)]
    fn begin(v: &mut Voice, target: f32, frames: f32) -> Shade {
        if v.last_shade.is_nan() {
            v.last_shade = target;
        }
        let now = v.last_shade;
        let on = now > 0.0 || target > 0.0;
        Shade { on, live: v.shade_live != 0 && on, l: v.shade_l, r: v.shade_r, coefficient: v.shade_coefficient, now, step: (target - now) / frames }
    }

    #[inline(always)]
    fn apply(&mut self, l: &mut f32, r: &mut f32) {
        if !self.live {
            self.l = *l;
            self.r = *r;
            self.live = true;
        }
        self.l += self.coefficient * (*l - self.l);
        self.r += self.coefficient * (*r - self.r);
        *l -= self.now * (*l - self.l);
        *r -= self.now * (*r - self.r);
        self.now += self.step;
    }

    #[inline(always)]
    fn end(&self, v: &mut Voice, target: f32) {
        v.last_shade = target;
        v.shade_l = self.l;
        v.shade_r = self.r;
        v.shade_live = self.live as i32;
    }
}

/// The pan of one voice gliding to the block's target; only a mono voice is panned.
struct Pan {
    l: f32,
    r: f32,
    step_l: f32,
    step_r: f32,
    target_l: f32,
    target_r: f32,
}

impl Pan {
    #[inline(always)]
    fn begin(v: &mut Voice, mut target_l: f32, mut target_r: f32, frames: f32) -> Pan {
        let channels = if v.synth.is_null() || v.synth_table.is_null() { v.channels } else { unsafe { (*v.synth_table).channels as i32 } };
        if channels != 1 {
            target_l = 1.0;
            target_r = 1.0;
        }
        if v.last_pan_l.is_nan() {
            v.last_pan_l = target_l;
            v.last_pan_r = target_r;
        }
        let (l, r) = (v.last_pan_l, v.last_pan_r);
        Pan { l, r, step_l: (target_l - l) / frames, step_r: (target_r - r) / frames, target_l, target_r }
    }

    #[inline(always)]
    fn apply(&mut self, l: &mut f32, r: &mut f32) {
        *l *= self.l;
        *r *= self.r;
        self.l += self.step_l;
        self.r += self.step_r;
    }

    #[inline(always)]
    fn end(&self, v: &mut Voice) {
        v.last_pan_l = self.target_l;
        v.last_pan_r = self.target_r;
    }
}

impl Voice {
    /// The channels of one frame added up, top 16 bits (Voice.FrameSumAt): 0 outside what can be read.
    pub fn frame_sum(&self, mut frame: i32) -> i32 {
        if self.loop_end >= 0 && frame > self.loop_end {
            frame -= self.loop_end - self.loop_start + 1;
        }
        if self.data.is_null() || frame < self.offset || frame >= self.end.min(self.read_end) {
            return 0;
        }
        let at = ((frame - self.offset) * self.channels) as usize;
        (0..self.channels.max(0) as usize).map(|c| unsafe { *self.data.add(at + c) } as i32).sum()
    }

    /// A slot nothing has played yet.
    pub fn empty() -> Voice {
        // SAFETY: every field is a number or a raw pointer, for which all zeros is a value
        unsafe { std::mem::zeroed() }
    }
}