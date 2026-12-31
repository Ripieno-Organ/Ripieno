//! The keys in the engine itself (10 Dec 2026). Until now a key went to the control side (C#), which started the
//! voice and handed it over with the next plan: when .NET stopped for a garbage collection the note waited for it.
//! Now a pipe going on or off is pushed straight into a queue here (`KeyQueue`) and the block takes it at its start:
//! which attack, which loop, the tuning of the note, the release in phase with the attack it follows, the voice that
//! makes room when all are busy - everything SoundEngine.StartPipe / ReleasePipe / SwitchAttacks did - is decided here,
//! from a description of the organ made once at load (`Organ`). The control side learns of the voices afterwards, from
//! what the block publishes, and only looks after what can wait: the decoded tails.

use std::cell::UnsafeCell;
use std::sync::Arc;
use std::sync::atomic::{AtomicBool, AtomicI32, AtomicI64, AtomicPtr, AtomicU32, AtomicUsize, Ordering};

use crate::back::{EVENT_ABRUPT_END, EVENT_CLICKING_LOOP, EVENT_TAIL_BORN, Event, Spare};
use crate::demand::{Fed, Rest};
use crate::engine::{ALIGN_INTS, Audio, bucket};
use crate::synth::{PipeTable, SynthVoice};
use crate::voice::Voice;
use crate::wind::{ChestNow, TremulantDesc, Winds, pipe_need};

pub const KEY_PIPE_ON: i32 = 0;
pub const KEY_PIPE_OFF: i32 = 1;
pub const KEY_ALL_OFF: i32 = 2;
/// `ptr` = the `Organ` that plays from here on (null = none); every voice stops.
pub const KEY_INSTALL: i32 = 3;
/// `ptr` = a `Pipe` that takes the place of pipe `index` of the organ playing.
pub const KEY_SET_PIPE: i32 = 4;
/// Tremulant `index` of the organ playing switched: `ptr` not null = on. In the order of the keys: a note pressed
/// after a wave tremulant is drawn plays the sample recorded with it.
pub const KEY_TREMULANT: i32 = 5;

#[derive(Clone, Copy)]
pub struct KeyEvent {
    pub kind: i32,
    pub index: i32,
    pub ptr: *mut core::ffi::c_void,
    /// The frame of the engine's clock (`KeyQueue::clock`) it is due at; 0 = as soon as a block takes it. Written by `push`.
    pub due: i64,
}

/// Every how many frames a block is cut while a key is due inside it: the blocks of a PC, whose notes are heard even.
pub const DUE_GRAIN: usize = 240;

/// Keys whose times are kept (`KeyQueue::times`).
const TIMES: usize = 8192;

/// From the threads that play (MIDI, the screen, a piece) to the block: many writers, which wait for each other
/// for the few instructions of a push, and one reader that never waits for anybody.
pub struct KeyQueue {
    items: UnsafeCell<Box<[KeyEvent]>>,
    written: AtomicUsize,
    read: AtomicUsize,
    busy: AtomicBool,
    /// Frames rendered since the engine was made: the clock of `due`.
    clock: AtomicI64,
    /// The frame the keys pushed from now on are due at (0 = at once): a piece is sent a little ahead, so that neither
    /// the size of the card's blocks nor a late thread moves its notes (27 Dec 2026, the phone: blocks of 20 ms and more
    /// made equal notes one short and one long).
    due: AtomicI64,
    /// False = the times are only written down, not obeyed: how it was before, to measure the difference.
    obey: AtomicBool,
    /// Of every key with a time: pipe * 2 + 1 when it goes on, the frame it was due at, the frame it was taken at.
    times: Box<[[AtomicI64; 3]]>,
    timed: AtomicUsize,
}

// SAFETY: a cell is written by the one writer that holds `busy` before `written` passes it, read after
unsafe impl Sync for KeyQueue {}
unsafe impl Send for KeyQueue {}

impl KeyQueue {
    pub fn new(capacity: usize) -> KeyQueue {
        let empty = KeyEvent { kind: KEY_ALL_OFF, index: 0, ptr: std::ptr::null_mut(), due: 0 };
        KeyQueue { items: UnsafeCell::new(vec![empty; capacity.max(1)].into_boxed_slice()), written: AtomicUsize::new(0), read: AtomicUsize::new(0), busy: AtomicBool::new(false),
            clock: AtomicI64::new(0), due: AtomicI64::new(0), obey: AtomicBool::new(true),
            times: (0..TIMES).map(|_| std::array::from_fn(|_| AtomicI64::new(0))).collect(), timed: AtomicUsize::new(0) }
    }

    /// False when the queue is full (the block is not running anyway): the event is dropped.
    pub fn push(&self, e: KeyEvent) -> bool {
        while self.busy.compare_exchange_weak(false, true, Ordering::Acquire, Ordering::Relaxed).is_err() {
            std::hint::spin_loop();
        }
        let items = unsafe { &mut *self.items.get() };
        let w = self.written.load(Ordering::Relaxed);
        let room = w.wrapping_sub(self.read.load(Ordering::Acquire)) < items.len();
        if room {
            items[w % items.len()] = KeyEvent { due: self.due.load(Ordering::Relaxed), ..e };
            self.written.store(w.wrapping_add(1), Ordering::Release);
        }
        self.busy.store(false, Ordering::Release);
        room
    }

    fn pop(&self) -> Option<KeyEvent> {
        let r = self.read.load(Ordering::Relaxed);
        if r == self.written.load(Ordering::Acquire) {
            return None;
        }
        let items = unsafe { &*self.items.get() };
        let e = items[r % items.len()];
        if e.due != 0 {
            let now = self.clock.load(Ordering::Relaxed);
            if self.obey.load(Ordering::Relaxed) && e.due > now {
                return None; // what comes after it waits too: the order of the events is the order of the keys
            }
            let n = self.timed.load(Ordering::Relaxed);
            for (place, value) in self.times[n % TIMES].iter().zip([e.index as i64 * 2 + (e.kind == KEY_PIPE_ON) as i64, e.due, now]) {
                place.store(value, Ordering::Relaxed);
            }
            self.timed.store(n + 1, Ordering::Release);
        }
        self.read.store(r.wrapping_add(1), Ordering::Release);
        Some(e)
    }

    /// Frames rendered since the engine was made.
    pub fn clock(&self) -> i64 {
        self.clock.load(Ordering::Acquire)
    }

    /// The block has rendered `frames` more.
    pub fn pass(&self, frames: usize) {
        self.clock.fetch_add(frames as i64, Ordering::AcqRel);
    }

    /// The keys pushed from now on are due at `frame` (0 = at once). By whoever sends a piece, for its own keys.
    pub fn set_due(&self, frame: i64, obey: bool) {
        self.obey.store(obey, Ordering::Relaxed);
        self.due.store(frame, Ordering::Relaxed);
    }

    /// How many frames of the next `frames` to render before looking at the keys again (the block's thread only).
    pub fn until_due(&self, frames: usize) -> usize {
        let (mut r, w) = (self.read.load(Ordering::Relaxed), self.written.load(Ordering::Acquire));
        let (items, now) = (unsafe { &*self.items.get() }, self.clock());
        while r != w && self.obey.load(Ordering::Relaxed) {
            let due = items[r % items.len()].due;
            if due > now {
                let cut = ((due - now) as u64).div_ceil(DUE_GRAIN as u64).saturating_mul(DUE_GRAIN as u64).min(frames as u64) as usize;
                // Never a crumb at the end (a PC's 256: 240 + 16): its fixed costs on a few frames would look like a late
                // block to the governor; the key waits for the next block instead, half a grain at most
                return if frames - cut < DUE_GRAIN / 2 { frames } else { cut };
            }
            r = r.wrapping_add(1);
        }
        frames
    }

    /// The times of the last keys that had one, oldest first, three numbers each (see `times`); how many were written.
    pub fn times(&self, out: &mut [i64]) -> usize {
        let n = self.timed.load(Ordering::Acquire);
        let count = n.min(TIMES).min(out.len() / 3);
        for (k, to) in out.chunks_exact_mut(3).take(count).enumerate() {
            for (value, place) in to.iter_mut().zip(&self.times[(n - count + k) % TIMES]) {
                *value = place.load(Ordering::Relaxed);
            }
        }
        count
    }

    /// Events waiting to be taken.
    pub fn waiting(&self) -> usize {
        self.written.load(Ordering::Acquire).wrapping_sub(self.read.load(Ordering::Acquire))
    }

    /// Events taken so far.
    pub fn taken(&self) -> u64 {
        self.read.load(Ordering::Acquire) as u64
    }
}

/// What the keys need of the settings, as they are when the keys are taken. Same layout as NativeKeySettings in C#.
#[repr(C)]
#[derive(Clone, Copy)]
pub struct KeySettings {
    /// Cents added to each pipe by the organist's voicing (null = none); kept by the control side while a plan names it.
    pub voicing_cents: *const f32,
    pub voicing_cents_len: i32,
    pub rate: i32,
    pub release_alignment: i32,
    pub release_tail_ms: i32,
    pub extend_releases: i32,
    /// 1 = `temperament` holds the cents of the twelve notes, C first.
    pub temperament_on: i32,
    /// The master gain a voice starts from (the block glides to its target from there).
    pub start_master: f32,
    pub random_detune_cents: f32,
    /// ReleaseExtension.SegmentSeconds.
    pub extension_segment_seconds: f32,
    pub pad_f: f32,
    pub mic_gain: [f32; 16],
    pub temperament: [f32; 12],
}

impl KeySettings {
    pub fn none() -> KeySettings {
        // SAFETY: numbers and a pointer: all zeros is a value
        let mut s: KeySettings = unsafe { std::mem::zeroed() };
        s.rate = 48000;
        s.mic_gain = [1.0; 16];
        s
    }

    fn mic_gain(&self, microphone: i32) -> f32 {
        usize::try_from(microphone).ok().and_then(|m| self.mic_gain.get(m)).copied().unwrap_or(1.0)
    }

    fn voicing_cents(&self, pipe: usize) -> f32 {
        if self.voicing_cents.is_null() || pipe >= self.voicing_cents_len.max(0) as usize { 0.0 } else { unsafe { *self.voicing_cents.add(pipe) } }
    }
}

pub const SAMPLE_DEMAND: i32 = 1;
pub const SAMPLE_TAIL: i32 = 2;

/// A sample as the keys need it: what of it is always in memory. Same layout as NativeSampleDesc in C#.
#[repr(C)]
#[derive(Clone, Copy)]
pub struct SampleDesc {
    /// The frames always in memory, from the first: the whole sample, or its start when it is read on demand.
    pub data: *const i16,
    pub low: *const u8,
    /// A sample read on demand with a cue point: its first moments from there (null = none).
    pub window: *const i16,
    pub window_low: *const u8,
    /// A sample read on demand: where its decoders say what is in memory of it (demand.rs; null = nowhere, a
    /// voice stays on its start). Made by `ripieno_decoders_add`; the organ keeps it alive.
    pub rest: *const Rest,
    /// Frames of the whole sample.
    pub frames: i32,
    /// Frames `data` holds.
    pub readable: i32,
    pub channels: i32,
    pub rate: i32,
    pub window_start: i32,
    pub window_frames: i32,
    /// SAMPLE_DEMAND: read on demand; SAMPLE_TAIL: its tail is decoded while it plays.
    pub flags: i32,
    pub loops_at: i32,
    pub loops: i32,
    /// The cents its frames were retuned by when the organ was loaded (the baking: 0 = as recorded). A note on it is
    /// tuned by what is left, so a pipe at the pitch it was baked for copies its frames, and any other pipe or tuning
    /// is filtered as ever, at the right pitch. Where C# had a pad: a library or a caller that knows nothing says 0.
    pub baked_cents: f32,
}

/// Same layout as NativeLoopDesc in C#.
#[repr(C)]
#[derive(Clone, Copy)]
pub struct LoopDesc {
    pub start: i32,
    /// Inclusive.
    pub end: i32,
    /// LoopSmoothing: 0 = seamless.
    pub crossfade: i32,
    pub pad: i32,
}

/// Same layout as NativeAttackDesc in C#.
#[repr(C)]
#[derive(Clone, Copy)]
pub struct AttackDesc {
    pub sample: i32,
    pub tremulant_state: i32,
    pub release_crossfade_ms: i32,
    /// Index of its phase table, -1 = none.
    pub aligner: i32,
}

/// Same layout as NativeReleaseDesc in C#.
#[repr(C)]
#[derive(Clone, Copy)]
pub struct ReleaseDesc {
    pub sample: i32,
    pub start: i32,
    pub tremulant_state: i32,
    pub max_key_press: i32,
    pub crossfade_ms: i32,
    pub aligner: i32,
    pub extension_decay: f32,
    pub pad: i32,
}

pub const PIPE_PRESENT: i32 = 1;
pub const PIPE_ACCEPTS_RETUNING: i32 = 2;
pub const PIPE_PERCUSSIVE: i32 = 4;
pub const PIPE_INDEPENDENT_RELEASE: i32 = 8;

/// Same layout as NativePipeDesc in C#.
#[repr(C)]
#[derive(Clone, Copy)]
pub struct PipeDesc {
    /// A synthetic pipe played live (null = a sampled one).
    pub synth_table: *const PipeTable,
    pub windchest: i32,
    pub midi_key: i32,
    pub physical_pipe: i32,
    pub microphone: i32,
    pub noise_kind: i32,
    pub flags: i32,
    pub default_crossfade_ms: i32,
    pub attacks_at: i32,
    pub attacks: i32,
    pub releases_at: i32,
    pub releases: i32,
    pub pad: i32,
    pub pitch_cents: f32,
    pub gain: f32,
    /// SimulatedStereo.PanOf.
    pub pan: f32,
    pub pad_f: f32,
}

struct Sample {
    d: SampleDesc,
    /// False = nothing of it can be read: a note on it does not sound.
    ok: bool,
    /// `d.rest`, kept alive.
    rest: Option<Arc<Rest>>,
    loops: Vec<LoopDesc>,
    /// LoopSmoothing of each loop: measured after the load too (`Organ::update`).
    crossfades: Vec<AtomicI32>,
    /// What is always in memory of it is held in RAM (lock.rs) until the sample goes.
    locked: bool,
}

impl Drop for Sample {
    fn drop(&mut self) {
        if self.locked {
            for (ptr, bytes) in self.always_in_memory() {
                crate::lock::release(ptr, bytes);
            }
        }
    }
}

impl Sample {
    /// The memory the description points at: the frames and their low bytes, the same at the cue point.
    fn always_in_memory(&self) -> [(*const u8, usize); 4] {
        let d = &self.d;
        let (frames, window) = (d.readable.max(0) as usize * d.channels.max(0) as usize, d.window_frames.max(0) as usize * d.channels.max(0) as usize);
        [(d.data.cast(), frames * 2), (d.low, frames), (d.window.cast(), window * 2), (d.window_low, window)]
    }

    fn looped(&self, index: usize) -> Option<LoopDesc> {
        let mut l = *self.loops.get(index)?;
        l.crossfade = self.crossfades[index].load(Ordering::Relaxed);
        Some(l)
    }
}

struct Attack {
    d: AttackDesc,
    sample: Sample,
    aligner: Option<Box<[i32; ALIGN_INTS]>>,
}

struct Release {
    d: ReleaseDesc,
    /// ReleaseExtension's decay (bits of the f32): measured after the load too.
    extension_decay: AtomicU32,
    sample: Sample,
    aligner: Option<Box<[i32; ALIGN_INTS]>>,
}

/// Sounding states of a synthetic pipe waiting for a note: made by the control side, taken by the block, which puts
/// them back when their note has ended (`Audio::give_back`).
const SYNTH_READY: usize = 4;
/// With fewer waiting the control side is told to make more (`Back::low`): a key struck again finds the state of the
/// note before still dying away.
const SYNTH_WANTED: usize = 2;

pub struct Pipe {
    d: PipeDesc,
    /// The pipe's gain (bits of the f32): trimmed after the load too.
    gain: AtomicU32,
    attacks: Vec<Attack>,
    releases: Vec<Release>,
    ready: [AtomicPtr<SynthVoice>; SYNTH_READY],
}

/// The flat description of pipes the control side hands over (see the `*Desc` structures).
pub struct Flat<'a> {
    pub attacks: &'a [AttackDesc],
    pub releases: &'a [ReleaseDesc],
    pub samples: &'a [SampleDesc],
    pub loops: &'a [LoopDesc],
    /// Phase tables, `ALIGN_INTS` numbers each.
    pub aligners: &'a [i32],
}

impl Flat<'_> {
    /// The sample at `index`; one that cannot be played (no frames in memory, an index out of the arrays) keeps its
    /// place among the attacks or the releases of its pipe, so the control side counts them as the engine does.
    fn sample(&self, index: i32) -> Sample {
        let found = usize::try_from(index).ok().and_then(|i| self.samples.get(i)).copied();
        // SAFETY: numbers and null pointers
        let d = found.unwrap_or(unsafe { std::mem::zeroed() });
        let ok = found.is_some() && !d.data.is_null() && (d.channels == 1 || d.channels == 2) && d.rate > 0 && d.readable >= 0;
        let (at, n) = (d.loops_at.max(0) as usize, d.loops.max(0) as usize);
        let loops = self.loops.get(at..at + n).map_or(Vec::new(), |l| l.to_vec());
        // SAFETY: made by `ripieno_decoders_add` (an Arc) and alive while the caller describes the sample
        let rest = (!d.rest.is_null() && d.flags & SAMPLE_DEMAND != 0).then(|| unsafe {
            Arc::increment_strong_count(d.rest);
            Arc::from_raw(d.rest)
        });
        let mut sample = Sample { d, ok, rest, crossfades: loops.iter().map(|l| AtomicI32::new(l.crossfade)).collect(), loops, locked: false };
        // In trial: the start of a sample read on demand never leaves the RAM (the mix would wait for the disk)
        if ok && d.flags & SAMPLE_DEMAND != 0 && crate::lock::on() {
            for (ptr, bytes) in sample.always_in_memory() {
                crate::lock::hold(ptr, bytes);
            }
            sample.locked = true;
        }
        sample
    }

    fn aligner(&self, index: i32) -> Option<Box<[i32; ALIGN_INTS]>> {
        let at = usize::try_from(index).ok()? * ALIGN_INTS;
        let table: &[i32; ALIGN_INTS] = self.aligners.get(at..at + ALIGN_INTS)?.try_into().ok()?;
        Some(Box::new(*table))
    }

    pub fn pipe(&self, d: &PipeDesc) -> Pipe {
        let range = |at: i32, n: i32| at.max(0) as usize..(at.max(0) + n.max(0)) as usize;
        let attacks = self.attacks.get(range(d.attacks_at, d.attacks)).unwrap_or(&[]);
        let releases = self.releases.get(range(d.releases_at, d.releases)).unwrap_or(&[]);
        Pipe {
            d: *d,
            gain: AtomicU32::new(d.gain.to_bits()),
            attacks: attacks.iter().map(|a| Attack { d: *a, sample: self.sample(a.sample), aligner: self.aligner(a.aligner) }).collect(),
            releases: releases.iter().map(|r| Release { d: *r, extension_decay: AtomicU32::new(r.extension_decay.to_bits()), sample: self.sample(r.sample), aligner: self.aligner(r.aligner) }).collect(),
            ready: std::array::from_fn(|_| AtomicPtr::new(std::ptr::null_mut())),
        }
    }
}

impl Drop for Pipe {
    /// The states still waiting for a note go with the pipe (the control side takes out the ones it wants back first).
    fn drop(&mut self) {
        for r in &mut self.ready {
            let state = std::mem::replace(r.get_mut(), std::ptr::null_mut());
            if !state.is_null() {
                // SAFETY: made by `ripieno_synth_voice_new` (a Box), and handed to the pipe for good
                drop(unsafe { Box::from_raw(state) });
            }
        }
    }
}

impl Pipe {
    /// A sounding state for the pipe's next note (control side); false when there is no room for it.
    pub fn put_synth(&self, state: *mut SynthVoice) -> bool {
        !state.is_null() && self.ready.iter().any(|r| r.compare_exchange(std::ptr::null_mut(), state, Ordering::AcqRel, Ordering::Relaxed).is_ok())
    }

    /// A state that waits, taken out (null = none).
    pub fn take_synth(&self) -> *mut SynthVoice {
        for r in &self.ready {
            let state = r.swap(std::ptr::null_mut(), Ordering::AcqRel);
            if !state.is_null() {
                return state;
            }
        }
        std::ptr::null_mut()
    }

    /// States waiting for a note.
    pub fn waiting(&self) -> usize {
        self.ready.iter().filter(|r| !r.load(Ordering::Acquire).is_null()).count()
    }

    fn present(&self) -> bool {
        self.d.flags & PIPE_PRESENT != 0
    }

    fn gain(&self) -> f32 {
        f32::from_bits(self.gain.load(Ordering::Relaxed))
    }

    /// Takes from `new` (the same pipe described again) what is measured after the load: the gain, how the releases
    /// cut short go on, the smoothing of the loops. Any thread.
    fn update(&self, new: &Pipe) {
        self.gain.store(new.d.gain.to_bits(), Ordering::Relaxed);
        let samples = self.attacks.iter().map(|a| &a.sample).zip(new.attacks.iter().map(|a| &a.sample));
        if self.attacks.len() == new.attacks.len() && self.releases.len() == new.releases.len() {
            for (r, n) in self.releases.iter().zip(&new.releases) {
                r.extension_decay.store(n.d.extension_decay.to_bits(), Ordering::Relaxed);
            }
            for (mine, theirs) in samples.chain(self.releases.iter().map(|r| &r.sample).zip(new.releases.iter().map(|r| &r.sample))) {
                for (c, l) in mine.crossfades.iter().zip(&theirs.loops) {
                    c.store(l.crossfade, Ordering::Relaxed);
                }
            }
        }
    }
}

/// What the block keeps of an organ while it plays it.
struct Playing {
    /// Pipe -> the slot of its attack, -1 = none.
    pipe_voice: Vec<i32>,
    /// The random detune drawn for a physical pipe and the frame it was drawn at: its other microphones reuse it.
    detune_cents: Vec<f32>,
    detune_frame: Vec<i64>,
    /// The wave tremulant of every windchest as the held notes were last switched to.
    wave: Vec<bool>,
    /// The reservoirs and the tremulants (wind.rs).
    winds: Winds,
    /// Pipes whose clicking loop has been told (`EVENT_CLICKING_LOOP`).
    loop_told: Vec<bool>,
    /// Pipes replaced while the organ plays: freed with it.
    replaced: Vec<*mut Pipe>,
}

/// An organ as the keys need it: made by the control side at load (`ripieno_organ_new`), freed by it once the engine
/// has taken the install of another (`Published::epoch`).
pub struct Organ {
    pipes: Vec<AtomicPtr<Pipe>>,
    playing: UnsafeCell<Playing>,
}

unsafe impl Sync for Organ {}
unsafe impl Send for Organ {}

impl Organ {
    /// `links`: pairs (windchest, tremulant) saying which tremulants act on which windchest.
    pub fn new(pipes: &[PipeDesc], flat: &Flat, windchests: usize, tremulants: &[TremulantDesc], links: &[i32]) -> Organ {
        let n = pipes.len();
        Organ {
            pipes: pipes.iter().map(|d| AtomicPtr::new(Box::into_raw(Box::new(flat.pipe(d))))).collect(),
            playing: UnsafeCell::new(Playing {
                pipe_voice: vec![-1; n],
                detune_cents: vec![0.0; n],
                detune_frame: vec![-1; n],
                wave: vec![false; windchests],
                winds: Winds::new(windchests, tremulants, links),
                loop_told: vec![false; n],
                replaced: Vec::with_capacity(64),
            }),
        }
    }

    pub fn has_real_wind(&self) -> bool {
        // SAFETY: read by the control side before the organ plays, or by tests
        unsafe { &*self.playing.get() }.winds.has_real()
    }

    /// The organ's own wind (`Winds::bring`), before any engine plays it.
    pub fn bring_wind(&self, of_pipe: &[i32], need: &[f32], pitch_share: &[f32], level_share: &[f32], shapes: &[crate::wind::WindShape]) {
        // SAFETY: nobody plays the organ yet (the caller's promise), so nothing else touches `playing`
        unsafe { &mut *self.playing.get() }.winds.bring(of_pipe, need, pitch_share, level_share, shapes);
    }

    /// The pipe at `index` as the organ was made (for the control side: its pool of synthetic states); null = none.
    pub fn pipe(&self, index: usize) -> *mut Pipe {
        self.pipes.get(index).map_or(std::ptr::null_mut(), |p| p.load(Ordering::Acquire))
    }

    /// The same pipes described again after something was measured on them (see `Pipe::update`). Any thread but
    /// never two at once.
    pub fn update(&self, pipes: &[PipeDesc], flat: &Flat) {
        for (mine, d) in self.pipes.iter().zip(pipes) {
            // SAFETY: a pipe lives as long as its organ
            unsafe { (*mine.load(Ordering::Acquire)).update(&flat.pipe(d)) };
        }
    }
}

impl Drop for Organ {
    fn drop(&mut self) {
        let playing = self.playing.get_mut();
        for p in self.pipes.drain(..).map(AtomicPtr::into_inner).chain(playing.replaced.drain(..)) {
            drop(unsafe { Box::from_raw(p) });
        }
    }
}

/// .NET's `new Random(seed)` (the subtractive generator it keeps for seeded use): the engine it replaces drew the
/// loop of every note and its detune from `Random(1)`, and the same notes must come out.
pub struct NetRandom {
    seed: [i32; 56],
    next: usize,
    nextp: usize,
}

impl NetRandom {
    pub fn new(seed: i32) -> NetRandom {
        let mut a = [0i32; 56];
        let subtraction = if seed == i32::MIN { i32::MAX } else { seed.abs() };
        let mut mj = 161803398 - subtraction;
        a[55] = mj;
        let mut mk = 1i32;
        let mut ii = 0usize;
        for _ in 1..55 {
            ii += 21;
            if ii >= 55 {
                ii -= 55;
            }
            a[ii] = mk;
            mk = mj.wrapping_sub(mk);
            if mk < 0 {
                mk = mk.wrapping_add(i32::MAX);
            }
            mj = a[ii];
        }
        for _ in 1..5 {
            for i in 1..56 {
                let mut n = i + 30;
                if n >= 55 {
                    n -= 55;
                }
                a[i] = a[i].wrapping_sub(a[1 + n]);
                if a[i] < 0 {
                    a[i] = a[i].wrapping_add(i32::MAX);
                }
            }
        }
        NetRandom { seed: a, next: 0, nextp: 21 }
    }

    /// Random.NextDouble.
    pub fn unit(&mut self) -> f64 {
        self.next = if self.next + 1 >= 56 { 1 } else { self.next + 1 };
        self.nextp = if self.nextp + 1 >= 56 { 1 } else { self.nextp + 1 };
        let mut v = self.seed[self.next].wrapping_sub(self.seed[self.nextp]);
        if v == i32::MAX {
            v -= 1;
        }
        if v < 0 {
            v = v.wrapping_add(i32::MAX);
        }
        self.seed[self.next] = v;
        v as f64 * (1.0 / i32::MAX as f64)
    }

    /// Random.Next(max).
    pub fn below(&mut self, max: i32) -> i32 {
        (self.unit() * max as f64) as i32
    }
}

/// What the block needs of a voice beside its state: where its pipe stands in the organ.
#[derive(Clone, Copy)]
pub struct Meta {
    pub windchest: i32,
    pub microphone: i32,
    pub noise_kind: i32,
    pub pan: f32,
    /// Wind its pipe draws (`wind::pipe_need`).
    pub wind_need: f32,
    /// A synthetic voice: the pipe its sounding state came from and goes back to (null = none, or of an organ gone).
    pub home: *const Pipe,
    /// A sample read on demand: what the block keeps of its voice (demand.rs).
    pub fed: Fed,
    /// Tests: the targets and the lane are these, whatever the plan says.
    pub fixed: Option<([f32; 4], f64, i32)>,
    /// Its wind lane (windlane.rs): `LANE_NONE` = mixed by itself, `LANE_WANTED` = to be given one at its first block,
    /// else the lane + 1. And the step of the random detune the lane plays for it, in cents.
    pub lane: u16,
    pub lane_cents: f32,
    /// The cents the sample it plays was baked by (`SampleDesc::baked_cents`): its release reckons from them.
    pub baked: f32,
    /// The rate of that sample: a release at another rate is stepped by the ratio.
    pub rate: i32,
}

/// A note this near (in cents) to the pitch its sample was baked for is at that pitch: the baking nudges the pitch so
/// that a loop is a whole number of frames (bake.rs: 0.02 cent, up to 0.05 for a loop too long to be written twice),
/// and the sums made here and there differ by a crumb. Baking.NearCents in C# says the same.
const BAKED_NEAR: f64 = 0.05;

pub const LANE_NONE: u16 = 0;
pub const LANE_WANTED: u16 = u16::MAX;

impl Meta {
    pub const NONE: Meta = Meta { windchest: -1, microphone: -1, noise_kind: 0, pan: 0.0, wind_need: 0.0, home: std::ptr::null(), fed: Fed::NONE, fixed: None, lane: LANE_NONE, lane_cents: 0.0, baked: 0.0, rate: 0 };
}

/// The longest a note waits for a block with room: beyond this a chord would be heard spread.
const HOLD_BACK_SECONDS: f64 = 0.012;

/// GrandOrgue's staccato model (CreateReleaseSampler): a recorded release carries the full reverberation of a long
/// note, but after a short note the room has not filled up yet, so the release is faded out early. The time the room
/// needs grows with the release length (100 ms for releases up to 1 s, 350 ms from 5 s up); a note shorter than that
/// gets a release that dies in that time plus up to 6 s in proportion to how long it was held. 0 = the whole release.
pub fn staccato_decay_ms(held_ms: i32, release_frames: i32, release_rate: i32) -> i32 {
    if release_rate <= 0 {
        return 0;
    }
    let full = ((60 * release_frames as i64 / release_rate as i64) as i32 + 40).clamp(100, 350);
    if held_ms >= full {
        return 0;
    }
    full + (6000 * held_ms as i64 / full as i64) as i32
}

/// GrandOrgue's "scaled releases": a note released during its attack has not reached full volume yet, so its release
/// is softer (20% at once, 100% after the attack time).
pub fn scaled_release_gain(mut midi_key: i32, held_ms: i32) -> f32 {
    if midi_key > 133 || midi_key <= 0 {
        midi_key = 60;
    }
    let attack_ms = if midi_key >= 96 { 50.0 } else if midi_key < 24 { 500.0 } else { 500.0 + (24.0 - midi_key as f32) * 6.25 };
    if held_ms as f32 >= attack_ms {
        return 1.0;
    }
    let x = held_ms as f32 / attack_ms;
    0.2 + 0.8 * (2.0 * x - x * x)
}

/// GrandOrgue picks, among the releases recorded with the same tremulant state, the one with the smallest
/// MaxKeyPressTime that still covers how long the key was held (-1 = no limit); any state when none has the same.
fn pick_release(releases: &[Release], tremulant_state: i32, held_ms: i32) -> Option<usize> {
    let pick = |same_only: bool| {
        let mut best: Option<usize> = None;
        for (k, r) in releases.iter().enumerate() {
            if same_only && r.d.tremulant_state != tremulant_state {
                continue;
            }
            let max = r.d.max_key_press as u32; // -1 becomes "infinite", as in GrandOrgue
            if (max as i64) < held_ms as i64 {
                continue;
            }
            if best.is_none_or(|b| releases[b].d.max_key_press as u32 > max) {
                best = Some(k);
            }
        }
        best
    };
    pick(true).or_else(|| pick(false))
}

fn pick_attack(attacks: &[Attack], trem_on: bool) -> usize {
    let wanted = trem_on as i32;
    attacks.iter().position(|a| a.d.tremulant_state == wanted).or_else(|| attacks.iter().position(|a| a.d.tremulant_state == -1)).unwrap_or(0)
}

/// ReleaseAlignTable.PositionFor plus the fraction of where the voice followed is: the start in phase with it.
fn start_in_phase(table: &[i32; ALIGN_INTS], followed: &Voice) -> f64 {
    let (max_amplitude, max_slope) = (table[0], table[1]);
    let at = followed.pos as i32;
    let (previous, current) = (followed.frame_sum(at), followed.frame_sum(at + 1));
    let slope = bucket(current - previous + max_slope - 1, max_slope, 2);
    let amplitude = bucket(current + max_amplitude - 1, max_amplitude, 32);
    table[2 + slope * 32 + amplitude] as f64 + (followed.pos - followed.pos.floor())
}

/// What a voice starts with, beside its sample: Voice.Start in C#, before this.
struct Start {
    pos: f64,
    step: f64,
    looped: Option<LoopDesc>,
    gain: f32,
    is_release: bool,
    tremulant_state: i32,
    release_crossfade_ms: i32,
    fade_in_frames: i32,
    decay_frames: i32,
    section: i32,
    /// The voice copies its frames and may share a wind lane, which plays this step of the random detune (cents).
    lane: Option<f32>,
}

impl Audio {
    fn organ<'a>(&self) -> Option<(&'a [AtomicPtr<Pipe>], &'a mut Playing)> {
        // SAFETY: the control side keeps the organ until the engine has taken another (longer than any use here);
        // only the block touches `playing`
        let organ: &'a Organ = unsafe { self.organ.as_ref()? };
        Some((organ.pipes.as_slice(), unsafe { &mut *organ.playing.get() }))
    }

    /// The reservoirs and the tremulants of the organ playing.
    pub(crate) fn winds<'a>(&self) -> Option<&'a mut Winds> {
        self.organ().map(|(_, playing)| &mut playing.winds)
    }

    /// What of the organ's own wind `pipe` shares with the pipes that get the same pitch (`Winds::class_of`).
    pub(crate) fn wind_class(&self, pipe: i32) -> (u32, u32) {
        match (usize::try_from(pipe), self.winds()) {
            (Ok(pipe), Some(winds)) => winds.class_of(pipe),
            _ => (0, 0),
        }
    }

    pub(crate) fn chest(&self, windchest: i32) -> ChestNow {
        usize::try_from(windchest).ok().filter(|w| *w < self.chest_count).map_or(ChestNow::NONE, |w| self.chests[w])
    }

    /// Where `pipe` is on its windchest: the windchest, and the pipe's own wind when the organ brings one (wind.rs,
    /// `RealWind`). The one place a voice learns its wind from.
    pub(crate) fn chest_of(&self, windchest: i32, pipe: usize) -> ChestNow {
        let mut chest = self.chest(windchest);
        if let Some(winds) = self.winds() {
            let (pitch, amplitude) = winds.of_pipe(pipe);
            // Untouched when there is nothing: the same bits as before for an organ without its own wind
            if pitch != 1.0 || amplitude != 1.0 {
                chest.pitch *= pitch;
                chest.gain *= amplitude;
            }
        }
        chest
    }


    /// The keys that came in since the last time, in order. `frames`: the block they are taken for; `in_block`: by
    /// the block itself (a note held back has then waited one block more).
    pub(crate) fn take_keys(&mut self, queue: &KeyQueue, set: &KeySettings, frames: usize, in_block: bool) {
        let mut room = -1; // not counted yet: only when a note is to start
        loop {
            let e = match self.held_back.take().or_else(|| queue.pop()) {
                Some(e) => e,
                None => break,
            };
            if e.kind == KEY_PIPE_ON {
                if room < 0 {
                    // The notes have waited long enough: they start whatever the room
                    let waited = self.blocks_held_back >= ((HOLD_BACK_SECONDS * set.rate as f64 / frames.max(1) as f64) as i32).max(1);
                    room = if waited { i32::MAX } else { self.start_room().max(0) };
                }
                if room == 0 {
                    // What comes after it waits too: the order of the events is the order of the keys
                    self.held_back = Some(e);
                    self.blocks_held_back += in_block as i32;
                    return;
                }
                if room != i32::MAX {
                    room -= 1;
                }
            }
            match e.kind {
                KEY_INSTALL => self.install(e.ptr as *mut Organ),
                KEY_SET_PIPE => self.set_pipe(e.index, e.ptr as *mut Pipe),
                KEY_TREMULANT => {
                    if let Some(winds) = self.winds() {
                        winds.switch(e.index, !e.ptr.is_null());
                        self.switch_attacks(set);
                    }
                }
                KEY_ALL_OFF => {
                    for s in 0..self.high {
                        if self.alive[s] {
                            self.stop(s);
                        }
                    }
                }
                KEY_PIPE_ON => self.start_pipe(e.index, set),
                KEY_PIPE_OFF => self.release_pipe(e.index, set),
                _ => {}
            }
        }
        self.blocks_held_back = 0;
    }

    fn install(&mut self, organ: *mut Organ) {
        self.stuck = 0;
        self.full = false;
        for s in 0..self.high {
            if self.alive[s] {
                self.alive[s] = false;
                self.let_go(s);
            }
            // The states go back to the pipes of the organ that leaves, which frees them with itself; one that
            // finds no room anywhere waits in its slot without a pipe to go back to (that organ will be gone)
            if !self.give_back(s) {
                self.meta[s].home = std::ptr::null();
                self.stuck += 1;
            }
        }
        self.organ = organ;
        self.epoch = self.epoch.wrapping_add(1);
        self.crew = crate::crew::Crew::new(); // what a voice costs is learnt again with every organ
        self.out.epoch = self.epoch;
        self.chest_count = 0;
    }

    fn set_pipe(&mut self, index: i32, pipe: *mut Pipe) {
        if pipe.is_null() {
            return;
        }
        let Some((pipes, playing)) = self.organ() else { return };
        let Some(place) = usize::try_from(index).ok().and_then(|i| pipes.get(i)) else { return };
        let old = place.swap(pipe, Ordering::AcqRel);
        if playing.replaced.len() < playing.replaced.capacity() {
            playing.replaced.push(old); // (beyond that the pipe replaced is never freed: a few hundred bytes)
        }
    }

    /// The voice ends here: its slot is free for another, its pipe no longer has an attack.
    pub(crate) fn stop(&mut self, s: usize) {
        self.alive[s] = false;
        self.full = false;
        self.let_go(s);
        if !self.give_back(s) {
            self.stuck += 1;
        }
        let v = &self.slots[s];
        // It ran off the end of its sample while still audible: a click, for the log of what was heard
        if v.end_level > self.abrupt_floor && v.end_level > v.life_peak * self.abrupt_ratio {
            self.back.tell(Event { kind: EVENT_ABRUPT_END, slot: s as i32, generation: v.generation, pipe: v.pipe, section: v.section, value: v.end_level / v.life_peak, stamp: 0 });
        }
        if v.is_release == 0 {
            if let Some((_, playing)) = self.organ() {
                if let Some(held) = usize::try_from(v.pipe).ok().and_then(|p| playing.pipe_voice.get_mut(p)) {
                    if *held == s as i32 {
                        *held = -1;
                    }
                }
            }
        }
    }

    /// The sounding state of the synthetic voice that ended in slot `s` goes back to its pipe for a later note, with
    /// nothing of .NET in between (until 10 Dec 2026 the control side took it back, and the slot waited for it); a
    /// pipe with no room hands it to the control side to free. False when neither has room: it stays in the slot,
    /// which no note takes meanwhile (`allocate`), and is tried again at the next block (`give_back_stuck`).
    fn give_back(&mut self, s: usize) -> bool {
        let state = self.slots[s].synth;
        if state.is_null() {
            return true;
        }
        let home = self.meta[s].home;
        // SAFETY: a pipe lives as long as its organ, and `home` is forgotten when another organ is installed
        let given = (!home.is_null() && unsafe { (*home).put_synth(state) }) || self.back.spare.push(Spare(state));
        if given {
            self.slots[s].synth = std::ptr::null_mut();
        }
        given
    }

    /// The states that found no room when their voices ended, tried again.
    pub(crate) fn give_back_stuck(&mut self) {
        if self.stuck == 0 {
            return;
        }
        self.stuck = 0;
        self.full = false;
        for s in 0..self.high {
            if !self.alive[s] && !self.give_back(s) {
                self.stuck += 1;
            }
        }
    }

    fn begin_fade_out(&mut self, s: usize, ms: i32, rate: i32) {
        let frames = (ms as i64 * rate as i64 / 1000).max(1) as f32;
        self.slots[s].fade_delta = -self.slots[s].fade / frames;
    }

    /// A free slot for `pipe`; when all are busy the oldest release is cut (told to the control side), None when
    /// there is none to cut.
    fn allocate(&mut self, pipe: i32) -> Option<usize> {
        // From where the last one was found: searched from the first every time, a full-organ chord change on a big
        // organ (1500 voices started in one block, 2000 sounding) looked at three million voices
        let count = self.slots.len();
        let mut i = self.free_hint;
        for _ in 0..if self.full { 0 } else { count } {
            if i >= count {
                i = 0;
            }
            // (a synthetic voice that ended keeps its slot while its state has found no room to go back to)
            if !self.alive[i] && self.slots[i].synth.is_null() {
                self.free_hint = i + 1;
                return Some(i);
            }
            i += 1;
        }
        // All busy: the oldest release tail goes, the least audible thing playing
        let oldest = self.oldest_release();
        match oldest {
            Some(s) => {
                self.out.cuts += 1;
                self.out.cut_pipe = self.slots[s].pipe;
                self.out.cut_level = self.slots[s].last_peak;
                self.stop(s);
            }
            None => {
                self.out.dropped += 1;
                self.out.dropped_pipe = pipe;
            }
        }
        // (the slot just cut is taken by whoever asked)
        self.full = true;
        oldest
    }

    /// The oldest release sounding, the lowest slot among equals. The releases are put in order once for all the notes
    /// that start together: looked for from the first slot at every note (until 28 Dec 2026), a chord of a thousand
    /// pipes over 4096 busy slots looked at millions of voices and its block came late, a crackle at every chord.
    fn oldest_release(&mut self) -> Option<usize> {
        let now = self.out.frames_total as i64;
        if self.oldest_at != now {
            self.oldest_at = now;
            self.oldest.clear();
            for s in 0..self.slots.len().min(self.oldest.capacity()) {
                let v = &self.slots[s];
                // Those born in this block are younger than all the others: not worth ordering
                if self.alive[s] && v.is_release != 0 && v.start_frame < now {
                    self.oldest.push((v.start_frame, s as u32, v.generation));
                }
            }
            self.oldest.sort_unstable_by(|a, b| b.cmp(a));
        }
        while let Some((from, s, generation)) = self.oldest.pop() {
            let v = &self.slots[s as usize];
            // Not one that ended meanwhile, nor another voice in its slot
            if self.alive[s as usize] && v.is_release != 0 && v.generation == generation && v.start_frame == from {
                return Some(s as usize);
            }
        }
        (0..self.slots.len()).filter(|s| self.alive[*s] && self.slots[*s].is_release != 0).min_by_key(|s| self.slots[*s].start_frame)
    }

    /// GrandOrgue's randomize speaking, up to the cents of the settings either way: drawn once per key press for a
    /// physical pipe, so its microphone perspectives (started at the same frame) move together instead of beating.
    fn random_detune(&mut self, d: &PipeDesc, pipe: usize, playing: &mut Playing, set: &KeySettings) -> f32 {
        if set.random_detune_cents <= 0.0 {
            return 0.0;
        }
        let draw = |r: &mut NetRandom| ((r.unit() * 2.0 - 1.0) * set.random_detune_cents as f64) as f32;
        let physical = if d.physical_pipe >= 0 && (d.physical_pipe as usize) < playing.detune_cents.len() { d.physical_pipe as usize } else { pipe };
        if physical >= playing.detune_cents.len() {
            return draw(&mut self.random);
        }
        let frame = self.out.frames_total as i64;
        if playing.detune_frame[physical] != frame {
            playing.detune_frame[physical] = frame;
            playing.detune_cents[physical] = draw(&mut self.random);
        }
        playing.detune_cents[physical]
    }

    /// Cents a new note is tuned by: the set's own tuning, the diapason, the random detune, the voicing of the pipe
    /// and the temperament. The same for a sample and for a synthetic pipe.
    /// `whole`: the sample is at the engine's rate. Then a note at 0 cents copies its frames, and with the wind lanes on
    /// its random detune is not put into its step: the nearest of a few steps is given back for the lane to play.
    /// `baked`: the cents the sample was retuned by at the load, which the note no longer needs.
    fn note_cents(&mut self, d: &PipeDesc, pipe: usize, playing: &mut Playing, set: &KeySettings, whole: bool, baked: f32) -> (f64, Option<f32>) {
        let detune = self.random_detune(d, pipe, playing, set);
        let mut cents = (d.pitch_cents + self.cents + set.voicing_cents(pipe)) as f64;
        if set.temperament_on != 0 && d.flags & PIPE_ACCEPTS_RETUNING != 0 {
            cents += set.temperament[d.midi_key.rem_euclid(12) as usize] as f64;
        }
        if baked != 0.0 {
            cents -= baked as f64;
            // Baked for this very tuning: only an exact 0 lets the voice copy its frames
            if cents.abs() < BAKED_NEAR {
                cents = 0.0;
            }
        }
        if whole && self.wind_lanes && cents == 0.0 {
            let most = set.random_detune_cents.max(0.0);
            let steps = crate::windlane::DETUNE_STEPS;
            return (0.0, Some(if most > 0.0 { (detune / most * steps).round() / steps * most } else { 0.0 }));
        }
        (cents + detune as f64, None)
    }

    /// Starts slot `s` on a sample: the one place attacks and releases are set up.
    fn start(&mut self, s: usize, d: &PipeDesc, pipe: usize, sample: &Sample, start: Start, set: &KeySettings) {
        let chest = self.chest_of(d.windchest, pipe);
        let sd = &sample.d;
        let demand = sd.flags & SAMPLE_DEMAND != 0;
        let mut v = self.fresh(pipe, &chest);
        v.data = sd.data;
        v.low = sd.low;
        v.read_end = sd.readable;
        // Read on demand: only its start is here, the rest comes as it is decoded (demand.rs). A release from the cue point
        // finds its first moments kept apart
        v.pending = demand as i32;
        if demand && !sd.window.is_null() && start.pos >= sd.window_start as f64 {
            v.data = sd.window;
            v.low = sd.window_low;
            v.offset = sd.window_start;
            v.read_end = sd.window_start + sd.window_frames;
        }
        v.channels = sd.channels;
        v.sample_rate = if demand { sd.rate } else { 0 };
        v.pos = start.pos;
        v.step = start.step;
        v.loop_start = start.looped.map_or(0, |l| l.start);
        v.loop_end = start.looped.map_or(-1, |l| l.end);
        v.loop_crossfade = start.looped.map_or(0, |l| l.crossfade);
        v.end = sd.frames;
        v.gain = start.gain;
        // The starting level: windchest, master and its microphone (the block glides from there)
        v.last_gain = start.gain * (chest.gain * set.start_master * set.mic_gain(d.microphone));
        v.fade = if start.fade_in_frames > 0 { 0.0 } else { 1.0 };
        v.fade_delta = if start.fade_in_frames > 0 { 1.0 / start.fade_in_frames as f32 } else { 0.0 };
        v.decay_delta = if start.decay_frames > 0 { -1.0 / start.decay_frames as f32 } else { 0.0 };
        v.section = start.section;
        v.born = start.is_release as i32;
        v.is_release = start.is_release as i32;
        v.tremulant_state = start.tremulant_state;
        v.release_crossfade_ms = start.release_crossfade_ms;
        self.slots[s] = v;
        self.begin(s, d);
        self.meta[s].baked = sd.baked_cents;
        self.meta[s].rate = sd.rate;
        if let Some(cents) = start.lane {
            (self.meta[s].lane, self.meta[s].lane_cents) = (LANE_WANTED, cents);
        }
        self.born_on_demand(s, sample.rest.as_ref().map_or(std::ptr::null(), Arc::as_ptr));
        // Only releases play into a compressed tail (a looping attack never leaves its raw part): its decoders are
        // the control side's, which has the raw start of the sample to get them going
        if start.is_release && sd.flags & SAMPLE_TAIL != 0 {
            self.back.tell(Event { kind: EVENT_TAIL_BORN, slot: s as i32, generation: v.generation, pipe: pipe as i32, section: start.section, value: 0.0, stamp: self.stamp + 1 });
        }
    }

    /// A voice of `pipe` born now, with what every new voice has whatever it plays (a sample or a table).
    fn fresh(&mut self, pipe: usize, chest: &ChestNow) -> Voice {
        let mut v = Voice::empty();
        self.generation = self.generation.wrapping_add(1).max(1);
        v.generation = self.generation;
        v.decay = 1.0;
        v.pipe = pipe as i32;
        v.ready0 = -1;
        v.ready1 = -1;
        v.start_frame = self.out.frames_total as i64;
        v.epoch = self.epoch;
        v.last_pitch = chest.pitch;
        v.last_peak = f32::MAX; // unknown until mixed once: never "inaudible" before it has played
        v.last_pan_l = f32::NAN;
        v.last_pan_r = f32::NAN;
        v.last_shade = f32::NAN;
        v.ext_start = -1;
        v.ext_gain = 1.0;
        v.direction = 1;
        v.hold_low = -1.0;
        v.demand_gain = 1.0;
        v
    }

    /// Slot `s` holds a new voice of pipe `d` from here on.
    fn begin(&mut self, s: usize, d: &PipeDesc) {
        self.alive[s] = true;
        self.meta[s] = Meta { windchest: d.windchest, microphone: d.microphone, noise_kind: d.noise_kind, pan: d.pan, wind_need: pipe_need(d.midi_key), ..Meta::NONE };
        self.high = self.high.max(s + 1);
    }

    fn start_pipe(&mut self, index: i32, set: &KeySettings) {
        let Some((pipes, playing)) = self.organ() else { return };
        let Some(pipe) = usize::try_from(index).ok().filter(|p| *p < pipes.len() && *p < playing.pipe_voice.len()) else { return };
        // SAFETY: a pipe lives as long as its organ
        let p = unsafe { &*pipes[pipe].load(Ordering::Acquire) };
        if !p.present() {
            return;
        }
        let playing: *mut Playing = playing;
        let playing = unsafe { &mut *playing };
        if !p.d.synth_table.is_null() {
            self.start_synth(p, pipe, playing, set);
            return;
        }
        if p.attacks.is_empty() {
            return;
        }
        // A key pressed again before its release finished: the old attack fades like a release
        let old = playing.pipe_voice[pipe];
        if old >= 0 {
            self.begin_fade_out(old as usize, p.d.default_crossfade_ms, set.rate);
        }
        let wave = playing.wave.get(p.d.windchest.max(0) as usize).copied().unwrap_or(false);
        self.start_attack(p, pipe, pick_attack(&p.attacks, wave), 0.0, 0, playing, set);
    }

    fn start_attack(&mut self, p: &Pipe, pipe: usize, attack: usize, pos: f64, fade_in_frames: i32, playing: &mut Playing, set: &KeySettings) -> Option<usize> {
        let a = &p.attacks[attack];
        if !a.sample.ok {
            return None;
        }
        let s = self.allocate(pipe as i32)?;
        let loop_index = if a.sample.loops.len() <= 1 { 0 } else { self.random.below(a.sample.loops.len() as i32) as usize };
        let looped = a.sample.looped(loop_index);
        let (cents, lane) = self.note_cents(&p.d, pipe, playing, set, a.sample.d.rate == set.rate, a.sample.d.baked_cents);
        let step = a.sample.d.rate as f64 / set.rate as f64 * 2f64.powf(cents / 1200.0);
        let start = Start { pos, step, looped, gain: p.gain(), is_release: false, tremulant_state: a.d.tremulant_state, release_crossfade_ms: a.d.release_crossfade_ms, fade_in_frames, decay_frames: 0, section: attack as i32, lane };
        self.start(s, &p.d, pipe, &a.sample, start, set);
        // A loop that clicks, played without loop smoothing: told the first time for each pipe
        if looped.is_some_and(|l| l.crossfade > 0) && !self.smooth_loops {
            if let Some(told) = playing.loop_told.get_mut(pipe).filter(|t| !**t) {
                *told = true;
                self.back.tell(Event { kind: EVENT_CLICKING_LOOP, pipe: pipe as i32, ..Event::NONE });
            }
        }
        // What the key will play when it goes up, the release of a short note and that of a long one: asked for
        // now when they are read on demand
        if !p.releases.is_empty() && p.d.flags & PIPE_PERCUSSIVE == 0 {
            let (quick, held) = (pick_release(&p.releases, a.d.tremulant_state, 0), pick_release(&p.releases, a.d.tremulant_state, i32::MAX));
            self.slots[s].ready0 = quick.map_or(-1, |k| k as i32);
            self.slots[s].ready1 = held.map_or(-1, |k| k as i32);
            let rest = |k: Option<usize>| k.and_then(|k| p.releases[k].sample.rest.as_ref()).map_or(std::ptr::null(), Arc::as_ptr);
            self.ready_on_demand(s, rest(quick), rest(held));
        }
        playing.pipe_voice[pipe] = s as i32;
        Some(s)
    }

    /// A synthetic pipe: one voice on its table, with a sounding state the control side made ahead.
    fn start_synth(&mut self, p: &Pipe, pipe: usize, playing: &mut Playing, set: &KeySettings) {
        // A key pressed again before its release finished: the old voice fades as an attack would
        let old = playing.pipe_voice[pipe];
        if old >= 0 {
            self.begin_fade_out(old as usize, p.d.default_crossfade_ms, set.rate);
        }
        let Some(s) = self.allocate(pipe as i32) else { return };
        // SAFETY: the table lives as long as the pipe that names it
        let table = unsafe { &*p.d.synth_table };
        let state = p.take_synth();
        // No state waiting, or not one of this table: the note does not sound
        if state.is_null() || !unsafe { (*state).fits(table) } || (table.channels != 1 && table.channels != 2) {
            p.put_synth(state);
            self.out.dropped += 1;
            self.out.dropped_pipe = pipe as i32;
            return;
        }
        let chest = self.chest_of(p.d.windchest, pipe);
        // The table is in equal temperament at 440 for its own note: the tuning moves it as it moves a sample
        let (cents, _) = self.note_cents(&p.d, pipe, playing, set, false, 0.0);
        let mut v = self.fresh(pipe, &chest);
        v.synth = state;
        v.synth_table = p.d.synth_table;
        v.channels = table.channels as i32;
        v.step = table.rate as f64 / set.rate as f64 * 2f64.powf(cents / 1200.0);
        v.loop_end = -1;
        v.gain = p.gain();
        v.last_gain = p.gain() * (chest.gain * set.start_master * set.mic_gain(p.d.microphone));
        v.fade = 1.0;
        v.born = 2;
        v.tremulant_state = -1;
        self.slots[s] = v;
        self.slots[s].start_synth();
        self.begin(s, &p.d);
        self.meta[s].home = p;
        if p.waiting() < SYNTH_WANTED {
            self.back.tell_low(pipe as i32);
        }
        playing.pipe_voice[pipe] = s as i32;
    }

    fn release_pipe(&mut self, index: i32, set: &KeySettings) {
        let Some((pipes, playing)) = self.organ() else { return };
        let Some(pipe) = usize::try_from(index).ok().filter(|p| *p < pipes.len() && *p < playing.pipe_voice.len()) else { return };
        let held = playing.pipe_voice[pipe];
        if held < 0 {
            return;
        }
        playing.pipe_voice[pipe] = -1;
        let at = held as usize;
        // SAFETY: a pipe lives as long as its organ
        let p = unsafe { &*pipes[pipe].load(Ordering::Acquire) };
        let frame = self.out.frames_total as i64;
        if !self.slots[at].synth.is_null() {
            // Key up: the same voice, told to die along the pipe's release. From here on it is a release for the
            // governor: the oldest of them goes first when the PC is short
            let v = &mut self.slots[at];
            v.key_up = 1;
            v.is_release = 1;
            v.start_frame = frame;
            return;
        }
        let attack = self.slots[at];
        // A release goes where its attack is: on the same lane, with the same step of the detune
        let (on_lane, lane_cents, baked, rate) = (self.meta[at].lane != LANE_NONE, self.meta[at].lane_cents, self.meta[at].baked, self.meta[at].rate);
        // Its step is the attack's, but for what the two samples were baked by when it is not the same
        // (the same within BAKED_NEAR: an attack's baking is nudged for its loop, a release's is not, and a release that
        // followed that hundredth of a cent would never copy its frames: Azzio at home, 30 Dec)
        // And for their rates: an attack baked is at the organ's rate, a release that could not be baked (several
        // loops, a compressed tail) is still at its own (31 Dec, read in the review: an octave low at 96 kHz in 48).
        // A release that cannot go on its attack's lane takes the detune the lane played into its own step
        let step_of = |r: &SampleDesc| {
            let mut step = if ((baked - r.baked_cents) as f64).abs() < BAKED_NEAR { attack.step } else { attack.step * 2f64.powf((baked - r.baked_cents) as f64 / 1200.0) };
            if rate > 0 && r.rate != rate {
                step *= r.rate as f64 / rate as f64;
            }
            if on_lane && step != 1.0 {
                step *= 2f64.powf(lane_cents as f64 / 1200.0);
            }
            step
        };
        let lane_of = |step: f64| (on_lane && step == 1.0).then_some(lane_cents);
        let held_ms = ((frame - attack.start_frame) * 1000 / set.rate.max(1) as i64) as i32;
        let looping = attack.loop_end >= 0;
        if p.d.flags & PIPE_INDEPENDENT_RELEASE != 0 {
            // GrandOrgue's HasIndependentRelease: the release sample starts at once at its full level and the attack
            // is left ringing (a looped one fades out), so the push of a drawstop sounds right after its pull
            if looping {
                self.begin_fade_out(at, p.d.default_crossfade_ms, set.rate);
            }
            let Some(k) = pick_release(&p.releases, attack.tremulant_state, held_ms).filter(|k| p.releases[*k].sample.ok) else { return };
            let Some(s) = self.allocate(pipe as i32) else { return };
            let r = &p.releases[k];
            let step = step_of(&r.sample.d);
            let start = Start { pos: r.d.start as f64, step, looped: None, gain: p.gain(), is_release: true, tremulant_state: r.d.tremulant_state, release_crossfade_ms: 0, fade_in_frames: 0, decay_frames: 0, section: k as i32, lane: lane_of(step) };
            self.start(s, &p.d, pipe, &r.sample, start, set);
            return;
        }
        if p.d.flags & PIPE_PERCUSSIVE != 0 && !looping {
            return; // rings to its end
        }
        let release = pick_release(&p.releases, attack.tremulant_state, held_ms);
        let crossfade = match release {
            Some(k) if p.releases[k].d.crossfade_ms > 0 => p.releases[k].d.crossfade_ms,
            _ if attack.release_crossfade_ms > 0 => attack.release_crossfade_ms,
            _ => p.d.default_crossfade_ms,
        };
        // As GrandOrgue does: the attack falls and the release rises over the same crossfade, so the sum stays level
        // (a release at full volume at once was louder for a moment, and clicked)
        self.begin_fade_out(at, crossfade, set.rate);
        let Some(k) = release.filter(|k| p.releases[*k].sample.ok) else { return };
        let Some(s) = self.allocate(pipe as i32) else { return };
        let r = &p.releases[k];
        let mut decay_ms = staccato_decay_ms(held_ms, r.sample.d.frames - r.d.start, r.sample.d.rate);
        if set.release_tail_ms > 0 && (set.release_tail_ms < decay_ms || decay_ms == 0) {
            decay_ms = set.release_tail_ms;
        }
        // In phase with the attack it follows, read where that attack is now (it has moved on if the slot was reused: `attack` is the copy)
        let pos = match (&r.aligner, set.release_alignment != 0) {
            (Some(table), true) => start_in_phase(table, &attack),
            _ => r.d.start as f64,
        };
        let fade_in = (crossfade as i64 * set.rate as i64 / 1000).max(1) as i32;
        let decay_frames = if decay_ms > 0 { (decay_ms as i64 * set.rate as i64 / 1000) as i32 } else { 0 };
        let step = step_of(&r.sample.d);
        let start = Start {
            pos,
            step,
            looped: None,
            gain: p.gain() * scaled_release_gain(p.d.midi_key, held_ms),
            is_release: true,
            tremulant_state: r.d.tremulant_state,
            release_crossfade_ms: 0,
            fade_in_frames: fade_in,
            decay_frames,
            section: k as i32,
            lane: lane_of(step),
        };
        self.start(s, &p.d, pipe, &r.sample, start, set);
        let extension_decay = f32::from_bits(r.extension_decay.load(Ordering::Relaxed));
        if set.extend_releases != 0 && extension_decay > 0.0 && r.sample.d.flags & SAMPLE_TAIL == 0 {
            // A release cut short goes on past its end (ReleaseExtension)
            let v = &mut self.slots[s];
            let segment = ((set.extension_segment_seconds as f64 * r.sample.d.rate as f64) as i32).min((v.end - v.pos as i32) / 2);
            if segment >= 16 {
                v.ext_start = v.end - segment;
                v.ext_decay = extension_decay;
            }
        }
    }

    /// The wave tremulants as they are switched now: where one changed, every held note recorded for the other state
    /// crosses over to the attack recorded for the new one, started in phase with what is playing (GrandOrgue's
    /// SwitchToAnotherAttack; the old attack decays like a release).
    fn switch_attacks(&mut self, set: &KeySettings) {
        let Some((pipes, playing)) = self.organ() else { return };
        let playing: *mut Playing = playing;
        let playing = unsafe { &mut *playing };
        for w in 0..playing.wave.len() {
            let on = playing.winds.wave(w);
            if playing.wave[w] == on {
                continue;
            }
            playing.wave[w] = on;
            let wanted = on as i32;
            for i in 0..self.high {
                let v = self.slots[i];
                let Some(pipe) = usize::try_from(v.pipe).ok().filter(|p| *p < pipes.len() && *p < playing.pipe_voice.len()) else { continue };
                if !self.alive[i] || v.is_release != 0 || self.meta[i].windchest != w as i32 || playing.pipe_voice[pipe] != i as i32 {
                    continue;
                }
                if v.tremulant_state == -1 || v.tremulant_state == wanted || !v.synth.is_null() {
                    continue;
                }
                // SAFETY: a pipe lives as long as its organ
                let p = unsafe { &*pipes[pipe].load(Ordering::Acquire) };
                if p.attacks.is_empty() {
                    continue;
                }
                let attack = pick_attack(&p.attacks, on);
                let a = &p.attacks[attack];
                if a.d.tremulant_state != wanted {
                    continue;
                }
                let crossfade = if a.d.release_crossfade_ms > 0 { a.d.release_crossfade_ms } else { p.d.default_crossfade_ms };
                let pos = match (&a.aligner, set.release_alignment != 0) {
                    (Some(table), true) => start_in_phase(table, &v),
                    _ => 0.0,
                };
                self.begin_fade_out(i, crossfade, set.rate);
                self.slots[i].is_release = 1;
                // A release older than its place in the order: for the rest of this block they are looked at one by one
                self.oldest_at = self.out.frames_total as i64;
                self.oldest.clear();
                self.start_attack(p, pipe, attack, pos, (crossfade as i64 * set.rate as i64 / 1000).max(1) as i32, playing, set);
            }
        }
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn the_random_numbers_are_those_of_dotnet() {
        // new Random(1): NextDouble() three times, then Next(10) five times
        let mut r = NetRandom::new(1);
        let first: Vec<f64> = (0..3).map(|_| r.unit()).collect();
        assert!((first[0] - 0.248668584157093).abs() < 1e-15, "{first:?}");
        assert!((first[1] - 0.110743977181029).abs() < 1e-15, "{first:?}");
        assert!((first[2] - 0.467010679872246).abs() < 1e-15, "{first:?}");
    }

    #[test]
    fn a_short_note_gets_a_short_soft_release() {
        assert_eq!(staccato_decay_ms(1000, 48000, 48000), 0);
        assert_eq!(staccato_decay_ms(50, 48000, 48000), 100 + 3000);
        assert_eq!(staccato_decay_ms(50, 0, 0), 0);
        assert_eq!(scaled_release_gain(60, 10_000), 1.0);
        assert!((scaled_release_gain(60, 0) - 0.2).abs() < 1e-6);
        assert!((scaled_release_gain(100, 25) - (0.2 + 0.8 * 0.75)).abs() < 1e-6);
    }

    #[test]
    fn the_staccato_model_is_grand_orgues() {
        // The room needs 100 ms (short release) to 350 ms (5 s release) to fill up; a note shorter than that fades
        // its release in that time plus 6 s scaled by how long it was held
        let rate = 48000;
        assert_eq!(staccato_decay_ms(400, 5 * rate, rate), 0);
        assert_eq!(staccato_decay_ms(20, 5 * rate, rate), 340 + 6000 * 20 / 340);
        assert_eq!(staccato_decay_ms(50, rate / 2, rate), 100 + 6000 * 50 / 100);
        assert_eq!(staccato_decay_ms(0, 20 * rate, rate), 350);
        assert_eq!(scaled_release_gain(60, 2000), 1.0);
        assert_eq!(scaled_release_gain(100, 50), 1.0);
        assert!((0.3..0.9).contains(&scaled_release_gain(60, 100)));
    }

    #[test]
    fn the_shortest_release_covering_the_key_press_is_chosen() {
        let flat = Flat { attacks: &[], releases: &[], samples: &[], loops: &[], aligners: &[] };
        let release = |max_key_press: i32, tremulant_state: i32| {
            let d = ReleaseDesc { sample: -1, start: 0, tremulant_state, max_key_press, crossfade_ms: 0, aligner: -1, extension_decay: 0.0, pad: 0 };
            Release { d, extension_decay: AtomicU32::new(0), sample: flat.sample(-1), aligner: None }
        };
        // any length, up to 1 s, up to 300 ms, and one recorded with the tremulant
        let all = [release(-1, -1), release(1000, -1), release(300, -1), release(-1, 1)];
        assert_eq!(pick_release(&all, -1, 120), Some(2));
        assert_eq!(pick_release(&all, -1, 600), Some(1));
        assert_eq!(pick_release(&all, -1, 5000), Some(0));
        assert_eq!(pick_release(&all, 1, 100), Some(3));
        assert_eq!(pick_release(&[], -1, 100), None);
    }

    /// The order made once a block gives the very voices the search from the first slot gave.
    #[test]
    fn with_every_slot_busy_the_oldest_release_goes_whoever_started_meanwhile() {
        crate::engine_tests::init_table();
        let mut dice = NetRandom::new(7);
        for round in 0..60 {
            let engine = crate::engine::Engine::new(200);
            let a = engine.inside();
            a.out.frames_total = 10_000;
            let fill = |a: &mut Audio, s: usize, frame: i64, release: bool| {
                let mut v = Voice::empty();
                a.generation += 1;
                (v.generation, v.pipe, v.start_frame, v.is_release) = (a.generation, -1, frame, release as i32);
                a.slots[s] = v;
                a.alive[s] = true;
                a.high = a.high.max(s + 1);
            };
            for s in 0..200 {
                let (frame, release) = (dice.below(40) as i64 * 250, dice.below(100) < 20 + round);
                fill(a, s, frame, release);
            }
            for step in 0..400 {
                match dice.below(12) {
                    0 => a.stop(dice.below(200) as usize), // a voice that ended
                    1 => a.out.frames_total += 480,
                    _ => {}
                }
                let free = a.alive.iter().any(|x| !x);
                let old = (0..200).filter(|s| a.alive[*s] && a.slots[*s].is_release != 0).min_by_key(|s| a.slots[*s].start_frame);
                let got = a.allocate(0);
                if free {
                    assert!(got.is_some_and(|s| !a.alive[s]), "round {round}, step {step}: a free slot is taken first");
                } else {
                    assert_eq!(got, old, "round {round}, step {step}");
                }
                if let Some(s) = got {
                    let (now, release) = (a.out.frames_total as i64, dice.below(2) == 0);
                    fill(a, s, now, release);
                }
            }
        }
    }

    #[test]
    fn the_queue_keeps_the_order_and_drops_when_full() {
        let q = KeyQueue::new(4);
        for k in 0..6 {
            assert_eq!(q.push(KeyEvent { kind: KEY_PIPE_ON, index: k, ptr: std::ptr::null_mut(), due: 0 }), k < 4);
        }
        assert_eq!(q.waiting(), 4);
        for k in 0..4 {
            assert_eq!(q.pop().unwrap().index, k);
        }
        assert!(q.pop().is_none());
        assert!(q.push(KeyEvent { kind: KEY_PIPE_OFF, index: 9, ptr: std::ptr::null_mut(), due: 0 }));
        assert_eq!(q.pop().unwrap().index, 9);
        assert_eq!(q.taken(), 5);
    }

    #[test]
    fn a_key_with_a_time_waits_for_it_and_cuts_the_block() {
        let key = |index| KeyEvent { kind: KEY_PIPE_ON, index, ptr: std::ptr::null_mut(), due: 0 };
        let q = KeyQueue::new(8);
        q.push(key(0));
        q.set_due(500, true);
        q.push(key(1));
        q.set_due(0, true);
        q.push(key(2));
        assert_eq!(q.pop().unwrap().index, 0);
        assert!(q.pop().is_none());
        // cut at the first grain not before the time; a block that ends earlier is whole
        assert_eq!(q.until_due(960), 720);
        assert_eq!(q.until_due(256), 256);
        // no crumb left at the end of the block: 720 + 48 is one piece, 720 + 120 two
        assert_eq!(q.until_due(768), 768);
        assert_eq!(q.until_due(840), 720);
        q.pass(720);
        assert_eq!(q.until_due(240), 240);
        assert_eq!((q.pop().unwrap().index, q.pop().unwrap().index), (1, 2));
        let mut times = [0; 6];
        assert_eq!(q.times(&mut times), 1);
        assert_eq!(times[..3], [3, 500, 720]);
        // only written down: taken at once
        q.set_due(5000, false);
        q.push(key(3));
        assert_eq!(q.until_due(960), 960);
        assert_eq!(q.pop().unwrap().index, 3);
        assert_eq!((q.times(&mut times), times[4], times[5]), (2, 5000, 720));
    }
}
