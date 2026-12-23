//! What the block hands back to the control side (10 Dec 2026), without waiting for it and without the control side
//! looking at every voice after every block: short lists the block writes and one reader empties when it gets to it.
//! A list that is full loses nothing that matters: each says what happens then.

use std::cell::UnsafeCell;
use std::sync::atomic::{AtomicU32, AtomicUsize, Ordering};

use crate::synth::SynthVoice;

/// A list with one writer (the block) and one reader, neither ever waiting.
pub struct Ring<T: Copy> {
    items: Box<[UnsafeCell<T>]>,
    written: AtomicUsize,
    read: AtomicUsize,
}

// SAFETY: an item is written before `written` passes it and read only after; one writer, one reader.
unsafe impl<T: Copy + Send> Sync for Ring<T> {}
unsafe impl<T: Copy + Send> Send for Ring<T> {}

impl<T: Copy> Ring<T> {
    pub fn new(room: usize, empty: T) -> Ring<T> {
        Ring { items: (0..room.max(1)).map(|_| UnsafeCell::new(empty)).collect(), written: AtomicUsize::new(0), read: AtomicUsize::new(0) }
    }

    /// False when the list is full: the item is not in it.
    pub fn push(&self, item: T) -> bool {
        let at = self.written.load(Ordering::Relaxed);
        if at.wrapping_sub(self.read.load(Ordering::Acquire)) >= self.items.len() {
            return false;
        }
        unsafe { *self.items[at % self.items.len()].get() = item };
        self.written.store(at.wrapping_add(1), Ordering::Release);
        true
    }

    pub fn pop(&self) -> Option<T> {
        let at = self.read.load(Ordering::Relaxed);
        if at == self.written.load(Ordering::Acquire) {
            return None;
        }
        let item = unsafe { *self.items[at % self.items.len()].get() };
        self.read.store(at.wrapping_add(1), Ordering::Release);
        Some(item)
    }
}

/// The sounding state of a synthetic voice that ended and found no room in its pipe: the control side frees it.
#[derive(Clone, Copy)]
pub struct Spare(pub *mut SynthVoice);

// SAFETY: a state in the list belongs to nobody else.
unsafe impl Send for Spare {}

/// Pipes that can wait in `low` (beyond that `low_lost` is raised: the control side then looks at every pipe).
const LOW_ROOM: usize = 4096;
/// Events that can wait (beyond that `events_lost` is raised: the control side then looks at every voice once).
const EVENT_ROOM: usize = 16384;

/// A release started on a sample whose tail is decoded while it plays: the control side starts decoding and feeds
/// the voice (`slot`, `generation`; `section` = which release of `pipe`).
pub const EVENT_TAIL_BORN: i32 = 1;
/// A voice of `pipe` ran off the end of its sample while still audible, a click: `value` = its level then over
/// its loudest (the thresholds are the plan's, `PlanHeader::abrupt_floor` and `abrupt_ratio`).
pub const EVENT_ABRUPT_END: i32 = 2;
/// A loop of `pipe` that clicks was started without loop smoothing (told once for a pipe).
pub const EVENT_CLICKING_LOOP: i32 = 3;

/// Something the control side is told of. Same layout as NativeEvent in C#.
#[repr(C)]
#[derive(Clone, Copy)]
pub struct Event {
    pub kind: i32,
    pub slot: i32,
    pub generation: u32,
    pub pipe: i32,
    pub section: i32,
    pub value: f32,
    /// `Published::stamp` of the publication that first shows the voice (`EVENT_TAIL_BORN`; 0 for the others): the
    /// event may be read before it.
    pub stamp: u64,
}

impl Event {
    pub const NONE: Event = Event { kind: 0, slot: -1, generation: 0, pipe: -1, section: -1, value: 0.0, stamp: 0 };
}

pub struct Back {
    /// What happened to the voices that the control side has something to do about, or to write down.
    pub events: Ring<Event>,
    pub events_lost: AtomicU32,
    /// Synthetic pipes of the organ playing left with fewer states waiting than a note may need (their index):
    /// the control side makes more.
    pub low: Ring<i32>,
    pub low_lost: AtomicU32,
    /// States too many for their pipe. Full = the state stays in its slot, which is not used until there is room.
    pub spare: Ring<Spare>,
}

impl Back {
    pub fn new(max_voices: usize) -> Back {
        Back {
            events: Ring::new(EVENT_ROOM, Event::NONE),
            events_lost: AtomicU32::new(0),
            low: Ring::new(LOW_ROOM, 0),
            low_lost: AtomicU32::new(0),
            spare: Ring::new(max_voices, Spare(std::ptr::null_mut())),
        }
    }

    pub fn tell(&self, event: Event) {
        if !self.events.push(event) {
            self.events_lost.fetch_add(1, Ordering::Relaxed);
        }
    }

    /// Pipe `index` has few states left.
    pub fn tell_low(&self, index: i32) {
        if !self.low.push(index) {
            self.low_lost.fetch_add(1, Ordering::Relaxed);
        }
    }
}

impl Drop for Back {
    /// The states nobody took go with the engine.
    fn drop(&mut self) {
        while let Some(Spare(state)) = self.spare.pop() {
            if !state.is_null() {
                // SAFETY: made by `ripieno_synth_voice_new` (a Box), handed to the engine for good
                drop(unsafe { Box::from_raw(state) });
            }
        }
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn a_ring_keeps_the_order_and_refuses_when_full() {
        let ring = Ring::new(3, 0);
        assert!(ring.push(1) && ring.push(2) && ring.push(3));
        assert!(!ring.push(4));
        assert_eq!(ring.pop(), Some(1));
        assert!(ring.push(5));
        assert_eq!((ring.pop(), ring.pop(), ring.pop(), ring.pop()), (Some(2), Some(3), Some(5), None));
    }

    #[test]
    fn pipes_that_do_not_fit_in_the_list_are_counted() {
        let back = Back::new(4);
        for p in 0..LOW_ROOM as i32 + 2 {
            back.tell_low(p);
        }
        assert_eq!(back.low_lost.load(Ordering::Relaxed), 2);
        assert_eq!(back.low.pop(), Some(0));
    }
}
