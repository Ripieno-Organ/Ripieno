//! Memory the system may not page out (11 Dec 2026, in trial): the starts of the samples read on demand. With the PC
//! short of RAM Windows takes pages away from the process, the mix then waits for the disk to bring a start back
//! and a block comes hundreds of ms late. The one owner of the rule: VirtualLock on Windows, mlock elsewhere.
//!
//! The system locks whole pages and does not count: two arrays can share a page, and the same array can be held by
//! two organs. So the holds are counted here, a page is unlocked when its last hold goes.

use std::collections::HashMap;
use std::sync::Mutex;
use std::sync::atomic::{AtomicBool, AtomicU64, Ordering};

/// What a hold is counted in: a whole number of pages on every system this runs on (4, 16 or 64 KiB pages).
#[cfg(windows)]
const GRAIN: usize = 4096;
#[cfg(not(windows))]
const GRAIN: usize = 65536;

static ON: AtomicBool = AtomicBool::new(false);
static LOCKED: AtomicU64 = AtomicU64::new(0);
static MOST: AtomicU64 = AtomicU64::new(0);
static REFUSED: AtomicU64 = AtomicU64::new(0);
/// Grain number -> (holds, locked by the system).
static HELD: Mutex<Option<HashMap<usize, (u32, bool)>>> = Mutex::new(None);

/// Whether the organs made from here on lock the starts of their samples read on demand.
pub fn set(on: bool) {
    ON.store(on, Ordering::Relaxed);
}

pub fn on() -> bool {
    ON.load(Ordering::Relaxed)
}

/// Bytes locked now, the most there were at once, and bytes the system refused to lock since the start.
pub fn numbers() -> (u64, u64, u64) {
    (LOCKED.load(Ordering::Relaxed), MOST.load(Ordering::Relaxed), REFUSED.load(Ordering::Relaxed))
}

fn grains(ptr: *const u8, bytes: usize) -> std::ops::Range<usize> {
    if ptr.is_null() || bytes == 0 {
        return 0..0;
    }
    let from = ptr as usize;
    from / GRAIN..(from + bytes - 1) / GRAIN + 1
}

/// Keeps `bytes` at `ptr` in RAM until `release` is called with the same two. Never from the audio thread.
pub fn hold(ptr: *const u8, bytes: usize) {
    let mut held = HELD.lock().unwrap_or_else(|e| e.into_inner());
    let held = held.get_or_insert_with(HashMap::new);
    let all = grains(ptr, bytes);
    // The grains nobody held yet are locked a whole run at a time
    let mut run = all.start..all.start;
    for g in all.start..=all.end {
        let new = g < all.end && {
            let h = held.entry(g).or_insert((0, false));
            h.0 += 1;
            h.0 == 1
        };
        if new && run.end == g {
            run.end = g + 1;
            continue;
        }
        if !run.is_empty() {
            let size = run.len() * GRAIN;
            let locked = os::lock(run.start * GRAIN, size);
            (if locked { &LOCKED } else { &REFUSED }).fetch_add(size as u64, Ordering::Relaxed);
            for r in run.clone() {
                held.get_mut(&r).unwrap().1 = locked;
            }
        }
        run = if new { g..g + 1 } else { g + 1..g + 1 };
    }
    MOST.fetch_max(LOCKED.load(Ordering::Relaxed), Ordering::Relaxed);
}

/// The hold taken with `hold` on the same memory, let go.
pub fn release(ptr: *const u8, bytes: usize) {
    let mut held = HELD.lock().unwrap_or_else(|e| e.into_inner());
    let Some(held) = held.as_mut() else { return };
    // The grains nobody holds any more are unlocked a whole run at a time, as they were locked: one by one, the
    // 3.7 GB of starts of Buckeburg were a million calls and took over a minute when the organ left (home, 11 Dec 2026)
    let all = grains(ptr, bytes);
    let mut run = all.start..all.start;
    for g in all.start..=all.end {
        let free = g < all.end && {
            let last = held.get_mut(&g).is_some_and(|h| {
                h.0 -= 1;
                h.0 == 0
            });
            last && held.remove(&g).is_some_and(|h| h.1)
        };
        if free && run.end == g {
            run.end = g + 1;
            continue;
        }
        if !run.is_empty() {
            let size = run.len() * GRAIN;
            os::unlock(run.start * GRAIN, size);
            LOCKED.fetch_sub(size as u64, Ordering::Relaxed);
        }
        run = if free { g..g + 1 } else { g + 1..g + 1 };
    }
}

#[cfg(windows)]
mod os {
    use std::ffi::c_void;

    const HARD_MIN_DISABLE: u32 = 0x2;
    const HARD_MAX_DISABLE: u32 = 0x8;
    /// Room Windows wants between the least and the most of a working set, and then some.
    const SLACK: usize = 64 << 20;

    #[link(name = "kernel32")]
    unsafe extern "system" {
        fn GetCurrentProcess() -> isize;
        fn GetProcessWorkingSetSize(process: isize, min: *mut usize, max: *mut usize) -> i32;
        fn SetProcessWorkingSetSizeEx(process: isize, min: usize, max: usize, flags: u32) -> i32;
        fn VirtualLock(address: *const c_void, size: usize) -> i32;
        fn VirtualUnlock(address: *const c_void, size: usize) -> i32;
    }

    /// The least working set of the process moved by `by` bytes: Windows locks no more than fits in it. Soft
    /// limits, so the system can still take the rest when it must.
    fn grow(by: isize) -> bool {
        unsafe {
            let process = GetCurrentProcess();
            let (mut min, mut max) = (0usize, 0usize);
            if GetProcessWorkingSetSize(process, &mut min, &mut max) == 0 {
                return false;
            }
            let min = min.saturating_add_signed(by).max(1 << 20);
            SetProcessWorkingSetSizeEx(process, min, max.max(min.saturating_add(SLACK)), HARD_MIN_DISABLE | HARD_MAX_DISABLE) != 0
        }
    }

    pub fn lock(address: usize, size: usize) -> bool {
        if !grow(size as isize) {
            return false;
        }
        if unsafe { VirtualLock(address as *const c_void, size) } != 0 {
            return true;
        }
        grow(-(size as isize));
        false
    }

    pub fn unlock(address: usize, size: usize) {
        unsafe { VirtualUnlock(address as *const c_void, size) };
        grow(-(size as isize));
    }
}

#[cfg(unix)]
mod os {
    use std::ffi::c_void;

    unsafe extern "C" {
        fn mlock(address: *const c_void, size: usize) -> i32;
        fn munlock(address: *const c_void, size: usize) -> i32;
    }

    pub fn lock(address: usize, size: usize) -> bool {
        unsafe { mlock(address as *const c_void, size) == 0 }
    }

    pub fn unlock(address: usize, size: usize) {
        unsafe { munlock(address as *const c_void, size) };
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn memory_held_twice_stays_locked_until_the_last_hold_goes() {
        let memory = vec![1u8; GRAIN * 8];
        let (ptr, before) = (memory.as_ptr(), numbers().0);
        hold(ptr, memory.len());
        let locked = numbers().0 - before;
        assert!(locked >= (GRAIN * 8) as u64, "locked {locked}");
        // A second holder of part of it (two arrays in one page, the same sample in two organs) locks nothing more
        hold(unsafe { ptr.add(GRAIN) }, GRAIN);
        assert_eq!(numbers().0 - before, locked);
        release(ptr, memory.len());
        assert!(numbers().0 - before >= GRAIN as u64 && numbers().0 - before < locked);
        release(unsafe { ptr.add(GRAIN) }, GRAIN);
        assert_eq!(numbers().0, before);
    }
}
