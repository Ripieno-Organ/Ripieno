//! The decoders of the samples read on demand (12 Dec 2026, step 5b of the control side in Rust; before, the
//! threads of DemandSamples.cs). The block asks for the rest of a sample (demand.rs, `Demand`); threads of this
//! module read it from the organ's package and decode it a piece at a time in the pauses of the audio, and publish
//! every piece in the sample's `Rest`, where the block finds it. Nothing between a key and the rest of its sample
//! passes through .NET any more: a garbage collection does not stop a decoder.
//!
//! What is decoded first (10-13 Nov 2026, measured on the user's organs): what the notes held wait for, before the
//! releases; of each queue the piece whose voice runs out of memory soonest; then the releases of the keys just
//! pressed, the samples left half way, and - while the PC has memory to spare - every sample ahead of play, the
//! keys in the middle of the keyboard first. When the memory runs short the samples not played for a while are
//! given back, the lateral keys first.
//!
//! The first play of a package is the slow one (13 Dec 2026, measured on the user's SATA disks: 15.6 ms a read
//! from the cold disk, 0.5 once Windows has the file in memory, and notes standing on their starts only cold). So
//! the samples of a stop just drawn are read from the package at once, before a key asks for them (`soon`, one
//! thread, from the middle of the keyboard outwards): nothing is decoded or kept, the system keeps what was read.
//!
//! The caller keeps what it alone knows: where a sample is in the package (`Place`), how much RAM the PC has free
//! (`tell_free`, a number it measures and tells every now and then) and the analyses that walk a whole sample
//! (`hold`).

use std::collections::VecDeque;
use std::fs::File;
use std::path::PathBuf;
use std::sync::atomic::{AtomicBool, AtomicI32, AtomicI64, AtomicU64, AtomicUsize, Ordering};
use std::sync::{Arc, Condvar, Mutex, RwLock};
use std::thread::JoinHandle;
use std::time::{Duration, Instant};

use crate::bake;
use crate::demand::{Demand, Frames, Rest, now_ms};
use crate::pack::{self, Cursor, Plain, Split, Wrong};

/// A sample played within this time is never given back.
const KEEP_PLAYED_MS: i64 = 5000;
/// A sample no voice touched for this long is played by none (the block touches it at most every 100 ms).
const UNPLAYED_MS: i64 = 250;
/// Seconds decoded at a time for a voice: the first piece reaches past the start, so the voice moves on at once.
const PIECE_SECONDS: f64 = 1.0;
/// Frames decoded between two looks at the audio: about a tenth of a millisecond of work.
const CHUNK_FRAMES: usize = 4800;
/// How much RAM the PC keeps free while the organ plays, in reserves: samples are given back under the first,
/// until the second is free again; decoding ahead of play goes on above the third (11 and 13 Nov 2026: lower and
/// further apart than at first, so a give-back happens a third as often).
const GIVE_BACK_UNDER: f64 = 1.0;
const GIVE_BACK_UNTIL: f64 = 1.75;
const AHEAD_ABOVE: f64 = 2.0;
/// Keys of a band of the reading ahead of the stops drawn (`read_soon`): the bands nearest the middle of the
/// keyboard are read first, where the hands are; the last keys at either end, hardly ever played, come last.
const SOON_BAND: f64 = 12.0;

/// Nanoseconds of a clock of this module (the order of the requests, the statistics).
fn clock() -> i64 {
    static BASE: std::sync::OnceLock<Instant> = std::sync::OnceLock::new();
    BASE.get_or_init(Instant::now).elapsed().as_nanos() as i64
}

fn nanos(seconds: f64) -> i64 {
    (seconds * 1e9) as i64
}

/// Where a sample is in its package and what it is made of (the index of the package, read by the caller).
#[repr(C)]
#[derive(Clone, Copy)]
pub struct Place {
    /// The package file, as `Decoders::file` numbered it.
    pub file: i32,
    /// 1 = split, 2 = plain (WholeOrganPack.Layout).
    pub layout: i32,
    pub channels: i32,
    pub frames: i32,
    pub rate: i32,
    pub has_low: i32,
    pub part1: i32,
    pub part2: i32,
    pub part3: i32,
    /// A release kept from its cue point plays that window, then needs every frame up to there: the cue point
    /// when the sample has such a window, else 0.
    pub window_start: i32,
    /// The start kept in memory has its low bits (a 24-bit load).
    pub head_low: i32,
    pub pad: i32,
    pub offset: i64,
}

/// A sample being decoded: its bytes as the package holds them and the memory it will keep.
struct Job {
    frames: *mut Frames,
    bytes: Vec<u8>,
    split: Split,
    first: Cursor,
    second: Cursor,
    available: usize,
    total: usize,
    low: bool,
    /// Channels of what is decoded.
    channels: usize,
    /// The sample is baked as it is decoded: `frames`, `available` and `total` are then of the baked sample.
    baker: Option<Baker>,
    /// Bytes the baker holds of the sample as the package gives it, counted as taken until the job ends.
    borrowed: i64,
}

unsafe impl Send for Job {}

/// What a job keeps to bake its sample a piece at a time (bake.rs, the owner of the filter): the frames decoded so
/// far, as the package gives them, until the last of them is baked.
struct Baker {
    plan: bake::Plan,
    stream: bake::Stream,
    data: Vec<i16>,
    low: Vec<u8>,
    decoded: usize,
    /// Frames of the sample as the package holds it.
    frames: usize,
}

impl Baker {
    /// None when the PC has no memory for the frames to decode.
    fn new(plan: bake::Plan, frames: usize, channels: usize, low: bool) -> Option<Baker> {
        let (mut data, mut lo) = (Vec::new(), Vec::new());
        data.try_reserve_exact(frames * channels).ok()?;
        data.resize(frames * channels, 0);
        if low {
            lo.try_reserve_exact(frames * channels).ok()?;
            lo.resize(frames * channels, 0);
        }
        Some(Baker { plan, stream: bake::Stream::new(), data, low: lo, decoded: 0, frames })
    }
}

impl Job {
    fn done(&self) -> bool {
        self.available >= self.total
    }

    /// Bytes of the decoded sample.
    fn memory(&self) -> i64 {
        (self.total * self.channels) as i64 * if self.low { 3 } else { 2 }
    }

    /// About `frames` more frames (rounded down to 64, or to the end); true when the sample is whole.
    fn step(&mut self, frames: usize) -> Result<bool, Wrong> {
        if self.done() {
            return Ok(true);
        }
        let len = self.total * self.channels;
        // SAFETY: the memory is `len` samples long, and only this job (under the sample's lock) writes it; the
        // block reads no frame before it is published
        let (data, low) = unsafe {
            let f = &*self.frames;
            (std::slice::from_raw_parts_mut(f.data, len), if self.low { std::slice::from_raw_parts_mut(f.low, len) } else { &mut [][..] })
        };
        let next = |from: usize, total: usize| if frames >= total - from { total } else { total.min(from + (frames / 64 * 64).max(64)) };
        if let Some(b) = self.baker.as_mut() {
            // Decoded as the package holds it, then baked as far as those frames reach
            let (from, to) = (b.decoded, next(b.decoded, b.frames));
            pack::split_step(&self.bytes, &self.split, &mut self.first, &mut self.second, from, to, &mut b.data, &mut b.low)?;
            b.decoded = to;
            // As many baked frames as were asked for, and as many again: what the decoding left behind is caught up
            // with, never a whole loop's turns in one go
            self.baked(Some(low).filter(|_| self.low), frames.saturating_mul(2).max(128))?;
        } else {
            let to = next(self.available, self.total);
            pack::split_step(&self.bytes, &self.split, &mut self.first, &mut self.second, self.available, to, data, low)?;
            self.available = to;
        }
        if self.done() {
            self.bytes = Vec::new();
            self.baker = None;
        }
        Ok(self.done())
    }

    /// Bakes what the frames decoded so far allow into the job's memory (`low`: its low bits, for a 24-bit job).
    fn baked(&mut self, low: Option<&mut [u8]>, most: usize) -> Result<(), Wrong> {
        let Some(b) = self.baker.as_mut() else { return Ok(()) };
        // SAFETY: as in `step`
        let data = unsafe { std::slice::from_raw_parts_mut((*self.frames).data, self.total * self.channels) };
        let before = self.available;
        self.available = b.stream.advance_by(&b.plan, &b.data, low.is_some().then_some(&b.low[..]), self.channels, b.decoded, data, low, most);
        // Every frame decoded, frames still to bake and none made: the plan is not of this sample
        if b.decoded >= b.frames && self.available < self.total && self.available == before { Err(Wrong::Damaged) } else { Ok(()) }
    }
}

struct State {
    /// How the sample is baked while it is decoded (`Decoders::bake`); None = published as the package holds it.
    plan: Option<bake::Plan>,
    job: Option<Job>,
    /// The whole sample decoded; null while only its start is in memory.
    resident: *mut Frames,
    resident_bytes: i64,
}

unsafe impl Send for State {}

struct Sample {
    place: Place,
    rest: Arc<Rest>,
    /// Channels of what is decoded.
    channels: usize,
    priority: AtomicU64,
    state: Mutex<State>,
    /// A decoder has it in hand or in its queue.
    queued: AtomicBool,
    /// It waits among the samples asked for ahead of their voice.
    prepared: AtomicBool,
    /// The request in the decoders' hands is of a note being held.
    held: AtomicBool,
    whole: AtomicBool,
    /// The whole sample in memory has its low bits.
    whole_low: AtomicBool,
    /// Frames decoded of the job under way (0 = none).
    grown: AtomicI32,
    /// Analyses walking the whole sample: never given back meanwhile.
    holds: AtomicI32,
    asked_at: AtomicI64,
    /// When a voice with the whole start still to play would have begun: the voice that runs out first is served first.
    started_at: AtomicI64,
    prepared_at: AtomicI64,
    /// Read from the package ahead of the keys, or waiting to be (`soon`).
    soon: AtomicBool,
}

impl Sample {
    fn priority(&self) -> f64 {
        f64::from_bits(self.priority.load(Ordering::Relaxed))
    }
}

#[derive(Default)]
struct Queues {
    requests: VecDeque<Arc<Sample>>,
    /// Decoded in part, waiting for the rest: finished in the order they were asked.
    pieces: VecDeque<Arc<Sample>>,
    /// What the notes held wait for: served before the releases and the samples asked for ahead.
    held_requests: VecDeque<Arc<Sample>>,
    held_pieces: VecDeque<Arc<Sample>>,
    /// Samples that will sound soon (the release of a key just pressed).
    prepared: VecDeque<Arc<Sample>>,
    /// Left half way when their voices ended: finished or let go when no voice waits.
    later: VecDeque<Arc<Sample>>,
}

impl Queues {
    fn waited(&self) -> bool {
        !(self.held_requests.is_empty() && self.held_pieces.is_empty() && self.requests.is_empty() && self.pieces.is_empty() && self.prepared.is_empty())
    }

    fn waiting(&self) -> usize {
        self.held_requests.len() + self.held_pieces.len() + self.requests.len() + self.pieces.len() + self.prepared.len()
    }
}

/// The package files open for one thread: Windows runs the reads of a handle one at a time, whatever the threads
/// (7 Dec 2026), so every decoder has its own.
#[derive(Default)]
struct Reader {
    files: Vec<Option<File>>,
}

impl Reader {
    fn read(&mut self, paths: &RwLock<Vec<PathBuf>>, file: usize, mut offset: u64, mut target: &mut [u8]) -> Result<(), Wrong> {
        if self.files.len() <= file {
            self.files.resize_with(file + 1, || None);
        }
        if self.files[file].is_none() {
            let paths = paths.read().unwrap_or_else(|e| e.into_inner());
            self.files[file] = Some(File::open(paths.get(file).ok_or(Wrong::Disk)?).map_err(|_| Wrong::Disk)?);
        }
        let f = self.files[file].as_ref().unwrap();
        while !target.is_empty() {
            #[cfg(windows)]
            let n = std::os::windows::fs::FileExt::seek_read(f, target, offset);
            #[cfg(unix)]
            let n = std::os::unix::fs::FileExt::read_at(f, target, offset);
            match n {
                Ok(n) if n > 0 => {
                    target = &mut target[n..];
                    offset += n as u64;
                }
                Err(e) if e.kind() == std::io::ErrorKind::Interrupted => {}
                _ => return Err(Wrong::Disk),
            }
        }
        Ok(())
    }
}

/// What the caller is told of the work done (`ripieno_decoders_numbers`): keep the order.
#[repr(C)]
#[derive(Default, Clone, Copy)]
pub struct Numbers {
    pub resident_bytes: i64,
    pub decoded: i64,
    pub requested: i64,
    pub given: i64,
    pub dropped: i64,
    pub prepared: i64,
    pub failed: i64,
    pub decode_nanos: i64,
    pub wait_nanos: i64,
    pub wait_max_nanos: i64,
    pub served: i64,
    pub bytes_read: i64,
    pub threads: i64,
    pub ahead_over: i64,
    pub whole_16: i64,
    /// Reads of a sample's bytes from the package: how many, their time, the longest (13 Dec 2026: the waits of
    /// the voices follow the first play of a package, so the disk is measured apart from the decoding).
    pub reads: i64,
    pub read_nanos: i64,
    pub read_max_nanos: i64,
    /// Making the memory of the samples read (the system commits it).
    pub memory_nanos: i64,
    /// Time the pieces asked by the voices waited for a pause of the audio.
    pub gap_nanos: i64,
    /// Samples of the stops drawn read from the package ahead of the keys (`soon`): how many, their bytes and
    /// time, and those still to read.
    pub soon_reads: i64,
    pub soon_bytes: i64,
    pub soon_nanos: i64,
    pub soon_waiting: i64,
}

#[derive(Default)]
struct Counters {
    resident_bytes: AtomicI64,
    decoded: AtomicI64,
    requested: AtomicI64,
    given: AtomicI64,
    dropped: AtomicI64,
    prepared: AtomicI64,
    failed: AtomicI64,
    decode_nanos: AtomicI64,
    wait_nanos: AtomicI64,
    wait_max_nanos: AtomicI64,
    served: AtomicI64,
    bytes_read: AtomicI64,
    reads: AtomicI64,
    read_nanos: AtomicI64,
    read_max_nanos: AtomicI64,
    memory_nanos: AtomicI64,
    gap_nanos: AtomicI64,
    soon_reads: AtomicI64,
    soon_bytes: AtomicI64,
    soon_nanos: AtomicI64,
    soon_waiting: AtomicI64,
}

/// How the decoders are started.
pub struct Start {
    pub threads: usize,
    /// Makes every piece asked by a voice take this many times as long (RipienoCheck: a heavier set, a slower PC).
    pub slowdown: f64,
    /// Decoding ahead of play; off only to test the decoding on demand alone.
    pub ahead: bool,
}

pub struct Decoders {
    demand: Arc<Demand>,
    samples: RwLock<Vec<Arc<Sample>>>,
    paths: RwLock<Vec<PathBuf>>,
    /// The quality asked: the low bits too, mono.
    full: bool,
    mono: bool,
    /// The whole samples are decoded with their low bits only while the PC can hold them (see `whole_in_16`).
    whole_full: AtomicBool,
    /// RAM the PC keeps free; 0 = the memory is not looked at.
    reserve: i64,
    /// Under this much free RAM no new sample is decoded, whoever asks (a PC that swaps stops the audio for seconds).
    floor: i64,
    /// Seconds of every sample kept decoded for good (DemandSamples.HeadSeconds, its owner).
    head: f64,
    /// The count of engines rendering a block and the event set while none does (AudioGap); nulls = never waited for.
    gap_count: *const AtomicI32,
    gap_idle: *mut core::ffi::c_void,
    queues: Mutex<Queues>,
    /// The decoders' wake-ups not taken yet.
    signal: Mutex<usize>,
    wake: Condvar,
    woken: AtomicBool,
    stop: AtomicBool,
    /// Offline rendering, faster than real time: what the block asks is decoded at once by `serve_now`.
    offline: AtomicBool,
    workers: Mutex<Vec<JoinHandle<()>>>,
    threads: AtomicUsize,
    slowdown: AtomicU64,
    ahead: AtomicBool,
    /// Every sample in the order of the decoding ahead of play.
    order: RwLock<Vec<Arc<Sample>>>,
    prewarm_next: AtomicUsize,
    /// Decoders decoding ahead now: one is always left free for what the voices ask.
    prewarming: AtomicUsize,
    room_ahead: AtomicBool,
    room_to_keep: AtomicBool,
    /// Samples had to be given back once: decoding ahead would only bring them back to be given back again.
    ahead_over: AtomicBool,
    housekeeping: Mutex<i64>,
    /// The free RAM the caller told last, and what was taken (-) or given back (+) here since.
    told_free: AtomicI64,
    since_told: AtomicI64,
    /// For `hold` and `serve_now`, which run on the caller's threads.
    /// The readers of who decodes on its own thread (`hold`, `serve_now`): one each while it decodes, so that the
    /// analyses of the load, which hold many samples at once, do not wait in a row for one another (31 Dec 2026:
    /// with the baking each waited seven times as long).
    readers: Mutex<Vec<Reader>>,
    /// One caller of `serve_now` at a time.
    serving: Mutex<()>,
    /// The samples to read from the package ahead of the keys, and the wake-up of the thread that reads them.
    soon: Mutex<Vec<Arc<Sample>>>,
    soon_wake: Condvar,
    n: Counters,
}

unsafe impl Send for Decoders {}
unsafe impl Sync for Decoders {}

impl Decoders {
    pub fn new(full: bool, mono: bool, reserve: i64, floor: i64, head: f64, gap_count: *const AtomicI32, gap_idle: *mut core::ffi::c_void) -> Decoders {
        Decoders {
            demand: Arc::new(Demand::new()),
            samples: RwLock::default(),
            paths: RwLock::default(),
            full,
            mono,
            whole_full: AtomicBool::new(full),
            reserve,
            floor,
            head,
            gap_count,
            gap_idle,
            queues: Mutex::default(),
            signal: Mutex::new(0),
            wake: Condvar::new(),
            woken: AtomicBool::new(false),
            stop: AtomicBool::new(false),
            offline: AtomicBool::new(false),
            workers: Mutex::default(),
            threads: AtomicUsize::new(0),
            slowdown: AtomicU64::new(1f64.to_bits()),
            ahead: AtomicBool::new(true),
            order: RwLock::default(),
            prewarm_next: AtomicUsize::new(0),
            prewarming: AtomicUsize::new(0),
            room_ahead: AtomicBool::new(false),
            room_to_keep: AtomicBool::new(true),
            ahead_over: AtomicBool::new(false),
            housekeeping: Mutex::new(i64::MIN / 2),
            told_free: AtomicI64::new(i64::MAX / 4),
            since_told: AtomicI64::new(0),
            readers: Mutex::default(),
            serving: Mutex::default(),
            soon: Mutex::default(),
            soon_wake: Condvar::new(),
            n: Counters::default(),
        }
    }

    /// A package file the samples are read from; its number for `Place::file`.
    pub fn file(&self, path: PathBuf) -> i32 {
        let mut paths = self.paths.write().unwrap_or_else(|e| e.into_inner());
        paths.push(path);
        paths.len() as i32 - 1
    }

    /// A sample read on demand: its number and what the engine knows it by.
    pub fn add(&self, place: Place) -> (i32, Arc<Rest>) {
        let mut samples = self.samples.write().unwrap_or_else(|e| e.into_inner());
        let id = samples.len() as i32;
        let rest = Arc::new(Rest::new(self.demand.clone(), id, place.frames));
        let channels = if place.layout == 2 { self.plain_of(&place, true).out_channels() } else { self.split_of(&place, true).out_channels() };
        samples.push(Arc::new(Sample {
            place,
            rest: rest.clone(),
            channels,
            priority: AtomicU64::new(f64::MAX.to_bits()),
            state: Mutex::new(State { plan: None, job: None, resident: std::ptr::null_mut(), resident_bytes: 0 }),
            queued: AtomicBool::new(false),
            prepared: AtomicBool::new(false),
            held: AtomicBool::new(false),
            whole: AtomicBool::new(false),
            whole_low: AtomicBool::new(false),
            grown: AtomicI32::new(0),
            holds: AtomicI32::new(0),
            asked_at: AtomicI64::new(0),
            started_at: AtomicI64::new(0),
            prepared_at: AtomicI64::new(0),
            soon: AtomicBool::new(false),
        }));
        (id, rest)
    }

    /// From here on sample `id` is baked by `plan` while it is decoded (bake.rs): what is published of it, and held
    /// for the analyses, are the baked frames, as many as the plan says. What was decoded of it goes back first.
    /// False when it cannot be (an analysis holds it as it was, the plan is not of this sample).
    pub fn bake(&self, id: i32, plan: bake::Plan) -> bool {
        let Some(s) = self.sample(id) else { return false };
        if plan.source_frames != s.place.frames || plan.frames <= 0 || !(1..=2).contains(&s.channels) {
            return false;
        }
        let mut state = s.state.lock().unwrap_or_else(|e| e.into_inner());
        if s.holds.load(Ordering::Acquire) != 0 {
            return false;
        }
        self.abandon(&s, &mut state);
        if !state.resident.is_null() {
            let frames = std::mem::replace(&mut state.resident, std::ptr::null_mut());
            s.whole.store(false, Ordering::Release);
            s.rest.publish(std::ptr::null_mut(), 0);
            unsafe { Frames::retire(frames) };
            self.gave(state.resident_bytes);
            self.n.resident_bytes.fetch_sub(state.resident_bytes, Ordering::Relaxed);
            state.resident_bytes = 0;
        }
        state.plan = Some(plan);
        s.rest.set_total(plan.frames);
        true
    }

    fn sample(&self, id: i32) -> Option<Arc<Sample>> {
        self.samples.read().unwrap_or_else(|e| e.into_inner()).get(id as usize).cloned()
    }

    /// The parts of a split sample a quality reads: always the first ones.
    fn split_of(&self, p: &Place, full: bool) -> Split {
        let low = full && p.has_low != 0;
        let side = p.channels == 2 && (!self.mono || low);
        Split {
            channels: p.channels.max(1) as usize,
            low,
            mono: self.mono,
            part1: p.part1.max(0) as usize,
            part2: if side { p.part2.max(0) as usize } else { 0 },
            part3: if low { p.part3.max(0) as usize } else { 0 },
        }
    }

    fn plain_of(&self, p: &Place, full: bool) -> Plain {
        Plain {
            channels: p.channels.max(1) as usize,
            frames: p.frames.max(0) as usize,
            has_low: p.has_low != 0,
            full,
            mono: self.mono,
            part1: p.part1.max(0) as usize,
            part2: p.part2.max(0) as usize,
            part3: p.part3.max(0) as usize,
        }
    }

    /// The organ was asked at 24 bit but its whole samples are decoded at 16: at 24 they do not fit the RAM of this
    /// PC (the starts, always in memory, stay at 24 bit). 14 Nov 2026, Skinner on a 16 GB PC: notes stood on their
    /// start for seconds waiting for samples there was no room for. The 16 bits are the 24 rounded, so a voice
    /// moving from its start to the whole sample only loses what is below -96 dB.
    pub fn whole_in_16(&self) -> bool {
        self.full && !self.whole_full.load(Ordering::Relaxed)
    }

    pub fn decode_whole_in_16(&self) {
        self.whole_full.store(false, Ordering::Relaxed);
    }

    pub fn set_offline(&self, on: bool) {
        self.offline.store(on, Ordering::Release);
    }

    /// The RAM the PC has free now, as the caller measures it.
    pub fn tell_free(&self, bytes: i64) {
        self.since_told.store(0, Ordering::Relaxed);
        self.told_free.store(bytes, Ordering::Relaxed);
    }

    fn free(&self) -> i64 {
        self.told_free.load(Ordering::Relaxed).saturating_add(self.since_told.load(Ordering::Relaxed))
    }

    fn took(&self, bytes: i64) {
        self.since_told.fetch_sub(bytes, Ordering::Relaxed);
    }

    fn gave(&self, bytes: i64) {
        self.since_told.fetch_add(bytes, Ordering::Relaxed);
    }

    fn times(&self, factor: f64) -> f64 {
        factor * self.reserve as f64
    }

    pub fn numbers(&self) -> Numbers {
        let n = &self.n;
        let get = |a: &AtomicI64| a.load(Ordering::Relaxed);
        Numbers {
            resident_bytes: get(&n.resident_bytes),
            decoded: get(&n.decoded),
            requested: get(&n.requested),
            given: get(&n.given),
            dropped: get(&n.dropped),
            prepared: get(&n.prepared),
            failed: get(&n.failed),
            decode_nanos: get(&n.decode_nanos),
            wait_nanos: get(&n.wait_nanos),
            wait_max_nanos: get(&n.wait_max_nanos),
            served: get(&n.served),
            bytes_read: get(&n.bytes_read),
            threads: self.threads.load(Ordering::Relaxed) as i64,
            ahead_over: self.ahead_over.load(Ordering::Relaxed) as i64,
            whole_16: self.whole_in_16() as i64,
            reads: get(&n.reads),
            read_nanos: get(&n.read_nanos),
            read_max_nanos: get(&n.read_max_nanos),
            memory_nanos: get(&n.memory_nanos),
            gap_nanos: get(&n.gap_nanos),
            soon_reads: get(&n.soon_reads),
            soon_bytes: get(&n.soon_bytes),
            soon_nanos: get(&n.soon_nanos),
            soon_waiting: get(&n.soon_waiting),
        }
    }

    /// What a sample is doing: 1 whole in memory, 2 in the decoders' hands, 4 for a note held, 8 asked for ahead,
    /// 16 decoded in part, 32 its whole has the low bits. What the block asked since the last look is taken first.
    pub fn state(&self, id: i32) -> i32 {
        if !self.offline.load(Ordering::Acquire) {
            self.take_asked();
        }
        let Some(s) = self.sample(id) else { return 0 };
        s.whole.load(Ordering::Acquire) as i32
            | (s.queued.load(Ordering::Acquire) as i32) << 1
            | (s.held.load(Ordering::Acquire) as i32) << 2
            | (s.prepared.load(Ordering::Acquire) as i32) << 3
            | ((s.grown.load(Ordering::Acquire) > 0) as i32) << 4
            | (s.whole_low.load(Ordering::Acquire) as i32) << 5
    }

    // --- the pauses of the audio ---

    fn rendering(&self) -> bool {
        // SAFETY: the count outlives the decoders (AudioGap's, never freed)
        !self.gap_count.is_null() && unsafe { (*self.gap_count).load(Ordering::Acquire) } != 0
    }

    /// Waits for the block being rendered to be done, at most `millis`: when the audio never pauses (the PC cannot
    /// keep up) the work still goes on, slowly, rather than not at all.
    fn wait_gap(&self, millis: u32) {
        if self.rendering() {
            crate::engine::wait_event(self.gap_idle, millis);
        }
    }

    /// Waits for the moment a block has just been rendered (the whole pause is ahead); at once when no engine plays.
    fn wait_block_end(&self, millis: u64) {
        let until = Instant::now() + Duration::from_millis(millis);
        while !self.rendering() && Instant::now() < until {
            std::thread::yield_now();
        }
        self.wait_gap(until.saturating_duration_since(Instant::now()).as_millis().max(1) as u32);
    }

    // --- asking ---

    fn release(&self, count: usize) {
        *self.signal.lock().unwrap_or_else(|e| e.into_inner()) += count;
        if count > 1 { self.wake.notify_all() } else { self.wake.notify_one() }
    }

    /// One wake-up for the whole chord: the decoder that wakes calls the others.
    fn wake_once(&self) {
        if !self.woken.swap(true, Ordering::AcqRel) {
            self.release(1);
        }
    }

    /// What the block asked since the last look goes into the queues.
    fn take_asked(&self) {
        while let Some((id, want, seconds)) = self.demand.take() {
            self.ask(id, want, seconds as f64);
        }
    }

    /// A sample is wanted: 1 = it will sound soon (the release of a key just pressed), 2 = a release plays it,
    /// 3 = a note held plays it; `seconds` = how long its voice can still play what is in memory.
    pub fn ask(&self, id: i32, want: i32, seconds: f64) {
        let Some(s) = self.sample(id) else { return };
        if want == crate::demand::WANT_SOON {
            if s.whole.load(Ordering::Acquire) || s.queued.load(Ordering::Acquire) || s.prepared.swap(true, Ordering::AcqRel) {
                return;
            }
            self.n.prepared.fetch_add(1, Ordering::Relaxed);
            s.prepared_at.store(clock(), Ordering::Relaxed);
            self.queues.lock().unwrap_or_else(|e| e.into_inner()).prepared.push_back(s);
        } else {
            if s.whole.load(Ordering::Acquire) || s.queued.swap(true, Ordering::AcqRel) {
                return;
            }
            let held = want == crate::demand::WANT_HELD;
            self.n.requested.fetch_add(1, Ordering::Relaxed);
            let now = clock();
            s.asked_at.store(now, Ordering::Relaxed);
            s.started_at.store(now - nanos(self.head - self.head.min(seconds)), Ordering::Relaxed);
            s.held.store(held, Ordering::Release);
            let mut q = self.queues.lock().unwrap_or_else(|e| e.into_inner());
            if held { q.held_requests.push_back(s) } else { q.requests.push_back(s) }
        }
        self.wake_once();
    }

    /// Offline rendering: every sample the block asked for is decoded now, on the caller's thread (the start in
    /// memory would be used up before a decoder could answer). One caller at a time, and the others wait for it:
    /// with several engines on one organ (RipienoCheck `pipes`) the first to look takes what all of them asked, and
    /// an engine that went on rendering meanwhile used its start up (31 Dec 2026, seen once the decoders bake: 2
    /// million frames of notes held on their start, pitches read 40 cents off).
    pub fn serve_now(&self) {
        let _one = self.serving.lock().unwrap_or_else(|e| e.into_inner());
        let mut reader = self.reader();
        while let Some((id, want, _)) = self.demand.take() {
            if want == crate::demand::WANT_SOON {
                continue;
            }
            let Some(s) = self.sample(id) else { continue };
            self.n.requested.fetch_add(1, Ordering::Relaxed);
            if self.decode(&s, false, &mut reader).is_err() {
                self.n.failed.fetch_add(1, Ordering::Relaxed);
            }
        }
        self.keep(reader);
    }

    /// A reader for a decoding on the caller's thread; `keep` gives it back with its files open.
    fn reader(&self) -> Reader {
        self.readers.lock().unwrap_or_else(|e| e.into_inner()).pop().unwrap_or_default()
    }

    fn keep(&self, reader: Reader) {
        self.readers.lock().unwrap_or_else(|e| e.into_inner()).push(reader);
    }

    // --- decoding ---

    /// Bytes of the package a sample is decoded from at a quality.
    fn packed(&self, p: &Place, full: bool) -> usize {
        if p.layout == 2 {
            let plain = self.plain_of(p, full);
            plain.part1 + plain.part2 + plain.part3
        } else {
            let split = self.split_of(p, full);
            split.part1 + split.part2 + split.part3
        }
    }

    /// These samples may sound soon (their stop was just drawn): their bytes are read from the package now, in
    /// the order they lie in it, so the key that asks for one finds the file in the system's memory and not on a
    /// cold disk. Each sample once. Any thread.
    pub fn soon(&self, ids: &[i32]) {
        let mut found: Vec<Arc<Sample>> = {
            let samples = self.samples.read().unwrap_or_else(|e| e.into_inner());
            ids.iter().filter_map(|&id| samples.get(usize::try_from(id).ok()?).cloned()).collect()
        };
        found.retain(|s| (s.place.layout == 1 || s.place.layout == 2) && !s.whole.load(Ordering::Acquire) && !s.soon.swap(true, Ordering::AcqRel));
        if found.is_empty() {
            return;
        }
        self.n.soon_waiting.fetch_add(found.len() as i64, Ordering::Relaxed);
        self.soon.lock().unwrap_or_else(|e| e.into_inner()).append(&mut found);
        self.soon_wake.notify_one();
    }

    /// The thread of `soon`: below the interface, one read at a time (a disk reads in order far faster than
    /// scattered), nothing kept, and only while no voice waits for a sample; the middle of the keyboard first.
    fn read_soon(&self) {
        let mut reader = Reader::default();
        let mut bytes: Vec<u8> = Vec::new();
        Urgency::default().set(false);
        loop {
            let mut batch = {
                let waiting = self.soon.lock().unwrap_or_else(|e| e.into_inner());
                let mut waiting = self.soon_wake.wait_while(waiting, |w| w.is_empty() && !self.stop.load(Ordering::Acquire)).unwrap_or_else(|e| e.into_inner());
                std::mem::take(&mut *waiting)
            };
            // From the middle of the keyboard outwards, an octave at a time (the same order as the decoding ahead:
            // `priority`, the loader's distance from the middle key), and within an octave as they lie in the file
            batch.sort_by_key(|s| ((s.priority() / SOON_BAND) as i64, s.place.file, s.place.offset));
            for s in &batch {
                // The keys pressed come first: while a voice waits for its sample the disk is left to the decoders
                // (13 Dec 2026, home, a chord played the moment the stops were drawn on a cold disk: this reading
                // and theirs shared the disk, and the notes stood on their starts as long as without it)
                while !self.stop.load(Ordering::Acquire) && self.queues.lock().unwrap_or_else(|e| e.into_inner()).waited() {
                    std::thread::sleep(Duration::from_millis(2));
                }
                if self.stop.load(Ordering::Acquire) {
                    return;
                }
                // (decoded meanwhile, or being decoded: already read)
                if !s.whole.load(Ordering::Acquire) && s.grown.load(Ordering::Acquire) == 0 {
                    let length = self.packed(&s.place, self.whole_full.load(Ordering::Relaxed));
                    if bytes.len() < length && bytes.try_reserve_exact(length - bytes.len()).is_ok() {
                        bytes.resize(length, 0);
                    }
                    let t0 = Instant::now();
                    if bytes.len() >= length && reader.read(&self.paths, s.place.file.max(0) as usize, s.place.offset.max(0) as u64, &mut bytes[..length]).is_ok() {
                        self.n.soon_reads.fetch_add(1, Ordering::Relaxed);
                        self.n.soon_bytes.fetch_add(length as i64, Ordering::Relaxed);
                        self.n.soon_nanos.fetch_add(t0.elapsed().as_nanos() as i64, Ordering::Relaxed);
                    }
                }
                self.n.soon_waiting.fetch_sub(1, Ordering::Relaxed);
            }
            if self.stop.load(Ordering::Acquire) {
                return;
            }
        }
    }

    /// Reads the sample's bytes and makes the memory it will keep; None when the package does not hold it readable.
    fn open(&self, s: &Sample, plan: Option<bake::Plan>, reader: &mut Reader) -> Result<Option<Job>, Wrong> {
        let p = &s.place;
        let full = self.whole_full.load(Ordering::Relaxed);
        if p.layout != 1 && p.layout != 2 {
            return Ok(None);
        }
        let plain = self.plain_of(p, full);
        let split = self.split_of(p, full);
        let length = self.packed(p, full);
        let (low, total) = if p.layout == 2 { (plain.low(), plain.frames) } else { (split.low, p.frames.max(0) as usize) };
        let mut bytes: Vec<u8> = Vec::new();
        bytes.try_reserve_exact(length).map_err(|_| Wrong::NoMemory)?;
        bytes.resize(length, 0);
        let t0 = Instant::now();
        reader.read(&self.paths, p.file.max(0) as usize, p.offset.max(0) as u64, &mut bytes)?;
        let read = t0.elapsed().as_nanos() as i64;
        self.n.bytes_read.fetch_add(length as i64, Ordering::Relaxed);
        self.n.reads.fetch_add(1, Ordering::Relaxed);
        self.n.read_nanos.fetch_add(read, Ordering::Relaxed);
        self.n.read_max_nanos.fetch_max(read, Ordering::Relaxed);
        // Baked while decoded: the memory kept is the baked sample's, the frames of the package are the job's until then
        let mut baker = match plan {
            Some(plan) if (1..=2).contains(&s.channels) && plan.source_frames.max(0) as usize == total && plan.frames > 0 => {
                Some(Baker::new(plan, total, s.channels, low).ok_or(Wrong::NoMemory)?)
            }
            Some(_) => return Err(Wrong::Damaged),
            None => None,
        };
        let (source, total) = (total, baker.as_ref().map_or(total, |b| b.plan.frames as usize));
        let len = total * s.channels;
        let t0 = Instant::now();
        let frames = Frames::new(len, low);
        self.n.memory_nanos.fetch_add(t0.elapsed().as_nanos() as i64, Ordering::Relaxed);
        if frames.is_null() {
            return Err(Wrong::NoMemory);
        }
        let plain_now = p.layout == 2;
        let mut job = Job { frames, bytes, split, first: Cursor::default(), second: Cursor::default(), available: 0, total, low, channels: s.channels, baker: None, borrowed: 0 };
        job.borrowed = baker.as_ref().map_or(0, |b| (b.data.len() * 2 + b.low.len()) as i64);
        self.took(job.memory() + job.borrowed);
        if plain_now {
            // Channel after channel: nothing of the second channel before the whole first one, so all at once
            // SAFETY: just made, `len` samples long, nobody else knows it yet
            let (data, lo) = unsafe {
                (std::slice::from_raw_parts_mut((*frames).data, len.max(1)), if low { std::slice::from_raw_parts_mut((*frames).low, len.max(1)) } else { &mut [][..] })
            };
            let done = match baker.take() {
                Some(mut b) => pack::plain(&job.bytes, &plain, &mut b.data, &mut b.low).and_then(|_| {
                    b.decoded = source;
                    job.baker = Some(b);
                    job.baked(Some(lo).filter(|_| low), usize::MAX)
                }),
                None => pack::plain(&job.bytes, &plain, data, lo).map(|_| job.available = total),
            };
            if let Err(e) = done {
                self.gave(job.memory() + job.borrowed);
                unsafe { Frames::retire(frames) };
                return Err(e);
            }
            job.bytes = Vec::new();
            job.baker = None;
            self.gave(std::mem::take(&mut job.borrowed));
        } else {
            job.baker = baker;
        }
        Ok(Some(job))
    }

    /// Under the sample's lock: the whole sample is in memory.
    fn complete(&self, s: &Sample, state: &mut State) {
        let Some(job) = state.job.take() else { return };
        state.resident = job.frames;
        state.resident_bytes = job.memory();
        self.gave(job.borrowed);
        s.whole_low.store(job.low, Ordering::Release);
        s.rest.publish(job.frames, job.total as i32);
        s.whole.store(true, Ordering::Release);
        s.grown.store(0, Ordering::Release);
        self.n.resident_bytes.fetch_add(state.resident_bytes, Ordering::Relaxed);
        self.n.decoded.fetch_add(1, Ordering::Relaxed);
    }

    /// Under the sample's lock: decoding failed or was left half way, the voices go on with the start.
    fn abandon(&self, s: &Sample, state: &mut State) {
        let Some(job) = state.job.take() else { return };
        // The block is told first: only then may the memory go
        s.rest.publish(std::ptr::null_mut(), 0);
        s.grown.store(0, Ordering::Release);
        self.gave(job.memory() + job.borrowed);
        unsafe { Frames::retire(job.frames) };
    }

    /// Decodes `frames` more frames a little at a time, each little in a pause of the audio; true when whole.
    /// `asked`: a voice waits for them (the waits for the pauses are counted).
    fn step_between_blocks(&self, s: &Sample, job: &mut Job, mut frames: usize, asked: bool) -> Result<bool, Wrong> {
        let slowdown = f64::from_bits(self.slowdown.load(Ordering::Relaxed));
        let mut whole = job.done();
        while !whole && frames > 0 && !self.stop.load(Ordering::Acquire) {
            let waiting = Instant::now();
            self.wait_gap(8);
            let t0 = Instant::now();
            if asked {
                self.n.gap_nanos.fetch_add((t0 - waiting).as_nanos() as i64, Ordering::Relaxed);
            }
            let n = CHUNK_FRAMES.min(frames);
            whole = job.step(n)?;
            // The block's voices move on to the piece at their next block
            s.rest.publish(job.frames, job.available as i32);
            s.grown.store(job.available as i32, Ordering::Release);
            frames -= n;
            if slowdown > 1.0 {
                // Only in RipienoCheck: the core stays busy as long as a heavier sample would keep it
                let until = t0 + t0.elapsed().mul_f64(slowdown);
                while Instant::now() < until {
                    std::hint::spin_loop();
                }
            }
            self.n.decode_nanos.fetch_add(t0.elapsed().as_nanos() as i64, Ordering::Relaxed);
        }
        Ok(whole)
    }

    /// Decodes the whole sample (the rest of it, if decoding was under way); false when it already was whole, the
    /// package does not hold it, or the decoders are stopping.
    fn decode(&self, s: &Sample, between_blocks: bool, reader: &mut Reader) -> Result<bool, Wrong> {
        let mut state = s.state.lock().unwrap_or_else(|e| e.into_inner());
        if !state.resident.is_null() {
            return Ok(false);
        }
        let done = self.decode_locked(s, &mut state, between_blocks, reader);
        if done.is_err() {
            self.abandon(s, &mut state);
        }
        done
    }

    fn decode_locked(&self, s: &Sample, state: &mut State, between_blocks: bool, reader: &mut Reader) -> Result<bool, Wrong> {
        if state.job.is_none() {
            let Some(job) = self.open(s, state.plan, reader)? else { return Ok(false) };
            s.rest.publish(job.frames, job.available as i32);
            state.job = Some(job);
        }
        let job = state.job.as_mut().unwrap();
        if between_blocks {
            // Stopped half way (the organ is being unloaded): not whole, so not resident
            if !self.step_between_blocks(s, job, usize::MAX, false)? {
                return Ok(false);
            }
        } else {
            let t0 = Instant::now();
            job.step(usize::MAX)?;
            self.n.decode_nanos.fetch_add(t0.elapsed().as_nanos() as i64, Ordering::Relaxed);
        }
        self.complete(s, state);
        Ok(true)
    }

    /// The next piece of a sample a voice asked for, published as soon as it is there; true when nothing is left
    /// to do (whole, or the package failed).
    fn advance(&self, s: &Sample, reader: &mut Reader) -> Result<bool, Wrong> {
        let mut state = s.state.lock().unwrap_or_else(|e| e.into_inner());
        if !state.resident.is_null() {
            return Ok(true);
        }
        let done = self.advance_locked(s, &mut state, reader);
        if done.is_err() {
            self.abandon(s, &mut state);
        }
        done
    }

    fn advance_locked(&self, s: &Sample, state: &mut State, reader: &mut Reader) -> Result<bool, Wrong> {
        if state.job.is_none() {
            // No room for it: what is no longer played is given back now, and the voice goes on with its start
            // until there is (it sounds; decoding into a full RAM would stop every voice)
            if self.reserve > 0 && self.free() < self.floor && !self.make_room() {
                self.wait_gap(8);
                return Ok(false);
            }
            let Some(job) = self.open(s, state.plan, reader)? else { return Ok(true) };
            s.rest.publish(job.frames, job.available as i32);
            state.job = Some(job);
        }
        let job = state.job.as_mut().unwrap();
        let mut piece = (PIECE_SECONDS * s.place.rate as f64) as usize;
        if job.available == 0 {
            piece += s.place.window_start.max(0) as usize;
        }
        if !self.step_between_blocks(s, job, piece, true)? {
            return Ok(false);
        }
        self.complete(s, state);
        Ok(true)
    }

    // --- giving back ---

    fn give_back(&self, s: &Sample) {
        // In a decoder's hands (or an analysis is taking it): not resident, nothing to give
        let Ok(mut state) = s.state.try_lock() else { return };
        if s.holds.load(Ordering::Acquire) != 0 || state.resident.is_null() {
            return;
        }
        let frames = std::mem::replace(&mut state.resident, std::ptr::null_mut());
        s.whole.store(false, Ordering::Release);
        s.rest.publish(std::ptr::null_mut(), 0);
        // Freed now, or by the block's list once the last voice reading it lets go
        unsafe { Frames::retire(frames) };
        self.gave(state.resident_bytes);
        self.n.resident_bytes.fetch_sub(state.resident_bytes, Ordering::Relaxed);
        self.n.given.fetch_add(1, Ordering::Relaxed);
        state.resident_bytes = 0;
    }

    /// The RAM is under the floor and a voice waits for a sample: gives back at once and frees what the voices
    /// have let go; true when the free RAM is over the floor again.
    fn make_room(&self) -> bool {
        if let Ok(mut last) = self.housekeeping.try_lock() {
            Frames::sweep();
            self.give_back_some(self.free(), true, &mut last);
        }
        self.free() >= self.floor
    }

    /// The PC is short of memory: the samples not played for a while go back to their starts, those played
    /// longest ago first; among the never played, the farthest from the middle of the keyboard first.
    fn give_back_some(&self, free: i64, urgent: bool, last: &mut i64) {
        let now = now_ms();
        let target = self.times(GIVE_BACK_UNTIL) - free as f64;
        if target <= 0.0 || (!urgent && now - *last < 1000) {
            return;
        }
        *last = now;
        let mut candidates: Vec<Arc<Sample>> = self
            .samples
            .read()
            .unwrap_or_else(|e| e.into_inner())
            .iter()
            .filter(|s| s.whole.load(Ordering::Acquire) && s.holds.load(Ordering::Acquire) == 0 && now - s.rest.last_used() > KEEP_PLAYED_MS)
            .cloned()
            .collect();
        candidates.sort_by(|a, b| a.rest.last_used().cmp(&b.rest.last_used()).then(b.priority().total_cmp(&a.priority())));
        // Freeing is a call to the system for every sample: started right after an audio block
        self.wait_block_end(20);
        let before = self.n.resident_bytes.load(Ordering::Relaxed);
        for s in &candidates {
            if (before - self.n.resident_bytes.load(Ordering::Relaxed)) as f64 >= target {
                break;
            }
            self.give_back(s);
        }
        if before <= self.n.resident_bytes.load(Ordering::Relaxed) {
            return;
        }
        // This PC does not hold the whole organ: no more decoding ahead until another organ is loaded, nor at
        // 24 bit. 14 Nov 2026 (Skinner, 2.5 GB free): with room ahead again after every give-back, in one minute
        // 19 058 samples were decoded and 18 411 given back with 166 asked by the voices.
        self.ahead_over.store(true, Ordering::Release);
        self.decode_whole_in_16();
    }

    // --- the analyses ---

    /// Keeps the whole sample in memory until `unhold` (decoded now if it is not). Ok: whether it was decoded
    /// here, and its memory (null when the package does not give it: the hold counts all the same).
    pub fn hold(&self, id: i32) -> Result<(bool, *mut i16, *mut u8, usize), Wrong> {
        let s = self.sample(id).ok_or(Wrong::Damaged)?;
        s.holds.fetch_add(1, Ordering::AcqRel);
        let mine = {
            let mut reader = self.reader();
            let done = self.decode(&s, false, &mut reader);
            self.keep(reader);
            match done {
                Ok(mine) => mine,
                Err(Wrong::NoMemory) => {
                    // Nothing is held, or the sample could never be given back again
                    s.holds.fetch_sub(1, Ordering::AcqRel);
                    return Err(Wrong::NoMemory);
                }
                Err(_) => {
                    self.n.failed.fetch_add(1, Ordering::Relaxed);
                    false
                }
            }
        };
        let state = s.state.lock().unwrap_or_else(|e| e.into_inner());
        if state.resident.is_null() {
            return Ok((mine, std::ptr::null_mut(), std::ptr::null_mut(), 0));
        }
        // SAFETY: resident, and not given back while it is held
        let (data, low) = unsafe { ((*state.resident).data, (*state.resident).low) };
        let frames = state.plan.map_or(s.place.frames, |p| p.frames);
        Ok((mine, data, low, frames.max(0) as usize * s.channels))
    }

    /// `mine`: `hold` decoded it; then it goes back to its start at once when no voice played it since `since`
    /// (or whatever was played, with `give_back`).
    pub fn unhold(&self, id: i32, mine: bool, give_back: bool, since: i64) {
        let Some(s) = self.sample(id) else { return };
        s.holds.fetch_sub(1, Ordering::AcqRel);
        if mine && (give_back || s.rest.last_used() < since) {
            self.give_back(&s);
        }
    }

    // --- the threads ---

    /// Starts the decoders; `priorities` orders the decoding ahead of play (lower first), one for each sample.
    pub fn start(self: &Arc<Self>, priorities: &[f64], start: Start) {
        let samples = self.samples.read().unwrap_or_else(|e| e.into_inner()).clone();
        for (s, p) in samples.iter().zip(priorities) {
            s.priority.store(p.to_bits(), Ordering::Relaxed);
        }
        if self.whole_full.load(Ordering::Relaxed) && self.reserve > 0 {
            // All of it at 24 bit beside what the PC must keep free: when it cannot be, 16 bit from the first sample
            let whole: i64 = samples.iter().filter(|s| s.place.head_low != 0).map(|s| s.place.frames as i64 * s.channels as i64 * 3).sum();
            if whole as f64 > self.free() as f64 - self.times(AHEAD_ABOVE) {
                self.decode_whole_in_16();
            }
        }
        let mut order = samples;
        order.sort_by(|a, b| a.priority().total_cmp(&b.priority()));
        *self.order.write().unwrap_or_else(|e| e.into_inner()) = order;
        self.slowdown.store(start.slowdown.to_bits(), Ordering::Relaxed);
        self.ahead.store(start.ahead, Ordering::Relaxed);
        self.threads.store(start.threads, Ordering::Relaxed);
        let mut workers = self.workers.lock().unwrap_or_else(|e| e.into_inner());
        for i in 0..start.threads {
            let me = Arc::clone(self);
            let made = std::thread::Builder::new().name(format!("Ripieno campioni su richiesta {}", i + 1)).spawn(move || me.work(i == 0));
            if let Ok(worker) = made {
                workers.push(worker);
            }
        }
        let me = Arc::clone(self);
        if let Ok(worker) = std::thread::Builder::new().name("Ripieno lettura dei registri tirati".into()).spawn(move || me.read_soon()) {
            workers.push(worker);
        }
    }

    /// `watch`: this decoder looks often at what the block asked (nobody wakes the decoders from the audio thread:
    /// one of them looks every few milliseconds and calls the others).
    fn work(&self, watch: bool) {
        let mut reader = Reader::default();
        let idle = Duration::from_millis(if watch { 4 } else { 100 });
        // Above normal, below the mixers: at normal priority the decoders got no CPU while the mixers filled the
        // cores (10 Nov 2026, 100 000 frames missed in 20 s on 4 cores)
        let mut urgent = Urgency::default();
        urgent.set(true);
        loop {
            {
                let signal = self.signal.lock().unwrap_or_else(|e| e.into_inner());
                let (mut signal, _) = self.wake.wait_timeout_while(signal, idle, |n| *n == 0).unwrap_or_else(|e| e.into_inner());
                *signal = signal.saturating_sub(1);
            }
            if self.stop.load(Ordering::Acquire) {
                break;
            }
            // Requests may come in again from here on; a chord is shared with the other decoders
            self.woken.store(false, Ordering::Release);
            if !self.offline.load(Ordering::Acquire) {
                self.take_asked();
            }
            let (waiting, threads) = (self.queues.lock().unwrap_or_else(|e| e.into_inner()).waiting(), self.threads.load(Ordering::Relaxed));
            if waiting > 1 && threads > 1 {
                self.release(waiting.min(threads) - 1);
            }
            // What the voices ask for comes first, always, and of that the piece whose voice runs out soonest
            while !self.stop.load(Ordering::Acquire) {
                // (also between two pieces: a chord asked while every decoder is at work)
                if !self.offline.load(Ordering::Acquire) {
                    self.take_asked();
                }
                let Some((s, first)) = self.next() else { break };
                urgent.set(true);
                self.piece(&s, &mut reader);
                if first {
                    let wait = clock() - s.asked_at.load(Ordering::Relaxed);
                    self.n.wait_nanos.fetch_add(wait, Ordering::Relaxed);
                    self.n.served.fetch_add(1, Ordering::Relaxed);
                    self.n.wait_max_nanos.fetch_max(wait, Ordering::Relaxed);
                }
            }
            if let Ok(mut last) = self.housekeeping.try_lock() {
                Frames::sweep();
                let free = self.free();
                if self.reserve > 0 && (free as f64) < self.times(GIVE_BACK_UNDER) {
                    self.give_back_some(free, false, &mut last);
                }
                self.room_ahead.store(
                    self.ahead.load(Ordering::Relaxed) && !self.ahead_over.load(Ordering::Acquire) && free as f64 > self.times(AHEAD_ABOVE),
                    Ordering::Release,
                );
                self.room_to_keep.store(free as f64 > self.times(GIVE_BACK_UNTIL), Ordering::Release);
            }
            // What nobody waits for yet goes below the interface (26 Nov 2026: seven decoders above normal decoding
            // ahead after a load kept the mouse and the screen jerking for 10 seconds)
            urgent.set(false);
            if self.later(&mut reader) || (self.room_ahead.load(Ordering::Acquire) && self.prewarm(8, &mut reader)) {
                self.release(1); // more to do: again without waiting
            }
        }
    }

    /// When (`clock`) the voice that asked for the sample reaches the end of what is in memory of it.
    fn runs_out_at(&self, s: &Sample) -> i64 {
        let decoded = (s.grown.load(Ordering::Relaxed) - s.place.window_start.max(0)) as f64 / s.place.rate.max(1) as f64;
        s.started_at.load(Ordering::Relaxed) + nanos(self.head.max(decoded))
    }

    /// The next piece to decode and whether it is the first of its request; None when the voices wait for nothing.
    fn next(&self) -> Option<(Arc<Sample>, bool)> {
        let mut q = self.queues.lock().unwrap_or_else(|e| e.into_inner());
        // The notes held come before everything else: one left without its sample is a hole in the music, while a
        // release that comes late only dies away sooner
        let (request, piece) = (q.held_requests.front().map(|s| self.runs_out_at(s)), q.held_pieces.front().map(|s| self.runs_out_at(s)));
        match (request, piece) {
            (Some(r), p) if p.is_none_or(|p| r <= p) => return q.held_requests.pop_front().map(|s| (s, true)),
            (_, Some(_)) => return q.held_pieces.pop_front().map(|s| (s, false)),
            _ => {}
        }
        // A sample asked for at key down is taken as needed a start and a short note after: after what the voices
        // sounding now wait for, and before what is not pressing
        let ahead = nanos(self.head + 0.2);
        loop {
            let request = q.requests.front().map_or(i64::MAX, |s| self.runs_out_at(s));
            let piece = q.pieces.front().map_or(i64::MAX, |s| self.runs_out_at(s));
            let prepared = q.prepared.front().map(|s| s.prepared_at.load(Ordering::Relaxed) + ahead);
            if let Some(at) = prepared.filter(|&at| at < request && at < piece) {
                let s = q.prepared.pop_front()?;
                s.prepared.store(false, Ordering::Release);
                // Asked by a voice meanwhile (or decoded): the voices' queue has it
                if s.whole.load(Ordering::Acquire) || s.queued.swap(true, Ordering::AcqRel) {
                    continue;
                }
                s.held.store(false, Ordering::Release);
                s.started_at.store(at - nanos(self.head), Ordering::Relaxed);
                return Some((s, false));
            }
            if q.requests.is_empty() && q.pieces.is_empty() {
                // (a prepared one not due before `i64::MAX` cannot be: the queues are empty)
                return None;
            }
            return if !q.requests.is_empty() && request <= piece { q.requests.pop_front().map(|s| (s, true)) } else { q.pieces.pop_front().map(|s| (s, false)) };
        }
    }

    /// One piece of a sample asked for: back in the queue of pieces when more is left. A sample no voice plays any
    /// more (a short note: the key went up before its start ran out) is not decoded now: the voices that wait come first.
    fn piece(&self, s: &Arc<Sample>, reader: &mut Reader) {
        if now_ms() - s.rest.last_used() > UNPLAYED_MS {
            self.n.dropped.fetch_add(1, Ordering::Relaxed);
            if s.grown.load(Ordering::Acquire) > 0 {
                self.queues.lock().unwrap_or_else(|e| e.into_inner()).later.push_back(s.clone());
            }
            s.queued.store(false, Ordering::Release);
            return;
        }
        let whole = self.advance(s, reader).unwrap_or_else(|_| {
            // Counted, and said by the caller: the voices of that sample end after its start
            self.n.failed.fetch_add(1, Ordering::Relaxed);
            true
        });
        if whole {
            s.queued.store(false, Ordering::Release);
        } else {
            let mut q = self.queues.lock().unwrap_or_else(|e| e.into_inner());
            if s.held.load(Ordering::Acquire) { q.held_pieces.push_back(s.clone()) } else { q.pieces.push_back(s.clone()) }
        }
    }

    /// A sample left half way because nobody played it any more, while no voice waits: finished when the PC has
    /// memory for it (the next time it sounds it is there), else let go. True when more are waiting.
    fn later(&self, reader: &mut Reader) -> bool {
        let s = {
            let mut q = self.queues.lock().unwrap_or_else(|e| e.into_inner());
            if q.waited() {
                return false;
            }
            let Some(s) = q.later.pop_front() else { return false };
            s
        };
        if s.queued.swap(true, Ordering::AcqRel) {
            return true; // asked again meanwhile: the voices' queue has it
        }
        if self.room_to_keep.load(Ordering::Acquire) {
            if self.decode(&s, true, reader).is_err() {
                self.n.failed.fetch_add(1, Ordering::Relaxed);
            }
        } else {
            let mut state = s.state.lock().unwrap_or_else(|e| e.into_inner());
            self.abandon(&s, &mut state);
        }
        s.queued.store(false, Ordering::Release);
        !self.queues.lock().unwrap_or_else(|e| e.into_inner()).later.is_empty()
    }

    /// Decodes the next samples in order of priority; true when some were decoded. Every decoder but one may be at
    /// it at the same time (11 Nov 2026: it was one, and a big organ took minutes to be all in memory): the one
    /// left out answers at once what the voices ask, and the others go back to that after each sample.
    fn prewarm(&self, mut count: usize, reader: &mut Reader) -> bool {
        let order = self.order.read().unwrap_or_else(|e| e.into_inner());
        if self.prewarm_next.load(Ordering::Acquire) >= order.len() {
            return false;
        }
        if self.prewarming.fetch_add(1, Ordering::AcqRel) + 1 > self.threads.load(Ordering::Relaxed).saturating_sub(1).max(1) {
            self.prewarming.fetch_sub(1, Ordering::AcqRel);
            return false;
        }
        let mut any = false;
        while count > 0 && !self.stop.load(Ordering::Acquire) && !self.queues.lock().unwrap_or_else(|e| e.into_inner()).waited() {
            let Some(s) = order.get(self.prewarm_next.fetch_add(1, Ordering::AcqRel)) else { break };
            if s.whole.load(Ordering::Acquire) || s.queued.swap(true, Ordering::AcqRel) {
                continue;
            }
            match self.decode(s, true, reader) {
                Ok(true) => {
                    any = true;
                    count -= 1;
                }
                Ok(false) => {}
                Err(_) => {
                    self.n.failed.fetch_add(1, Ordering::Relaxed);
                }
            }
            s.queued.store(false, Ordering::Release);
        }
        self.prewarming.fetch_sub(1, Ordering::AcqRel);
        any
    }

    /// Stops the decoders and gives back every sample no analysis holds: nothing is decoded after this.
    pub fn close(&self) {
        self.stop.store(true, Ordering::Release);
        let workers = std::mem::take(&mut *self.workers.lock().unwrap_or_else(|e| e.into_inner()));
        self.release(workers.len() + 1);
        // (under its lock: the thread of `soon` is either before its look at `stop` or waiting)
        drop(self.soon.lock().unwrap_or_else(|e| e.into_inner()));
        self.soon_wake.notify_all();
        for worker in workers {
            let _ = worker.join();
        }
        *self.queues.lock().unwrap_or_else(|e| e.into_inner()) = Queues::default();
        self.soon.lock().unwrap_or_else(|e| e.into_inner()).clear();
        self.order.write().unwrap_or_else(|e| e.into_inner()).clear();
        // A sample still asked keeps itself and the list alive: the list is emptied
        while self.demand.take().is_some() {}
        for s in self.samples.read().unwrap_or_else(|e| e.into_inner()).iter() {
            let mut state = s.state.lock().unwrap_or_else(|e| e.into_inner());
            self.abandon(s, &mut state);
            drop(state);
            // (one an analysis still reads stays: better kept than freed under it)
            self.give_back(s);
        }
        Frames::sweep();
    }
}

/// Above normal while a voice waits for the sample, below normal for the work done ahead.
#[derive(Default)]
struct Urgency(Option<bool>);

impl Urgency {
    fn set(&mut self, urgent: bool) {
        if self.0 == Some(urgent) {
            return;
        }
        self.0 = Some(urgent);
        #[cfg(windows)]
        unsafe {
            unsafe extern "system" {
                fn GetCurrentThread() -> *mut core::ffi::c_void;
                fn SetThreadPriority(thread: *mut core::ffi::c_void, priority: i32) -> i32;
            }
            SetThreadPriority(GetCurrentThread(), if urgent { 1 } else { -1 });
        }
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::pack::tests::{encode, noise};

    /// A package of one file with mono 16-bit samples of `frames` frames each, and decoders over it.
    fn organ(name: &str, frames: usize, count: usize, reserve: i64) -> (Arc<Decoders>, Vec<Vec<i16>>, Vec<Arc<Rest>>, PathBuf) {
        let path = std::env::temp_dir().join(format!("ripieno-decoders-{}-{name}.bin", std::process::id()));
        let d = Arc::new(Decoders::new(false, false, reserve, 1 << 20, 0.5, std::ptr::null(), std::ptr::null_mut()));
        let file = d.file(path.clone());
        let (mut bytes, mut all, mut rests) = (vec![0u8; 100], Vec::new(), Vec::new());
        for i in 0..count {
            let samples = noise(frames, 40 + i as u32);
            let encoded = encode(&samples);
            let place = Place {
                file,
                layout: 1,
                channels: 1,
                frames: frames as i32,
                rate: 48000,
                has_low: 0,
                part1: encoded.len() as i32,
                part2: 0,
                part3: 0,
                window_start: 0,
                head_low: 0,
                pad: 0,
                offset: bytes.len() as i64,
            };
            bytes.extend(encoded);
            let (id, rest) = d.add(place);
            assert_eq!(id as usize, i);
            all.push(samples);
            rests.push(rest);
        }
        std::fs::write(&path, bytes).unwrap();
        (d, all, rests, path)
    }

    fn wait_for(what: impl Fn() -> bool) -> bool {
        let until = Instant::now() + Duration::from_secs(20);
        while !what() && Instant::now() < until {
            std::thread::sleep(Duration::from_millis(2));
        }
        what()
    }

    fn held(d: &Decoders, id: i32) -> Vec<i16> {
        let (_, data, _, len) = d.hold(id).unwrap();
        assert!(!data.is_null());
        unsafe { std::slice::from_raw_parts(data, len) }.to_vec()
    }

    #[test]
    fn a_sample_asked_by_a_held_note_is_decoded_by_the_threads_and_published() {
        let (d, all, rests, path) = organ("asked", 100_000, 2, 0);
        d.start(&[0.0, 1.0], Start { threads: 2, slowdown: 1.0, ahead: false });
        rests[1].touch(now_ms());
        d.ask(1, crate::demand::WANT_HELD, 0.3);
        assert!(wait_for(|| {
            rests[1].touch(now_ms()); // as the voice of the held note does every block
            d.state(1) & 1 != 0
        }));
        assert_eq!(d.state(0) & 1, 0, "nothing ahead of play: only what was asked");
        assert_eq!(held(&d, 1), all[1]);
        d.unhold(1, false, false, 0);
        let n = d.numbers();
        assert_eq!((n.decoded, n.requested, n.served, n.failed, n.reads), (1, 1, 1, 0, 1));
        assert!(n.read_nanos > 0 && n.read_max_nanos <= n.read_nanos);
        assert_eq!(n.resident_bytes, 200_000);
        d.close();
        assert_eq!(d.numbers().resident_bytes, 0);
        let _ = std::fs::remove_file(path);
    }

    /// A sample the decoders are told to bake comes out, a piece at a time between the blocks or all at once for an
    /// analysis, as the sample baked whole (bake.rs); one decoded before it was told goes back and is baked too.
    #[test]
    fn a_sample_to_bake_is_published_baked_as_the_whole_baking_gives_it() {
        crate::engine_tests::init_table();
        let (d, all, rests, path) = organ("baked", 100_000, 3, 0);
        let plans: Vec<bake::Plan> = [31.0, -80.0].iter().map(|c| bake::Plan::new(100_000, Some((60_000, 99_000)), *c).unwrap()).collect();
        // Decoded as it is, then told: what is in memory goes back
        assert_eq!(held(&d, 1), all[1]);
        d.unhold(1, false, false, 0);
        assert!(d.state(1) & 1 != 0);
        assert!(d.bake(0, plans[0]) && d.bake(1, plans[1]));
        assert_eq!(d.state(1) & 1, 0);
        assert!(!d.bake(2, bake::Plan::new(90_000, None, 5.0).unwrap()), "a plan of another sample");
        d.start(&[0.0, 1.0, 2.0], Start { threads: 2, slowdown: 1.0, ahead: false });
        rests[0].touch(now_ms());
        d.ask(0, crate::demand::WANT_HELD, 0.3);
        assert!(wait_for(|| {
            rests[0].touch(now_ms());
            d.state(0) & 1 != 0
        }));
        for (id, plan) in plans.iter().enumerate() {
            let mut whole = vec![0i16; plan.frames as usize];
            assert!(bake::bake(plan, &all[id], None, 1, &mut whole, None));
            assert!(held(&d, id as i32) == whole, "sample {id}");
            d.unhold(id as i32, false, false, 0);
        }
        assert_eq!(held(&d, 2), all[2]);
        d.unhold(2, false, false, 0);
        assert_eq!(d.numbers().resident_bytes, 2 * (plans[0].frames + plans[1].frames) as i64 + 200_000);
        d.close();
        assert_eq!(d.numbers().resident_bytes, 0);
        let _ = std::fs::remove_file(path);
    }

    /// What decoding a sample costs with and without the baking, on this thread, against the baking alone:
    /// `cargo test --release decode_cost -- --ignored --nocapture`.
    #[test]
    #[ignore]
    fn decode_cost() {
        crate::engine_tests::init_table();
        let (frames, count) = (200_000usize, 40usize);
        let (d, all, _, path) = organ("cost", frames, 2 * count, 0);
        let plan = bake::Plan::new(frames as i32, Some((60_000, 150_000)), 23.0).unwrap();
        for id in count..2 * count {
            assert!(d.bake(id as i32, plan));
        }
        for (name, range) in [("plain", 0..count), ("baked", count..2 * count)] {
            let t = Instant::now();
            for id in range {
                d.hold(id as i32).unwrap();
            }
            println!("{name}: {:.1} ns a source frame", t.elapsed().as_nanos() as f64 / (frames * count) as f64);
        }
        let mut out = vec![0i16; plan.frames as usize];
        let t = Instant::now();
        for sample in &all[..count] {
            assert!(bake::bake(&plan, sample, None, 1, &mut out, None));
        }
        println!("the baking alone: {:.1} ns a source frame", t.elapsed().as_nanos() as f64 / (frames * count) as f64);
        d.close();
        let _ = std::fs::remove_file(path);
    }

    #[test]
    fn with_memory_to_spare_every_sample_is_decoded_ahead_the_first_in_order_first() {
        let (d, all, _, path) = organ("ahead", 30_000, 6, 1);
        d.tell_free(1 << 40);
        d.start(&[5.0, 4.0, 3.0, 2.0, 1.0, 0.0], Start { threads: 3, slowdown: 1.0, ahead: true });
        assert!(wait_for(|| (0..6).all(|i| d.state(i) & 1 != 0)));
        for i in 0..6 {
            assert_eq!(held(&d, i), all[i as usize]);
            d.unhold(i, false, false, 0);
        }
        d.close();
        let _ = std::fs::remove_file(path);
    }

    #[test]
    fn a_sample_decoded_for_an_analysis_goes_back_to_its_start_and_a_missing_package_is_not_held_for_good() {
        let (d, all, _, path) = organ("hold", 20_000, 1, 0);
        let (mine, data, _, len) = d.hold(0).unwrap();
        assert!(mine && len == 20_000);
        assert_eq!(unsafe { std::slice::from_raw_parts(data, len) }, &all[0][..]);
        let (again, ..) = d.hold(0).unwrap();
        assert!(!again, "already in memory");
        d.unhold(0, again, false, now_ms());
        assert_eq!(d.state(0) & 1, 1);
        d.unhold(0, mine, false, now_ms());
        assert_eq!(d.state(0) & 1, 0, "nobody played it meanwhile: given back");
        assert_eq!(d.numbers().given, 1);
        d.close();
        std::fs::remove_file(&path).unwrap();
        // A new reader finds no file: nothing decoded, the hold counted and let go
        let (gone, _, _, lost) = organ("hold", 20_000, 1, 0);
        std::fs::remove_file(&lost).unwrap();
        let (mine, data, ..) = gone.hold(0).unwrap();
        assert!(!mine && data.is_null());
        gone.unhold(0, mine, false, 0);
        assert_eq!(gone.numbers().failed, 1);
        gone.close();
    }

    #[test]
    fn when_the_memory_is_short_what_was_not_played_for_a_while_is_given_back_and_nothing_more_is_decoded_ahead() {
        let (d, _, rests, path) = organ("short", 20_000, 3, 1 << 30);
        for i in 0..3 {
            let (mine, ..) = d.hold(i).unwrap();
            d.unhold(i, false, false, 0);
            assert!(mine);
        }
        rests[2].touch(now_ms()); // played now: kept
        d.tell_free(1 << 20); // far under the reserve
        let mut last = i64::MIN / 2;
        d.give_back_some(d.free(), false, &mut last);
        assert_eq!((d.state(0) & 1, d.state(1) & 1, d.state(2) & 1), (0, 0, 1));
        assert!(d.numbers().ahead_over == 1);
        d.close();
        let _ = std::fs::remove_file(path);
    }

    #[test]
    fn the_samples_of_a_stop_just_drawn_are_read_from_the_package_once_and_nothing_is_decoded() {
        let (d, _, _, path) = organ("soon", 20_000, 4, 0);
        d.start(&[0.0; 4], Start { threads: 2, slowdown: 1.0, ahead: false });
        d.soon(&[3, 1, 1, 9]);
        assert!(wait_for(|| d.numbers().soon_reads == 2 && d.numbers().soon_waiting == 0));
        d.soon(&[1, 3]);
        let n = d.numbers();
        assert_eq!((n.soon_reads, n.soon_waiting, n.decoded, n.resident_bytes), (2, 0, 0, 0));
        assert!(n.soon_bytes > 0);
        d.close();
        let _ = std::fs::remove_file(path);
    }

    #[test]
    fn offline_what_the_block_asks_is_decoded_at_once() {
        let (d, all, rests, path) = organ("offline", 20_000, 2, 0);
        d.set_offline(true);
        rests[0].ask(crate::demand::WANT_RELEASE, 0.1);
        rests[1].ask(crate::demand::WANT_SOON, 0.0);
        d.serve_now();
        assert_eq!((d.state(0) & 1, d.state(1) & 1), (1, 0));
        assert_eq!(held(&d, 0), all[0]);
        d.unhold(0, false, false, 0);
        d.close();
        let _ = std::fs::remove_file(path);
    }
}
