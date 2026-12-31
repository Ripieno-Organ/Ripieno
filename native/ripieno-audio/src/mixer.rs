//! Mixes many voices over the cores (ported from the C# ParallelMixer, removed on 21 Nov 2026).
//! The calling thread does the shared-state work first; here every voice only reads its job and writes its own
//! state, so the voices are handed out in chunks by an atomic counter (work stealing), each worker summing into its
//! own scratch buffer that the caller adds up at the end. The caller mixes chunks too and waits only for the chunks
//! others actually took: a worker the system wakes late costs nothing.

use std::cell::UnsafeCell;
use std::sync::{Arc, OnceLock};
use std::sync::atomic::{AtomicBool, AtomicPtr, AtomicU32, AtomicU64, AtomicUsize, Ordering};
use std::thread::{self, JoinHandle, Thread};
use std::time::Instant;

use crate::voice::Voice;

/// Below this many voices the wake-up costs more than it saves. A phone's core takes some 3 % of a block for one pipe made
/// live (Galaxy A13, 23 Dec 2026), twenty times a PC's: there a few voices are already worth another core.
const MIN_VOICES_FOR_PARALLEL: usize = if PHONE { 4 } else { 48 };
/// Voices per thread below which one more thread is not worth waking.
const MIN_VOICES_PER_THREAD: usize = if PHONE { 2 } else { 24 };
const MAX_CHUNK: usize = 64;
const MIN_CHUNK: usize = if PHONE { 1 } else { 8 };
pub(crate) const PHONE: bool = cfg!(target_os = "android");
const MAX_WORKERS: usize = 8;

/// Threads left asleep that a block may still wake: with few at work, one the system slows down makes the block late
/// (26 Dec 2026, home PC: one block in ten thousand on two threads). Whoever ends a chunk `after` seconds into the mix with
/// chunks still to take wakes the others, up to `threads` in all.
#[derive(Clone, Copy)]
pub struct Reserve {
    pub threads: usize,
    pub after: f64,
}

/// One voice to mix this block, with the targets its gains glide to (the engine's own: C# no longer sees it).
#[repr(C)]
pub struct Job {
    pub voice: *mut Voice,
    pub target_pitch: f64,
    pub target_gain: f32,
    pub target_pan_l: f32,
    pub target_pan_r: f32,
    pub target_shade: f32,
    /// Where in the output this voice is added, in floats from its start (0, or the second lane).
    pub lane: i32,
    /// Written here: 1 while the voice goes on, 0 when it has ended.
    pub alive: i32,
    /// Frames this voice is asked for: 0 = the block's; a voice on a wind lane gives what its lane reads (windlane.rs).
    pub frames: i32,
}

struct WorkerSlot {
    scratch: UnsafeCell<Vec<f32>>,
    /// The block the scratch was cleared for; 0 = never, or already added up.
    scratch_block: AtomicU32,
}

struct Shared {
    /// The block on offer in one word, so a worker claims a chunk and learns which block and how many chunks it has
    /// in the same atomic step: block number (bits 48-62), chunk count (32-47), next chunk (0-31). A worker that
    /// wakes late finds the block finished and goes back to sleep; it can never mix a chunk of another block,
    /// because the caller waits for every claimed chunk before it offers the next one.
    offer: AtomicU64,
    chunks_done: AtomicU32,
    jobs: AtomicPtr<Job>,
    count: AtomicUsize,
    chunk_size: AtomicUsize,
    frames: AtomicUsize,
    out_len: AtomicUsize,
    stop: AtomicBool,
    workers: Box<[WorkerSlot]>,
    /// The workers' handles, for whoever calls the reserve.
    asleep: OnceLock<Box<[Thread]>>,
    epoch: Instant,
    /// Nanoseconds after `epoch` when this block calls its reserve (`u64::MAX` = never, or called already), and how many
    /// workers it may have then.
    call_at: AtomicU64,
    call_up_to: AtomicUsize,
}

// SAFETY: a scratch is touched only by its worker after claiming a chunk, and by the caller when no chunk is out
unsafe impl Sync for Shared {}
unsafe impl Send for Shared {}

impl Shared {
    /// Takes chunks of the block on offer until none is left; a worker sums into its scratch, the caller into `out`.
    ///
    /// # Safety
    /// For the caller (`worker` None) `dst` must hold `out_len` floats nobody else writes; a worker sums into its own
    /// scratch and `dst` is not used. The jobs on offer must be valid (see `Mixer::mix`).
    unsafe fn run_chunks(&self, worker: Option<usize>, dst: *mut f32) {
        loop {
            let offer = self.offer.load(Ordering::SeqCst);
            let chunks = ((offer >> 32) & 0xFFFF) as usize;
            let next = (offer & 0xFFFF_FFFF) as usize;
            if next >= chunks {
                return;
            }
            if self.offer.compare_exchange(offer, offer + 1, Ordering::SeqCst, Ordering::SeqCst).is_err() {
                continue;
            }
            // Chunk `next` of this block is ours: the block cannot end, nor its fields change, until we count it done
            let block = ((offer >> 48) & 0x7FFF) as u32;
            // A worker's scratch is looked up only now, with a chunk in hand: the caller may have grown (moved) it
            // between the block that woke this worker and the one whose chunk it took
            let dst = match worker {
                Some(w) => unsafe { (*self.workers[w].scratch.get()).as_mut_ptr() },
                None => dst,
            };
            if let Some(w) = worker {
                let slot = &self.workers[w];
                if slot.scratch_block.load(Ordering::Relaxed) != block {
                    let len = self.out_len.load(Ordering::Relaxed);
                    unsafe { std::slice::from_raw_parts_mut(dst, len) }.fill(0.0);
                    slot.scratch_block.store(block, Ordering::SeqCst);
                }
            }
            let size = self.chunk_size.load(Ordering::Relaxed);
            let from = next * size;
            let to = self.count.load(Ordering::Relaxed).min(from + size);
            unsafe { mix_range(self.jobs.load(Ordering::Relaxed), from, to, dst, self.frames.load(Ordering::Relaxed)) };
            // Before the chunk is counted: until then the block, and its call, are still this one's
            if next + 1 < chunks {
                self.call_if_behind();
            }
            self.chunks_done.fetch_add(1, Ordering::SeqCst);
        }
    }

    fn call_if_behind(&self) {
        let at = self.call_at.load(Ordering::Relaxed);
        if at == u64::MAX || (self.epoch.elapsed().as_nanos() as u64) < at || self.call_at.swap(u64::MAX, Ordering::Relaxed) == u64::MAX {
            return;
        }
        if let Some(asleep) = self.asleep.get() {
            for t in asleep.iter().take(self.call_up_to.load(Ordering::Relaxed)) {
                t.unpark(); // one already at work only looks once more for a chunk
            }
        }
    }
}

/// # Safety
/// Jobs `from..to` must be valid, each with its own voice, and `dst` must cover every lane.
unsafe fn mix_range(jobs: *mut Job, from: usize, to: usize, dst: *mut f32, frames: usize) {
    for k in from..to {
        let job = unsafe { &mut *jobs.add(k) };
        let frames = if job.frames > 0 { job.frames as usize } else { frames };
        let out = unsafe { std::slice::from_raw_parts_mut(dst.add(job.lane as usize), 2 * frames) };
        let voice = unsafe { &mut *job.voice };
        // A sampled pipe or a synthetic one: the same targets, the same lane
        let alive = if voice.synth.is_null() {
            voice.mix(out, job.target_gain, job.target_pitch, job.target_pan_l, job.target_pan_r, job.target_shade)
        } else {
            voice.mix_synth(out, job.target_gain, job.target_pitch, job.target_pan_l, job.target_pan_r, job.target_shade)
        };
        job.alive = alive as i32;
    }
}

pub struct Mixer {
    shared: Arc<Shared>,
    threads: Vec<JoinHandle<()>>,
    block: u32,
    /// Threads (the caller included) that mixed the last block.
    pub threads_used: i32,
}

impl Mixer {
    pub fn new() -> Mixer {
        let cores = thread::available_parallelism().map_or(1, |n| n.get());
        let workers = cores.saturating_sub(1).min(MAX_WORKERS);
        let slots = (0..workers).map(|_| WorkerSlot { scratch: UnsafeCell::new(Vec::new()), scratch_block: AtomicU32::new(0) }).collect();
        Mixer {
            shared: Arc::new(Shared {
                offer: AtomicU64::new(0),
                chunks_done: AtomicU32::new(0),
                jobs: AtomicPtr::new(std::ptr::null_mut()),
                count: AtomicUsize::new(0),
                chunk_size: AtomicUsize::new(MIN_CHUNK),
                frames: AtomicUsize::new(0),
                out_len: AtomicUsize::new(0),
                stop: AtomicBool::new(false),
                workers: slots,
                asleep: OnceLock::new(),
                epoch: Instant::now(),
                call_at: AtomicU64::new(u64::MAX),
                call_up_to: AtomicUsize::new(0),
            }),
            threads: Vec::new(),
            block: 0,
            threads_used: 1,
        }
    }

    /// The threads made and their priority asked before any note: called by a card's first buffer, still silent. Left to
    /// the first block with many voices, that work made it late and the first notes clicked (27 Dec 2026, Linux: seven
    /// threads and eight calls to RealtimeKit in one block).
    pub(crate) fn make_ready(&mut self) {
        if self.shared.workers.is_empty() {
            return;
        }
        if self.threads.is_empty() {
            self.start_workers();
        }
        boost_caller();
    }

    /// How many threads are there besides the caller.
    #[cfg(test)]
    pub(crate) fn started(&self) -> usize {
        self.threads.len()
    }

    /// Created when a card starts (`make_ready`), else at the first block that needs them: a mixer without a card that
    /// never plays more than a few voices costs nothing.
    fn start_workers(&mut self) {
        for w in 0..self.shared.workers.len() {
            let shared = Arc::clone(&self.shared);
            let handle = thread::Builder::new().name(format!("Ripieno mix {}", w + 1)).spawn(move || {
                boost_thread();
                loop {
                    thread::park();
                    if shared.stop.load(Ordering::SeqCst) {
                        break;
                    }
                    // SAFETY: this worker's own scratch, sized by the caller before the block was offered
                    unsafe { shared.run_chunks(Some(w), std::ptr::null_mut()) };
                }
            });
            match handle {
                Ok(h) => self.threads.push(h),
                Err(_) => break, // no more threads on this system: the ones started share the work
            }
        }
        let _ = self.shared.asleep.set(self.threads.iter().map(|t| t.thread().clone()).collect());
    }

    /// The most threads (the caller included) a block of `voices` may take; `threads` > 0 = the number asked for. How many
    /// of them it does take is the engine's choice (crew.rs).
    pub fn most_for(&self, voices: usize, threads: i32) -> usize {
        let max = self.shared.workers.len();
        if max == 0 || voices < MIN_VOICES_FOR_PARALLEL {
            return 1;
        }
        let wanted = if threads <= 0 { max + 1 } else { (threads as usize).min(max + 1) };
        wanted.min(voices / MIN_VOICES_PER_THREAD).max(1)
    }

    /// Whether the last block mixed with a reserve called it.
    #[cfg(test)]
    pub(crate) fn called(&self) -> bool {
        self.shared.call_at.load(Ordering::Relaxed) == u64::MAX
    }

    fn workers_for(&mut self, voices: usize, threads: i32) -> usize {
        let workers = self.most_for(voices, threads) - 1;
        if workers > 0 && self.threads.is_empty() {
            self.start_workers();
        }
        workers.min(self.threads.len())
    }

    /// Adds every job's voice into `out`; returns how many voices go on.
    ///
    /// # Safety
    /// Every job must point to a distinct, valid voice (see `ripieno_voice_mix`) and its lane must leave room for
    /// `2 * frames` floats inside `out`.
    pub unsafe fn mix(&mut self, jobs: &mut [Job], out: &mut [f32], frames: usize, threads: i32, reserve: Option<Reserve>) -> usize {
        let n = jobs.len();
        if n == 0 {
            self.threads_used = 1;
            return 0;
        }
        let workers = self.workers_for(n, threads);
        if workers == 0 {
            self.threads_used = 1;
            unsafe { mix_range(jobs.as_mut_ptr(), 0, n, out.as_mut_ptr(), frames) };
        } else {
            boost_caller();
            let shared = &*self.shared;
            // No chunk is out here: the scratch buffers can grow
            for slot in shared.workers.iter() {
                let scratch = unsafe { &mut *slot.scratch.get() };
                if scratch.len() < out.len() {
                    scratch.resize(out.len(), 0.0);
                }
            }
            // Smaller chunks with a reserve: the one a slowed thread holds is what nobody can take over
            let shares = if reserve.is_some() { 8 } else { 3 };
            let chunk_size = (n / ((workers + 1) * shares)).clamp(MIN_CHUNK, MAX_CHUNK);
            let chunks = n.div_ceil(chunk_size);
            self.block = self.block % 0x7FFF + 1; // 1..32767: 0 is the scratch buffers' "never cleared"
            let block = self.block;
            self.threads_used = workers as i32 + 1;
            shared.jobs.store(jobs.as_mut_ptr(), Ordering::Relaxed);
            shared.count.store(n, Ordering::Relaxed);
            shared.chunk_size.store(chunk_size, Ordering::Relaxed);
            shared.frames.store(frames, Ordering::Relaxed);
            shared.out_len.store(out.len(), Ordering::Relaxed);
            let call_at = reserve.map_or(u64::MAX, |r| shared.epoch.elapsed().as_nanos() as u64 + (r.after * 1e9) as u64);
            shared.call_at.store(call_at, Ordering::Relaxed);
            shared.call_up_to.store(reserve.map_or(0, |r| r.threads.saturating_sub(1)), Ordering::Relaxed);
            shared.chunks_done.store(0, Ordering::SeqCst);
            shared.offer.store(((block as u64) << 48) | ((chunks as u64) << 32), Ordering::SeqCst); // publishes all the above
            for t in self.threads.iter().take(workers) {
                t.thread().unpark();
            }

            // The caller is a worker too: it takes chunks straight into the output, and when the workers are slow to
            // wake it simply mixes everything itself
            unsafe { shared.run_chunks(None, out.as_mut_ptr()) };

            // Only the chunks someone took are waited for, never a worker that has not woken up yet
            while (shared.chunks_done.load(Ordering::SeqCst) as usize) < chunks {
                std::hint::spin_loop();
            }
            for slot in shared.workers.iter() {
                if slot.scratch_block.load(Ordering::SeqCst) != block {
                    continue;
                }
                let scratch = unsafe { &*slot.scratch.get() };
                for (o, s) in out.iter_mut().zip(scratch.iter()) {
                    *o += *s;
                }
                // Summed: unmarked, so a worker idle until the block number wraps around is never added stale
                slot.scratch_block.store(0, Ordering::SeqCst);
            }
        }
        jobs.iter().filter(|j| j.alive != 0).count()
    }
}

impl Drop for Mixer {
    fn drop(&mut self) {
        self.shared.stop.store(true, Ordering::SeqCst);
        for t in self.threads.drain(..) {
            t.thread().unpark();
            let _ = t.join();
        }
    }
}

/// Like the thread feeding the card: MMCSS "Pro Audio" on Windows, so no window redraw delays a block.
#[cfg(windows)]
fn boost_thread() {
    use core::ffi::c_void;
    // kernel32 is linked by the standard library; avrt.dll is looked up when the thread starts (the toolchain without
    // installation has no import library for it, and a system without it only loses the boost)
    unsafe extern "system" {
        fn GetCurrentThread() -> *mut c_void;
        fn SetThreadPriority(thread: *mut c_void, priority: i32) -> i32;
        fn LoadLibraryW(name: *const u16) -> *mut c_void;
        fn GetProcAddress(module: *mut c_void, name: *const u8) -> *mut c_void;
    }
    type SetCharacteristics = unsafe extern "system" fn(*const u16, *mut u32) -> *mut c_void;
    type SetPriority = unsafe extern "system" fn(*mut c_void, i32) -> i32;
    const THREAD_PRIORITY_HIGHEST: i32 = 2;
    const AVRT_PRIORITY_HIGH: i32 = 1;
    let wide = |s: &str| -> Vec<u16> { s.encode_utf16().chain(std::iter::once(0)).collect() };
    unsafe {
        SetThreadPriority(GetCurrentThread(), THREAD_PRIORITY_HIGHEST);
        let avrt = LoadLibraryW(wide("avrt.dll").as_ptr());
        if avrt.is_null() {
            return;
        }
        let characteristics = GetProcAddress(avrt, c"AvSetMmThreadCharacteristicsW".as_ptr().cast());
        let priority = GetProcAddress(avrt, c"AvSetMmThreadPriority".as_ptr().cast());
        if characteristics.is_null() || priority.is_null() {
            return;
        }
        let characteristics: SetCharacteristics = std::mem::transmute(characteristics);
        let priority: SetPriority = std::mem::transmute(priority);
        let mut index = 0u32;
        let handle = characteristics(wide("Pro Audio").as_ptr(), &mut index);
        if !handle.is_null() {
            priority(handle, AVRT_PRIORITY_HIGH);
        }
    }
}

/// Linux: real time when the user may have it (audio group with rtprio, as JACK sets up); refused, as on a PC as it
/// comes, the nice RealtimeKit gives is asked instead (rtkit.rs). Neither: the thread keeps its priority.
#[cfg(target_os = "linux")]
fn boost_thread() {
    #[repr(C)]
    struct SchedParam {
        sched_priority: i32,
    }
    unsafe extern "C" {
        fn pthread_self() -> usize;
        fn pthread_setschedparam(thread: usize, policy: i32, param: *const SchedParam) -> i32;
    }
    const SCHED_FIFO: i32 = 1;
    // Under the card's own thread (PipeWire/JACK use 70-88), above every normal thread
    let param = SchedParam { sched_priority: 60 };
    if unsafe { pthread_setschedparam(pthread_self(), SCHED_FIFO, &param) } != 0 {
        crate::rtkit::ask_for_this_thread();
    }
}

/// Linux: the thread that mixes without being one of the mixer's own (the one feeding the card) is raised as they
/// are, the first time it mixes with them. Never for a few voices mixed alone, so a program that only renders a
/// note asks nothing; one flag of the thread, no memory taken.
#[cfg(target_os = "linux")]
fn boost_caller() {
    use std::cell::Cell;
    thread_local! {
        static DONE: Cell<bool> = const { Cell::new(false) };
    }
    if !DONE.replace(true) {
        boost_thread();
    }
}

#[cfg(not(target_os = "linux"))]
fn boost_caller() {}

/// macOS: the highest quality-of-service class a thread may ask for without privileges.
#[cfg(target_os = "macos")]
fn boost_thread() {
    unsafe extern "C" {
        fn pthread_set_qos_class_self_np(qos_class: u32, relative_priority: i32) -> i32;
    }
    const QOS_CLASS_USER_INTERACTIVE: u32 = 0x21;
    unsafe {
        let _ = pthread_set_qos_class_self_np(QOS_CLASS_USER_INTERACTIVE, 0);
    }
}

/// Android: the nice value of the system's own audio threads (THREAD_PRIORITY_AUDIO), which an app may give to its threads.
#[cfg(target_os = "android")]
fn boost_thread() {
    unsafe extern "C" {
        fn setpriority(which: i32, who: u32, prio: i32) -> i32;
    }
    const PRIO_PROCESS: i32 = 0; // with 0 = the calling thread
    unsafe {
        let _ = setpriority(PRIO_PROCESS, 0, -16);
    }
}

#[cfg(not(any(windows, target_os = "linux", target_os = "macos", target_os = "android")))]
fn boost_thread() {}
