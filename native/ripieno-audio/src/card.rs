//! The sound card's side of the engine (16 Nov 2026): the function the card's driver calls for every buffer, all
//! of it outside .NET - the block is rendered by `Engine::block` on the driver's own thread, which never enters
//! managed code, so no garbage collection can make a buffer late. What is played is also put in a ring for whoever
//! records it (a C# thread drains it: late there is harmless). The other way round, a second ring brings what is
//! made in C# and only added to the output (the metronome's clicks, made a little ahead of time).

use crate::resample::Resampler;
use std::cell::UnsafeCell;
use std::ffi::{c_ulong, c_void};
use std::sync::atomic::{AtomicBool, AtomicU32, AtomicU64, AtomicUsize, Ordering};
use std::time::{Duration, Instant};

use crate::engine::{Engine, MAX_OUT};

/// A card of more than two channels is rendered this many frames at a time at most.
const WIDE_FRAMES: usize = 16384;

/// paOutputUnderflow of PortAudio's status flags.
const PA_OUTPUT_UNDERFLOW: c_ulong = 0x4;
const PA_CONTINUE: i32 = 0;
const PA_ABORT: i32 = 2;

/// Interleaved stereo frames from one thread to another without a lock: one writer, one reader, each moving only
/// its own counter.
struct Ring {
    data: UnsafeCell<Box<[f32]>>,
    capacity: usize, // frames
    written: AtomicUsize,
    read: AtomicUsize,
}

impl Ring {
    fn new(frames: usize) -> Ring {
        let capacity = frames.max(1);
        Ring { data: UnsafeCell::new(vec![0.0; 2 * capacity].into_boxed_slice()), capacity, written: AtomicUsize::new(0), read: AtomicUsize::new(0) }
    }

    /// Frames written and not read yet.
    fn queued(&self) -> usize {
        self.written.load(Ordering::Acquire).wrapping_sub(self.read.load(Ordering::Acquire))
    }

    /// Writer: queues as many frames of `stereo` as there is room for; returns how many.
    fn write(&self, stereo: &[f32]) -> usize {
        let w = self.written.load(Ordering::Relaxed);
        let used = w.wrapping_sub(self.read.load(Ordering::Acquire)).min(self.capacity);
        let frames = (stereo.len() / 2).min(self.capacity - used);
        let data = unsafe { &mut *self.data.get() };
        let at = w % self.capacity;
        let first = frames.min(self.capacity - at);
        data[2 * at..2 * (at + first)].copy_from_slice(&stereo[..2 * first]);
        data[..2 * (frames - first)].copy_from_slice(&stereo[2 * first..2 * frames]);
        self.written.store(w.wrapping_add(frames), Ordering::Release);
        frames
    }

    /// Reader: hands up to `frames` frames, oldest first, to `take` (the frame the piece starts at, the piece);
    /// returns how many.
    fn read(&self, frames: usize, mut take: impl FnMut(usize, &[f32])) -> usize {
        let r = self.read.load(Ordering::Relaxed);
        let frames = self.written.load(Ordering::Acquire).wrapping_sub(r).min(frames);
        let data = unsafe { &*self.data.get() };
        let at = r % self.capacity;
        let first = frames.min(self.capacity - at);
        take(0, &data[2 * at..2 * (at + first)]);
        take(first, &data[..2 * (frames - first)]);
        self.read.store(r.wrapping_add(frames), Ordering::Release);
        frames
    }
}

pub struct Card {
    engine: *const Engine,
    /// What was played, for whoever records it (written here, read by the control side).
    played: Ring,
    /// Frames that found `played` full (nobody drains it): not recorded.
    dropped: AtomicU64,
    underruns: AtomicU32,
    blocks: AtomicU64,
    stopping: AtomicBool,
    tapped: AtomicBool,
    /// Sound made by the control side to be added to what the engine renders (written there, read here).
    extra: Ring,
    /// The extra sound is added before `played` is filled: it is recorded too.
    extra_recorded: AtomicBool,
    /// The channels of the card's buffers: 2, or more for surround (the rings stay stereo).
    channels: AtomicUsize,
    /// More than two channels: the stereo sum of what was played, and the extra sound, a buffer at a time.
    down: UnsafeCell<Box<[f32]>>,
    aside: UnsafeCell<Box<[f32]>>,
    /// The engine plays at another rate than the card's (the organ's own): what it renders is brought to the card's
    /// rate here, once (resample.rs). Set before the card plays, read by the card's thread only.
    rates: UnsafeCell<Option<Resampler>>,
}

// SAFETY: every ring has one writer and one reader (see Ring); the engine is Sync.
unsafe impl Sync for Card {}
unsafe impl Send for Card {}

impl Card {
    pub fn new(engine: *const Engine, ring_frames: usize) -> Card {
        Card {
            engine,
            played: Ring::new(ring_frames),
            dropped: AtomicU64::new(0),
            underruns: AtomicU32::new(0),
            blocks: AtomicU64::new(0),
            stopping: AtomicBool::new(false),
            tapped: AtomicBool::new(false),
            extra: Ring::new(ring_frames),
            extra_recorded: AtomicBool::new(false),
            channels: AtomicUsize::new(2),
            down: UnsafeCell::new(vec![0.0; 2 * WIDE_FRAMES].into_boxed_slice()),
            aside: UnsafeCell::new(vec![0.0; 2 * WIDE_FRAMES].into_boxed_slice()),
            rates: UnsafeCell::new(None),
        }
    }

    /// The engine renders at `engine_rate` and the card plays at `card_rate`, for the channels set so far: from now
    /// on `render` gives the card its own rate. False when the pair cannot be done (then the engine must be at the
    /// card's rate, as before). Not while the card is playing; the channels must not change after.
    pub fn set_rates(&self, engine_rate: usize, card_rate: usize) -> bool {
        let made = Resampler::new(engine_rate, card_rate, self.channels());
        let ok = made.is_some();
        // SAFETY: the card is not playing yet (the caller's promise)
        unsafe { *self.rates.get() = made };
        ok
    }

    /// The channels of the buffers `render` is given from now on (2..=8; not while the card is playing).
    pub fn set_channels(&self, channels: usize) {
        self.channels.store(channels.clamp(2, MAX_OUT), Ordering::Release);
    }

    pub fn channels(&self) -> usize {
        self.channels.load(Ordering::Acquire)
    }

    /// A buffer of more than two channels: the engine fills the channels, and the stereo sum of it is what is
    /// kept for the recorder; the extra sound goes to the first two channels.
    fn render_wide(&self, out: &mut [f32], channels: usize) {
        // SAFETY: only the card's thread renders, one buffer at a time
        let (down, aside) = unsafe { (&mut *self.down.get(), &mut *self.aside.get()) };
        let recorded = self.extra_recorded.load(Ordering::Relaxed);
        for part in out.chunks_mut(WIDE_FRAMES * channels) {
            let frames = part.len() / channels;
            let (down, aside) = (&mut down[..2 * frames], &mut aside[..2 * frames]);
            unsafe { (*self.engine).block_wide(part, channels, Some(&mut *down)) };
            aside.fill(0.0);
            self.extra.read(frames, |at, piece| aside[2 * at..2 * at + piece.len()].copy_from_slice(piece));
            for (frame, x) in part.chunks_exact_mut(channels).zip(aside.chunks_exact(2)) {
                frame[0] += x[0];
                frame[1] += x[1];
            }
            if recorded {
                for (d, x) in down.iter_mut().zip(aside.iter()) {
                    *d += *x;
                }
            }
            if self.tapped.load(Ordering::Relaxed) {
                let missed = frames - self.played.write(down);
                if missed > 0 {
                    self.dropped.fetch_add(missed as u64, Ordering::Relaxed);
                }
            }
        }
        self.blocks.fetch_add(1, Ordering::Relaxed);
    }

    /// One buffer for the card; false when the card is being stopped (silence given).
    pub fn render(&self, out: &mut [f32]) -> bool {
        // SAFETY: only the card's thread renders, one buffer at a time
        let Some(rates) = (unsafe { &mut *self.rates.get() }) else {
            return self.render_at_engine_rate(out);
        };
        let channels = rates.channels();
        for piece in out.chunks_mut(crate::resample::PIECE * channels) {
            let new = rates.needs(piece.len() / channels);
            if new > 0 && !self.render_at_engine_rate(rates.room(new)) {
                out.fill(0.0);
                return false;
            }
            rates.give(new, piece);
        }
        true
    }

    /// One buffer at the engine's rate: the whole of the card's work but for the rate.
    fn render_at_engine_rate(&self, out: &mut [f32]) -> bool {
        if self.stopping.load(Ordering::Acquire) {
            out.fill(0.0);
            return false;
        }
        if self.blocks.load(Ordering::Relaxed) == 0 {
            // SAFETY: only the card's thread renders, one buffer at a time
            unsafe { (*self.engine).make_ready() };
        }
        let channels = self.channels();
        if channels != 2 {
            self.render_wide(out, channels);
            return true;
        }
        unsafe { (*self.engine).block(out) };
        self.blocks.fetch_add(1, Ordering::Relaxed);
        let recorded = self.extra_recorded.load(Ordering::Relaxed);
        if recorded {
            self.add_extra(out);
        }
        if self.tapped.load(Ordering::Relaxed) {
            let missed = out.len() / 2 - self.played.write(out);
            if missed > 0 {
                self.dropped.fetch_add(missed as u64, Ordering::Relaxed);
            }
        }
        if !recorded {
            self.add_extra(out);
        }
        true
    }

    /// Adds what the control side queued, as far as it goes (nothing queued = nothing added).
    fn add_extra(&self, out: &mut [f32]) {
        self.extra.read(out.len() / 2, |at, part| {
            for (o, x) in out[2 * at..].iter_mut().zip(part) {
                *o += *x;
            }
        });
    }

    /// Frames of extra sound queued and not played yet.
    pub fn extra_queued(&self) -> usize {
        self.extra.queued()
    }

    /// Queues extra sound (one writer); returns the frames taken (fewer when the ring is full).
    pub fn extra_write(&self, stereo: &[f32]) -> usize {
        self.extra.write(stereo)
    }

    pub fn set_extra_recorded(&self, on: bool) {
        self.extra_recorded.store(on, Ordering::Release);
    }

    /// Takes up to `out.len() / 2` frames of what was played, oldest first; returns the frames taken.
    pub fn read(&self, out: &mut [f32]) -> usize {
        self.played.read(out.len() / 2, |at, part| out[2 * at..2 * at + part.len()].copy_from_slice(part))
    }

    pub fn set_tapped(&self, on: bool) {
        self.tapped.store(on, Ordering::Release);
    }

    pub fn stop(&self, on: bool) {
        self.stopping.store(on, Ordering::Release);
    }

    pub fn underruns(&self) -> u32 {
        self.underruns.load(Ordering::Relaxed)
    }

    pub fn blocks(&self) -> u64 {
        self.blocks.load(Ordering::Relaxed)
    }

    pub fn dropped(&self) -> u64 {
        self.dropped.load(Ordering::Relaxed)
    }

    /// Renders `blocks` buffers of `frames` frames one every `period`, as a card would, into `capture` (as far as
    /// it has room). Returns the longest time a buffer took to render, in nanoseconds. For the tests and the
    /// checks: the calling thread stays in here, outside .NET, for the whole run.
    pub fn run(&self, capture: &mut [f32], frames: usize, blocks: usize, period: Duration) -> u64 {
        let channels = self.channels();
        let mut scratch = vec![0.0f32; channels * frames];
        let mut worst = 0u64;
        let begun = Instant::now();
        for b in 0..blocks {
            let due = period * b as u32;
            let now = begun.elapsed();
            if due > now {
                std::thread::sleep(due - now);
            }
            let started = Instant::now();
            let out = match capture.get_mut(channels * frames * b..channels * frames * (b + 1)) {
                Some(part) => part,
                None => &mut scratch[..],
            };
            self.render(out);
            worst = worst.max(started.elapsed().as_nanos() as u64);
        }
        worst
    }
}

/// PortAudio's stream callback (PaStreamCallback) for a float32 output stream of the card's channels (stereo unless
/// `ripieno_card_channels` said more) whose user data is a `Card`.
///
/// # Safety
/// `user` must come from `ripieno_card_new` and outlive the stream; `output` must hold `channels * frames` floats.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ripieno_card_portaudio_callback(
    _input: *const c_void,
    output: *mut c_void,
    frames: c_ulong,
    _time: *const c_void,
    status: c_ulong,
    user: *mut c_void,
) -> i32 {
    if user.is_null() || output.is_null() {
        return PA_ABORT;
    }
    let card = unsafe { &*(user as *const Card) };
    if status & PA_OUTPUT_UNDERFLOW != 0 {
        card.underruns.fetch_add(1, Ordering::Relaxed);
    }
    let out = unsafe { std::slice::from_raw_parts_mut(output as *mut f32, card.channels() * frames as usize) };
    if card.render(out) { PA_CONTINUE } else { PA_ABORT }
}

/// AAudio's data callback (Android, 23 Dec 2026) for a float32 output stream of the card's channels whose user data
/// is a `Card`. The stream itself is opened by the program; the underruns are AAudio's own count.
///
/// # Safety
/// `user` must come from `ripieno_card_new` and outlive the stream; `output` must hold `channels * frames` floats.
#[cfg(target_os = "android")]
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ripieno_card_aaudio_callback(_stream: *mut c_void, user: *mut c_void, output: *mut c_void, frames: i32) -> i32 {
    const CONTINUE: i32 = 0;
    const STOP: i32 = 1;
    if user.is_null() || output.is_null() || frames <= 0 {
        return STOP;
    }
    let card = unsafe { &*(user as *const Card) };
    let out = unsafe { std::slice::from_raw_parts_mut(output as *mut f32, card.channels() * frames as usize) };
    if card.render(out) { CONTINUE } else { STOP }
}

/// The address of the function to give AAudio as the data callback (user data = the card).
#[cfg(target_os = "android")]
#[unsafe(no_mangle)]
pub extern "C" fn ripieno_card_aaudio() -> *const c_void {
    ripieno_card_aaudio_callback as *const c_void
}
