//! The load governor (LoadGovernor.cs and SoundEngine.Governor.cs until 10 Dec 2026): it decides, block by block,
//! how much the engine must save so the card never runs dry, and takes the voices that must go. In the engine itself
//! it sees the voices of the block it governs - the tails born from the keys of this very block too - where the
//! control side saw them one block later, and it goes on while .NET is stopped.
//!
//! `LoadGovernor` knows only numbers (no voices, no clock): the share of the block each render took, how many voices
//! it mixed and how long a block lasts, so it is tested with made-up timings.
//! Two signals: the measured load (smoothed, and a peak that decays in half a second) raises the level one step at a
//! time; the voices about to be mixed, times the learnt cost of a voice, predict the load of a block before it is
//! rendered, so a big chord is budgeted at note-on instead of discovered as a dropout. The level comes back down one
//! step after a few calm seconds.
//! A block far slower than its voices explain (Windows gave the CPU to someone else, a worker that woke late) is a
//! *stall*: it is counted, but it neither teaches the cost model nor raises the level beyond 1, because dropping
//! voices cannot shorten a pause of the system - it would only strip the organ for nothing.
//!
//! Levels, each adding to the one before (cheapest to hear first):
//! 0 = full quality: the 32-tap interpolation (the finest, 64 taps with blended rows, when the user asked for it and the
//!     block has time to spare: `FINEST_LOAD`);
//! 1 = the 16-tap interpolation (it differs only above ~15 kHz, at -50 dB), and only releases nobody can hear (-70 dB
//!     under the mix) are dropped: nothing audible changes, so a single spiky block or a prediction may switch it on
//!     (and the oldest tails of a block forecast late, `voice_limit`);
//! 2 = release tails beyond the voice budget (80 % of the block) fade out, oldest first, and release tails last at
//!     most 2 s; 3 = budget 70 %, 1 s, and the 4-point Hermite interpolation instead of the 16-tap polyphase;
//! 4 = 0.4 s and a smaller budget.
//! Only late blocks or a high smoothed load reach level 2: at home (24 Oct 2026) single peaks switching the old
//! level 1, which already cut audible tails, on and off made full chords sound hollow and pumping, while with no
//! governor at all they played clean.

use crate::engine::Audio;
use crate::voice::Voice;

/// `PlanHeader::quality`. Exact is 0: an engine never changes its sound unless asked (tests, offline renders).
/// It is not for playing: with nothing reduced nor stolen SP Modern at 512 had 59 % of its blocks late, one long
/// crackle (11 Dec 2026, when the user could still choose it as «Massima qualità»).
pub const MODE_EXACT: i32 = 0;
pub const MODE_AUTOMATIC: i32 = 1;
/// The cheap settings from the start.
pub const MODE_PERFORMANCE: i32 = 2;

pub const MAX_LEVEL: i32 = 4;
/// Load the voice budget aims at from level 3 (level 2 allows 0.1 more, level 4 0.1 less): the rest is margin for
/// the scheduler.
pub const TARGET_LOAD: f64 = 0.7;
/// Predicted or peak load above which the governor acts before the block is late.
pub const DANGER_LOAD: f64 = 0.9;
/// Smoothed load above which the level goes up.
pub const HIGH_LOAD: f64 = 0.75;
/// The level comes down when the smoothed load stays below this (and the peak below `CALM_PEAK`) for `CALM_SECONDS`.
pub const CALM_LOAD: f64 = 0.5;
pub const CALM_PEAK: f64 = 0.8;
pub const CALM_SECONDS: f64 = 2.0;
/// A second late block within this many seconds of the first takes level 1 to the audible level 2; one alone that the voices
/// do not explain is a hiccup of the system. 26 Dec 2026, NEOCLASSIC: one late block in ten seconds left the organ at level 2.
pub const AGAIN_SECONDS: f64 = 0.5;
/// Climbing to an audible level again this soon after leaving it doubles the wait before leaving it the next time (up to
/// `LONGEST_WAIT`), so it never pumps; after `FORGIVE_SECONDS` without climbing the wait is `CALM_SECONDS` again.
const SOON_SECONDS: f64 = 10.0;
const LONGEST_WAIT: f64 = 30.0;
const FORGIVE_SECONDS: f64 = 60.0;
/// Never budget fewer voices than this: a few notes must always sound whole.
pub const MIN_VOICE_BUDGET: i32 = 64;
/// What a voice costs with the 32 taps over the 16 (the mix, not the block: base excluded): it only guesses the cost with
/// one filter from the other until blocks mixed with it have taught its own (`VoiceCost`). Measured 8 Dec 2026 (home PC, 1000 stereo 24-bit voices of a 44.1 kHz set on 48 kHz): x1.37 on
/// one core, x1.26 on all of them; 1.35 errs on the safe side (the 16 taps come back a little early).
pub const FINE_COST: f64 = 1.35;
/// What a voice costs with the finest filter (64 taps, rows blended) over the 32 taps. Measured 29 Dec 2026 (i7-12700T,
/// 1000 stereo voices, the engine alone, `cost_of_a_voice`): 24.8 ns a voice and frame against 9.7, x2.55.
pub const FINEST_COST: f64 = 2.6;
/// The finest filter is for a PC with time to spare: a block is mixed with it only while its forecast with that
/// filter stays under `FINEST_LOAD`, and once given up it comes back under `FINEST_BACK` (so it does not come and go
/// block by block). Above, the 32 taps of «Automatica», and its levels as ever: the old «Massima qualità» never gave
/// anything up and crackled for seconds (11 Dec 2026).
/// Half a block and no more: on Pibrac at its fullest on one core (29 Dec 2026) 0.6 gave no late block but a p99 of 81 %
/// against the 70 % of «Automatica».
pub const FINEST_LOAD: f64 = 0.5;
pub const FINEST_BACK: f64 = 0.35;
/// Load of a block `voice_limit` keeps under: below 1 by what the model does not see (voices just started read
/// memory never touched and cost more than the learnt figure; a mixing thread woken late).
pub const LIMIT_LOAD: f64 = 0.85;

/// What a voice costs more, in voices, in the block it starts in: its sample is memory the processor has not read
/// yet, where the others go on in what is at hand. The forecast counted every voice the same, so the block of a
/// chord change, with a few hundred attacks and releases just started, came out well above it: 12 Dec 2026, Pibrac
/// on 3 threads at 256, 793 voices took 108 % of the block where 685 take 45 %, with the level at 1 and the limit
/// at 90 %. (Until 10 Dec the control side started the notes inside the block, slowly, and that time taken off the
/// limit hid it: on Długa Kościelna the engine after it kept 12 % more voices and its p99 went from 74 to 92 %.)
pub const FRESH_EXTRA: i32 = 2;
/// The most the voices just started may add, as a share of the voices of the block. Without it a full-organ chord
/// change on a big organ (Długa Kościelna, 12 Dec 2026 on the Xeon: some 700 attacks and releases started at once)
/// counted 1400 voices more, every tail went at every change and the organ played with half its voices (500 for
/// 1317, load p99 48 %): late blocks gone, but the tails cut. This much is the margin the engine had until 10 Dec.
pub const FRESH_MOST: f64 = 0.15;

/// What the voices just started add to the `voices` of the block (`fresh` of them), in voices.
pub(crate) fn fresh_extra(fresh: i32, voices: i32) -> i32 {
    (fresh * FRESH_EXTRA).min((voices as f64 * FRESH_MOST) as i32)
}

/// The share of the sound the card holds in reserve (`set_reserve`) that the blocks may eat before one of them counts as
/// late: the rest is for what the engine does not see (the card's own thread woken late, the system busy elsewhere).
pub const RESERVE_SHARE: f64 = 0.25;
/// Of what is left of that share, how much one block may take beyond its own length (`voice_limit`): half, so a few
/// heavy blocks in a row each find some room.
const RESERVE_AT_ONCE: f64 = 0.5;

const SMOOTH_SECONDS: f64 = 0.3;
const PEAK_HALF_LIFE_SECONDS: f64 = 0.25;
const RAISE_COOLDOWN_SECONDS: f64 = 0.1;
const LATE_COOLDOWN_SECONDS: f64 = 0.02;
const NO_LIMIT: i32 = i32::MAX;

/// Share of a block one voice costs, learnt from the blocks with many voices mixed with one filter.
#[derive(Clone, Copy, Default)]
struct VoiceCost {
    /// 0 until known.
    load: f64,
    seed: [f64; 8],
    seeded: usize,
}

impl VoiceCost {
    /// Follows rises quickly and falls slowly, so it errs on the safe side.
    fn learn(&mut self, per_voice: f64, alpha: f64) {
        if self.seeded < self.seed.len() {
            // The first busy blocks carry one-time costs (threads started, memory touched for the first time): the
            // model starts from the median of several, not from the first
            self.seed[self.seeded] = per_voice;
            self.seeded += 1;
            if self.seeded == self.seed.len() {
                self.seed.sort_unstable_by(f64::total_cmp);
                self.load = self.seed[self.seed.len() / 2];
            }
            return;
        }
        // Rises within about a quarter of a second, falls over one
        let rate = if per_voice > self.load { (alpha * 4.0).min(1.0) } else { alpha };
        self.load += (per_voice - self.load) * rate;
    }
}

pub struct LoadGovernor {
    mode: i32,
    /// 0 = full quality; up to `MAX_LEVEL`.
    pub level: i32,
    pub smoothed_load: f64,
    pub peak_load: f64,
    /// What a voice costs with the 32 taps and with fewer, each from its own blocks. Until 26 Dec 2026 there was one figure,
    /// and the fine blocks could only raise it (their ratio is not fixed): at level 0 every spike stayed in it for good,
    /// until a forecast nobody would have seen come true switched level 1 on with the load at a third.
    fine: VoiceCost,
    plain: VoiceCost,
    /// Share of a block that does not depend on the voices (reverb, windchests, keys).
    pub base_load: f64,
    /// Blocks that took longer than they last (each one a likely crackle); with a reserve in the card, those that
    /// found it eaten (`set_reserve`).
    pub late_blocks: u64,
    /// Late blocks that the voices do not explain: the system paused the audio.
    pub stalls: u64,
    /// The last observed block was a stall (or a spike the voices do not explain).
    pub last_was_stall: bool,
    /// Times the level went up because a prediction said the next blocks would not make it.
    pub predictions: u64,
    since_raise: f64,
    calm: f64,
    /// Seconds since the last late block that was not a stall.
    since_late: f64,
    /// Seconds an audible level has done nothing (no voice taken, no release shortened) and no block came late.
    idle: f64,
    /// Idle seconds asked before an audible level is left; seconds since one was left, and since one was climbed to.
    wait: f64,
    since_down: f64,
    since_climb: f64,
    /// Seconds of sound the card holds beyond the block it asks for (0 = none known: a PC's small buffer).
    reserve: f64,
    /// Seconds of that reserve the blocks slower than their length have eaten, given back by the quicker ones.
    debt: f64,
    /// The length of the last block observed, in seconds.
    block_seconds: f64,
    /// The block about to be mixed has the time for the finest filter (`FINEST_LOAD`).
    finest_fits: bool,
}

impl LoadGovernor {
    pub fn new(mode: i32) -> LoadGovernor {
        let mut g = LoadGovernor {
            mode: MODE_EXACT,
            level: 0,
            smoothed_load: 0.0,
            peak_load: 0.0,
            fine: VoiceCost::default(),
            plain: VoiceCost::default(),
            base_load: 0.0,
            late_blocks: 0,
            stalls: 0,
            last_was_stall: false,
            predictions: 0,
            since_raise: f64::MAX,
            calm: 0.0,
            since_late: f64::MAX,
            idle: 0.0,
            wait: CALM_SECONDS,
            since_down: f64::MAX,
            since_climb: f64::MAX,
            reserve: 0.0,
            debt: 0.0,
            block_seconds: 0.0,
            finest_fits: true,
        };
        g.set_mode(mode);
        g
    }

    /// Share of a block one voice costs with the 32 taps (`fine`) or with fewer; 0 until known.
    pub fn load_per_voice(&self, fine: bool) -> f64 {
        match (fine, self.fine.load, self.plain.load) {
            (true, 0.0, plain) => plain * FINE_COST,
            (true, fine, _) => fine,
            (false, fine, 0.0) => fine / FINE_COST,
            (false, _, plain) => plain,
        }
    }

    pub fn mode(&self) -> i32 {
        self.mode
    }

    /// The card holds `seconds` of sound beyond the block it asks for (a phone: 140 ms; 0 = none known). A block slower
    /// than its length then harms nobody until the blocks together have eaten `RESERVE_SHARE` of it: 27 Dec 2026, Galaxy
    /// A13, Passacaglia on the Fourier Azzio: blocks of 22 ms on 20, not one gap, and the level climbed to the audible ones
    /// and stayed there («sembra che riduca la qualità di tanto dopo un po'»). With no reserve every block is judged
    /// against its own length, as ever.
    pub fn set_reserve(&mut self, seconds: f64) {
        self.reserve = if seconds.is_finite() { seconds.max(0.0) } else { 0.0 };
        self.debt = self.debt.min(self.reserve);
    }

    /// Smoothed load above which the level goes up: `HIGH_LOAD`, whose margin is for the blocks the system makes slow;
    /// where the reserve's share holds a whole block that margin is in the card, and only a load near the whole block is high.
    fn high_load(&self) -> f64 {
        if self.block_seconds > 0.0 && self.reserve * RESERVE_SHARE >= self.block_seconds { DANGER_LOAD } else { HIGH_LOAD }
    }

    /// The share of a block's length the reserve still lends to one block.
    fn room(&self) -> f64 {
        if self.block_seconds <= 0.0 {
            return 0.0;
        }
        (self.reserve * RESERVE_SHARE - self.debt).max(0.0) * RESERVE_AT_ONCE / self.block_seconds
    }

    pub fn set_mode(&mut self, mode: i32) {
        self.mode = if mode == MODE_AUTOMATIC || mode == MODE_PERFORMANCE { mode } else { MODE_EXACT };
        self.level = self.level.clamp(self.min_level(), self.max_level());
    }

    fn min_level(&self) -> i32 {
        if self.mode == MODE_PERFORMANCE { 3 } else { 0 }
    }

    fn max_level(&self) -> i32 {
        if self.mode == MODE_EXACT { 0 } else { MAX_LEVEL }
    }

    // What each level means for the engine
    pub fn cap_voices(&self) -> bool {
        self.level >= 2
    }

    pub fn cull_inaudible(&self) -> bool {
        self.level >= 1
    }

    pub fn allow_polyphase(&self) -> bool {
        self.level < 3
    }

    /// The 32-tap interpolation instead of the 16-tap one: always in an exact engine, and in «Automatica» at
    /// level 0, so the first thing given back under load is the one nobody hears (user, 8 Dec 2026: «metti fine
    /// dentro automatico»).
    pub fn fine_filter(&self) -> bool {
        self.mode == MODE_EXACT || (self.mode == MODE_AUTOMATIC && self.level == 0)
    }

    /// The interpolation of the next block (`Voice::polyphase`) when the settings allow up to `allowed`.
    pub fn polyphase(&self, allowed: i32) -> i32 {
        if allowed <= 0 || !self.allow_polyphase() {
            0
        } else if allowed >= 3 && self.fine_filter() && (self.mode == MODE_EXACT || self.finest_fits) {
            3
        } else if allowed >= 2 && self.fine_filter() {
            2
        } else {
            1
        }
    }

    /// Longest a release may sound, in ms; 0 = as long as recorded.
    pub fn release_limit_ms(&self) -> i32 {
        match self.level {
            4.. => 400,
            3 => 1000,
            2 => 2000,
            _ => 0,
        }
    }

    /// Before a block: `voices` will be mixed (the notes just pressed included). Returns how many the budget allows
    /// (i32::MAX = no limit) and raises the level when the prediction says this block would be in danger.
    pub fn voice_budget(&mut self, voices: i32) -> i32 {
        if self.mode == MODE_EXACT {
            return NO_LIMIT;
        }
        let known = self.load_per_voice(false) > 0.0;
        if known {
            let finest = self.base_load + voices as f64 * self.load_per_voice(true) * FINEST_COST;
            self.finest_fits = finest <= if self.finest_fits { FINEST_LOAD } else { FINEST_BACK };
            let predicted = self.base_load + voices as f64 * self.load_per_voice(self.fine_filter());
            if predicted > DANGER_LOAD && self.level == 0 {
                self.level = 1;
                self.predictions += 1;
                self.since_raise = 0.0;
                self.calm = 0.0;
            }
        }
        if !self.cap_voices() || !known {
            return NO_LIMIT;
        }
        let target = match self.level {
            2 => TARGET_LOAD + 0.1,
            4.. => TARGET_LOAD - 0.1,
            _ => TARGET_LOAD,
        };
        Self::voices_for(target - self.base_load, self.load_per_voice(false))
    }

    fn voices_for(load: f64, per_voice: f64) -> i32 {
        (load / per_voice).clamp(MIN_VOICE_BUDGET as f64, (i32::MAX / 2) as f64) as i32
    }

    /// Voices this PC mixes in a block before the block comes late, whatever they are (the tails already fading out
    /// for the budget included: they cost as much until they end); i32::MAX while unknown or at level 0.
    /// 14 Nov 2026: a full-organ chord change on a big organ (770 pipes: as many attacks fading, releases rising and
    /// new attacks) went past 3000 voices where 8 cores mix 2000 at 63 %, and every change was a late block while the
    /// tails taken by the budget took their 60 ms to go.
    /// At level 1 the limit is `DANGER_LOAD`, the very forecast that switches the level on: only the voices that
    /// would make this block late go (18 Nov 2026, NEOCLASSIC with three real microphones at home: four late blocks
    /// at about 2000 voices, 101-105 %, all at level 1, where nothing held the voices and the level only went up
    /// after the click). Under that the level stays inaudible, as since 24 Oct 2026.
    /// `spent`: share of the block already gone before the mix (the keys and the voices they started: a full-organ
    /// chord change takes a tenth of a block, at times most of it).
    pub fn voice_limit(&self, spent: f64) -> i32 {
        let per_voice = self.load_per_voice(false);
        if self.level < 1 || per_voice <= 0.0 {
            return NO_LIMIT;
        }
        let load = if self.cap_voices() { LIMIT_LOAD } else { DANGER_LOAD };
        Self::voices_for(load + self.room() - spent.max(0.0) - self.base_load, per_voice)
    }

    /// After a block. `load`: its render time divided by its duration (1 = exactly on time); `voices`: those mixed
    /// in it; `fine`: it was mixed with the 32-tap filter.
    pub fn observe(&mut self, mut load: f64, voices: i32, block_seconds: f64, fine: bool) {
        if load.is_nan() || load < 0.0 || block_seconds <= 0.0 {
            return;
        }
        // Late = the card is left short: slower than its length, and the reserve (when there is one) eaten that far
        let debt = self.debt + (load - 1.0) * block_seconds;
        let mut late = load > 1.0 && debt > self.reserve * RESERVE_SHARE;
        self.debt = debt.clamp(0.0, self.reserve);
        self.block_seconds = block_seconds;
        if late {
            self.late_blocks += 1;
        }
        let per_voice = self.load_per_voice(fine);
        let expected = if per_voice > 0.0 { self.base_load + voices as f64 * per_voice } else { f64::NAN };
        self.last_was_stall = load > DANGER_LOAD && expected < 0.5 && load > 2.0 * expected + 0.25;
        if self.last_was_stall {
            // A pause of the system: one step down is all that can help (less work left when the CPU comes back)
            if late {
                self.stalls += 1;
                if self.level == 0 && self.max_level() > 0 {
                    self.raise(1, self.max_level());
                }
            }
            load = expected;
        } else {
            self.learn(load, voices, block_seconds, fine);
        }

        let alpha = 1.0 - (-block_seconds / SMOOTH_SECONDS).exp();
        self.smoothed_load += (load - self.smoothed_load) * alpha;
        self.peak_load = load.max(self.peak_load * 0.5f64.powf(block_seconds / PEAK_HALF_LIFE_SECONDS));
        self.since_raise += block_seconds;
        late &= load > 1.0;

        // Until the cost of a voice is known a late block cannot be blamed on the voices: level 1 at most
        let max = if self.load_per_voice(fine) > 0.0 { self.max_level() } else { self.max_level().min(1) };
        // Late although its voices were forecast in time: alone it never leads to an audible level, nor from one to the
        // next (a hiccup of the system at level 2 is no more the organ's fault than at level 1)
        let hiccup = expected <= DANGER_LOAD && self.since_late > AGAIN_SECONDS;
        self.since_late = if late { 0.0 } else { self.since_late + block_seconds };
        self.since_down += block_seconds;
        self.since_climb += block_seconds;
        self.idle = if late { 0.0 } else { self.idle + block_seconds };
        if late && self.since_raise >= LATE_COOLDOWN_SECONDS && self.level < if hiccup { max.min(1) } else { max } {
            self.raise(if load > 1.5 && !hiccup { 2 } else { 1 }, max);
        } else if self.smoothed_load > self.high_load() && self.since_raise >= RAISE_COOLDOWN_SECONDS && self.level < max {
            self.raise(1, max);
        } else if self.peak_load > DANGER_LOAD && self.level == 0 && max > 0 {
            // A single spiky block only earns the inaudible level: cutting audible tails for it was heard as pumping
            self.raise(1, max);
        }

        if self.smoothed_load < CALM_LOAD && self.peak_load < CALM_PEAK {
            self.calm += block_seconds;
        } else {
            self.calm = 0.0;
        }
        // Far below the threshold the way back is twice as quick
        let calm_needed = if self.smoothed_load < CALM_LOAD / 2.0 { CALM_SECONDS / 2.0 } else { CALM_SECONDS };
        // An audible level whose budget aims at 70-80 % of the block may never see `CALM_LOAD`: it is left when it has had
        // nothing to do
        if self.since_climb >= FORGIVE_SECONDS {
            self.wait = CALM_SECONDS;
        }
        let audible = self.level >= 2;
        if (self.calm >= calm_needed || audible && self.idle >= self.wait) && self.level > self.min_level() {
            self.level -= 1;
            self.calm = 0.0;
            self.idle = 0.0;
            if audible {
                self.since_down = 0.0;
            }
        }
        self.level = self.level.max(self.min_level());
    }

    /// The level has just taken a voice or shortened a release.
    pub fn acted(&mut self) {
        self.idle = 0.0;
    }

    fn raise(&mut self, steps: i32, max: i32) {
        self.level = max.min(self.level + steps);
        self.since_raise = 0.0;
        self.calm = 0.0;
        if self.level >= 2 {
            if self.since_down < SOON_SECONDS {
                self.wait = (self.wait * 2.0).min(LONGEST_WAIT);
                self.since_down = f64::MAX; // once for each time it was left
            }
            self.since_climb = 0.0;
            self.idle = 0.0;
        }
    }

    /// The cost model: the base from nearly silent blocks, the cost of a voice from busy ones.
    fn learn(&mut self, load: f64, voices: i32, block_seconds: f64, fine: bool) {
        let alpha = 1.0 - (-block_seconds).exp();
        if voices < 8 {
            self.base_load += (load.min(0.5) - self.base_load) * alpha;
            return;
        }
        if voices < 32 {
            return;
        }
        let per_voice = (load - self.base_load).max(0.0) / voices as f64;
        let guess = self.load_per_voice(fine);
        let cost = if fine { &mut self.fine } else { &mut self.plain };
        // The other filter is known: from the guess, corrected as ever, not from the first blocks alone. The change of
        // filter comes when the PC is short of time, and a cost taken too low there is a late block
        if cost.load == 0.0 && guess > 0.0 {
            (cost.load, cost.seeded) = (guess, cost.seed.len());
        }
        cost.learn(per_voice, alpha);
    }
}

/// An inaudible voice fades out over this many ms: fast enough to free the CPU, slow enough not to click.
const STEAL_FADE_MS: i64 = 8;
/// An audible release tail taken by the voice budget fades over this many ms: a damp, not a chop (8 ms on hundreds
/// of tails at once was heard as the chord going hollow).
const BUDGET_FADE_MS: i64 = 60;
/// A release that outlived the governor's limit fades over this many ms (a quick, natural-sounding damp).
const SHORTEN_FADE_MS: i64 = 150;
/// A release this far below the loudest sound of the last half second is inaudible: -70 dB.
const INAUDIBLE_RATIO: f32 = 3.16e-4;
/// Hurried, the attacks on their way out come after every release: they are short anyway.
const AFTER_RELEASES: i64 = i64::MAX / 2;

/// The governor with what it needs of the engine it governs.
pub(crate) struct Governing {
    pub(crate) governor: LoadGovernor,
    /// Peak of the voices' mix, held and decaying over about half a second.
    mix_peak_held: f32,
    /// The voices that may go, oldest first (frame they started at, slot): room for every voice, never grown.
    order: Vec<(i64, u32)>,
    /// Tests: the load the governor is told for every block instead of the measured one.
    test_load: Option<f64>,
}

/// What a voice costs the mixing, in voices on a sample: 1 for a sample, more for a synthetic pipe with many harmonics.
pub(crate) fn weight(v: &Voice) -> i32 {
    // SAFETY: the table of a synthetic voice lives as long as its pipe
    if v.synth.is_null() || v.synth_table.is_null() { 1 } else { unsafe { (*v.synth_table).weight() } }
}

/// To silence over `frames` frames from where it is, unless it is already going faster.
fn fade_out(v: &mut Voice, frames: i64) {
    let wanted = -v.fade / frames.max(1) as f32;
    if !(v.fade_delta < wanted) {
        v.fade_delta = wanted;
    }
}

impl Governing {
    pub(crate) fn new(max_voices: usize) -> Governing {
        Governing { governor: LoadGovernor::new(MODE_EXACT), mix_peak_held: 0.0, order: Vec::with_capacity(max_voices), test_load: None }
    }

    /// What a plan says: the quality asked for and, in tests, the load to believe.
    pub(crate) fn set(&mut self, quality: i32, test_load: Option<f64>) {
        if quality != self.governor.mode() {
            self.governor.set_mode(quality);
        }
        self.test_load = test_load;
    }

    /// The share of the block gone so far, as the governor is to count it (nothing when its load is made up).
    pub(crate) fn spent(&self, measured: f64) -> f64 {
        if self.test_load.is_some() { 0.0 } else { measured }
    }
}

impl Audio {
    fn frames_of(&self, ms: i64) -> i64 {
        ms * self.rate as i64 / 1000
    }

    /// How many notes may start in a block: the voices the PC mixes in a block (`voice_limit`) less the notes held
    /// and half of what is on its way out (the tails and the attacks left, which `hurry_oldest` ends within the
    /// block). i32::MAX when there is no limit (an exact engine, cost of a voice unknown, level 0). 14 Nov 2026: with
    /// every tail gone, the block of a full-organ chord change was still late, 770 new attacks beside the 770
    /// leaving. The notes beyond it are held back, in the order of the keys and for 12 ms at most (`take_keys`).
    pub(crate) fn start_room(&self) -> i32 {
        let g = &self.governing.governor;
        if g.mode() == MODE_EXACT {
            return NO_LIMIT;
        }
        let limit = g.voice_limit(0.0);
        if limit == NO_LIMIT {
            return NO_LIMIT;
        }
        let (mut held, mut leaving) = (0, 0);
        for s in 0..self.high {
            if !self.alive[s] {
                continue;
            }
            let v = &self.slots[s];
            if v.is_release == 0 && v.fade_delta >= 0.0 { held += weight(v) } else { leaving += weight(v) }
        }
        MIN_VOICE_BUDGET.max(limit / 4).max(limit - held - leaving / 2)
    }

    /// The voice at `s` starts in this block.
    pub(crate) fn starts_now(&self, s: usize) -> bool {
        self.slots[s].start_frame == self.out.frames_total as i64
    }

    /// Before mixing: voice budget, release limit, inaudible releases, with the notes of this block already started.
    /// `spent`: the share of the block gone so far.
    pub(crate) fn govern(&mut self, frames: usize, spent: f64) {
        if self.governing.governor.mode() == MODE_EXACT {
            return;
        }
        let (mut mixable, mut active, mut fresh) = (0, 0, 0);
        for s in 0..self.high {
            if !self.alive[s] {
                continue;
            }
            let w = weight(&self.slots[s]);
            active += w;
            if self.slots[s].stolen == 0 {
                mixable += w;
            }
            if self.starts_now(s) {
                fresh += w;
            }
        }
        let extra = fresh_extra(fresh, active);
        mixable += extra;
        active += extra;
        let budget = self.governing.governor.voice_budget(mixable);
        if mixable > budget {
            self.governing.governor.acted();
            self.steal_oldest(mixable - budget);
        }
        let limit = self.governing.governor.voice_limit(self.governing.spent(spent));
        if active > limit {
            self.governing.governor.acted();
            self.hurry_oldest(active - limit, frames);
        }
        let limit_ms = self.governing.governor.release_limit_ms();
        if limit_ms > 0 {
            self.shorten_releases(limit_ms);
        }
        if self.governing.governor.cull_inaudible() {
            self.cull_inaudible();
        }
    }

    /// The voices that may go, oldest first: for the budget the releases and the attacks fading after key up not
    /// taken yet; `hurried`, every release (those already fading for the budget too) and, after all of them, the
    /// attacks fading after key up.
    fn oldest_first(&self, hurried: bool, order: &mut Vec<(i64, u32)>) {
        order.clear();
        for s in 0..self.high.min(order.capacity()) {
            if !self.alive[s] {
                continue;
            }
            let v = &self.slots[s];
            let release = v.is_release != 0;
            let leaving_attack = !release && v.fade_delta < 0.0;
            if !release && !leaving_attack || !hurried && v.stolen != 0 {
                continue;
            }
            order.push((if hurried && leaving_attack { v.start_frame.saturating_add(AFTER_RELEASES) } else { v.start_frame }, s as u32));
        }
        order.sort_unstable();
    }

    /// Fades out the oldest release tails (and attacks already fading after their key went up) until `excess` voices
    /// are gone. Held notes and new attacks are never stolen.
    fn steal_oldest(&mut self, excess: i32) {
        self.take_oldest(excess, false, self.frames_of(BUDGET_FADE_MS));
    }

    /// The `excess` oldest voices that may go (`oldest_first`) fade out over `fade` frames.
    fn take_oldest(&mut self, excess: i32, hurried: bool, fade: i64) {
        let mut order = std::mem::take(&mut self.governing.order);
        self.oldest_first(hurried, &mut order);
        for (_, s) in order.iter().take(excess.max(0) as usize) {
            if self.slots[*s as usize].stolen == 0 {
                self.taken_for_time += 1;
            }
            self.steal(*s as usize, fade);
        }
        self.governing.order = order;
    }

    /// More voices than the block can mix in time: the oldest release tails (those already fading for the budget
    /// too) end within this block, over half of it and 8 ms at most. Under that many voices a tail that old is
    /// covered by what has just started; a late block is a crackle over everything.
    /// When every tail is gone and the voices are still too many, the attacks fading after key up go the same way
    /// (14 Nov 2026, Skinner at home, full-organ chords every 250 ms: 4.7 % of the blocks late, two at every chord
    /// change. The 770 attacks of the chord left went on for their whole crossfade beside the 770 new ones, twice
    /// what the PC mixes in a block). Notes held and attacks just started are never touched.
    fn hurry_oldest(&mut self, excess: i32, frames: usize) {
        self.take_oldest(excess, true, (frames as i64 / 2).clamp(32, self.frames_of(STEAL_FADE_MS).max(32)));
    }

    /// The voice goes, to silence over `fade` frames; counted once however many times it is asked to hurry.
    fn steal(&mut self, s: usize, fade: i64) {
        if self.slots[s].stolen == 0 {
            self.out.stolen += 1;
        }
        // A release that has not started rising yet is silent: it simply goes (a fade from 0 would never end)
        if self.slots[s].fade <= 0.0 {
            self.stop(s);
            return;
        }
        self.slots[s].stolen = 1;
        fade_out(&mut self.slots[s], fade);
    }

    /// Releases older than the governor's limit fade out quickly instead of ringing on.
    fn shorten_releases(&mut self, limit_ms: i32) {
        let (limit, fade) = (self.frames_of(limit_ms as i64), self.frames_of(SHORTEN_FADE_MS).max(1));
        let now = self.out.frames_total as i64;
        for s in 0..self.high {
            let v = &mut self.slots[s];
            if !self.alive[s] || v.is_release == 0 || v.stolen != 0 || now - v.start_frame < limit {
                continue;
            }
            // The second, slower ramp: unless it is already going faster
            let wanted = -v.decay / fade as f32;
            if v.decay_delta > wanted {
                v.decay_delta = wanted;
                self.governing.governor.acted();
            }
        }
    }

    /// Releases far below everything else sounding (-70 dB) cost as much as loud ones: they go. Only after their
    /// first 300 ms, so a release still rising from its crossfade is never mistaken for one.
    fn cull_inaudible(&mut self) {
        let threshold = (self.governing.mix_peak_held * INAUDIBLE_RATIO).max(3e-6);
        let (young, fade) = (3 * self.rate as i64 / 10, self.frames_of(STEAL_FADE_MS));
        let now = self.out.frames_total as i64;
        for s in 0..self.high {
            let v = &self.slots[s];
            if self.alive[s] && v.is_release != 0 && v.stolen == 0 && v.last_peak < threshold && now - v.start_frame >= young {
                self.steal(s, fade);
            }
        }
    }

    /// After the block: the governor learns how long it took, and what it says goes with what is published.
    /// `load`: the measured share of the block; `voices`: those mixed, each for what it costs; `polyphase`: the
    /// interpolation the block was mixed with.
    pub(crate) fn governed(&mut self, load: f64, voices: i32, frames: usize, mix_peak: f32, polyphase: i32) {
        let seconds = frames as f64 / self.rate.max(1) as f64;
        let g = &mut self.governing;
        g.mix_peak_held = mix_peak.max(g.mix_peak_held * 0.5f64.powf(seconds / 0.5) as f32);
        // A block mixed with the finest filter teaches the cost of the 32 taps: each voice counted for what it cost more
        let voices = if polyphase == 3 { (voices as f64 * FINEST_COST) as i32 } else { voices };
        g.governor.observe(g.test_load.unwrap_or(load), voices, seconds, polyphase >= 2);
        let (g, out) = (&g.governor, &mut self.out);
        out.governed_late = g.late_blocks;
        out.stalls = g.stalls;
        out.predictions = g.predictions;
        out.smoothed_load = g.smoothed_load;
        out.peak_load = g.peak_load;
        out.load_per_voice = g.load_per_voice(false);
        out.base_load = g.base_load;
        out.level = g.level;
        out.voice_limit = g.voice_limit(0.0);
        out.stall = g.last_was_stall as i32;
        out.polyphase = polyphase;
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    const BLOCK: f64 = 256.0 / 48000.0; // 5.33 ms

    /// Feeds `seconds` of identical blocks.
    fn feed(g: &mut LoadGovernor, load: f64, voices: i32, seconds: f64) {
        let mut t = 0.0;
        while t < seconds {
            g.observe(load, voices, BLOCK, false);
            t += BLOCK;
        }
    }

    /// A governor that has learnt a voice costs 0.1 % of a block (300 voices = 30 %).
    fn learnt_in(mode: i32) -> LoadGovernor {
        let mut g = LoadGovernor::new(mode);
        feed(&mut g, 0.0, 0, 1.0);
        feed(&mut g, 0.3, 300, 2.0);
        g
    }

    fn learnt() -> LoadGovernor {
        learnt_in(MODE_AUTOMATIC)
    }

    fn between(value: f64, low: f64, high: f64) {
        assert!((low..=high).contains(&value), "{value} not in {low}..{high}");
    }

    #[test]
    fn learns_the_cost_of_a_voice_from_steady_blocks() {
        let mut g = learnt();
        between(g.load_per_voice(false), 0.00095, 0.00105);
        assert_eq!(g.level, 0);
        assert_eq!(g.voice_budget(300), NO_LIMIT);
    }

    #[test]
    fn automatic_uses_the_fine_filter_only_at_full_quality() {
        // 8 Dec 2026: the 32 taps at level 0; the first step under load gives them back before anything audible
        let mut g = learnt();
        assert_eq!(g.level, 0);
        assert!(g.fine_filter());
        assert_eq!(g.polyphase(2), 2);
        assert_eq!(g.polyphase(1), 1);
        feed(&mut g, 1.2, 1200, 0.02);
        assert!(g.level >= 1);
        assert!(!g.fine_filter());
        assert_eq!(g.polyphase(2), 1);
        assert!(LoadGovernor::new(MODE_EXACT).fine_filter());
        assert!(!LoadGovernor::new(MODE_PERFORMANCE).fine_filter());
        assert_eq!(LoadGovernor::new(MODE_PERFORMANCE).polyphase(2), 0);
        assert_eq!(LoadGovernor::new(MODE_EXACT).polyphase(0), 0);
        assert_eq!(LoadGovernor::new(MODE_EXACT).polyphase(3), 3);
        assert_eq!(LoadGovernor::new(MODE_PERFORMANCE).polyphase(3), 0);
    }

    #[test]
    fn the_finest_filter_only_while_the_block_has_time_to_spare() {
        // A voice costs 0.1 % of a block with 16 taps: 0.135 % with 32, 0.351 % with the finest
        let mut g = learnt();
        g.voice_budget(100);
        assert_eq!(g.polyphase(3), 3);
        assert_eq!(g.polyphase(2), 2);
        // 250 voices would take 88 % of the block with it: the 32 taps, and no level goes up for that
        g.voice_budget(250);
        assert_eq!(g.polyphase(3), 2);
        assert_eq!(g.level, 0);
        // Back only well under the line (120 voices = 42 %: not yet; 90 = 32 %)
        g.voice_budget(120);
        assert_eq!(g.polyphase(3), 2);
        g.voice_budget(90);
        assert_eq!(g.polyphase(3), 3);
        // At any level above 0 the filter is that of «Automatica»
        g.level = 1;
        assert_eq!(g.polyphase(3), 1);
    }

    #[test]
    fn blocks_mixed_with_the_fine_filter_teach_the_cost_in_16_tap_units() {
        let mut g = LoadGovernor::new(MODE_AUTOMATIC);
        for _ in 0..188 {
            g.observe(0.0, 0, BLOCK, true);
        }
        for _ in 0..376 {
            g.observe(0.3 * FINE_COST, 300, BLOCK, true);
        }
        between(g.load_per_voice(false), 0.00095, 0.00105);
        // A forecast at level 0 counts the fine filter: 600 voices = 60 % with 16 taps, 81 % with 32: still safe;
        // 700 = 94.5 %: the inaudible level, which also drops the fine filter
        assert_eq!(g.voice_budget(600), NO_LIMIT);
        assert_eq!(g.level, 0);
        g.voice_budget(700);
        assert_eq!(g.level, 1);
        assert!(!g.fine_filter());
    }

    #[test]
    fn a_spike_at_full_quality_is_forgotten_and_raises_nothing() {
        // 26 Dec 2026, Giubiasco: spikes in fine blocks raised the only figure for good, and level 1 came on at a load of 30 %
        let mut g = LoadGovernor::new(MODE_AUTOMATIC);
        feed(&mut g, 0.0, 0, 1.0);
        for _ in 0..400 {
            g.observe(0.3, 500, BLOCK, true);
        }
        let steady = g.load_per_voice(true);
        for _ in 0..40 {
            g.observe(0.75, 500, BLOCK, true); // under the danger line, two and a half times what the voices cost
            for _ in 0..180 {
                assert_eq!(g.voice_budget(500), NO_LIMIT);
                g.observe(0.3, 500, BLOCK, true);
            }
        }
        assert_eq!((g.level, g.predictions), (0, 0));
        between(g.load_per_voice(true), steady, steady * 1.05);
    }

    #[test]
    fn each_filter_learns_its_own_cost() {
        // Buckeburg, 8 Dec 2026: the 32 taps only x1.1 there; dividing by 1.35 taught the 16 taps a cost too low
        let mut g = learnt();
        for _ in 0..800 {
            g.observe(0.33, 300, BLOCK, true);
        }
        between(g.load_per_voice(true), 0.00105, 0.00115);
        between(g.load_per_voice(false), 0.00095, 0.00105);
    }

    #[test]
    fn the_first_busy_blocks_do_not_seed_the_model_with_their_one_time_cost() {
        let mut g = LoadGovernor::new(MODE_AUTOMATIC);
        g.observe(3.0, 180, BLOCK, false); // threads started, memory touched: 17x the real cost
        feed(&mut g, 0.18, 180, 0.5);
        between(g.load_per_voice(false), 0.0009, 0.0011);
    }

    #[test]
    fn the_voice_limit_is_what_a_block_can_mix_less_what_the_block_has_already_spent() {
        // 14 Nov 2026: the tails taken by the budget fade over 60 ms and cost as much meanwhile; past this limit the
        // oldest end within the block. A voice costs 0.1 % here.
        let mut g = learnt();
        assert_eq!(g.voice_limit(0.0), NO_LIMIT); // no limit while the governor cuts nothing audible
        feed(&mut g, 1.2, 1200, 0.2); // late blocks: the audible levels
        assert!(g.cap_voices());
        let per_voice = g.load_per_voice(false);
        between(g.voice_limit(0.0) as f64, (0.80 / per_voice).floor(), (0.86 / per_voice).floor());
        assert!(g.voice_limit(0.0) > g.voice_budget(1200), "above the budget: it takes only what the budget was too late for");
        // A chord change that took a quarter of the block before the mix leaves room for that many fewer voices
        between((g.voice_limit(0.0) - g.voice_limit(0.25)) as f64, (0.24 / per_voice).floor(), (0.26 / per_voice).floor());
        assert_eq!(g.voice_limit(5.0), MIN_VOICE_BUDGET);
        assert_eq!(LoadGovernor::new(MODE_EXACT).voice_limit(0.0), NO_LIMIT);
    }

    #[test]
    fn a_big_chord_is_budgeted_before_it_is_rendered() {
        let mut g = learnt();
        // 1200 voices would take 120 % of the block: the prediction acts before any late block, but only with the
        // inaudible level (no audible tail is cut for a prediction)
        let budget = g.voice_budget(1200);
        assert_eq!(g.level, 1);
        assert_eq!(g.predictions, 1);
        assert_eq!(g.late_blocks, 0);
        assert_eq!(budget, NO_LIMIT);
        assert!(g.cull_inaudible());
    }

    #[test]
    fn at_the_inaudible_level_only_the_voices_of_a_block_forecast_late_go() {
        // 18 Nov 2026, NEOCLASSIC with three real microphones: late blocks at 2000 voices with the level at 1
        let mut g = learnt();
        g.voice_budget(1200);
        assert_eq!(g.level, 1);
        between(g.voice_limit(0.0) as f64, (0.88 / g.load_per_voice(false)).floor(), (0.91 / g.load_per_voice(false)).floor());
        assert!(g.voice_limit(0.0) > 800, "under the 90 % forecast level 1 takes nothing that is heard");
    }

    #[test]
    fn single_near_misses_only_drop_what_nobody_hears() {
        // Home test 24 Oct 2026: spiky blocks at a 40 % average load kept cutting audible tails, the chords pumped
        let mut g = learnt();
        for _ in 0..5 {
            g.observe(0.95, 400, BLOCK, false);
            feed(&mut g, 0.4, 400, 0.12);
        }
        assert_eq!(g.level, 1);
        assert!(!g.cap_voices());
        assert_eq!(g.release_limit_ms(), 0);
    }

    #[test]
    fn real_late_blocks_still_reach_the_audible_levels() {
        let mut g = learnt();
        g.observe(1.2, 1200, BLOCK, false); // late, and the voices explain it: not a stall
        feed(&mut g, 0.7, 700, 0.12);
        g.observe(1.2, 1200, BLOCK, false);
        assert_eq!(g.level, 2);
        assert!(g.cap_voices());
        between(g.voice_budget(1200) as f64, 790.0, 810.0); // level 2 aims at 80 % of the block
    }

    #[test]
    fn a_chord_that_fits_is_left_alone() {
        let mut g = learnt();
        assert_eq!(g.voice_budget(600), NO_LIMIT); // 60 % with 16 taps, 81 % with the fine filter: under the danger line
        assert_eq!(g.level, 0);
        assert!(g.fine_filter());
        // 80 % with 16 taps but 108 % with 32: the fine filter goes (inaudible level), no voice does
        assert_eq!(g.voice_budget(800), NO_LIMIT);
        assert_eq!(g.level, 1);
        assert!(!g.fine_filter());
    }

    #[test]
    fn late_blocks_raise_the_level_one_step_at_a_time_up_to_the_last() {
        let mut g = learnt();
        g.observe(1.1, 1100, BLOCK, false);
        assert_eq!(g.level, 1);
        g.observe(1.1, 1100, BLOCK, false); // inside the cooldown: no second step
        assert_eq!(g.level, 1);
        feed(&mut g, 1.1, 1100, 1.0);
        assert_eq!(g.level, MAX_LEVEL);
        assert!(g.late_blocks > 100);
    }

    #[test]
    fn a_much_late_block_jumps_two_levels() {
        let mut g = learnt();
        g.observe(1.6, 1600, BLOCK, false);
        assert_eq!(g.level, 2);
    }

    #[test]
    fn a_near_miss_raises_the_level_without_any_late_block() {
        let mut g = learnt();
        g.observe(0.95, 950, BLOCK, false);
        assert_eq!(g.level, 1);
        assert_eq!(g.late_blocks, 0);
    }

    #[test]
    fn comes_back_one_level_after_calm_seconds_and_not_before() {
        let mut g = learnt();
        feed(&mut g, 1.1, 1100, 0.5);
        assert_eq!(g.level, MAX_LEVEL);
        feed(&mut g, 0.4, 400, 1.5); // calm, but not long enough (the peak decays first)
        assert_eq!(g.level, MAX_LEVEL);
        feed(&mut g, 0.4, 400, 1.5);
        assert_eq!(g.level, MAX_LEVEL - 1);
        feed(&mut g, 0.4, 400, 6.5);
        assert_eq!(g.level, 0);
    }

    #[test]
    fn an_audible_level_that_works_is_held_and_one_that_does_nothing_is_left() {
        let mut g = learnt();
        feed(&mut g, 1.1, 1100, 0.2);
        let level = g.level;
        assert!(level >= 2);
        for _ in 0..2000 {
            g.acted();
            g.observe(0.65, 650, BLOCK, false);
        }
        assert_eq!(g.level, level);
        feed(&mut g, 0.65, 650, 2.2);
        assert_eq!(g.level, level - 1);
        feed(&mut g, 0.65, 650, 10.0);
        assert_eq!(g.level, 1, "65 % is not calm: the inaudible level stays");
    }

    #[test]
    fn one_late_block_the_voices_do_not_explain_never_leads_to_an_audible_level() {
        let mut g = learnt();
        g.voice_budget(1200);
        assert_eq!(g.level, 1);
        feed(&mut g, 0.6, 600, 1.0);
        let late = g.late_blocks;
        g.observe(1.05, 600, BLOCK, false);
        feed(&mut g, 0.6, 600, 1.0);
        assert_eq!((g.level, g.late_blocks), (1, late + 1));
        // Two close together do
        g.observe(1.05, 600, BLOCK, false);
        feed(&mut g, 0.6, 600, 0.3);
        g.observe(1.05, 600, BLOCK, false);
        assert_eq!(g.level, 2);
        // At an audible level too: one alone leaves it where it is, two close together climb
        feed(&mut g, 0.6, 600, 1.0);
        g.observe(1.05, 600, BLOCK, false);
        assert_eq!(g.level, 2);
        feed(&mut g, 0.6, 600, 0.3);
        g.observe(1.05, 600, BLOCK, false);
        assert_eq!(g.level, 3);
        // And one the voices explain, at once
        let mut g = learnt();
        g.voice_budget(1200);
        feed(&mut g, 0.6, 600, 0.2);
        g.observe(1.02, 950, BLOCK, false);
        assert_eq!(g.level, 2);
    }

    #[test]
    fn climbing_again_soon_doubles_the_wait() {
        let mut g = learnt();
        let climb = |g: &mut LoadGovernor| {
            g.observe(1.05, 600, BLOCK, false);
            feed(g, 0.6, 600, 0.1);
            g.observe(1.05, 600, BLOCK, false);
        };
        let left_after = |g: &mut LoadGovernor| {
            let mut t = 0.0;
            while g.level >= 2 && t < 100.0 {
                g.observe(0.6, 600, BLOCK, false);
                t += BLOCK;
            }
            t
        };
        g.voice_budget(1200);
        climb(&mut g);
        assert_eq!(g.level, 2);
        between(left_after(&mut g), 1.9, 2.1);
        feed(&mut g, 0.6, 600, 3.0);
        climb(&mut g);
        between(left_after(&mut g), 3.9, 4.1);
        feed(&mut g, 0.6, 600, 70.0);
        climb(&mut g);
        between(left_after(&mut g), 1.9, 2.1);
    }

    #[test]
    fn very_low_load_comes_back_twice_as_fast() {
        let mut g = learnt();
        feed(&mut g, 1.1, 1100, 0.5);
        feed(&mut g, 0.1, 100, 1.5);
        assert!(g.level < MAX_LEVEL, "level {}", g.level);
    }

    #[test]
    fn a_stall_the_voices_do_not_explain_is_counted_but_does_not_strip_the_organ() {
        let mut g = learnt();
        let per_voice = g.load_per_voice(false);
        for _ in 0..20 {
            g.observe(3.0, 100, BLOCK, false); // 100 voices cost 10 %: a 300 % block is Windows, not the organ
            feed(&mut g, 0.1, 100, 0.2);
        }
        assert_eq!(g.stalls, 20);
        assert_eq!(g.late_blocks, 20);
        assert!(g.level <= 1, "level {}", g.level);
        between(g.load_per_voice(false), per_voice * 0.9, per_voice * 1.1);
    }

    #[test]
    fn without_a_cost_model_a_late_block_raises_to_level_one_at_most() {
        let mut g = LoadGovernor::new(MODE_AUTOMATIC);
        feed(&mut g, 1.5, 0, 0.5); // late with no voices: nothing to learn from
        assert_eq!(g.level, 1);
    }

    #[test]
    fn the_budget_never_goes_below_the_minimum() {
        let mut g = LoadGovernor::new(MODE_AUTOMATIC);
        feed(&mut g, 0.0, 0, 1.0);
        feed(&mut g, 0.95, 40, 1.0); // every voice costs 2.4 % of the block
        feed(&mut g, 1.2, 50, 1.0);
        assert_eq!(g.voice_budget(50), MIN_VOICE_BUDGET);
    }

    #[test]
    fn an_exact_engine_never_reduces_but_still_counts_late_blocks() {
        let mut g = learnt_in(MODE_EXACT);
        feed(&mut g, 1.5, 1500, 2.0);
        assert_eq!(g.level, 0);
        assert_eq!(g.voice_budget(5000), NO_LIMIT);
        assert!(g.late_blocks > 300);
        assert!(g.allow_polyphase());
        assert_eq!(g.release_limit_ms(), 0);
    }

    #[test]
    fn performance_starts_from_the_cheap_settings_and_never_goes_above_them() {
        let mut g = learnt_in(MODE_PERFORMANCE);
        assert_eq!(g.level, 3);
        assert!(!g.allow_polyphase());
        assert_eq!(g.release_limit_ms(), 1000);
        feed(&mut g, 0.05, 50, 20.0);
        assert_eq!(g.level, 3);
    }

    #[test]
    fn switching_to_exact_restores_full_quality_at_once() {
        let mut g = learnt();
        feed(&mut g, 1.1, 1100, 1.0);
        g.set_mode(MODE_EXACT);
        assert_eq!(g.level, 0);
    }

    #[test]
    fn each_level_costs_less_than_the_one_before() {
        for (level, release_ms, polyphase) in [(0, 0, true), (1, 0, true), (2, 2000, true), (3, 1000, false), (4, 400, false)] {
            let mut g = learnt();
            // Reach the level: each late block the voices explain, after the cooldown, is one step
            for _ in 0..level {
                g.observe(1.2, 1200, BLOCK, false);
                feed(&mut g, 0.7, 700, 0.12);
            }
            assert_eq!(g.level, level);
            assert_eq!(g.release_limit_ms(), release_ms);
            assert_eq!(g.allow_polyphase(), polyphase);
            assert_eq!(g.cap_voices(), level >= 2);
        }
    }

    #[test]
    fn a_synthetic_voice_weighs_by_its_harmonics() {
        use crate::synth::PipeTable;
        assert_eq!(PipeTable::weight_of(18, 2), 1);
        assert_eq!(PipeTable::weight_of(150, 2), 2);
        assert!(PipeTable::weight_of(600, 2) > PipeTable::weight_of(150, 2));
    }

    #[test]
    fn nonsense_timings_are_ignored() {
        let mut g = learnt();
        g.observe(f64::NAN, 100, BLOCK, false);
        g.observe(-1.0, 100, BLOCK, false);
        g.observe(0.5, 100, 0.0, false);
        assert_eq!(g.level, 0);
        assert_eq!(g.late_blocks, 0);
    }

    const PHONE_BLOCK: f64 = 960.0 / 48000.0; // 20 ms
    /// What a phone's card holds beyond the block it asks for: 160 ms less that block.
    const PHONE_RESERVE: f64 = 0.14;

    /// A phone that has learnt a voice costs 0.5 % of its block (100 voices = 50 %), with `reserve` seconds in the card.
    fn phone(reserve: f64) -> LoadGovernor {
        let mut g = LoadGovernor::new(MODE_AUTOMATIC);
        g.set_reserve(reserve);
        for _ in 0..50 {
            g.observe(0.0, 0, PHONE_BLOCK, false);
        }
        for _ in 0..100 {
            g.observe(0.5, 100, PHONE_BLOCK, false);
        }
        g
    }

    /// The Passacaglia on the phone: blocks at 60 %, and now and then one at 110 % that its voices explain.
    fn a_few_slow_blocks(g: &mut LoadGovernor) {
        for _ in 0..3 {
            g.voice_budget(220);
            g.observe(1.1, 220, PHONE_BLOCK, false);
            for _ in 0..5 {
                g.observe(0.6, 120, PHONE_BLOCK, false);
            }
        }
    }

    #[test]
    fn without_a_reserve_a_few_slow_blocks_of_a_phone_reach_the_audible_levels() {
        // 27 Dec 2026, Galaxy A13: 11 blocks of 22 ms on 20 in 81 s, not one gap (160 ms in the card), and the sound got poor
        let mut g = phone(0.0);
        a_few_slow_blocks(&mut g);
        assert_eq!(g.late_blocks, 3);
        assert!(g.cap_voices(), "level {}", g.level);
        assert!(g.release_limit_ms() > 0);
    }

    #[test]
    fn with_a_reserve_in_the_card_a_few_slow_blocks_cut_nothing_that_is_heard() {
        let mut g = phone(PHONE_RESERVE);
        a_few_slow_blocks(&mut g);
        assert_eq!(g.late_blocks, 0);
        assert!(!g.cap_voices(), "level {}", g.level);
        assert_eq!(g.release_limit_ms(), 0);
        // the inaudible level may be on (the 16 taps), but it ends no tail for a block that the reserve covers:
        // 300 voices are 150 % of the block
        assert!(g.voice_limit(0.0) > 300, "limit {}", g.voice_limit(0.0));
        // and it holds the level at a load that a small buffer would not bear
        for _ in 0..200 {
            g.observe(0.85, 170, PHONE_BLOCK, false);
        }
        assert!(!g.cap_voices(), "level {}", g.level);
    }

    #[test]
    fn a_reserve_that_is_being_eaten_still_brings_the_audible_levels() {
        let mut g = phone(PHONE_RESERVE);
        // 120 % for good: every block eats 4 ms; past a quarter of the reserve (35 ms) the blocks are late
        let mut blocks = 0;
        while g.late_blocks == 0 && blocks < 100 {
            g.observe(1.2, 240, PHONE_BLOCK, false);
            blocks += 1;
        }
        assert!((8..=10).contains(&blocks), "late after {blocks} blocks");
        for _ in 0..10 {
            g.observe(1.2, 240, PHONE_BLOCK, false);
        }
        assert!(g.cap_voices(), "level {}", g.level);
        // nothing more is lent meanwhile: the limit of a block is the one of a card without a reserve
        let mut bare = phone(0.0);
        for _ in 0..20 {
            bare.observe(1.2, 240, PHONE_BLOCK, false);
        }
        assert!(bare.cap_voices());
        between(g.voice_limit(0.0) as f64, bare.voice_limit(0.0) as f64 * 0.9, bare.voice_limit(0.0) as f64 * 1.1);
        // quick blocks give the reserve back
        for _ in 0..50 {
            g.observe(0.3, 60, PHONE_BLOCK, false);
        }
        g.observe(1.1, 220, PHONE_BLOCK, false);
        let late = g.late_blocks;
        g.observe(1.1, 220, PHONE_BLOCK, false);
        assert_eq!(g.late_blocks, late);
    }

    #[test]
    fn a_small_reserve_counts_for_little() {
        // The phone's quick path for a keyboard: 10 ms beyond blocks of 5; a block at 150 % eats its quarter at once
        let quick = 240.0 / 48000.0;
        let mut g = LoadGovernor::new(MODE_AUTOMATIC);
        g.set_reserve(0.01);
        for _ in 0..400 {
            g.observe(0.5, 100, quick, false);
        }
        g.observe(1.2, 240, quick, false);
        assert_eq!(g.late_blocks, 0);
        g.observe(1.5, 300, quick, false);
        assert_eq!(g.late_blocks, 1);
        assert_eq!(g.high_load(), HIGH_LOAD);
    }
}
