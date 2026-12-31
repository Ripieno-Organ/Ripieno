//! The whole audio block outside .NET (16 Nov 2026). The voices live here for good, and since 10 Dec 2026 they are
//! started and let go here too, from the keys pushed straight into the engine (keys.rs), and governed here
//! (governor.rs), fed there the samples read on demand (demand.rs), and blown there: the wind and the tremulants
//! (wind.rs). The control side (C#: the settings, the decoded tails) hands over a *plan* for every block and reads
//! back what was played.
//! The two sides never wait for each other: when the control side is stopped (a garbage collection) the block goes
//! on with the plan it has - the keys still start their notes, nothing clicks - and the next plan lands a block later.
//!
//! Plan: what is set for every windchest (the gain of its enclosures, its swell box), the gains and the places every voice's
//! targets are worked out from here (`Audio::targets`, BlockTargets in C# before), and one entry for every voice the
//! control side knows and wants sounding, with what it *orders* for it (`PlanEntry`): its decoded tail.
//! A voice it knows and no longer lists stops; one born after what it had seen goes on. Handed over
//! through three buffers (the writer's, the latest committed, the reader's), so a plan is taken whole or not at all.
//! After the voices: the lane of the simulated microphones through its response, tilt, reverb, limiter - the order
//! of the C# engine it was ported from (removed 21 Nov 2026: this is the only one).
//! Surround (6 Dec 2026), the shape of GrandOrgue's audio groups: a voice belongs to a *bus* (a stereo pair: the
//! front microphones, the rear ones), every bus is mixed apart and a matrix of gains in the plan says which channels
//! of the card each side of each bus goes to. Nothing is decided here: the control side fills buses and matrix
//! (SurroundRouting in C#). A stereo block (`block`) has one bus whatever the plan says: exactly as before.

use std::cell::UnsafeCell;
use std::sync::Arc;
use std::sync::atomic::{AtomicBool, AtomicI32, AtomicPtr, AtomicU32, AtomicU64, AtomicUsize, Ordering};
use std::time::Instant;

use crate::governor::{FINE_COST, FINEST_COST, Governing, fresh_extra, weight};
use crate::keys::{KeyEvent, KeyQueue, KeySettings, LANE_NONE, LANE_WANTED, Meta, NetRandom, Organ};
use crate::crew::{CALL_AT, Crew};
use crate::mixer::{Job, Mixer, PHONE, Reserve};
use crate::places::Places;
use crate::post::{Limiter, Tilt};
use crate::reverb::Reverb;
use crate::voice::Voice;
use crate::back::Back;
use crate::wind::{ChestNow, ChestSet, WindSet};
use crate::windlane::{self, WindLane};

/// The biggest block the lanes are sized for; a bigger one is mixed in one lane (never allocates while playing).
const MAX_FRAMES: usize = 16384;
const MAX_CHUNK: usize = 1024;
/// The most places of the simulated stereo the lanes have room for.
pub const MAX_PLACES: usize = 8;
/// The most buses (stereo pairs mixed apart) of a plan, and the most channels of a card.
pub const MAX_BUSES: usize = 4;
pub const MAX_OUT: usize = 8;
const RETIRED: usize = 64;
/// The most lanes of the output (the two plain ones, two for each place, the buses): room for their frames held.
const HELD_LANES: usize = 2 + 2 * MAX_PLACES + MAX_BUSES;
/// The most windchests a plan tells of.
const CHEST_ROOM: usize = 4096;
/// Keys that can wait for a block (the block is not running when they are more).
const KEY_ROOM: usize = 16384;

/// A phase table (ReleaseAlignTable in C#): the largest amplitude, the largest slope, then the start
/// for every slope (2) and amplitude (32) bucket.
pub const ALIGN_INTS: usize = 2 + 2 * 32;

/// A response for a stage (the reverb, or the simulated microphones): when `change` is not the number the stage
/// last saw, `reverb` (null = none) is swapped in with a crossfade. Same layout as NativeStageSet in C#.
/// In `Header::wind_on`: the wind's pitch held still (a library older than 27 Dec 2026 reads the field as «on» and lets it move).
pub const WIND_STILL: i32 = 2;

#[repr(C)]
#[derive(Clone, Copy)]
pub struct StageSet {
    pub reverb: *mut Reverb,
    pub change: u32,
    pub rate: i32,
    pub wet: f32,
    pub dry: f32,
    /// Gains of the half sum and half difference of the channels fed to the response (1, 1 = as it is).
    pub mid: f32,
    pub side: f32,
    /// 1 = the dry signal alone (the A/B switch), gliding.
    pub bypass: i32,
    pub pad: i32,
}

/// Same layout as NativePlanHeader in C#.
#[repr(C)]
#[derive(Clone, Copy)]
pub struct PlanHeader {
    pub seq: u64,
    /// A voice that runs off the end of its sample above this level, and above this share of its own loudest,
    /// ended audibly (`back::EVENT_ABRUPT_END`).
    pub abrupt_floor: f32,
    pub abrupt_ratio: f32,
    pub reverb: StageSet,
    pub mics: StageSet,
    /// The places of the simulated stereo (null = none). Made and freed by the control side, which keeps it for as
    /// long as a plan may name it - as it keeps the arrays below, one number a pipe.
    pub places: *mut Places,
    /// The organist's voicing: gain of each pipe (null = none).
    pub voicing_gain: *const f32,
    /// The place of each pipe in the simulated stereo with the room, 0 = none, else 1 + the place, and its gains
    /// on the two sides (null = no places).
    pub seats_place: *const u8,
    pub seats_left: *const f32,
    pub seats_right: *const f32,
    /// 1 = the pipe feeds the simulated microphones: mixed apart and through `mics` (null = none does).
    pub feed: *const u8,
    /// Tests (`test_load_on` = 1): the load the governor is told for every block instead of the measured one.
    pub test_load: f64,
    /// The settings the keys are taken with.
    pub keys: KeySettings,
    pub count: i32,
    pub threads: i32,
    /// Stereo pairs mixed apart when the block has more than two channels (0 or 1 = one).
    pub buses: i32,
    /// Bit 0 = the wind model is on (wind.rs, `WindSet`); `WIND_STILL` = its pitch is held still.
    pub wind_on: i32,
    /// The bus what `mics` adds goes to (the simulated far microphones behind); 0 = on top of its dry sound.
    pub wet_bus: i32,
    /// 1 = the lanes of the places as they are (the A/B switch), gliding.
    pub places_bypass: i32,
    /// The organ the plan is made for (`Published::epoch`): the windchests of another are not taken.
    pub epoch: u32,
    /// Windchests told (`ripieno_engine_plan_chests`).
    pub chests: i32,
    pub voicing_gain_len: i32,
    pub seats_len: i32,
    pub feed_len: i32,
    /// Ripieno's own blower: its pipe (-1 = none) and what it is multiplied by instead of `noise`.
    pub blower_pipe: i32,
    pub blower_kind: i32,
    /// The best interpolation the settings allow: 2 = 32-tap windowed sinc, 1 = 16-tap, 0 = 4-point Hermite. The
    /// governor says which the block is mixed with (`LoadGovernor::polyphase`).
    pub polyphase: i32,
    pub smooth_loops: i32,
    /// `governor::MODE_*`: 0 = never reduce.
    pub quality: i32,
    pub test_load_on: i32,
    pub pad: i32,
    pub tilt_db: f32,
    /// Master gain times the organ's own.
    pub master: f32,
    pub blower_factor: f32,
    /// Simulated stereo without the room: how far the pipes are spread, 0 = not.
    pub width: f32,
    /// SwellBox.Coefficient at the card's rate.
    pub shade_coefficient: f32,
    /// The diapason in cents: the voices sounding follow it, the new ones start by it.
    pub pitch_cents: f32,
    /// The wind model: how deep the sag (0..1) and what a reservoir supplies without strain.
    pub wind_depth: f32,
    pub wind_capacity: f32,
    /// What the voices of each kind of noise are multiplied by (index = GoNoiseKind; 0 = real pipes).
    pub noise: [f32; 4],
    /// The bus of each microphone of the set.
    pub mic_bus: [i32; 16],
    /// For a block of more than two channels: the gain of every side of every bus into every channel of the card,
    /// channel c from left (k = 2 * bus) or right (2 * bus + 1) at `c * 2 * MAX_BUSES + k`.
    pub matrix: [f32; MAX_OUT * 2 * MAX_BUSES],
}

pub const ORDER_FEED: i32 = 1;

/// A voice the control side has something to give to: its decoded tail. Every other voice lives and ends by
/// itself. Same layout as NativePlanEntry in C#.
#[repr(C)]
#[derive(Clone, Copy)]
pub struct PlanEntry {
    /// ORDER_FEED: where the voice's samples are from now on (its decoded tail), the first at frame `offset`,
    /// readable up to `read_end`.
    pub data: *const i16,
    pub low: *const u8,
    pub slot: i32,
    /// Which voice of the slot: another one there is left alone.
    pub generation: u32,
    pub orders: i32,
    pub offset: i32,
    pub read_end: i32,
    pub pending: i32,
}

/// What the control side reads back after a block. Same layout as NativePublished in C#.
#[repr(C)]
#[derive(Clone, Copy, Default)]
pub struct Published {
    /// Blocks rendered so far.
    pub block: u64,
    pub frames_total: u64,
    /// `seq` of the last plan taken.
    pub applied_plan: u64,
    pub block_nanos: u64,
    /// Raised every time the voices are published (a block, or keys taken between two).
    pub stamp: u64,
    /// Keys taken so far.
    pub keys_taken: u64,
    /// The longest a block took.
    pub worst_nanos: u64,
    /// The governor after the block (governor.rs): blocks it was told late (the made-up load of a test counts),
    /// those the voices do not explain, voices it faded out early, times a forecast raised the level, and its
    /// cost model.
    pub governed_late: u64,
    pub stalls: u64,
    pub stolen: u64,
    pub predictions: u64,
    /// The samples read on demand, since the engine was made (demand.rs): frames a voice wanted and were not there
    /// yet, frames a voice was held on its start.
    pub missed_frames: i64,
    pub held_frames: i64,
    pub smoothed_load: f64,
    pub peak_load: f64,
    pub load_per_voice: f64,
    pub base_load: f64,
    /// Slots that may hold a voice (0..slots).
    pub slots: i32,
    pub active: i32,
    pub frames: i32,
    pub threads_used: i32,
    pub non_finite: u32,
    pub reverb_active: i32,
    pub mics_active: i32,
    pub late_tail_blocks: i32,
    pub mix_peak: f32,
    pub peak: f32,
    pub limiter_gain: f32,
    pub limiter_trim: f32,
    /// Blocks that took longer to render than they last, since the engine was made.
    pub late_blocks: u32,
    /// Organs installed so far: the voices of now belong to the last.
    pub epoch: u32,
    /// Releases cut dead because every voice was busy, the pipe of the last and its level.
    pub cuts: u32,
    pub cut_pipe: i32,
    pub cut_level: f32,
    /// Notes that did not sound (every voice busy and none to cut, or no state for a synthetic pipe), the last pipe.
    pub dropped: u32,
    pub dropped_pipe: i32,
    /// The governor's level after the block, the voices it lets a block mix now (i32::MAX = any), whether the block
    /// was a stall, and the interpolation the block was mixed with.
    pub level: i32,
    pub voice_limit: i32,
    pub stall: i32,
    pub polyphase: i32,
    /// Releases shortened because the rest of their sample did not come in time (demand.rs), since the engine was made.
    pub cut_releases: u32,
    /// Events and pipes short of states that found their list full (back.rs): the control side then looks at
    /// every voice, at every pipe, once.
    pub events_lost: u32,
    pub low_lost: u32,
    /// Of the `active` voices, those of a noise (blower, stops, keys): a blower sounds as long as the organ is on.
    pub noises: i32,
}

struct PlanBuffer {
    header: PlanHeader,
    entries: Box<[PlanEntry]>,
    chests: Box<[ChestSet]>,
}

struct Held {
    reverb: *mut Reverb,
    wet: f32,
    dry: f32,
    mid: f32,
    side: f32,
}

/// The slot of a response in the chain: the port of ReverbStage (a 50 ms crossfade between the response that goes
/// and the one that comes, a 20 ms glide for the A/B switch). The responses are made and freed by the control side:
/// one no longer used is put in `retired` for it to free.
struct Stage {
    current: Option<Held>,
    fading: Option<Held>,
    fade_frames: i32,
    fade_pos: i32,
    bypass: bool,
    bypass_mix: f32,
    rate: i32,
    last_change: u32,
    wet: Vec<f32>,
    wet_old: Vec<f32>,
    fed: Vec<f32>,
}

impl Stage {
    const CROSSFADE_MS: i32 = 50;
    const BYPASS_MS: i32 = 20;

    fn new() -> Stage {
        Stage {
            current: None,
            fading: None,
            fade_frames: 0,
            fade_pos: 0,
            bypass: false,
            bypass_mix: 0.0,
            rate: 48000,
            last_change: 0,
            wet: vec![0.0; 2 * MAX_CHUNK],
            wet_old: vec![0.0; 2 * MAX_CHUNK],
            fed: vec![0.0; 2 * MAX_CHUNK],
        }
    }

    fn active(&self) -> bool {
        self.current.is_some() || self.fading.is_some()
    }

    fn apply(&mut self, set: &StageSet, retired: &Retired) {
        self.bypass = set.bypass != 0;
        if set.rate > 0 {
            self.rate = set.rate;
        }
        if set.change == self.last_change {
            return;
        }
        self.last_change = set.change;
        if let Some(gone) = self.fading.take() {
            retired.push(gone.reverb); // a second change inside the crossfade: the one fading out goes at once
        }
        self.fading = self.current.take();
        self.current = if set.reverb.is_null() { None } else { Some(Held { reverb: set.reverb, wet: set.wet, dry: set.dry, mid: set.mid, side: set.side }) };
        self.fade_pos = 0;
        self.fade_frames = if self.fading.is_none() && self.current.is_none() { 0 } else { (Self::CROSSFADE_MS * self.rate / 1000).max(1) };
    }

    /// `aside`: where what the response adds goes instead of on top of `stereo` (which then keeps its dry part only).
    fn process(&mut self, stereo: &mut [f32], mut aside: Option<&mut [f32]>, retired: &Retired) {
        if !self.active() {
            return;
        }
        for (k, chunk) in stereo.chunks_mut(2 * MAX_CHUNK).enumerate() {
            let n = chunk.len();
            let part = aside.as_mut().and_then(|a| a.get_mut(k * 2 * MAX_CHUNK..k * 2 * MAX_CHUNK + n));
            self.mix(chunk, part, retired);
        }
    }

    /// One response over `stereo` into `wet`, its input narrowed as the response wants it.
    fn convolve(held: &Held, stereo: &[f32], fed: &mut [f32], wet: &mut [f32]) {
        let reverb = unsafe { &mut *held.reverb };
        if held.mid == 1.0 && held.side == 1.0 {
            reverb.process(stereo, wet);
            return;
        }
        let (same, other) = ((held.mid + held.side) * 0.5, (held.mid - held.side) * 0.5);
        for (out, frame) in fed.chunks_exact_mut(2).zip(stereo.chunks_exact(2)) {
            let (l, r) = (frame[0], frame[1]);
            out[0] = same * l + other * r;
            out[1] = same * r + other * l;
        }
        reverb.process(&fed[..stereo.len()], wet);
    }

    fn mix(&mut self, stereo: &mut [f32], mut aside: Option<&mut [f32]>, retired: &Retired) {
        let n = stereo.len();
        if let Some(held) = &self.current {
            Self::convolve(held, stereo, &mut self.fed, &mut self.wet[..n]);
        }
        if let Some(held) = &self.fading {
            Self::convolve(held, stereo, &mut self.fed, &mut self.wet_old[..n]);
        }
        let (wet_gain, dry_gain) = self.current.as_ref().map_or((0.0, 1.0), |h| (h.wet, h.dry));
        let (old_wet_gain, old_dry_gain) = self.fading.as_ref().map_or((0.0, 1.0), |h| (h.wet, h.dry));

        // The A/B switch: 0 = the reverb as set, 1 = dry only, gliding while it moves
        let target = if self.bypass { 1.0f32 } else { 0.0 };
        let gliding = self.bypass_mix != target;
        if !gliding && self.fading.is_none() && self.fade_pos >= self.fade_frames {
            let d = dry_gain + (1.0 - dry_gain) * self.bypass_mix;
            let w = wet_gain * (1.0 - self.bypass_mix);
            if let Some(aside) = aside {
                for i in 0..n {
                    stereo[i] *= d;
                    aside[i] += self.wet[i] * w;
                }
                return;
            }
            for i in 0..n {
                stereo[i] = stereo[i] * d + self.wet[i] * w;
            }
            return;
        }

        let step = 1.0 / (Self::BYPASS_MS * self.rate / 1000).max(1) as f32;
        for f in 0..n / 2 {
            if gliding {
                self.bypass_mix = if target > self.bypass_mix { target.min(self.bypass_mix + step) } else { target.max(self.bypass_mix - step) };
            }
            let mix = if self.fade_pos >= self.fade_frames { 1.0 } else { self.fade_pos as f32 / self.fade_frames as f32 };
            let keep = 1.0 - self.bypass_mix;
            let mut dry = old_dry_gain + (dry_gain - old_dry_gain) * mix;
            dry += (1.0 - dry) * self.bypass_mix;
            let (w_new, w_old) = (wet_gain * mix * keep, old_wet_gain * (1.0 - mix) * keep);
            let i = 2 * f;
            if let Some(aside) = aside.as_mut() {
                stereo[i] *= dry;
                stereo[i + 1] *= dry;
                aside[i] += self.wet[i] * w_new + self.wet_old[i] * w_old;
                aside[i + 1] += self.wet[i + 1] * w_new + self.wet_old[i + 1] * w_old;
            } else {
                stereo[i] = stereo[i] * dry + self.wet[i] * w_new + self.wet_old[i] * w_old;
                stereo[i + 1] = stereo[i + 1] * dry + self.wet[i + 1] * w_new + self.wet_old[i + 1] * w_old;
            }
            if self.fade_pos < self.fade_frames {
                self.fade_pos += 1;
            }
        }
        if self.fade_pos >= self.fade_frames {
            if let Some(gone) = self.fading.take() {
                retired.push(gone.reverb);
            }
        }
    }

    fn late_tail_blocks(&self) -> i32 {
        self.current.as_ref().map_or(0, |h| unsafe { (*h.reverb).late_tail_blocks() })
    }
}

/// Responses the block no longer uses, for the control side to free (single writer: the block; single reader).
struct Retired {
    items: [AtomicPtr<Reverb>; RETIRED],
    written: AtomicUsize,
    read: AtomicUsize,
}

impl Retired {
    fn new() -> Retired {
        Retired { items: std::array::from_fn(|_| AtomicPtr::new(std::ptr::null_mut())), written: AtomicUsize::new(0), read: AtomicUsize::new(0) }
    }

    fn push(&self, reverb: *mut Reverb) {
        let at = self.written.load(Ordering::Relaxed);
        // Never full in practice (64 changes of reverb unread); a response not listed is freed with the engine's owner
        if at - self.read.load(Ordering::Acquire) < RETIRED {
            self.items[at % RETIRED].store(reverb, Ordering::Relaxed);
            self.written.store(at + 1, Ordering::Release);
        }
    }

    fn pop(&self) -> *mut Reverb {
        let at = self.read.load(Ordering::Relaxed);
        if at == self.written.load(Ordering::Acquire) {
            return std::ptr::null_mut();
        }
        let reverb = self.items[at % RETIRED].load(Ordering::Relaxed);
        self.read.store(at + 1, Ordering::Release);
        reverb
    }
}

/// What only the block touches.
pub(crate) struct Audio {
    pub(crate) slots: Vec<Voice>,
    pub(crate) alive: Vec<bool>,
    pub(crate) meta: Vec<Meta>,
    pub(crate) stamp: u64,
    /// What the block hands back to the control side (back.rs).
    pub(crate) back: Arc<Back>,
    /// Synthetic voices that ended and whose state found no room to go back to (`give_back_stuck`).
    pub(crate) stuck: usize,
    /// As the plan in use says: loop smoothing, and when the end of a voice counts as a click.
    pub(crate) smooth_loops: bool,
    pub(crate) abrupt_floor: f32,
    pub(crate) abrupt_ratio: f32,
    /// What the voices that ended counted for the samples read on demand (demand.rs, `let_go`).
    pub(crate) ended_missed: i64,
    pub(crate) ended_held: i64,
    pub(crate) ended_cut: u32,
    pub(crate) generation: u32,
    pub(crate) free_hint: usize,
    /// Voices taken because the block had no time for them (governor.rs, `take_oldest`).
    pub(crate) taken_for_time: u64,
    /// Every slot was found busy and none has been let go since: no need to search them again (`allocate`).
    pub(crate) full: bool,
    /// The releases as they were at frame `oldest_at`, the oldest last: (start frame, slot, generation) (`oldest_release`).
    pub(crate) oldest: Vec<(i64, u32, u32)>,
    pub(crate) oldest_at: i64,
    /// The organ playing (null = none) and how many were installed.
    pub(crate) organ: *mut Organ,
    pub(crate) epoch: u32,
    pub(crate) random: NetRandom,
    /// A chord bigger than what is left of the block: the notes that do not fit start at the next one.
    pub(crate) held_back: Option<KeyEvent>,
    pub(crate) blocks_held_back: i32,
    /// The windchests: what the last plan made for this organ set for each (and how many it told of), where each
    /// is in this block (wind.rs, `blow`), the settings of the wind model; and the diapason applied.
    pub(crate) chest_sets: Vec<ChestSet>,
    pub(crate) chests: Vec<ChestNow>,
    pub(crate) chest_count: usize,
    pub(crate) wind: WindSet,
    pub(crate) cents: f32,
    pub(crate) governing: Governing,
    pub(crate) high: usize,
    jobs: Vec<Job>,
    job_slot: Vec<u32>,
    lanes: Vec<f32>,
    /// The wind lanes (windlane.rs), and whether the notes that start may take one.
    wind_lane: Vec<WindLane>,
    /// The last frames of every lane of the output, kept for the next block while the wind lanes are on: what is
    /// not on a wind lane waits as long as what is (`windlane::LEAD`), so every note of the organ is as late.
    held: Vec<f32>,
    /// The wind lanes were on at the last block (the frames held are of that block).
    held_on: bool,
    pub(crate) wind_lanes: bool,
    mixer: Mixer,
    /// How many of the mixer's threads the next block takes, when the plan leaves the choice.
    pub(crate) crew: Crew,
    tilt: Tilt,
    /// The tilt of the buses after the first.
    tilts: [Tilt; MAX_BUSES - 1],
    limiter: Limiter,
    reverb: Stage,
    mics: Stage,
    buses: usize,
    wet_bus: usize,
    matrix: [f32; MAX_OUT * 2 * MAX_BUSES],
    /// A block of more than two channels: the first bus, then every bus and their sum frame by frame for the limiter.
    main: Vec<f32>,
    wide: Vec<f32>,
    places: *mut Places,
    places_bypass: bool,
    pub(crate) threads: i32,
    pub(crate) rate: i32,
    tilt_db: f32,
    front: usize,
    /// `demand::now_ms` when the block (or the taking of the keys) began.
    pub(crate) now: i64,
    pub(crate) out: Published,
}

impl Drop for Audio {
    /// The whole samples the voices still read are let go with the engine.
    fn drop(&mut self) {
        for s in 0..self.high {
            self.let_go(s);
            let state = std::mem::replace(&mut self.slots[s].synth, std::ptr::null_mut());
            if !state.is_null() {
                // SAFETY: made by `ripieno_synth_voice_new` (a Box), the engine's since its note took it
                drop(unsafe { Box::from_raw(state) });
            }
        }
    }
}

pub struct Engine {
    audio: UnsafeCell<Audio>,
    /// The keys on their way to the block.
    keys: KeyQueue,
    plans: [UnsafeCell<PlanBuffer>; 3],
    /// Index of the plan last committed, plus FRESH while the block has not taken it.
    latest: AtomicU32,
    /// The buffer the control side is writing.
    back: UnsafeCell<usize>,
    /// Even = `published` and `states` are whole; odd = the block is writing them.
    seq: AtomicU64,
    published: UnsafeCell<Published>,
    states: UnsafeCell<Vec<Voice>>,
    states_alive: UnsafeCell<Vec<i32>>,
    retired: Retired,
    handed: Arc<Back>,
    /// A Windows event set at the end of every block (the control side waits on it); null = none.
    signal: AtomicPtr<core::ffi::c_void>,
    /// The count of engines rendering a block and the Windows event that is set while it is zero (AudioGap in C#:
    /// what can wait works between the blocks); null = nobody told.
    gap_count: AtomicPtr<AtomicI32>,
    gap_idle: AtomicPtr<core::ffi::c_void>,
    /// Frames of sound the card holds beyond the block it asks for (`set_reserve`); 0 = none known.
    reserve: AtomicU32,
    /// Whether new notes may share a wind lane (the control side says), and whether a lane is in use (the block says).
    wind_lanes: AtomicBool,
    wind_busy: AtomicBool,
    /// Voices the governor has taken because the block had no time for them, since the engine was made (`taken_for_time`).
    taken: AtomicU64,
    capacity: usize,
}

const FRESH: u32 = 4;

// SAFETY: `audio` is touched by the block only (one call at a time), `back` by the control side only; a plan
// buffer belongs to one side at a time (see commit_plan / take_plan); `published`, `states` and `states_alive` are
// written by the block inside an odd `seq` and copied by readers that retry when `seq` moved.
unsafe impl Sync for Engine {}
unsafe impl Send for Engine {}

impl Engine {
    pub fn new(max_voices: usize) -> Engine {
        let back = Arc::new(Back::new(max_voices));
        let plan = || {
            let mut header: PlanHeader = unsafe { std::mem::zeroed() };
            header.keys = KeySettings::none();
            UnsafeCell::new(PlanBuffer {
                header,
                entries: vec![PlanEntry { data: std::ptr::null(), low: std::ptr::null(), slot: 0, generation: 0, orders: 0, offset: 0, read_end: 0, pending: 0 }; max_voices].into_boxed_slice(),
                chests: vec![ChestSet { gain: 0.0, shade: 0.0 }; CHEST_ROOM].into_boxed_slice(),
            })
        };
        Engine {
            audio: UnsafeCell::new(Audio {
                slots: vec![Voice::empty(); max_voices],
                alive: vec![false; max_voices],
                meta: vec![Meta::NONE; max_voices],
                stamp: 0,
                back: back.clone(),
                stuck: 0,
                smooth_loops: false,
                abrupt_floor: f32::MAX,
                abrupt_ratio: 1.0,
                ended_missed: 0,
                ended_held: 0,
                ended_cut: 0,
                generation: 0,
                free_hint: 0,
                taken_for_time: 0,
                full: false,
                oldest: Vec::with_capacity(max_voices),
                oldest_at: -1,
                organ: std::ptr::null_mut(),
                epoch: 0,
                random: NetRandom::new(1),
                held_back: None,
                blocks_held_back: 0,
                chest_sets: vec![ChestSet { gain: 0.0, shade: 0.0 }; CHEST_ROOM],
                chests: vec![ChestNow::NONE; CHEST_ROOM],
                chest_count: 0,
                wind: WindSet { on: false, depth: 0.0, capacity: 1.0, still: false },
                cents: 0.0,
                governing: Governing::new(max_voices),
                high: 0,
                jobs: Vec::with_capacity(max_voices),
                job_slot: Vec::with_capacity(max_voices),
                lanes: vec![0.0; (2 + 2 * MAX_PLACES + MAX_BUSES - 1) * 2 * MAX_FRAMES + windlane::MOST * 2 * windlane::ROOM],
                wind_lane: (0..windlane::MOST).map(|_| WindLane::new()).collect(),
                held: vec![0.0; HELD_LANES * 2 * windlane::LEAD],
                held_on: false,
                wind_lanes: false,
                tilts: Default::default(),
                buses: 1,
                wet_bus: 0,
                matrix: [0.0; MAX_OUT * 2 * MAX_BUSES],
                main: vec![0.0; 2 * MAX_FRAMES],
                wide: vec![0.0; (2 * MAX_BUSES + 2) * MAX_FRAMES],
                places: std::ptr::null_mut(),
                places_bypass: false,
                mixer: Mixer::new(),
                crew: Crew::new(),
                tilt: Tilt::default(),
                limiter: Limiter::default(),
                reverb: Stage::new(),
                mics: Stage::new(),
                threads: 0,
                rate: 48000,
                tilt_db: 0.0,
                front: 1,
                now: 0,
                out: Published::default(),
            }),
            keys: KeyQueue::new(KEY_ROOM),
            plans: [plan(), plan(), plan()],
            latest: AtomicU32::new(2),
            back: UnsafeCell::new(0),
            seq: AtomicU64::new(0),
            published: UnsafeCell::new(Published::default()),
            states: UnsafeCell::new(vec![Voice::empty(); max_voices]),
            states_alive: UnsafeCell::new(vec![0; max_voices]),
            retired: Retired::new(),
            handed: back,
            signal: AtomicPtr::new(std::ptr::null_mut()),
            gap_count: AtomicPtr::new(std::ptr::null_mut()),
            gap_idle: AtomicPtr::new(std::ptr::null_mut()),
            reserve: AtomicU32::new(0),
            wind_lanes: AtomicBool::new(false),
            wind_busy: AtomicBool::new(false),
            taken: AtomicU64::new(0),
            capacity: max_voices,
        }
    }

    /// The block's side, for the tests that look inside it (no block is being made meanwhile).
    #[cfg(test)]
    #[allow(clippy::mut_from_ref)]
    pub(crate) fn inside(&self) -> &mut Audio {
        unsafe { &mut *self.audio.get() }
    }

    pub fn capacity(&self) -> usize {
        self.capacity
    }

    pub fn set_signal(&self, handle: *mut core::ffi::c_void) {
        self.signal.store(handle, Ordering::SeqCst);
    }

    /// Where to say that a block is being rendered (see `gap_count`); nulls = nowhere. Not while a block runs.
    pub fn set_gap(&self, count: *mut i32, idle: *mut core::ffi::c_void) {
        self.gap_idle.store(idle, Ordering::SeqCst);
        self.gap_count.store(count as *mut AtomicI32, Ordering::SeqCst);
    }

    /// The buffer the control side fills next: its header and its entries (control side only).
    pub fn begin_plan(&self) -> (*mut PlanHeader, *mut PlanEntry) {
        let buffer = unsafe { &mut *self.plans[*self.back.get()].get() };
        (&mut buffer.header, buffer.entries.as_mut_ptr())
    }

    /// The windchests of the plan being filled, and how many there is room for (control side only).
    pub fn plan_chests(&self) -> (*mut ChestSet, usize) {
        let buffer = unsafe { &mut *self.plans[*self.back.get()].get() };
        (buffer.chests.as_mut_ptr(), buffer.chests.len())
    }

    /// A key for the block, from any thread; false when the queue is full.
    pub fn push_key(&self, e: KeyEvent) -> bool {
        self.keys.push(e)
    }

    /// The card holds `frames` of sound beyond the block it asks for (a phone's deep buffer; 0 = none known, a PC): the
    /// governor then counts a slow block as late only once that reserve is being eaten (`LoadGovernor::set_reserve`).
    /// Voices taken so far for lack of time (the budget, the limit of a block): not those nobody could hear, nor the tails
    /// shortened. Whoever holds the wind's pitch asks (WindHold in the control side).
    pub fn taken_for_time(&self) -> u64 {
        self.taken.load(Ordering::Relaxed)
    }

    pub fn set_reserve(&self, frames: u32) {
        self.reserve.store(frames, Ordering::Release);
    }

    /// The queue of the keys, for its clock and its times.
    pub fn keys(&self) -> &KeyQueue {
        &self.keys
    }

    /// Keys pushed and not taken yet.
    pub fn keys_waiting(&self) -> usize {
        self.keys.waiting()
    }

    /// Takes the keys waiting now, with these settings, and publishes the voices they start, without rendering:
    /// for whoever asks the blocks itself and makes each plan after the keys of its block (tests, offline
    /// renders). Where the block is called from, never while one runs.
    pub fn take_keys(&self, set: &KeySettings, frames: usize) {
        let audio = unsafe { &mut *self.audio.get() };
        audio.now = crate::demand::now_ms();
        audio.take_keys(&self.keys, set, frames, false);
        audio.out.keys_taken = self.keys.taken();
        self.publish(audio);
    }

    /// Tests: a voice put straight into a slot (a new one when its generation is new there), with the targets and
    /// the lane of its blocks, whatever the plans say; it stops only when it ends.
    #[cfg(test)]
    pub fn test_voice(&self, slot: usize, voice: Voice, targets: [f32; 4], pitch: f64, lane: i32) {
        let audio = unsafe { &mut *self.audio.get() };
        if audio.slots[slot].generation != voice.generation {
            audio.slots[slot] = voice;
            audio.alive[slot] = voice.synth.is_null() || audio.slots[slot].start_synth();
            audio.high = audio.high.max(slot + 1);
        }
        audio.slots[slot].key_up = voice.key_up;
        audio.meta[slot] = Meta { fixed: Some((targets, pitch, lane)), ..Meta::NONE };
    }

    /// What the control side reads: published whole, a reader that started before or during the copy reads again.
    fn publish(&self, audio: &mut Audio) {
        audio.stamp += 1;
        audio.out.stamp = audio.stamp;
        audio.out.slots = audio.high as i32;
        audio.count_demand();
        audio.out.events_lost = self.handed.events_lost.load(Ordering::Relaxed);
        audio.out.low_lost = self.handed.low_lost.load(Ordering::Relaxed);
        self.seq.fetch_add(1, Ordering::AcqRel);
        unsafe {
            let states = &mut *self.states.get();
            let alive = &mut *self.states_alive.get();
            // Only what sounds, and once more what has just ended: an empty slot has not changed since (26 Dec 2026, home PC:
            // 3100 slots for 450 voices, all of them copied at every block cost 1 % of a core)
            for s in 0..audio.high {
                if audio.alive[s] || alive[s] != 0 {
                    states[s] = audio.slots[s];
                    alive[s] = audio.alive[s] as i32;
                }
            }
            std::ptr::write_volatile(self.published.get(), audio.out);
        }
        self.seq.fetch_add(1, Ordering::AcqRel);
    }

    /// Hands the plan just filled to the block; the buffer of the plan it replaces becomes the next to fill.
    pub fn commit_plan(&self) {
        unsafe {
            let back = self.back.get();
            *back = (self.latest.swap(*back as u32 | FRESH, Ordering::AcqRel) & 3) as usize;
        }
    }

    pub fn take_retired(&self) -> *mut Reverb {
        self.retired.pop()
    }

    /// What the block handed back (one reader: the control side).
    pub fn back(&self) -> &Back {
        &self.handed
    }

    /// Copies what the last finished block published; false when nothing can be read (the buffers are too small).
    /// `voices` none = the totals alone: the control side looks at the voices only when it follows one (11 Dec
    /// 2026: copying every slot after every block was all that was left of its cost).
    pub fn read(&self, header: &mut Published, mut voices: Option<(&mut [Voice], &mut [i32])>) -> bool {
        loop {
            let before = self.seq.load(Ordering::Acquire);
            if before & 1 == 1 {
                std::hint::spin_loop();
                continue;
            }
            let published = unsafe { std::ptr::read_volatile(self.published.get()) };
            if let Some((states, alive)) = voices.as_mut() {
                let slots = (published.slots.max(0) as usize).min(self.capacity);
                if slots > states.len() || slots > alive.len() {
                    return false;
                }
                unsafe {
                    std::ptr::copy_nonoverlapping((*self.states.get()).as_ptr(), states.as_mut_ptr(), slots);
                    std::ptr::copy_nonoverlapping((*self.states_alive.get()).as_ptr(), alive.as_mut_ptr(), slots);
                }
            }
            if self.seq.load(Ordering::Acquire) == before {
                *header = published;
                return true;
            }
        }
    }

    /// The mixer's threads made ready before any note (see `Mixer::make_ready`). Only from the thread that asks the
    /// blocks, between one and the next.
    pub(crate) fn make_ready(&self) {
        // SAFETY: the block side's own state, and no block is being made: the caller is the thread that makes them
        unsafe { (*self.audio.get()).mixer.make_ready() };
    }

    #[cfg(test)]
    pub(crate) fn mixer_threads(&self) -> usize {
        // SAFETY: the tests ask between one block and the next
        unsafe { (*self.audio.get()).mixer.started() }
    }

    /// Renders the next block into `out` (interleaved stereo, overwritten). One call at a time.
    /// New notes that copy their frames share a wind lane from here on (windlane.rs); off, they are filtered one by one
    /// as before. The notes that sound stay where they are.
    pub fn set_wind_lanes(&self, on: bool) {
        self.wind_lanes.store(on, Ordering::Relaxed);
    }

    fn wind_laned(&self) -> bool {
        self.wind_lanes.load(Ordering::Relaxed) || self.wind_busy.load(Ordering::Relaxed)
    }

    pub fn block(&self, out: &mut [f32]) {
        let mut rest = out;
        while rest.len() > 1 {
            // Cut where a key of a piece is due: its note starts there, not at the start of the card's block
            let mut cut = self.keys.until_due(rest.len() / 2);
            if self.wind_laned() {
                cut = cut.min(windlane::MOST_FRAMES); // a wind lane holds no more
            }
            let (part, after) = rest.split_at_mut(2 * cut);
            self.render(part, 2, None);
            rest = after;
        }
    }

    /// The next block for a card of `channels` channels (interleaved, overwritten): every bus of the plan to the
    /// channels its matrix says. `downmix` (interleaved stereo, as many frames) gets all the buses summed: what a
    /// stereo block would have been, for whoever records. One call at a time.
    pub fn block_wide(&self, out: &mut [f32], channels: usize, mut downmix: Option<&mut [f32]>) {
        if channels == 2 {
            self.block(out);
            if let Some(down) = downmix {
                let n = down.len().min(out.len());
                down[..n].copy_from_slice(&out[..n]);
            }
            return;
        }
        if !(2..=MAX_OUT).contains(&channels) {
            out.fill(0.0);
            return;
        }
        let mut at = 0;
        let most = if self.wind_laned() { windlane::MOST_FRAMES } else { MAX_FRAMES };
        for part in out.chunks_mut(most * channels) {
            let frames = part.len() / channels;
            let down = downmix.as_mut().and_then(|d| d.get_mut(2 * at..2 * (at + frames)));
            self.render(part, channels, down);
            at += frames;
        }
    }

    fn render(&self, out: &mut [f32], channels: usize, downmix: Option<&mut [f32]>) {
        let started = Instant::now();
        let gap = self.gap_count.load(Ordering::Acquire);
        if !gap.is_null() && unsafe { (*gap).fetch_add(1, Ordering::AcqRel) } == 0 {
            set_event(self.gap_idle.load(Ordering::Acquire), false);
        }
        let audio = unsafe { &mut *self.audio.get() };
        audio.now = crate::demand::now_ms();
        let frames = out.len() / channels;
        out.fill(0.0);
        // Stereo: the block is made in `out` itself. More channels: in a buffer of ours, and `out` filled at the end
        // SAFETY: `audio.main` is touched through `main` only, in this call
        let (main, out): (&mut [f32], Option<&mut [f32]>) =
            if channels == 2 { (out, None) } else { (unsafe { std::slice::from_raw_parts_mut(audio.main.as_mut_ptr(), 2 * frames) }, Some(out)) };
        if out.is_some() {
            main.fill(0.0);
        }

        // The newest plan, when one was committed since the last block
        if self.latest.load(Ordering::Acquire) & FRESH != 0 {
            audio.front = (self.latest.swap(audio.front as u32, Ordering::AcqRel) & 3) as usize;
            let plan = unsafe { &*self.plans[audio.front].get() };
            audio.apply(plan, &self.retired);
        }
        let plan = unsafe { &*self.plans[audio.front].get() };
        let h = &plan.header;
        audio.governing.governor.set_reserve(self.reserve.load(Ordering::Relaxed) as f64 / audio.rate.max(1) as f64);
        audio.give_back_stuck();
        audio.wind_lanes = self.wind_lanes.load(Ordering::Relaxed) && frames <= windlane::MOST_FRAMES;
        // The wind of this block: the reservoirs feel what is speaking, the tremulants beat on (wind.rs)
        audio.blow(frames);
        // The keys that came in since the last block: their notes start in this one
        if audio.held_back.is_some() || self.keys.waiting() > 0 {
            audio.take_keys(&self.keys, &h.keys, frames, true);
            audio.out.keys_taken = self.keys.taken();
        }
        let mine = h.epoch == audio.epoch;
        // The samples read on demand: the voices move on to what was decoded, what is missing is asked for
        audio.feed(frames);
        // The governor, with the notes of this block already started: what must go to keep the block in time
        audio.govern(frames, started.elapsed().as_secs_f64() * audio.rate.max(1) as f64 / frames.max(1) as f64);
        self.taken.store(audio.taken_for_time, Ordering::Relaxed);

        audio.jobs.clear();
        audio.job_slot.clear();
        let feed = if mine && !h.feed.is_null() { unsafe { std::slice::from_raw_parts(h.feed, h.feed_len.max(0) as usize) } } else { &[] };
        let two_lanes = !feed.is_empty() && frames <= MAX_FRAMES;
        // SAFETY: the control side keeps the places alive while a plan names them, and only the block uses them
        let mut places = if frames <= MAX_FRAMES { unsafe { audio.places.as_mut() } } else { None };
        let seats = places.as_ref().map_or(0, |p| p.count());
        // Lanes: plain, fed to the microphones, then the same pair for every place
        let lane_count = if seats > 0 { 2 + 2 * seats } else if two_lanes { 2 } else { 1 };
        if audio.lanes.len() < lane_count * 2 * MAX_FRAMES {
            places = None; // never here: the lanes are sized when the plan is taken
        }
        let lane_count = if places.is_some() { lane_count } else { lane_count.min(2) };
        // The buses after the first: one lane each, after the lanes of the first
        let buses = if out.is_some() { audio.buses } else { 1 };
        let total = lane_count + buses - 1;
        let polyphase = audio.governing.governor.polyphase(h.polyphase);
        // The wind lanes of this block: each asks its voices for the frames it reads, in a stretch of the mix after the lanes
        let lane_filter = if frames <= windlane::MOST_FRAMES { windlane::Filter::of(polyphase) } else { None };
        let stretch = 2 * (frames + frames / 8 + windlane::AHEAD + 40);
        let mut stretches = 0usize;
        let (mut weighed, mut fresh) = (0, 0);
        let slots = audio.slots.as_mut_ptr();
        for s in 0..audio.high {
            if !audio.alive[s] {
                continue;
            }
            let meta = audio.meta[s];
            let w = weight(&audio.slots[s]);
            weighed += w;
            if audio.starts_now(s) {
                fresh += w;
            }
            let (t, pitch, lane) = match meta.fixed {
                Some(fixed) => fixed,
                None => audio.targets(s, h, mine, feed),
            };
            if meta.fixed.is_none() {
                // What every voice of the block is mixed with
                let v = &mut audio.slots[s];
                v.polyphase = polyphase;
                v.smooth_loop = h.smooth_loops;
                v.shade_coefficient = h.shade_coefficient;
            }
            // Which lane of the output it is added to
            let to = {
                let bus = (lane.max(0) as usize >> 8) & 0xFF;
                let l = lane.max(0) as usize & 0xFF;
                let fed = two_lanes && l & 1 != 0;
                // A synthetic pipe has its own stereo: never through a place of the simulated one
                let synthetic = !audio.slots[s].synth.is_null();
                let place = if l / 2 <= seats && lane_count > 2 && !synthetic { l / 2 } else { 0 };
                if bus > 0 && bus < buses { lane_count + bus - 1 } else { 2 * place + fed as usize }
            };
            // A note that copies its frames, at its first block: onto the wind lane of those that get its pitch
            if meta.lane == LANE_WANTED {
                let cents = meta.lane_cents;
                let v = &audio.slots[s];
                let can = audio.wind_lanes && lane_filter.is_some() && v.synth.is_null() && v.step == 1.0;
                let key = windlane::Key { place: lane, windchest: meta.windchest, wind: audio.wind_class(v.pipe), detune: cents.to_bits() };
                match if can { windlane::find(&mut audio.wind_lane, key, pitch * 2f64.powf(cents as f64 / 1200.0)) } else { None } {
                    Some(l) => {
                        audio.meta[s].lane = l as u16 + 1;
                        audio.slots[s].last_pitch = 1.0;
                    }
                    None => {
                        // No lane for it: by itself as before, its detune in its own step
                        audio.meta[s].lane = LANE_NONE;
                        audio.slots[s].step *= 2f64.powf(cents as f64 / 1200.0);
                    }
                }
            }
            let (mut pitch, mut at, mut asked) = (pitch, to * 2 * frames, 0);
            let on = audio.meta[s].lane;
            if on != LANE_NONE && on != LANE_WANTED {
                let wl = &mut audio.wind_lane[on as usize - 1];
                if wl.users == 0 {
                    wl.target = pitch * 2f64.powf(audio.meta[s].lane_cents as f64 / 1200.0);
                    wl.want = wl.need(frames, wl.target).min(stretch / 2).max(1);
                    wl.region = total * 2 * frames + stretches * stretch;
                    wl.out = to;
                    stretches += 1;
                }
                wl.users += 1;
                (pitch, at, asked) = (1.0, wl.region, wl.want);
            }
            audio.jobs.push(Job {
                voice: unsafe { slots.add(s) },
                target_pitch: pitch,
                target_gain: t[0],
                target_pan_l: t[1],
                target_pan_r: t[2],
                target_shade: t[3],
                lane: at as i32,
                alive: 1,
                frames: asked as i32,
            });
            audio.job_slot.push(s as u32);
        }

        // The governor learns from the block as it forecast it: the voices just started count for more
        weighed += fresh_extra(fresh, weighed);
        // As few threads as the block needs, unless the plan asks for a number (a phone takes all it may: not measured there)
        let seconds = frames as f64 / audio.rate.max(1) as f64;
        let filter = match polyphase {
            3 => FINE_COST * FINEST_COST,
            2 => FINE_COST,
            _ => 1.0,
        };
        let ceiling = audio.mixer.most_for(audio.jobs.len(), audio.threads);
        let choice = audio.threads <= 0 && !PHONE;
        let threads = if choice { audio.crew.choose(weighed, filter, ceiling, seconds) } else { ceiling };
        let reserve = (threads < ceiling).then_some(Reserve { threads: ceiling, after: CALL_AT * seconds });
        let mut mixing = 0.0;

        let winded = audio.wind_lane.iter().any(|l| l.key.is_some());
        if audio.wind_lanes != audio.held_on {
            audio.held.fill(0.0);
            audio.held_on = audio.wind_lanes;
        }
        if total > 1 || winded {
            let lanes = &mut audio.lanes[..total * 2 * frames + stretches * stretch];
            lanes.fill(0.0);
            let from = Instant::now();
            unsafe { audio.mixer.mix(&mut audio.jobs, lanes, frames, threads as i32, reserve) };
            // Every wind lane takes what its voices copied and is read at its wind's pitch into its lane of the output
            let (lanes, copied) = lanes.split_at_mut(total * 2 * frames);
            if audio.wind_lanes {
                for (lane, held) in lanes.chunks_exact_mut(2 * frames).zip(audio.held.chunks_exact_mut(2 * windlane::LEAD)) {
                    wait(lane, held);
                }
            }
            for wl in audio.wind_lane.iter_mut().filter(|l| l.key.is_some()) {
                if wl.users > 0 {
                    let from = wl.region - total * 2 * frames;
                    wl.take(&copied[from..from + 2 * wl.want]);
                } else {
                    // Its voices have ended: the last frames it holds, then silence
                    wl.want = wl.need(frames, wl.target);
                    wl.take_silence(wl.want);
                }
                let to = wl.out.min(total - 1) * 2 * frames;
                if let Some(filter) = lane_filter {
                    wl.give(&mut lanes[to..to + 2 * frames], wl.target, filter);
                }
                wl.end_block(frames);
            }
            mixing = from.elapsed().as_secs_f64() / seconds;
            let (first, rears) = lanes.split_at_mut(lane_count * 2 * frames);
            if lane_count > 1 {
                let (first, seated) = first.split_at_mut(4 * frames);
                let (plain, fed) = first.split_at_mut(2 * frames);
                if let Some(places) = places {
                    // Every place into the two sides, each on the lane its voices belong to
                    let bypass = places.glide(audio.places_bypass, frames, audio.rate);
                    for (k, lane) in seated.chunks_exact(2 * frames).enumerate() {
                        let to_fed = k & 1 != 0;
                        places.process(to_fed, k / 2, lane, if to_fed { &mut *fed } else { &mut *plain }, bypass);
                    }
                }
                // The second lane through the simulation (what it adds on its own bus, when it has one), then both
                // into the output
                let aside = if audio.wet_bus > 0 && audio.wet_bus < buses { rears.get_mut((audio.wet_bus - 1) * 2 * frames..audio.wet_bus * 2 * frames) } else { None };
                audio.mics.process(fed, aside, &self.retired);
                main.copy_from_slice(plain);
                for (o, f) in main.iter_mut().zip(fed.iter()) {
                    *o += *f;
                }
            } else {
                main.copy_from_slice(first);
            }
        } else if !audio.jobs.is_empty() {
            let from = Instant::now();
            unsafe { audio.mixer.mix(&mut audio.jobs, main, frames, threads as i32, reserve) };
            mixing = from.elapsed().as_secs_f64() / seconds;
            if audio.wind_lanes {
                wait(main, &mut audio.held[..2 * windlane::LEAD]);
            }
        } else if audio.wind_lanes {
            // Nothing sounds: the frames held from the last block still go out
            wait(main, &mut audio.held[..2 * windlane::LEAD]);
        }
        self.wind_busy.store(audio.wind_lane.iter().any(|l| l.key.is_some()), Ordering::Relaxed);
        for k in 0..audio.jobs.len() {
            if audio.jobs[k].alive == 0 {
                audio.stop(audio.job_slot[k] as usize);
            }
        }

        let peak_of = |s: &[f32]| s.iter().fold(0.0f32, |p, x| p.max(x.abs()));
        let rears: &mut [f32] = if buses > 1 { &mut audio.lanes[lane_count * 2 * frames..total * 2 * frames] } else { &mut [] };
        let mix_peak = peak_of(main).max(peak_of(rears));
        audio.tilt.process(main, audio.tilt_db, audio.rate);
        for (tilt, rear) in audio.tilts.iter_mut().zip(rears.chunks_exact_mut((2 * frames).max(1))) {
            tilt.process(rear, audio.tilt_db, audio.rate);
        }
        // The added room on the front only: the rear microphones are the room already
        audio.reverb.process(main, None, &self.retired);
        // A non-finite sample silences the block: better a gap than a bang, and the limiter would keep it
        let sum: f32 = main.iter().sum::<f32>() + rears.iter().sum::<f32>();
        if !sum.is_finite() {
            main.fill(0.0);
            rears.fill(0.0);
            audio.out.non_finite += 1;
        }
        let peak;
        match out {
            None => {
                peak = peak_of(main);
                audio.limiter.process(main, audio.rate);
            }
            Some(out) => {
                // Every bus and their sum side by side, so one gain holds them all - each speaker and the stereo
                // that is recorded - under the ceiling; then each bus to its channels
                let w = 2 * buses + 2;
                let wide = &mut audio.wide[..w * frames];
                for (f, o) in wide.chunks_exact_mut(w).enumerate() {
                    o[0] = main[2 * f];
                    o[1] = main[2 * f + 1];
                    let (mut left, mut right) = (o[0], o[1]);
                    for b in 1..buses {
                        let at = ((b - 1) * frames + f) * 2;
                        o[2 * b] = rears[at];
                        o[2 * b + 1] = rears[at + 1];
                        left += rears[at];
                        right += rears[at + 1];
                    }
                    o[w - 2] = left;
                    o[w - 1] = right;
                }
                peak = peak_of(wide);
                audio.limiter.process_n(wide, w, audio.rate);
                for (src, dst) in wide.chunks_exact(w).zip(out.chunks_exact_mut(channels)) {
                    for (c, d) in dst.iter_mut().enumerate() {
                        let row = &audio.matrix[c * 2 * MAX_BUSES..];
                        let mut v = 0.0f32;
                        for k in 0..2 * buses {
                            v += row[k] * src[k];
                        }
                        *d = v;
                    }
                }
                if let Some(down) = downmix {
                    for (src, d) in wide.chunks_exact(w).zip(down.chunks_exact_mut(2)) {
                        d[0] = src[w - 2];
                        d[1] = src[w - 1];
                    }
                }
            }
        }

        audio.out.block += 1;
        audio.out.frames_total += frames as u64;
        audio.out.frames = frames as i32;
        audio.out.threads_used = audio.mixer.threads_used;
        audio.out.reverb_active = audio.reverb.active() as i32;
        audio.out.mics_active = audio.mics.active() as i32;
        audio.out.late_tail_blocks = audio.reverb.late_tail_blocks();
        audio.out.mix_peak = mix_peak;
        audio.out.peak = peak;
        audio.out.limiter_gain = audio.limiter.gain();
        audio.out.limiter_trim = audio.limiter.trim();
        audio.out.block_nanos = started.elapsed().as_nanos() as u64;
        if crate::voice::TALLY.on.load(Ordering::Relaxed) {
            // For the checks: the time of the blocks and how much of it was the voices (`ripieno_lane_counts`)
            crate::voice::TALLY.frames[8].fetch_add(audio.out.block_nanos, Ordering::Relaxed);
            crate::voice::TALLY.frames[9].fetch_add((mixing * seconds * 1e9) as u64, Ordering::Relaxed);
        }
        if audio.out.block_nanos > frames as u64 * 1_000_000_000 / audio.rate.max(1) as u64 {
            audio.out.late_blocks += 1;
        }
        audio.out.worst_nanos = audio.out.worst_nanos.max(audio.out.block_nanos);
        let load = audio.out.block_nanos as f64 * 1e-9 * audio.rate.max(1) as f64 / frames.max(1) as f64;
        let mut told = load;
        if choice {
            audio.crew.learn(threads, weighed, filter, mixing, load - mixing, seconds);
            // The governor counts in blocks mixed by all the threads: late with fewer of them, it is threads that are missing
            told = load - mixing + audio.crew.at_ceiling(threads, ceiling, mixing);
            if load > 1.0 && threads < ceiling {
                audio.crew.late(ceiling);
                if told <= 1.0 {
                    audio.governing.governor.late_blocks += 1;
                }
            }
        }
        audio.governed(told, weighed, frames, mix_peak, polyphase);

        self.keys.pass(frames);
        self.publish(audio);

        if !gap.is_null() && unsafe { (*gap).fetch_sub(1, Ordering::AcqRel) } == 1 {
            set_event(self.gap_idle.load(Ordering::Acquire), true);
        }
        set_event(self.signal.load(Ordering::Relaxed), true);
    }
}

impl Audio {
    fn apply(&mut self, plan: &PlanBuffer, retired: &Retired) {
        let h = &plan.header;
        let rate = h.keys.rate.max(1);
        self.smooth_loops = h.smooth_loops != 0;
        self.abrupt_floor = h.abrupt_floor;
        self.abrupt_ratio = h.abrupt_ratio;
        // A new diapason: every sounding voice (attacks and releases) moves by the same ratio
        if h.pitch_cents != self.cents {
            let ratio = 2f64.powf((h.pitch_cents - self.cents) as f64 / 1200.0);
            self.cents = h.pitch_cents;
            for s in 0..self.high {
                if self.alive[s] {
                    self.slots[s].step *= ratio;
                }
            }
        }
        if h.epoch == self.epoch {
            let chests = (h.chests.max(0) as usize).min(plan.chests.len()).min(self.chest_sets.len());
            self.chest_sets[..chests].copy_from_slice(&plan.chests[..chests]);
            // Windchests told of for the first time start from what is set, at rest, until the block blows them
            for w in self.chest_count..chests {
                self.chests[w] = ChestNow { pitch: 1.0, gain: plan.chests[w].gain, shade: plan.chests[w].shade };
            }
            self.chest_count = chests;
        }
        self.wind = WindSet { on: h.wind_on != 0, depth: h.wind_depth, capacity: h.wind_capacity, still: h.wind_on & WIND_STILL != 0 };
        let count = (h.count.max(0) as usize).min(plan.entries.len());
        for e in &plan.entries[..count] {
            let s = e.slot as usize;
            // Another voice in the slot by now, or the same ended here meanwhile: the control side has not seen it yet
            if s >= self.slots.len() || !self.alive[s] || self.slots[s].generation != e.generation {
                continue;
            }
            let v = &mut self.slots[s];
            if e.orders & ORDER_FEED != 0 {
                v.data = e.data;
                v.low = e.low;
                v.offset = e.offset;
                v.read_end = e.read_end;
                v.pending = e.pending;
            }
        }
        self.buses = (h.buses.max(1) as usize).min(MAX_BUSES);
        self.wet_bus = h.wet_bus.max(0) as usize;
        self.matrix = h.matrix;
        self.places = h.places;
        self.places_bypass = h.places_bypass != 0;
        self.threads = h.threads;
        self.rate = rate;
        self.tilt_db = h.tilt_db;
        self.governing.set(h.quality, (h.test_load_on != 0).then_some(h.test_load));
        self.reverb.apply(&h.reverb, retired);
        self.mics.apply(&h.mics, retired);
        self.out.applied_plan = h.seq;
    }

    /// Where the gains of the voice in slot `s` glide to in this block, and its lane: gain, pan left and right,
    /// swell box; pitch; lane (first byte) and bus (second). BlockTargets and the lanes of SoundEngine before.
    /// `mine`: the plan was made for the organ playing (else only the windchests count, and they are silent).
    fn targets(&self, s: usize, h: &PlanHeader, mine: bool, feed: &[u8]) -> ([f32; 4], f64, i32) {
        let (v, meta) = (&self.slots[s], &self.meta[s]);
        let pipe = v.pipe.max(0) as usize;
        let chest = if v.pipe >= 0 { self.chest_of(meta.windchest, pipe) } else { self.chest(meta.windchest) };
        let at = |p: *const f32, len: i32| if !mine || p.is_null() || pipe >= len.max(0) as usize { None } else { Some(unsafe { *p.add(pipe) }) };
        let kind = meta.noise_kind.clamp(0, 3) as usize;
        // The noises: their kind's level; Ripieno's own blower has its own
        let noise = if meta.noise_kind == h.blower_kind && v.pipe == h.blower_pipe { h.blower_factor } else { h.noise[kind] };
        let mic = usize::try_from(meta.microphone).ok().filter(|m| *m < 16);
        let gain = v.gain * chest.gain * h.master * noise * mic.map_or(1.0, |m| h.keys.mic_gain[m]) * at(h.voicing_gain, h.voicing_gain_len).unwrap_or(1.0);
        // The noises of the set (blower, action) are not pipes inside the box
        let shade = if meta.noise_kind == 0 { chest.shade } else { 0.0 };
        let (mut left, mut right, mut place) = (1.0f32, 1.0f32, 0i32);
        let channels = if v.synth_table.is_null() { v.channels } else { unsafe { (*v.synth_table).channels as i32 } };
        if channels == 1 && mine {
            let seat = if h.seats_place.is_null() || pipe >= h.seats_len.max(0) as usize { 0 } else { unsafe { *h.seats_place.add(pipe) } };
            if seat != 0 {
                // In its place's lane, at the level worked out for it; with the A/B switch the lane comes out as it is
                place = seat as i32;
                if h.places_bypass == 0 {
                    left = at(h.seats_left, h.seats_len).unwrap_or(1.0);
                    right = at(h.seats_right, h.seats_len).unwrap_or(1.0);
                }
            } else if h.width != 0.0 {
                (left, right) = pan_gains(meta.pan * h.width);
            }
        }
        // What feeds the simulated microphones stays in front; the rest on the bus of its microphone
        let fed = feed.get(pipe).is_some_and(|f| *f != 0);
        let bus = if fed || !mine { 0 } else { mic.map_or(0, |m| h.mic_bus[m]) };
        ([gain, left, right, shade], chest.pitch, fed as i32 + 2 * place + (bus << 8))
    }
}

/// Constant-power gains for a place of the simulated stereo, -1 (left) .. +1 (right): 1/1 in the middle, the sum of
/// powers always 2. The one owner (SimulatedStereo.Gains in C# asks here).
/// `lane` comes out as many frames later as `held` holds (the frames of the last block that have not gone out yet).
fn wait(lane: &mut [f32], held: &mut [f32]) {
    let (n, l) = (lane.len(), held.len());
    let mut kept = [0f32; 2 * windlane::LEAD];
    if n >= l {
        kept[..l].copy_from_slice(&lane[n - l..]);
        lane.copy_within(..n - l, l);
        lane[..l].copy_from_slice(held);
        held.copy_from_slice(&kept[..l]);
    } else {
        kept[..n].copy_from_slice(lane);
        lane.copy_from_slice(&held[..n]);
        held.copy_within(n.., 0);
        held[l - n..].copy_from_slice(&kept[..n]);
    }
}

pub fn pan_gains(pan: f32) -> (f32, f32) {
    let angle = (pan.clamp(-1.0, 1.0) + 1.0) as f64 * std::f64::consts::PI / 4.0;
    ((angle.cos() * std::f64::consts::SQRT_2) as f32, (angle.sin() * std::f64::consts::SQRT_2) as f32)
}

/// ReleaseAlignTable.BucketIndex.
pub(crate) fn bucket(shifted: i32, max: i32, buckets: i64) -> usize {
    if max <= 0 {
        return (buckets / 2) as usize;
    }
    (shifted.clamp(0, 2 * max - 1) as i64 * buckets / (2 * max as i64)) as usize
}

/// Waits for an event the caller made (`set_event`) to be set, at most `millis`; at once for a null handle.
#[cfg(windows)]
pub(crate) fn wait_event(handle: *mut core::ffi::c_void, millis: u32) {
    unsafe extern "system" {
        fn WaitForSingleObject(handle: *mut core::ffi::c_void, millis: u32) -> u32;
    }
    if !handle.is_null() {
        unsafe { WaitForSingleObject(handle, millis) };
    }
}

#[cfg(not(windows))]
pub(crate) fn wait_event(handle: *mut core::ffi::c_void, millis: u32) {
    if !handle.is_null() {
        unsafe { (*(handle as *const crate::signal::Signal)).wait(millis as i32) };
    }
}

/// Sets (or resets) a Windows event; nothing for a null handle.
#[cfg(windows)]
fn set_event(handle: *mut core::ffi::c_void, on: bool) {
    unsafe extern "system" {
        fn SetEvent(handle: *mut core::ffi::c_void) -> i32;
        fn ResetEvent(handle: *mut core::ffi::c_void) -> i32;
    }
    if handle.is_null() {
        return;
    }
    unsafe {
        if on { SetEvent(handle) } else { ResetEvent(handle) };
    }
}

/// Linux and macOS: the handle is a `Signal` of signal.rs made by `ripieno_signal_new`; nothing for null.
#[cfg(not(windows))]
fn set_event(handle: *mut core::ffi::c_void, on: bool) {
    if handle.is_null() {
        return;
    }
    unsafe { (*(handle as *const crate::signal::Signal)).set(on) };
}
