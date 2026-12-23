//! MIDI input in the engine (10 Dec 2026): a note from a keyboard reaches the console (console.rs) and the engine's
//! keys on the driver's own thread, without .NET. The C# side hears of every message afterwards (`drain`), for what
//! can wait: the lights of the page, the «press a key» dialogs, the pistons and the expression pedals.
//!
//! `Router` owns the rule «which manual listens to which device and channel» (the bindings, the transposer). On
//! Windows the devices are opened here (WinMM); elsewhere the C# side opens them (RtMidi) and feeds each message
//! in (`feed`), so the rule is the same everywhere.

use std::sync::{Arc, Mutex, MutexGuard};

use crate::console::Console;
use crate::signal::Signal;

/// A binding that listens to every device.
pub const SLOT_ANY: i32 = -1;

/// Messages nobody reads are not kept beyond this many.
const MOST_EVENTS: usize = 1 << 14;

/// Where a manual listens. Same layout as NativeManualBinding in C#.
#[repr(C)]
#[derive(Clone, Copy)]
pub struct ManualBinding {
    /// The device (its number among the inputs, as the C# side counts them), `SLOT_ANY`, or another negative number
    /// for a device that is not there.
    pub slot: i32,
    /// 1..16; 0 = not connected.
    pub channel: i32,
}

/// A message that came in. Same layout as NativeMidiEvent in C#.
#[repr(C)]
#[derive(Clone, Copy, PartialEq, Debug)]
pub struct MidiEvent {
    pub slot: i32,
    /// status | data1 << 8 | data2 << 16, as WinMM packs it.
    pub raw: i32,
    /// 1 = already played here (a note, all notes off); 0 = left to the C# side (`hold`), which plays it with `play`.
    pub played: i32,
}

struct Inner {
    console: Option<Arc<Console>>,
    bindings: Vec<ManualBinding>,
    transpose: i32,
    hold: bool,
    events: Vec<MidiEvent>,
}

pub struct Router {
    inner: Mutex<Inner>,
    /// Set when a message is waiting for the C# side.
    arrived: Signal,
}

impl Router {
    pub fn new() -> Arc<Router> {
        Arc::new(Router {
            inner: Mutex::new(Inner { console: None, bindings: Vec::new(), transpose: 0, hold: false, events: Vec::new() }),
            arrived: Signal::new(false, false),
        })
    }

    fn lock(&self) -> MutexGuard<'_, Inner> {
        self.inner.lock().unwrap_or_else(|e| e.into_inner())
    }

    /// The organ that plays (None = none), the manuals' bindings in the console's order and the transposer.
    pub fn route(&self, console: Option<Arc<Console>>, bindings: &[ManualBinding], transpose: i32) {
        let mut inner = self.lock();
        inner.console = console;
        inner.bindings = bindings.to_vec();
        inner.transpose = transpose;
    }

    /// While on, notes are not played here: a dialog is listening and decides (it gives them back with `play`).
    pub fn hold(&self, on: bool) {
        self.lock().hold = on;
    }

    /// A message from a device, on the driver's thread.
    pub fn feed(&self, slot: i32, raw: i32) {
        let raw = raw & 0x00FF_FFFF;
        let status = raw & 0xF0;
        if !matches!(status, 0x80 | 0x90 | 0xB0 | 0xC0) {
            return;
        }
        let mut inner = self.lock();
        let played = !inner.hold && Self::sound(&inner, slot, raw);
        if inner.events.len() < MOST_EVENTS {
            inner.events.push(MidiEvent { slot, raw, played: played as i32 });
        }
        drop(inner);
        self.arrived.set(true);
    }

    /// Plays a message the C# side was left with (`MidiEvent::played` 0), whatever `hold` says.
    pub fn play(&self, slot: i32, raw: i32) {
        let inner = self.lock();
        Self::sound(&inner, slot, raw & 0x00FF_FFFF);
    }

    /// True when the message is one this side plays: a note, or «all notes off» (controllers 120 and 123).
    fn sound(inner: &Inner, slot: i32, raw: i32) -> bool {
        let status = raw & 0xF0;
        let channel = (raw & 0x0F) + 1;
        let d1 = (raw >> 8) & 0x7F;
        let d2 = (raw >> 16) & 0x7F;
        match status {
            0x80 | 0x90 => {
                let velocity = if status == 0x90 { d2 } else { 0 };
                let note = d1 + inner.transpose;
                if let Some(console) = &inner.console
                    && (0..=127).contains(&note)
                {
                    let mut c = console.lock();
                    for (manual, b) in inner.bindings.iter().enumerate().take(c.manual_count()) {
                        if b.channel == channel && (b.slot == SLOT_ANY || b.slot == slot) {
                            c.note(manual, note, velocity);
                        }
                    }
                }
                true
            }
            0xB0 if d1 == 120 || d1 == 123 => {
                if let Some(console) = &inner.console {
                    console.lock().release_all();
                }
                true
            }
            _ => false,
        }
    }

    /// Moves the oldest messages into `out`; how many.
    pub fn drain(&self, out: &mut [MidiEvent]) -> usize {
        let mut inner = self.lock();
        let n = out.len().min(inner.events.len());
        out[..n].copy_from_slice(&inner.events[..n]);
        inner.events.drain(..n);
        n
    }

    /// Waits for a message, at most `millis`; true when one came (or `wake` was called).
    pub fn wait(&self, millis: i32) -> bool {
        self.arrived.wait(millis)
    }

    pub fn wake(&self) {
        self.arrived.set(true);
    }
}

/// One input device open (Windows): its messages go to the router with the slot given.
pub struct Port {
    router: Arc<Router>,
    slot: i32,
    #[allow(dead_code)]
    handle: isize,
}

#[cfg(windows)]
mod winmm {
    use super::{Port, Router};
    use std::sync::Arc;

    #[repr(C)]
    struct MidiInCaps {
        mid: u16,
        pid: u16,
        driver_version: u32,
        name: [u16; 32],
        support: u32,
    }

    const CALLBACK_FUNCTION: u32 = 0x0003_0000;
    const MIM_DATA: u32 = 0x3C3;

    #[link(name = "winmm")]
    unsafe extern "system" {
        fn midiInGetNumDevs() -> u32;
        fn midiInGetDevCapsW(device: usize, caps: *mut MidiInCaps, size: u32) -> u32;
        fn midiInOpen(handle: *mut isize, device: u32, callback: usize, instance: usize, flags: u32) -> u32;
        fn midiInStart(handle: isize) -> u32;
        fn midiInStop(handle: isize) -> u32;
        fn midiInReset(handle: isize) -> u32;
        fn midiInClose(handle: isize) -> u32;
    }

    unsafe extern "system" fn callback(_handle: isize, message: u32, instance: usize, param1: usize, _param2: usize) {
        if message != MIM_DATA || instance == 0 {
            return;
        }
        // SAFETY: `instance` is the Port given to midiInOpen, freed only after midiInClose returned
        let port = unsafe { &*(instance as *const Port) };
        port.router.feed(port.slot, param1 as i32);
    }

    pub fn count() -> i32 {
        unsafe { midiInGetNumDevs() as i32 }
    }

    /// The product name of a device as UTF-16 into `out`; how many units (0 = no such device).
    pub fn name(device: i32, out: &mut [u16]) -> usize {
        let mut caps: MidiInCaps = unsafe { std::mem::zeroed() };
        if device < 0 || unsafe { midiInGetDevCapsW(device as usize, &mut caps, std::mem::size_of::<MidiInCaps>() as u32) } != 0 {
            return 0;
        }
        let length = caps.name.iter().position(|&c| c == 0).unwrap_or(caps.name.len()).min(out.len());
        out[..length].copy_from_slice(&caps.name[..length]);
        length
    }

    pub fn open(router: Arc<Router>, device: i32, slot: i32) -> *mut Port {
        if device < 0 {
            return std::ptr::null_mut();
        }
        let port = Box::into_raw(Box::new(Port { router, slot, handle: 0 }));
        let mut handle = 0isize;
        let callback: unsafe extern "system" fn(isize, u32, usize, usize, usize) = callback;
        let opened = unsafe { midiInOpen(&mut handle, device as u32, callback as usize, port as usize, CALLBACK_FUNCTION) } == 0;
        if !opened || unsafe { midiInStart(handle) } != 0 {
            unsafe {
                if opened {
                    midiInClose(handle);
                }
                drop(Box::from_raw(port));
            }
            return std::ptr::null_mut();
        }
        unsafe { (*port).handle = handle };
        port
    }

    /// # Safety
    /// `port` must come from `open` and is not used afterwards.
    pub unsafe fn close(port: *mut Port) {
        unsafe {
            let handle = (*port).handle;
            midiInStop(handle);
            midiInReset(handle);
            midiInClose(handle);
            drop(Box::from_raw(port));
        }
    }
}

#[cfg(not(windows))]
mod winmm {
    use super::{Port, Router};
    use std::sync::Arc;

    pub fn count() -> i32 {
        0
    }

    pub fn name(_device: i32, _out: &mut [u16]) -> usize {
        0
    }

    pub fn open(_router: Arc<Router>, _device: i32, _slot: i32) -> *mut Port {
        std::ptr::null_mut()
    }

    /// # Safety
    /// Nothing is ever opened here.
    pub unsafe fn close(_port: *mut Port) {}
}

pub use winmm::{close, count, name, open};

#[cfg(test)]
mod tests {
    use super::*;
    use crate::console::{ConsoleEvent, EVENT_KEY};

    /// One manual of 61 keys from note 36 with a stop on a rank of 61 pipes, drawn.
    fn organ() -> Arc<Console> {
        let c = Console::new();
        {
            let mut i = c.lock();
            let rank = i.add_rank(61, 0);
            let manual = i.add_manual(61, 1, 36, 61);
            let stop = i.add_stop(manual, 1, 61);
            i.stop_add_rank(stop, rank, 1, 61, 1);
            i.complete();
            i.stop_set(0, true);
        }
        c
    }

    fn pipes(c: &Console) -> Vec<(i32, i32)> {
        let mut out = [ConsoleEvent { kind: 0, a: 0, b: 0 }; 64];
        let n = c.drain(&mut out);
        out[..n].iter().filter(|e| e.kind != EVENT_KEY).map(|e| (e.kind, e.a)).collect()
    }

    fn drained(r: &Router) -> Vec<MidiEvent> {
        let mut out = [MidiEvent { slot: 0, raw: 0, played: 0 }; 16];
        let n = r.drain(&mut out);
        out[..n].to_vec()
    }

    const ON_C3_CHANNEL_2: i32 = 0x91 | 48 << 8 | 100 << 16;
    const OFF_C3_CHANNEL_2: i32 = 0x81 | 48 << 8;

    #[test]
    fn a_note_plays_on_the_manual_bound_to_its_device_and_channel() {
        let c = organ();
        let r = Router::new();
        r.route(Some(c.clone()), &[ManualBinding { slot: 3, channel: 2 }], 0);
        r.feed(1, ON_C3_CHANNEL_2);
        assert!(pipes(&c).is_empty());
        r.feed(3, ON_C3_CHANNEL_2);
        assert_eq!(pipes(&c), [(0, 12)]);
        r.feed(3, OFF_C3_CHANNEL_2);
        assert_eq!(pipes(&c), [(1, 12)]);
        assert_eq!(drained(&r).len(), 3);
        assert!(r.wait(0));
    }

    #[test]
    fn the_transposer_moves_the_note_and_note_on_with_velocity_zero_releases() {
        let c = organ();
        let r = Router::new();
        r.route(Some(c.clone()), &[ManualBinding { slot: SLOT_ANY, channel: 2 }], 2);
        r.feed(0, ON_C3_CHANNEL_2);
        assert_eq!(pipes(&c), [(0, 14)]);
        r.feed(0, 0x91 | 48 << 8);
        assert_eq!(pipes(&c), [(1, 14)]);
    }

    #[test]
    fn while_held_a_note_is_left_to_the_listener_which_may_play_it() {
        let c = organ();
        let r = Router::new();
        r.route(Some(c.clone()), &[ManualBinding { slot: SLOT_ANY, channel: 2 }], 0);
        r.hold(true);
        r.feed(0, ON_C3_CHANNEL_2);
        assert!(pipes(&c).is_empty());
        assert_eq!(drained(&r), [MidiEvent { slot: 0, raw: ON_C3_CHANNEL_2, played: 0 }]);
        r.play(0, ON_C3_CHANNEL_2);
        assert_eq!(pipes(&c), [(0, 12)]);
        r.hold(false);
        r.feed(0, 0xB1 | 123 << 8);
        assert_eq!(pipes(&c), [(1, 12)]);
        assert_eq!(drained(&r), [MidiEvent { slot: 0, raw: 0xB1 | 123 << 8, played: 1 }]);
    }

    #[test]
    fn a_controller_is_only_told_and_other_messages_are_ignored() {
        let r = Router::new();
        r.feed(0, 0xB0 | 7 << 8 | 90 << 16);
        r.feed(0, 0xE0 | 5 << 8);
        r.feed(0, 0xF8);
        assert_eq!(drained(&r), [MidiEvent { slot: 0, raw: 0xB0 | 7 << 8 | 90 << 16, played: 0 }]);
    }
}
