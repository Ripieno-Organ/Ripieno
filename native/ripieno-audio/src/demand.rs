//! The samples read on demand, fed inside the block (11 Dec 2026, step 5 of the control side in Rust). A voice is
//! born on the start of its sample, always in memory; the rest is decoded by the caller's decoders. Until now the
//! control side (C#) watched every such voice at every block - asked the decoders, moved the voice onto the whole
//! sample with the next plan - so a voice waited for .NET. Now the decoders publish what is in memory of a sample in
//! its `Rest`, and the block itself moves its voices there, asks for what is missing (`Demand`, a list the caller
//! empties) and says which samples are being played (`Rest::touch`: what is played is not given back).
//!
//! The memory of a whole sample (`Frames`) is allocated and freed here, because the block holds it while a voice
//! reads it: given back (`Frames::retire`) while it is read, it is freed once the last voice has let go - never on
//! the audio thread, which only puts it in a list (`Frames::sweep` frees it, from any other thread).

use std::alloc::{Layout, alloc_zeroed, dealloc};
use std::sync::atomic::{AtomicBool, AtomicI32, AtomicI64, AtomicPtr, AtomicU32, Ordering};
use std::sync::{Arc, Mutex, OnceLock};
use std::time::Instant;

use crate::engine::Audio;

/// Milliseconds of the engine's own clock: what `Rest::last_used` is told in (the caller asks here for «now»).
pub fn now_ms() -> i64 {
    static BASE: OnceLock<Instant> = OnceLock::new();
    BASE.get_or_init(Instant::now).elapsed().as_millis() as i64
}

const RETIRED: i32 = 1 << 30;

/// The frames of a whole sample, zeroed when made (what is not decoded yet is silence).
pub struct Frames {
    pub data: *mut i16,
    /// The low 8 bits of 24-bit material, or null.
    pub low: *mut u8,
    len: usize,
    /// Voices reading it, plus RETIRED once given back.
    state: AtomicI32,
    next: AtomicPtr<Frames>,
}

/// Given back and let go by their last voice: waiting to be freed off the audio thread.
static GARBAGE: AtomicPtr<Frames> = AtomicPtr::new(std::ptr::null_mut());

impl Frames {
    /// Null when the PC has no memory for it.
    pub fn new(len: usize, low: bool) -> *mut Frames {
        Frames::sweep();
        let len = len.max(1);
        let Ok(layout) = Layout::array::<i16>(len) else { return std::ptr::null_mut() };
        // SAFETY: the layouts are not empty
        let data = unsafe { alloc_zeroed(layout) } as *mut i16;
        if data.is_null() {
            return std::ptr::null_mut();
        }
        let low_at = if low { unsafe { alloc_zeroed(Layout::array::<u8>(len).unwrap()) } } else { std::ptr::null_mut() };
        if low && low_at.is_null() {
            unsafe { dealloc(data as *mut u8, layout) };
            return std::ptr::null_mut();
        }
        Box::into_raw(Box::new(Frames { data, low: low_at, len, state: AtomicI32::new(0), next: AtomicPtr::new(std::ptr::null_mut()) }))
    }

    /// A voice takes it; false once it was given back.
    fn try_acquire(&self) -> bool {
        let mut s = self.state.load(Ordering::Acquire);
        loop {
            if s & RETIRED != 0 {
                return false;
            }
            match self.state.compare_exchange_weak(s, s + 1, Ordering::AcqRel, Ordering::Acquire) {
                Ok(_) => return true,
                Err(now) => s = now,
            }
        }
    }

    /// The voice that took it lets it go (audio thread: never frees).
    ///
    /// # Safety
    /// `this` was taken with `try_acquire` and is let go once.
    unsafe fn release(this: *const Frames) {
        if unsafe { (*this).state.fetch_sub(1, Ordering::AcqRel) } == RETIRED + 1 {
            let this = this as *mut Frames;
            let mut head = GARBAGE.load(Ordering::Acquire);
            loop {
                unsafe { (*this).next.store(head, Ordering::Relaxed) };
                match GARBAGE.compare_exchange_weak(head, this, Ordering::AcqRel, Ordering::Acquire) {
                    Ok(_) => return,
                    Err(now) => head = now,
                }
            }
        }
    }

    /// Given back: freed now, or once the last voice reading it has let go. True when it is freed now.
    ///
    /// # Safety
    /// `this` comes from `new`, no `Rest` names it any more (`Rest::publish`), and it is retired once.
    pub unsafe fn retire(this: *mut Frames) -> bool {
        let before = unsafe { (*this).state.fetch_or(RETIRED, Ordering::AcqRel) };
        if before != 0 {
            return false;
        }
        unsafe { Frames::free(this) };
        true
    }

    unsafe fn free(this: *mut Frames) {
        let frames = unsafe { Box::from_raw(this) };
        unsafe {
            dealloc(frames.data as *mut u8, Layout::array::<i16>(frames.len).unwrap());
            if !frames.low.is_null() {
                dealloc(frames.low, Layout::array::<u8>(frames.len).unwrap());
            }
        }
    }

    /// Frees what the voices have let go of since the last time. Any thread but the audio one.
    pub fn sweep() {
        let mut at = GARBAGE.swap(std::ptr::null_mut(), Ordering::AcqRel);
        while !at.is_null() {
            let next = unsafe { (*at).next.load(Ordering::Relaxed) };
            unsafe { Frames::free(at) };
            at = next;
        }
    }
}

/// Why a sample is asked for; the highest asked since the caller last looked is what it is told.
pub const WANT_SOON: i32 = 1;
pub const WANT_RELEASE: i32 = 2;
pub const WANT_HELD: i32 = 3;

/// What the block asks of the decoders of one organ: the samples its voices wait for, for the caller to take.
pub struct Demand {
    asked: AtomicPtr<Rest>,
    taken: Mutex<Vec<*const Rest>>,
}

unsafe impl Sync for Demand {}
unsafe impl Send for Demand {}

impl Demand {
    pub fn new() -> Demand {
        Demand { asked: AtomicPtr::new(std::ptr::null_mut()), taken: Mutex::new(Vec::new()) }
    }

    /// The next sample asked for, the oldest first: its number, why (`WANT_*`) and how many seconds its voice can
    /// still play what is in memory. None when nothing waits. Not the audio thread.
    pub fn take(&self) -> Option<(i32, i32, f32)> {
        let mut taken = self.taken.lock().unwrap_or_else(|e| e.into_inner());
        loop {
            if taken.is_empty() {
                // The list has the newest first: taken from the end of `taken`, the oldest comes out first
                let mut at = self.asked.swap(std::ptr::null_mut(), Ordering::AcqRel) as *const Rest;
                while !at.is_null() {
                    taken.push(at);
                    at = unsafe { (*at).next.load(Ordering::Relaxed) };
                }
            }
            let at = taken.pop()?;
            // SAFETY: the list holds a count of every sample in it
            let rest = unsafe { Arc::from_raw(at) };
            rest.queued.store(false, Ordering::Release);
            let want = rest.want.swap(0, Ordering::AcqRel);
            if want != 0 {
                return Some((rest.id, want, f32::from_bits(rest.seconds.load(Ordering::Relaxed))));
            }
        }
    }
}

/// What is in memory of a sample read on demand beyond its start: published by the decoders, read by the block.
pub struct Rest {
    frames: AtomicPtr<Frames>,
    /// Frames of `frames` that are final; `total` = the whole sample (set again when the decoders are told to bake
    /// it: `set_total`).
    available: AtomicI32,
    total: AtomicI32,
    /// Blocks looking at `frames` right now: `publish` waits for them before the memory may be given back.
    busy: AtomicI32,
    last_used: AtomicI64,
    owner: Arc<Demand>,
    id: i32,
    queued: AtomicBool,
    want: AtomicI32,
    seconds: AtomicU32,
    next: AtomicPtr<Rest>,
}

unsafe impl Sync for Rest {}
unsafe impl Send for Rest {}

/// A voice writes the time it plays a sample at most this often (the give-back waits seconds anyway).
const TOUCH_EVERY_MS: i64 = 100;

impl Rest {
    pub fn new(owner: Arc<Demand>, id: i32, total: i32) -> Rest {
        Rest {
            frames: AtomicPtr::new(std::ptr::null_mut()),
            available: AtomicI32::new(0),
            total: AtomicI32::new(total),
            busy: AtomicI32::new(0),
            last_used: AtomicI64::new(i64::MIN / 2),
            owner,
            id,
            queued: AtomicBool::new(false),
            want: AtomicI32::new(0),
            seconds: AtomicU32::new(0),
            next: AtomicPtr::new(std::ptr::null_mut()),
        }
    }

    /// A voice plays it now (or will soon): it is not given back meanwhile.
    pub fn touch(&self, now: i64) {
        if now - self.last_used.load(Ordering::Relaxed) >= TOUCH_EVERY_MS {
            self.last_used.store(now, Ordering::Relaxed);
        }
    }

    pub fn last_used(&self) -> i64 {
        self.last_used.load(Ordering::Relaxed)
    }

    /// The decoders say what is in memory: `available` frames of `frames` are final (null = nothing, the sample was
    /// given back). When the memory changes no block is still looking at the one before on return, so it may be
    /// retired. One thread at a time for a sample; not the audio thread.
    pub fn publish(&self, frames: *mut Frames, available: i32) {
        if self.frames.load(Ordering::SeqCst) != frames {
            self.frames.store(std::ptr::null_mut(), Ordering::SeqCst);
            while self.busy.load(Ordering::SeqCst) != 0 {
                std::hint::spin_loop();
            }
            self.available.store(0, Ordering::SeqCst);
            if frames.is_null() {
                return;
            }
            self.available.store(available, Ordering::SeqCst);
            self.frames.store(frames, Ordering::SeqCst);
        } else {
            self.available.store(available, Ordering::SeqCst);
        }
    }

    fn whole(&self) -> bool {
        !self.frames.load(Ordering::Relaxed).is_null() && self.available.load(Ordering::Relaxed) >= self.total()
    }

    fn total(&self) -> i32 {
        self.total.load(Ordering::Relaxed)
    }

    /// The whole sample is `total` frames from here on (the decoders bake it: decoders.rs, `bake`). Only while
    /// nothing of it is published.
    pub fn set_total(&self, total: i32) {
        self.total.store(total, Ordering::Relaxed);
    }

    /// Asks the decoders for it (audio thread: nothing is allocated, nobody is waited for).
    pub(crate) fn ask(&self, want: i32, seconds: f32) {
        if self.whole() {
            return;
        }
        if self.want.fetch_max(want, Ordering::AcqRel) < want {
            self.seconds.store(seconds.to_bits(), Ordering::Relaxed);
        }
        if self.queued.swap(true, Ordering::AcqRel) {
            return;
        }
        let this = self as *const Rest as *mut Rest;
        // SAFETY: a `Rest` lives in an Arc (`ripieno_decoders_add`); the list keeps it alive until it is taken
        unsafe { Arc::increment_strong_count(this as *const Rest) };
        let mut head = self.owner.asked.load(Ordering::Acquire);
        loop {
            self.next.store(head, Ordering::Relaxed);
            match self.owner.asked.compare_exchange_weak(head, this, Ordering::AcqRel, Ordering::Acquire) {
                Ok(_) => return,
                Err(now) => head = now,
            }
        }
    }
}

/// What the block keeps of a voice on a sample read on demand (in its `Meta`).
#[derive(Clone, Copy)]
pub struct Fed {
    /// The voice's sample (null = not read on demand).
    pub rest: *const Rest,
    /// The whole sample the voice reads now, taken with `Frames::try_acquire` (null = still its start).
    frames: *const Frames,
    /// Frame at which a held attack asks for the rest of its sample; -1 = asked.
    ask_at: i32,
    /// The releases the key up may play: kept in memory while the note is held.
    ready: [*const Rest; 2],
}

impl Fed {
    pub const NONE: Fed = Fed { rest: std::ptr::null(), frames: std::ptr::null(), ask_at: -1, ready: [std::ptr::null(); 2] };
}

impl Audio {
    /// The voice just started in slot `s` plays a sample read on demand: taken at once when it is whole in memory,
    /// else asked for - a release now, an attack from its first frame only once the note has lasted a while (a short
    /// note never leaves its start, and decoding its sample kept the decoders from the releases, which always play on).
    pub(crate) fn born_on_demand(&mut self, s: usize, rest: *const Rest) {
        if rest.is_null() {
            return;
        }
        self.meta[s].fed.rest = rest;
        // SAFETY: a sample's `Rest` lives as long as the organ that names it
        unsafe { (*rest).touch(self.now) };
        self.move_on(s);
        let v = self.slots[s];
        if v.pending == 0 {
            return;
        }
        let attack = v.is_release == 0 && v.offset == 0;
        let ask_at = if attack { v.read_end - v.sample_rate / 5 } else { -1 };
        self.meta[s].fed.ask_at = ask_at;
        if ask_at < 0 || v.pos >= ask_at as f64 {
            self.ask(s, v.is_release == 0);
        }
    }

    /// The releases the key of slot `s` may play when it goes up: asked for now, so they are there by then.
    pub(crate) fn ready_on_demand(&mut self, s: usize, quick: *const Rest, held: *const Rest) {
        let ready = [quick, if held == quick { std::ptr::null() } else { held }];
        self.meta[s].fed.ready = ready;
        for r in ready {
            if let Some(r) = unsafe { r.as_ref() } {
                r.touch(self.now);
                r.ask(WANT_SOON, 0.0);
            }
        }
    }

    fn ask(&mut self, s: usize, held: bool) {
        let v = &self.slots[s];
        let left = ((v.read_end as f64 - v.pos) / v.sample_rate.max(1) as f64).max(0.0) as f32;
        self.meta[s].fed.ask_at = -1;
        // SAFETY: as in `born_on_demand`
        unsafe { (*self.meta[s].fed.rest).ask(if held { WANT_HELD } else { WANT_RELEASE }, left) };
    }

    /// Moves the voice to the whole sample once it is decoded, or to the part decoded so far once that reaches past
    /// what the voice has (the decoders publish a piece at a time): the same frames, so the move is seamless.
    fn move_on(&mut self, s: usize) {
        let fed = &mut self.meta[s].fed;
        let v = &mut self.slots[s];
        // SAFETY: as in `born_on_demand`
        let rest = unsafe { &*fed.rest };
        rest.busy.fetch_add(1, Ordering::SeqCst);
        let frames = rest.frames.load(Ordering::SeqCst);
        if frames.is_null() {
            rest.busy.fetch_sub(1, Ordering::SeqCst);
            return;
        }
        let available = rest.available.load(Ordering::SeqCst);
        if frames as *const Frames != fed.frames {
            // Only when it gives more than what is in hand: what is readable never shrinks
            let more = available >= rest.total() || (available > v.read_end && available > v.pos as i32 + 8);
            // SAFETY: `publish` waits for `busy` before this memory may be retired
            if !more || !unsafe { (*frames).try_acquire() } {
                rest.busy.fetch_sub(1, Ordering::SeqCst);
                return;
            }
            if !fed.frames.is_null() {
                unsafe { Frames::release(fed.frames) };
            }
            fed.frames = frames;
            v.data = unsafe { (*frames).data };
            v.low = unsafe { (*frames).low };
            v.offset = 0;
        }
        rest.busy.fetch_sub(1, Ordering::SeqCst);
        if available >= rest.total() {
            v.read_end = v.end;
            v.pending = 0;
        } else {
            v.read_end = v.read_end.max(available);
        }
    }

    /// What the voices on samples read on demand need at every block, before it is mixed.
    pub(crate) fn feed(&mut self, frames: usize) {
        for s in 0..self.high {
            let fed = self.meta[s].fed;
            if !self.alive[s] || (fed.rest.is_null() && fed.ready[0].is_null() && fed.ready[1].is_null()) {
                continue;
            }
            let v = &self.slots[s];
            let (pending, held, release) = (v.pending != 0, v.fade_delta >= 0.0, v.is_release != 0);
            let reaches = v.pos + frames as f64 * v.step * v.last_pitch >= fed.ask_at as f64;
            if let Some(rest) = unsafe { fed.rest.as_ref() } {
                // An attack fading away with only its start in memory no longer counts as playing its sample
                if !pending || held {
                    rest.touch(self.now);
                }
                if pending {
                    if fed.ask_at < 0 {
                        self.move_on(s);
                    } else if held && reaches {
                        // Asked while the note is still held: one fading away after key up will not need the rest
                        self.ask(s, true);
                    }
                }
            }
            if !release {
                for r in fed.ready {
                    if let Some(r) = unsafe { r.as_ref() } {
                        r.touch(self.now);
                    }
                }
            }
        }
    }

    /// The voice of slot `s` has ended: the whole sample it read is let go, and what it counted is kept.
    pub(crate) fn let_go(&mut self, s: usize) {
        let v = &mut self.slots[s];
        self.ended_missed += std::mem::take(&mut v.missed_frames);
        self.ended_held += std::mem::take(&mut v.held_frames);
        self.ended_cut += std::mem::take(&mut v.cut_releases) as u32;
        let fed = std::mem::replace(&mut self.meta[s].fed, Fed::NONE);
        if !fed.frames.is_null() {
            // SAFETY: taken in `move_on`, let go here once
            unsafe { Frames::release(fed.frames) };
        }
    }
}

impl Audio {
    /// What every voice so far counted for the samples read on demand, and how many voices sound, into what is
    /// published (also after keys taken without a block).
    pub(crate) fn count_demand(&mut self) {
        let (mut missed, mut held, mut cut) = (self.ended_missed, self.ended_held, self.ended_cut);
        let mut active = 0;
        for s in 0..self.high {
            if self.alive[s] {
                active += 1;
                let v = &self.slots[s];
                missed += v.missed_frames;
                held += v.held_frames;
                cut += v.cut_releases as u32;
            }
        }
        self.out.missed_frames = missed;
        self.out.held_frames = held;
        self.out.cut_releases = cut;
        self.out.active = active;
        self.out.noises = (0..self.high).filter(|&s| self.alive[s] && self.meta[s].noise_kind != 0).count() as i32;
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn frames_given_back_while_read_are_freed_after_the_last_voice() {
        let free = Frames::new(1000, true);
        assert!(!free.is_null());
        unsafe {
            assert_eq!(*(*free).data.add(999), 0);
            assert_eq!(*(*free).low.add(999), 0);
            assert!(Frames::retire(free)); // nobody reads it: freed at once
        }
        let read = Frames::new(16, false);
        unsafe {
            assert!((*read).low.is_null());
            assert!((*read).try_acquire());
            assert!((*read).try_acquire());
            assert!(!Frames::retire(read)); // two voices still read it
            assert!(!(*read).try_acquire()); // nobody new takes what was given back
            Frames::release(read);
            *(*read).data = 7; // still there for the second voice
            Frames::release(read); // the last one: into the list, freed by the next sweep
        }
        Frames::sweep();
    }

    #[test]
    fn a_sample_is_asked_once_and_told_with_the_highest_reason() {
        let demand = Arc::new(Demand::new());
        let (a, b) = (Arc::new(Rest::new(demand.clone(), 4, 100)), Arc::new(Rest::new(demand.clone(), 9, 100)));
        assert!(demand.take().is_none());
        a.ask(WANT_SOON, 0.0);
        b.ask(WANT_RELEASE, 0.25);
        a.ask(WANT_HELD, 0.5); // the same sample again, for a note held: one entry, the higher reason
        assert_eq!(demand.take(), Some((4, WANT_HELD, 0.5)));
        assert_eq!(demand.take(), Some((9, WANT_RELEASE, 0.25)));
        assert!(demand.take().is_none());
        a.ask(WANT_SOON, 0.0); // taken: it can be asked again
        assert_eq!(demand.take(), Some((4, WANT_SOON, 0.0)));
        // Whole in memory: nothing to ask
        let frames = Frames::new(100, false);
        a.publish(frames, 100);
        a.ask(WANT_HELD, 0.1);
        assert!(demand.take().is_none());
        a.publish(std::ptr::null_mut(), 0);
        assert!(unsafe { Frames::retire(frames) });
        assert_eq!(Arc::strong_count(&a), 1);
    }

    #[test]
    fn a_sample_played_is_touched_at_most_every_100_ms() {
        let rest = Rest::new(Arc::new(Demand::new()), 0, 10);
        assert!(rest.last_used() < -1_000_000);
        rest.touch(500);
        rest.touch(560);
        assert_eq!(rest.last_used(), 500);
        rest.touch(600);
        assert_eq!(rest.last_used(), 600);
    }
}
