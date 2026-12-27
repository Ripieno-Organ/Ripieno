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

/// «Una tastiera sola» (25 Dec 2026): one keyboard plays the whole organ. The keys of the manual `from`, as they come
/// from its device, are helped: the lowest one of the left hand also plays the feet (`bass_to`), the highest one of
/// the right hand also plays another manual (`melody_to`), or the right hand plays another manual instead (`upper`).
/// Here and not as couplers of the console (its bass and melody couplers are the organ's own): these follow only the
/// hands on the keyboard, never a piece Ripieno plays by itself, and the bass stays while a key is down.
/// Same layout as MidiHelps in C#.
#[repr(C)]
#[derive(Clone, Copy, PartialEq, Debug)]
pub struct Helps {
    /// The manual the hands play; below 0 = no help.
    pub from: i32,
    /// The first key of the right hand (as the keyboard sends it, before the transposer); the keys below are the left hand.
    pub point: i32,
    /// The manual of the feet, which gets the bass; below 0 = off.
    pub bass_to: i32,
    /// The manual that also gets the melody; below 0 = off.
    pub melody_to: i32,
    /// The manual the right hand plays in place of `from` (the keyboard split in two); below 0 = off.
    pub upper: i32,
}

impl Helps {
    pub const NONE: Helps = Helps { from: -1, point: 60, bass_to: -1, melody_to: -1, upper: -1 };
}

/// What the helped keyboard holds now.
struct Hands {
    /// Per key of the keyboard: its velocity (0 = up).
    velocity: [u8; 128],
    /// Per key down: it went to `Helps::upper`.
    upper: [bool; 128],
    /// The note held on the feet for the bass (-1 = none).
    bass: i32,
    /// The key and the note held on the melody's manual (-1 = none).
    melody_key: i32,
    melody: i32,
}

impl Hands {
    fn new() -> Hands {
        Hands { velocity: [0; 128], upper: [false; 128], bass: -1, melody_key: -1, melody: -1 }
    }
}

struct Inner {
    console: Option<Arc<Console>>,
    bindings: Vec<ManualBinding>,
    transpose: i32,
    hold: bool,
    events: Vec<MidiEvent>,
    helps: Helps,
    hands: Hands,
}

fn manual(index: i32) -> Option<usize> {
    usize::try_from(index).ok()
}

/// `note` moved by octaves into the notes `manual` has (the bass of a long keyboard on a pedalboard of 30 keys).
fn folded(c: &crate::console::Inner, manual: usize, mut note: i32) -> i32 {
    let Some((first, count)) = c.manual_notes(manual) else { return note };
    if count < 12 {
        return note;
    }
    while note < first {
        note += 12;
    }
    while note >= first + count {
        note -= 12;
    }
    note
}

impl Inner {
    /// Lets go of every key the helped keyboard holds and of what the helps added; the keys still down are mute until
    /// pressed again.
    fn let_go(&mut self) {
        let hands = std::mem::replace(&mut self.hands, Hands::new());
        let Some(console) = self.console.clone() else { return };
        let (Some(from), h) = (manual(self.helps.from), self.helps) else { return };
        let mut c = console.lock();
        for key in 0..128 {
            if hands.velocity[key] > 0 {
                let to = if hands.upper[key] { manual(h.upper).unwrap_or(from) } else { from };
                c.note(to, key as i32 + self.transpose, 0);
            }
        }
        if let (Some(feet), true) = (manual(h.bass_to), hands.bass >= 0) {
            c.note(feet, hands.bass, 0);
        }
        if let (Some(solo), true) = (manual(h.melody_to), hands.melody >= 0) {
            c.note(solo, hands.melody, 0);
        }
    }

    /// A key of the helped keyboard, pressed or released (`velocity` 0).
    fn helped(&mut self, c: &mut crate::console::Inner, from: usize, key: i32, velocity: i32) {
        let h = self.helps;
        let k = key as usize;
        let note = key + self.transpose;
        let split = manual(h.upper).filter(|&u| u < c.manual_count());
        let was = self.hands.velocity[k] > 0;
        let to_upper = if velocity > 0 { split.is_some() && key >= h.point } else { was && self.hands.upper[k] };
        if was && velocity > 0 && self.hands.upper[k] != to_upper {
            // pressed again after the split moved under it: it leaves where it was
            c.note(if to_upper { from } else { split.unwrap_or(from) }, note, 0);
        }
        self.hands.velocity[k] = velocity.clamp(0, 127) as u8;
        self.hands.upper[k] = velocity > 0 && to_upper;
        if (0..=127).contains(&note) {
            match split {
                Some(upper) if to_upper => c.note(upper, note, velocity),
                Some(upper) if velocity == 0 && !was => {
                    // a key pressed before the helps: wherever it went
                    c.note(from, note, 0);
                    c.note(upper, note, 0);
                }
                _ => c.note(from, note, velocity),
            }
        }

        // The bass: the key that was the lowest of the left hand when pressed plays the feet, and stays there, also
        // lifted, until another takes its place or every key is up - no hole in the bass between two chords.
        if let Some(feet) = manual(h.bass_to).filter(|&f| f < c.manual_count()) {
            if velocity > 0 {
                let lowest = (0..h.point.clamp(0, 128)).find(|&i| self.hands.velocity[i as usize] > 0);
                if key < h.point && lowest == Some(key) && (0..=127).contains(&note) {
                    if self.hands.bass >= 0 {
                        c.note(feet, self.hands.bass, 0);
                    }
                    self.hands.bass = folded(c, feet, note);
                    c.note(feet, self.hands.bass, velocity);
                }
            } else if self.hands.bass >= 0 && self.hands.velocity.iter().all(|&v| v == 0) {
                c.note(feet, self.hands.bass, 0);
                self.hands.bass = -1;
            }
        }

        // The melody: the highest key of the right hand held now also plays the other manual.
        if let Some(solo) = manual(h.melody_to).filter(|&s| s < c.manual_count() && split.is_none()) {
            let top = (h.point.clamp(0, 128)..128).rev().find(|&i| self.hands.velocity[i as usize] > 0).unwrap_or(-1);
            if top != self.hands.melody_key {
                if self.hands.melody >= 0 {
                    c.note(solo, self.hands.melody, 0);
                }
                self.hands.melody_key = top;
                self.hands.melody = -1;
                if top >= 0 && (0..=127).contains(&(top + self.transpose)) {
                    self.hands.melody = top + self.transpose;
                    c.note(solo, self.hands.melody, self.hands.velocity[top as usize] as i32);
                }
            }
        }
    }
}

pub struct Router {
    inner: Mutex<Inner>,
    /// Set when a message is waiting for the C# side.
    arrived: Signal,
}

impl Router {
    pub fn new() -> Arc<Router> {
        Arc::new(Router {
            inner: Mutex::new(Inner { console: None, bindings: Vec::new(), transpose: 0, hold: false, events: Vec::new(), helps: Helps::NONE, hands: Hands::new() }),
            arrived: Signal::new(false, false),
        })
    }

    fn lock(&self) -> MutexGuard<'_, Inner> {
        self.inner.lock().unwrap_or_else(|e| e.into_inner())
    }

    /// The organ that plays (None = none), the manuals' bindings in the console's order and the transposer.
    pub fn route(&self, console: Option<Arc<Console>>, bindings: &[ManualBinding], transpose: i32) {
        let mut inner = self.lock();
        let same = match (&inner.console, &console) {
            (Some(a), Some(b)) => Arc::ptr_eq(a, b),
            (None, None) => true,
            _ => false,
        };
        // Another organ or another transposer: the notes of the keys held would end elsewhere
        if !same || inner.transpose != transpose {
            inner.let_go();
        }
        inner.console = console;
        inner.bindings = bindings.to_vec();
        inner.transpose = transpose;
    }

    /// The helps of «Una tastiera sola» (`Helps::NONE` = none). What the old ones held is let go.
    pub fn help(&self, helps: Helps) {
        let mut inner = self.lock();
        if inner.helps != helps {
            inner.let_go();
            inner.helps = helps;
        }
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
        let played = !inner.hold && Self::sound(&mut inner, slot, raw);
        if inner.events.len() < MOST_EVENTS {
            inner.events.push(MidiEvent { slot, raw, played: played as i32 });
        }
        drop(inner);
        self.arrived.set(true);
    }

    /// Plays a message the C# side was left with (`MidiEvent::played` 0), whatever `hold` says.
    pub fn play(&self, slot: i32, raw: i32) {
        let mut inner = self.lock();
        Self::sound(&mut inner, slot, raw & 0x00FF_FFFF);
    }

    /// True when the message is one this side plays: a note, or «all notes off» (controllers 120 and 123).
    fn sound(inner: &mut Inner, slot: i32, raw: i32) -> bool {
        let status = raw & 0xF0;
        let channel = (raw & 0x0F) + 1;
        let d1 = (raw >> 8) & 0x7F;
        let d2 = (raw >> 16) & 0x7F;
        match status {
            0x80 | 0x90 => {
                let velocity = if status == 0x90 { d2 } else { 0 };
                let note = d1 + inner.transpose;
                if let Some(console) = inner.console.clone() {
                    let mut c = console.lock();
                    for manual in 0..inner.bindings.len().min(c.manual_count()) {
                        let b = inner.bindings[manual];
                        if b.channel != channel || (b.slot != SLOT_ANY && b.slot != slot) {
                            continue;
                        }
                        if inner.helps.from == manual as i32 {
                            inner.helped(&mut c, manual, d1, velocity);
                        } else if (0..=127).contains(&note) {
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
                inner.hands = Hands::new();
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

    // ------------------------------------------------------------------ «Una tastiera sola»

    const FEET: usize = 0;
    const GREAT: usize = 1;
    const SWELL: usize = 2;

    /// Pedal (30 keys from note 36), Great and Swell (61 keys from 36); one keyboard on channel 1 plays the Great.
    fn one_keyboard(helps: Helps, transpose: i32) -> (Arc<Console>, Arc<Router>) {
        let c = Console::new();
        {
            let mut i = c.lock();
            i.add_manual(30, 1, 36, 30);
            i.add_manual(61, 1, 36, 61);
            i.add_manual(61, 1, 36, 61);
            i.complete();
        }
        let r = Router::new();
        let none = ManualBinding { slot: -2, channel: 0 };
        r.route(Some(c.clone()), &[none, ManualBinding { slot: SLOT_ANY, channel: 1 }, none], transpose);
        r.help(helps);
        (c, r)
    }

    fn press(r: &Router, key: i32) {
        r.feed(0, 0x90 | key << 8 | 90 << 16);
    }

    fn lift(r: &Router, key: i32) {
        r.feed(0, 0x80 | key << 8);
    }

    /// The notes the player holds on a manual.
    fn down(c: &Console, manual: usize) -> Vec<i32> {
        let i = c.lock();
        (0..128).filter(|&n| i.held(manual, n)).collect()
    }

    const BASS: Helps = Helps { from: GREAT as i32, point: 60, bass_to: FEET as i32, melody_to: -1, upper: -1 };

    #[test]
    fn the_lowest_key_of_the_left_hand_also_plays_the_feet() {
        let (c, r) = one_keyboard(BASS, 0);
        press(&r, 48);
        press(&r, 52);
        press(&r, 55);
        press(&r, 72);
        assert_eq!(down(&c, GREAT), [48, 52, 55, 72]);
        assert_eq!(down(&c, FEET), [48]);
        // a lower key takes the bass
        press(&r, 43);
        assert_eq!(down(&c, FEET), [43]);
    }

    #[test]
    fn the_right_hand_alone_gives_no_bass() {
        let (c, r) = one_keyboard(BASS, 0);
        press(&r, 60);
        press(&r, 64);
        assert!(down(&c, FEET).is_empty());
    }

    #[test]
    fn the_bass_stays_when_its_key_is_lifted_until_the_next_bass_or_until_every_key_is_up() {
        let (c, r) = one_keyboard(BASS, 0);
        press(&r, 48);
        press(&r, 55);
        press(&r, 72);
        lift(&r, 48);
        // not the tenor left down: the bass does not jump to an inner voice
        assert_eq!(down(&c, FEET), [48]);
        assert_eq!(down(&c, GREAT), [55, 72]);
        lift(&r, 55);
        press(&r, 50);
        assert_eq!(down(&c, FEET), [50]);
        lift(&r, 50);
        assert_eq!(down(&c, FEET), [50]);
        lift(&r, 72);
        assert!(down(&c, FEET).is_empty());
        assert!(down(&c, GREAT).is_empty());
    }

    #[test]
    fn the_same_bass_pressed_again_sounds_again() {
        let (c, r) = one_keyboard(BASS, 0);
        // a stop on the feet, to hear the pipe go off and on
        press(&r, 72);
        press(&r, 48);
        lift(&r, 48);
        let mut out = [ConsoleEvent { kind: 0, a: 0, b: 0 }; 64];
        c.drain(&mut out);
        press(&r, 48);
        let n = c.drain(&mut out);
        let feet: Vec<i32> = out[..n].iter().filter(|e| e.kind == EVENT_KEY && e.a == FEET as i32).map(|e| e.b).collect();
        assert_eq!(feet, [12, 12], "the key of the feet goes up and comes down again");
        assert_eq!(down(&c, FEET), [48]);
    }

    #[test]
    fn a_bass_below_the_pedalboard_is_brought_into_it_by_octaves() {
        let (c, r) = one_keyboard(BASS, 0);
        press(&r, 28);
        assert_eq!(down(&c, FEET), [40]);
        lift(&r, 28);
        assert!(down(&c, FEET).is_empty());
    }

    #[test]
    fn the_highest_key_of_the_right_hand_also_plays_the_other_manual() {
        let (c, r) = one_keyboard(Helps { melody_to: SWELL as i32, ..BASS }, 0);
        press(&r, 48);
        assert!(down(&c, SWELL).is_empty(), "the left hand alone is no melody");
        press(&r, 64);
        press(&r, 72);
        press(&r, 67);
        assert_eq!(down(&c, SWELL), [72]);
        assert_eq!(down(&c, GREAT), [48, 64, 67, 72]);
        lift(&r, 72);
        assert_eq!(down(&c, SWELL), [67]);
        lift(&r, 67);
        lift(&r, 64);
        assert!(down(&c, SWELL).is_empty());
        assert_eq!(down(&c, FEET), [48]);
    }

    #[test]
    fn split_in_two_the_right_hand_plays_the_other_manual_instead() {
        let (c, r) = one_keyboard(Helps { upper: SWELL as i32, ..BASS }, 0);
        press(&r, 48);
        press(&r, 59);
        press(&r, 60);
        press(&r, 76);
        assert_eq!(down(&c, GREAT), [48, 59]);
        assert_eq!(down(&c, SWELL), [60, 76]);
        assert_eq!(down(&c, FEET), [48]);
        for key in [48, 59, 60, 76] {
            lift(&r, key);
        }
        assert!(down(&c, GREAT).is_empty() && down(&c, SWELL).is_empty() && down(&c, FEET).is_empty());
    }

    #[test]
    fn the_point_is_a_key_of_the_keyboard_and_the_transposer_moves_only_the_notes() {
        let (c, r) = one_keyboard(Helps { upper: SWELL as i32, ..BASS }, 2);
        press(&r, 59);
        press(&r, 60);
        assert_eq!(down(&c, GREAT), [61]);
        assert_eq!(down(&c, SWELL), [62]);
        assert_eq!(down(&c, FEET), [61]);
    }

    #[test]
    fn helps_taken_away_or_another_transposer_leave_no_key_down() {
        let (c, r) = one_keyboard(Helps { upper: SWELL as i32, ..BASS }, 0);
        press(&r, 48);
        press(&r, 72);
        r.help(Helps::NONE);
        assert!(down(&c, GREAT).is_empty() && down(&c, SWELL).is_empty() && down(&c, FEET).is_empty());
        // the keys lifted afterwards harm nothing, and the keyboard plays the Great alone again
        lift(&r, 48);
        lift(&r, 72);
        press(&r, 72);
        assert_eq!(down(&c, GREAT), [72]);
        assert!(down(&c, SWELL).is_empty());
        lift(&r, 72);

        r.help(BASS);
        press(&r, 48);
        let none = ManualBinding { slot: -2, channel: 0 };
        r.route(Some(c.clone()), &[none, ManualBinding { slot: SLOT_ANY, channel: 1 }, none], 3);
        assert!(down(&c, GREAT).is_empty() && down(&c, FEET).is_empty());
    }

    #[test]
    fn all_notes_off_forgets_the_bass() {
        let (c, r) = one_keyboard(BASS, 0);
        press(&r, 48);
        r.feed(0, 0xB0 | 123 << 8);
        assert!(down(&c, FEET).is_empty());
        press(&r, 72);
        lift(&r, 72);
        assert!(down(&c, FEET).is_empty());
    }

    #[test]
    fn a_key_pressed_before_the_split_is_let_go_wherever_it_went() {
        let (c, r) = one_keyboard(Helps::NONE, 0);
        press(&r, 72);
        assert_eq!(down(&c, GREAT), [72]);
        r.help(Helps { upper: SWELL as i32, ..BASS });
        lift(&r, 72);
        assert!(down(&c, GREAT).is_empty() && down(&c, SWELL).is_empty());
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
