//! What the mix goes through after the voices: the brightness tilt and the limiter. Ported from C# on 16 Nov 2026,
//! operation by operation; since 21 Nov 2026 the C# copies are gone and this is the only one (Limiter.cs only drives
//! this one for tests). Why each constant is what it is is written here.

/// GrandOrgue's first-order shelf: y = b0 x + b1 x[-1] - a1 y[-1], one state per channel.
#[derive(Default)]
struct OnePole {
    b0: f32,
    b1: f32,
    a1: f32,
    x_l: f32,
    y_l: f32,
    x_r: f32,
    y_r: f32,
}

impl OnePole {
    fn set(&mut self, b0: f64, b1: f64, a0: f64, a1: f64) {
        self.b0 = (b0 / a0) as f32;
        self.b1 = (b1 / a0) as f32;
        self.a1 = (a1 / a0) as f32;
    }

    fn set_high_shelf(&mut self, hz: f64, gain_db: f64, rate: i32) {
        let amp = 10f64.powf(gain_db / 40.0);
        let w0 = 2.0 * std::f64::consts::PI * hz / rate as f64;
        let (s, c) = (w0.sin(), w0.cos());
        self.set(s + amp + amp * c, s - amp - amp * c, s + 1.0 / amp + c / amp, s - 1.0 / amp - c / amp);
    }

    fn set_low_shelf(&mut self, hz: f64, gain_db: f64, rate: i32) {
        let amp = 10f64.powf(gain_db / 40.0);
        let w0 = 2.0 * std::f64::consts::PI * hz / rate as f64;
        let (s, c) = (w0.sin(), w0.cos());
        self.set(amp * s + c + 1.0, amp * s - c - 1.0, s / amp + c + 1.0, s / amp - c - 1.0);
    }

    fn run(&mut self, stereo: &mut [f32]) {
        let (mut x_l, mut y_l, mut x_r, mut y_r) = (self.x_l, self.y_l, self.x_r, self.y_r);
        for frame in stereo.chunks_exact_mut(2) {
            let (l, r) = (frame[0], frame[1]);
            y_l = self.b0 * l + self.b1 * x_l - self.a1 * y_l;
            y_r = self.b0 * r + self.b1 * x_r - self.a1 * y_r;
            x_l = l;
            x_r = r;
            frame[0] = y_l;
            frame[1] = y_r;
        }
        self.x_l = x_l;
        self.y_l = y_l;
        self.x_r = x_r;
        self.y_r = y_r;
    }
}

/// A brightness tilt on the stereo mix: a high shelf at 1.5 kHz by +tilt dB and a low shelf at 500 Hz by -tilt dB.
/// Coefficients are recomputed only when the tilt changes; at 0 dB the block passes untouched.
#[derive(Default)]
pub struct Tilt {
    tilt_db: f32,
    rate: i32,
    high: OnePole,
    low: OnePole,
}

impl Tilt {
    const HIGH_SHELF_HZ: f64 = 1500.0;
    const LOW_SHELF_HZ: f64 = 500.0;

    pub fn process(&mut self, stereo: &mut [f32], tilt_db: f32, rate: i32) {
        if tilt_db != self.tilt_db || rate != self.rate {
            self.tilt_db = tilt_db;
            self.rate = rate;
            self.high.set_high_shelf(Self::HIGH_SHELF_HZ, tilt_db as f64, rate);
            self.low.set_low_shelf(Self::LOW_SHELF_HZ, -(tilt_db as f64), rate);
        }
        if tilt_db == 0.0 {
            return;
        }
        self.high.run(stereo);
        self.low.run(stereo);
    }
}

/// The last stage of the mix: a stereo-linked peak limiter in place of clipping. With many stops drawn the mix can pass
/// full scale; clipping squares off every wave above it (harsh, buzzing distortion), the limiter turns the whole mix down
/// instead and brings it back slowly. No look-ahead, so no latency: the gain drops on the very sample that would pass
/// the ceiling, holds while the peaks keep coming (no ripple on a sustained chord) and then recovers. Below the ceiling
/// the signal passes untouched.
/// In front of it a slow trim takes over when the limiter works for long (full organ played on and on): the limiter
/// alone pumps, down on each chord and up 0.2 s later; the trim lowers the whole mix a few dB per second until the
/// limiter rests, and gives the level back slowly after a calm spell.
pub struct Limiter {
    gain: f32,
    hold: i32,
    rate: i32,
    hold_frames: i32,
    slow_hold_frames: i32,
    release: f32,
    slow_release: f32,
    trim: f32,
    trim_target: f32,
    busy: f64,
    calm: f64,
    loud_for: f64,
    required: f32,
}

impl Default for Limiter {
    fn default() -> Self {
        Limiter {
            gain: 1.0,
            hold: 0,
            rate: 0,
            hold_frames: 0,
            slow_hold_frames: 0,
            release: 0.0,
            slow_release: 0.0,
            trim: 1.0,
            trim_target: 1.0,
            busy: 0.0,
            calm: 0.0,
            loud_for: 0.0,
            required: 1.0,
        }
    }
}

fn db_to_gain(db: f64) -> f32 {
    10f64.powf(db / 20.0) as f32
}

fn peak_of(stereo: &[f32]) -> f32 {
    let mut peak = 0.0f32;
    for s in stereo {
        peak = peak.max(s.abs());
    }
    peak
}

impl Limiter {
    /// Highest output level, -0.5 dBFS.
    pub const CEILING: f32 = 0.944;
    const HOLD_SECONDS: f64 = 0.02;
    const RELEASE_SECONDS: f64 = 0.2;
    /// When the limiter works for long (the trim at work) or deep (under DEEP_GAIN once the peaks have been over the
    /// ceiling for DEEP_BUSY_SECONDS) it holds longer and lets go slowly. 10 Nov 2026: weak PC speakers, Ripieno's volume
    /// at +5 dB (17 dB over the default), BWV 565: with a 0.2 s release the limiter followed the beating of the pipes and
    /// the full organ went up and down by 4 dB once or twice a second (a tremolo on every chord). Measured on the piece
    /// through the full engine (RipienoCheck play --volume 5, Burea, gain of +5 over -12 render, changes faster than 1/4 s):
    /// 0.12 dB RMS before, 0.07 after (99th percentile 0.62 -> 0.35 dB), first chord held at -5.5 dB instead of
    /// -6/-2/-7/-4; 1.1 dB quieter. At the normal volume (-12 dB) the output is identical. A synthetic beating chord does
    /// not show the tremolo (old or new).
    const SLOW_HOLD_SECONDS: f64 = 0.1;
    const SLOW_RELEASE_SECONDS: f64 = 2.0;
    /// -3 dB.
    const DEEP_GAIN: f32 = 0.708;
    /// Deep limiting goes slow only after the peaks were over the ceiling this long: a single loud peak comes back at once.
    const DEEP_BUSY_SECONDS: f64 = 0.15;
    /// Limiting deeper than -1 dB counts as work for the trim.
    const WORKING_GAIN: f32 = 0.89;
    const RESTING_GAIN: f32 = 0.995;
    /// Seconds of limiting (recent, decaying at half speed) before the trim moves: single peaks stay the limiter's.
    const BUSY_SECONDS: f64 = 0.5;
    const TRIM_DOWN_DB_PER_SECOND: f64 = 3.0;
    const TRIM_UP_DB_PER_SECOND: f64 = 0.5;
    const CALM_SECONDS: f64 = 5.0;
    /// The trim never lowers the organ more than this, -20 dB (-12 until 10 Nov 2026: +5 dB on the slider is 17 dB over
    /// the default).
    const MIN_TRIM: f32 = 0.1;
    /// The trim follows the gain the limiter applies (so the limiter can rest), but never goes more than this (-1 dB)
    /// under what the mix itself asked for lately: the slow release keeps the gain low for a while and the trim would
    /// chase it to its floor.
    const FLOOR_MARGIN: f32 = 0.89;
    /// What the mix asked for is forgotten at this speed once the peaks are lower.
    const REQUIRED_RELAX_DB_PER_SECOND: f64 = 1.0;
    /// The trim only comes back while the mix stays this far under the ceiling (-6 dB).
    const RECOVER_HEADROOM: f32 = 0.5;

    /// Gain applied to the last frame, 0..1 (1 = not limiting).
    pub fn gain(&self) -> f32 {
        self.gain
    }

    /// Slow trim in front of the limiter, 0.1..1 (1 = untouched).
    pub fn trim(&self) -> f32 {
        self.trim
    }

    pub fn process(&mut self, stereo: &mut [f32], rate: i32) {
        self.process_n(stereo, 2, rate);
    }

    /// The same over frames of `channels` channels, all turned down together (surround: every bus and their sum).
    pub fn process_n(&mut self, stereo: &mut [f32], channels: usize, rate: i32) {
        if rate != self.rate {
            self.rate = rate;
            self.hold_frames = (Self::HOLD_SECONDS * rate as f64) as i32;
            self.release = (-1.0 / (Self::RELEASE_SECONDS * rate as f64)).exp() as f32;
            self.slow_hold_frames = (Self::SLOW_HOLD_SECONDS * rate as f64) as i32;
            self.slow_release = (-1.0 / (Self::SLOW_RELEASE_SECONDS * rate as f64)).exp() as f32;
        }
        let seconds = (stereo.len() / channels) as f64 / rate as f64;
        self.apply_trim(stereo, channels);
        let peak = peak_of(stereo);
        let mut least = self.gain;
        if self.gain < 1.0 || peak > Self::CEILING {
            let working = self.busy >= Self::BUSY_SECONDS;
            let deep_allowed = self.loud_for >= Self::DEEP_BUSY_SECONDS;
            for frame in stereo.chunks_exact_mut(channels) {
                let frame_peak = frame.iter().fold(0.0f32, |p, x| p.max(x.abs()));
                let allowed = if frame_peak > Self::CEILING { Self::CEILING / frame_peak } else { 1.0 };
                let slow = working || (deep_allowed && self.gain < Self::DEEP_GAIN);
                if allowed <= self.gain {
                    self.gain = allowed;
                    self.hold = if slow { self.slow_hold_frames } else { self.hold_frames };
                } else if self.hold > 0 {
                    self.hold -= 1;
                } else {
                    self.gain = allowed.min(1.0 - (1.0 - self.gain) * if slow { self.slow_release } else { self.release });
                }
                least = least.min(self.gain);
                for x in frame.iter_mut() {
                    *x *= self.gain;
                }
            }
            if self.gain > 0.99999 {
                self.gain = 1.0; // back to the untouched path
            }
        }
        // How long the peaks themselves were over the ceiling (not the release after them), and what the untrimmed mix asked for
        let needed = if peak > Self::CEILING { Self::CEILING / peak } else { 1.0 };
        let threshold = if self.loud_for >= Self::BUSY_SECONDS { Self::RESTING_GAIN } else { Self::WORKING_GAIN };
        self.loud_for = if needed < threshold { self.loud_for + seconds } else { (self.loud_for - seconds / 2.0).max(0.0) };
        let asked = if peak > 0.0 { (Self::CEILING * self.trim / peak).min(1.0) } else { 1.0 };
        self.required = asked.min((self.required * db_to_gain(Self::REQUIRED_RELAX_DB_PER_SECOND * seconds)).min(1.0));
        self.steer_trim(least, peak, seconds);
    }

    /// Ramps from the trim of the last block to the new target over this block, so a step never clicks.
    fn apply_trim(&mut self, stereo: &mut [f32], channels: usize) {
        if self.trim == 1.0 && self.trim_target == 1.0 {
            return;
        }
        let frames = stereo.len() / channels;
        let step = if frames == 0 { 0.0 } else { (self.trim_target - self.trim) / frames as f32 };
        for frame in stereo.chunks_exact_mut(channels) {
            self.trim += step;
            for x in frame.iter_mut() {
                *x *= self.trim;
            }
        }
        self.trim = self.trim_target;
    }

    fn steer_trim(&mut self, least_gain: f32, trimmed_peak: f32, seconds: f64) {
        // Once the trim is at work it goes on until the limiter rests, not just until it is light
        let threshold = if self.busy >= Self::BUSY_SECONDS { Self::RESTING_GAIN } else { Self::WORKING_GAIN };
        if least_gain < threshold {
            self.busy += seconds;
            self.calm = 0.0;
            if self.busy < Self::BUSY_SECONDS {
                return;
            }
            // Down by what the limiter needed, at most a few dB per second, never under the floor; the floor never lifts it
            let slowest = self.trim * db_to_gain(-Self::TRIM_DOWN_DB_PER_SECOND * seconds);
            let floor = Self::MIN_TRIM.max(self.required * Self::FLOOR_MARGIN);
            self.trim_target = self.trim.min(floor.max((self.trim * least_gain).max(slowest)));
            return;
        }
        self.busy = (self.busy - seconds / 2.0).max(0.0);
        self.calm += seconds;
        if self.trim >= 1.0 || self.calm < Self::CALM_SECONDS {
            return;
        }
        let up = db_to_gain(Self::TRIM_UP_DB_PER_SECOND * seconds);
        if trimmed_peak * up < Self::CEILING * Self::RECOVER_HEADROOM {
            self.trim_target = (self.trim * up).min(1.0);
        }
    }
}
