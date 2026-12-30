//! The console in the engine (10 Dec 2026): from a key of a manual to the pipes it sounds, without .NET.
//!
//! Until now a key went through OrganController in C# (ManualControl -> couplers -> StopControl -> RankControl) and
//! only its pipes reached the engine: a garbage collection there held the key back. The same rules, GrandOrgue's
//! (GOManual, GOCoupler, GOStop, GORank), live here now; C# keeps what can wait - which drawstops are on (logic
//! switches, combinations, crescendo) - and tells this side when a stop or a coupler goes on or off.
//!
//! A pipe going on or off is pushed straight into the engine attached (`attach`); with none attached it is kept in
//! the list of events, with every key that changed what it shows, for the C# side to read (`drain`).

use std::sync::atomic::{AtomicI32, Ordering};
use std::sync::{Arc, Mutex, MutexGuard};

use crate::engine::Engine;
use crate::keys::{KEY_PIPE_OFF, KEY_PIPE_ON, KeyEvent};

/// `a` = the pipe (its number in the whole organ).
pub const EVENT_PIPE_ON: i32 = 0;
pub const EVENT_PIPE_OFF: i32 = 1;
/// `a` = the manual, `b` = its logical key (0-based): pressed, released or moved by a coupler.
pub const EVENT_KEY: i32 = 2;

/// GOCoupler's CoupleToSubsequent... flags.
pub const FLAG_UNISON_INTERMANUAL: i32 = 1;
pub const FLAG_UPWARD_INTERMANUAL: i32 = 2;
pub const FLAG_DOWNWARD_INTERMANUAL: i32 = 4;
pub const FLAG_UPWARD_INTRAMANUAL: i32 = 8;
pub const FLAG_DOWNWARD_INTRAMANUAL: i32 = 16;
/// GrandOrgue's CouplerType Bass / Melody: only the lowest / the highest key held goes on (18 Dec 2026, Hauptwerk bass and
/// melody couplers were converted as normal ones and coupled every key).
pub const COUPLER_BASS: i32 = 32;
pub const COUPLER_MELODY: i32 = 64;
/// A unison off that silences only its keys, not the whole manual (Costa Serina's short octave wires single keys).
pub const UNISON_OFF_KEYS_ONLY: i32 = 128;

/// Events nobody reads are not kept beyond this many (keys only: a pipe is never dropped).
const MOST_KEY_EVENTS: usize = 1 << 16;

#[repr(C)]
#[derive(Clone, Copy, PartialEq, Debug)]
pub struct ConsoleEvent {
    pub kind: i32,
    pub a: i32,
    pub b: i32,
}

/// GORank: several stops may drive the same rank; a pipe sounds while at least one holds it.
struct Rank {
    first_global: i32,
    pipe_count: usize,
    /// [stop id][pipe]
    by_stop: Vec<Vec<i32>>,
    sounding: Vec<i32>,
    /// REF: pipes play another rank's pipe (rank, pipe, the stop id this pipe holds it with); empty = none.
    forward: Vec<Option<(usize, i32, usize)>>,
}

#[derive(Clone, Copy)]
struct Link {
    rank: usize,
    stop_id: usize,
    /// 1-based pipe of the rank under the first key
    first_pipe: i32,
    pipe_count: i32,
    /// 1-based key of the stop where the rank starts
    first_key: i32,
}

/// GOStop: key k of the stop sounds pipe (k + first_pipe - first_key) of each rank.
struct Stop {
    /// 1-based logical key of the manual under the stop's first pipe
    first_key: i32,
    count: i32,
    key_velocity: Vec<i32>,
    engaged: bool,
    links: Vec<Link>,
}

/// GOCoupler (normal, bass or melody type), or a unison off (no destination).
struct Coupler {
    source: usize,
    destination: Option<usize>,
    flags: i32,
    destination_keyshift: i32,
    first_logical_key: i32,
    number_of_keys: i32,
    keyshift: i32,
    index_in_destination: usize,
    key_velocity: Vec<i32>,
    internal: Vec<i32>,
    out: Vec<i32>,
    engaged: bool,
    /// Bass / melody: the source key passed on now (-1 = none).
    current: i32,
}

/// GOManual: each key keeps one velocity per source, 0 = the player's own key, the others the couplers that land
/// here; velocities are GrandOrgue's 0..511 ((midi << 2) + 3).
struct Manual {
    first_accessible_logical: i32,
    first_accessible_midi: i32,
    logical_keys: usize,
    input_couplers: Vec<Option<usize>>,
    by_source: Vec<Vec<i32>>,
    /// Read by the screen without the lock (`keys`).
    velocity: Box<[AtomicI32]>,
    remote: Vec<i32>,
    division: Vec<i32>,
    midi_key: Vec<i32>,
    /// Per logical key: how many unison offs silence it now.
    unison_off: Vec<i32>,
    stops: Vec<usize>,
    couplers: Vec<usize>,
}

impl Manual {
    /// MIDI note of logical key 1 (GOManual::GetFirstLogicalKeyMIDINoteNumber).
    fn first_logical_midi(&self) -> i32 {
        self.first_accessible_midi - self.first_accessible_logical + 1
    }
}

pub struct Inner {
    ranks: Vec<Rank>,
    stops: Vec<Stop>,
    couplers: Vec<Coupler>,
    manuals: Vec<Manual>,
    engine: *const Engine,
    events: Vec<ConsoleEvent>,
}

// SAFETY: the engine pointer is only used under the console's lock, and whoever attaches an engine detaches it
// before freeing it (`detach`)
unsafe impl Send for Inner {}

impl Inner {
    fn new() -> Inner {
        Inner { ranks: Vec::new(), stops: Vec::new(), couplers: Vec::new(), manuals: Vec::new(), engine: std::ptr::null(), events: Vec::new() }
    }

    // ------------------------------------------------------------------ building

    pub fn add_rank(&mut self, pipe_count: i32, first_global: i32) -> i32 {
        let n = pipe_count.max(0) as usize;
        self.ranks.push(Rank { first_global, pipe_count: n, by_stop: Vec::new(), sounding: vec![0; n], forward: Vec::new() });
        self.ranks.len() as i32 - 1
    }

    fn register_stop(&mut self, rank: usize) -> usize {
        let r = &mut self.ranks[rank];
        r.by_stop.push(vec![0; r.pipe_count]);
        r.by_stop.len() - 1
    }

    /// Makes a pipe of a rank a reference ("REF:m:s:p") to a pipe of another rank.
    pub fn forward(&mut self, rank: i32, pipe: i32, target: i32, target_pipe: i32) {
        let (Some(r), Some(t)) = (self.rank_index(rank), self.rank_index(target)) else { return };
        if pipe < 0 || pipe as usize >= self.ranks[r].pipe_count {
            return;
        }
        let id = self.register_stop(t);
        let count = self.ranks[r].pipe_count;
        let own = &mut self.ranks[r];
        if own.forward.is_empty() {
            own.forward = vec![None; count];
        }
        own.forward[pipe as usize] = Some((t, target_pipe, id));
    }

    fn rank_index(&self, rank: i32) -> Option<usize> {
        usize::try_from(rank).ok().filter(|&r| r < self.ranks.len())
    }

    pub fn add_manual(&mut self, logical_keys: i32, first_accessible_logical: i32, first_accessible_midi: i32, accessible_keys: i32) -> i32 {
        self.manuals.push(Manual {
            first_accessible_logical: first_accessible_logical.max(1),
            first_accessible_midi,
            logical_keys: logical_keys.max(1) as usize,
            input_couplers: vec![None],
            by_source: Vec::new(),
            velocity: Box::new([]),
            remote: Vec::new(),
            division: Vec::new(),
            midi_key: vec![0; accessible_keys.max(1) as usize],
            unison_off: vec![0; logical_keys.max(1) as usize],
            stops: Vec::new(),
            couplers: Vec::new(),
        });
        self.manuals.len() as i32 - 1
    }

    pub fn add_stop(&mut self, manual: i32, first_key: i32, count: i32) -> i32 {
        let count = count.max(1);
        self.stops.push(Stop { first_key: first_key.max(1), count, key_velocity: vec![0; count as usize], engaged: false, links: Vec::new() });
        let id = self.stops.len() - 1;
        if let Some(m) = usize::try_from(manual).ok().and_then(|m| self.manuals.get_mut(m)) {
            m.stops.push(id);
        }
        id as i32
    }

    pub fn stop_add_rank(&mut self, stop: i32, rank: i32, first_pipe: i32, pipe_count: i32, first_key: i32) {
        let Some(r) = self.rank_index(rank) else { return };
        if stop < 0 || stop as usize >= self.stops.len() {
            return;
        }
        let stop_id = self.register_stop(r);
        self.stops[stop as usize].links.push(Link { rank: r, stop_id, first_pipe: first_pipe.max(1), pipe_count, first_key: first_key.max(1) });
    }

    /// `destination` < 0 or `unison_off`: the coupler silences its manual's own keys while on.
    #[allow(clippy::too_many_arguments)]
    pub fn add_coupler(&mut self, source: i32, destination: i32, unison_off: bool, destination_keyshift: i32, first_midi_note: i32, number_of_keys: i32, flags: i32) -> i32 {
        let Some(s) = usize::try_from(source).ok().filter(|&s| s < self.manuals.len()) else { return -1 };
        let d = if unison_off { None } else { usize::try_from(destination).ok().filter(|&d| d < self.manuals.len()) };
        let id = self.couplers.len();
        let mut c = Coupler {
            source: s,
            destination: d,
            flags: if d.is_some() { flags } else { flags & UNISON_OFF_KEYS_ONLY },
            destination_keyshift: 0,
            first_logical_key: 0,
            number_of_keys: 0,
            keyshift: 0,
            index_in_destination: 0,
            key_velocity: vec![0; self.manuals[s].logical_keys],
            internal: Vec::new(),
            out: Vec::new(),
            engaged: false,
            current: -1,
        };
        if d.is_none() {
            // a unison off covers the whole manual unless it says it is for its keys only
            let keys_only = flags & UNISON_OFF_KEYS_ONLY != 0;
            c.first_logical_key = if keys_only { (first_midi_note - self.manuals[s].first_logical_midi()).max(0) } else { 0 };
            c.number_of_keys = if keys_only { number_of_keys.max(0) } else { self.manuals[s].logical_keys as i32 };
        }
        if let Some(d) = d {
            let source_first = self.manuals[s].first_logical_midi();
            c.destination_keyshift = destination_keyshift;
            c.first_logical_key = (first_midi_note - source_first).max(0);
            c.number_of_keys = number_of_keys;
            c.keyshift = destination_keyshift + source_first - self.manuals[d].first_logical_midi();
            c.internal = vec![0; self.manuals[d].logical_keys];
            c.out = vec![0; self.manuals[d].logical_keys];
            self.manuals[d].input_couplers.push(Some(id));
            c.index_in_destination = self.manuals[d].input_couplers.len() - 1;
        }
        self.couplers.push(c);
        self.manuals[s].couplers.push(id);
        id as i32
    }

    /// Makes the per-key tables once every coupler is in.
    pub fn complete(&mut self) {
        for m in &mut self.manuals {
            let sources = m.input_couplers.len();
            m.by_source = vec![vec![0; sources]; m.logical_keys];
            m.velocity = (0..m.logical_keys).map(|_| AtomicI32::new(0)).collect();
            m.remote = vec![0; m.logical_keys];
            m.division = vec![0; m.logical_keys];
        }
    }

    // ------------------------------------------------------------------ playing

    /// A key played on a manual, from MIDI, the screen or a piece. Velocity 0 = released.
    pub fn note(&mut self, manual: usize, midi_note: i32, velocity: i32) {
        let Some(m) = self.manuals.get_mut(manual) else { return };
        let index = midi_note - m.first_accessible_midi;
        if index < 0 || index as usize >= m.midi_key.len() {
            return;
        }
        if m.midi_key[index as usize] == velocity {
            return;
        }
        m.midi_key[index as usize] = velocity;
        let key = index + m.first_accessible_logical - 1;
        self.set_key_state(manual, key, if velocity > 0 { (velocity << 2) + 3 } else { 0 }, 0);
    }

    fn set_key_state(&mut self, manual: usize, key: i32, velocity: i32, source: usize) {
        let m = &mut self.manuals[manual];
        if key < 0 || key as usize >= m.by_source.len() {
            return;
        }
        let k = key as usize;
        let by = &mut m.by_source[k];
        if by[source] == velocity {
            return;
        }
        by[source] = velocity;
        let remote = by[1..].iter().copied().max().unwrap_or(0);
        m.velocity[k].store(by[0].max(remote), Ordering::Relaxed);
        m.remote[k] = remote;
        for i in 0..self.manuals[manual].couplers.len() {
            let c = self.manuals[manual].couplers[i];
            self.coupler_key(c, key);
        }
        let m = &self.manuals[manual];
        let sounding = if m.unison_off[k] > 0 { m.remote[k] } else { m.velocity[k].load(Ordering::Relaxed) };
        self.set_division(manual, k, sounding);
        if self.events.len() < MOST_KEY_EVENTS {
            self.events.push(ConsoleEvent { kind: EVENT_KEY, a: manual as i32, b: key });
        }
    }

    fn coupler_key(&mut self, coupler: usize, note: i32) {
        let c = &self.couplers[coupler];
        if c.destination.is_none() || note < 0 || note as usize >= c.key_velocity.len() {
            return;
        }
        if note < c.first_logical_key || note >= c.first_logical_key + c.number_of_keys {
            return;
        }
        let m = &self.manuals[c.source];
        let by = &m.by_source[note as usize];
        let mut velocity = 0;
        for (i, &v) in by.iter().enumerate() {
            if let Some(previous) = m.input_couplers[i]
                && !self.forwards(previous, coupler)
            {
                continue;
            }
            velocity = velocity.max(v);
        }
        let c = &mut self.couplers[coupler];
        if c.key_velocity[note as usize] == velocity {
            return;
        }
        c.key_velocity[note as usize] = velocity;
        if c.flags & (COUPLER_BASS | COUPLER_MELODY) != 0 {
            self.coupler_pick(coupler);
            return;
        }
        let to = note + c.keyshift;
        self.coupler_out(coupler, to, velocity);
    }

    /// Bass / melody coupler: passes on only the lowest / highest key held in its range, moving when that one changes.
    fn coupler_pick(&mut self, coupler: usize) {
        let c = &self.couplers[coupler];
        let lo = c.first_logical_key.max(0) as usize;
        let hi = ((c.first_logical_key + c.number_of_keys).max(0) as usize).min(c.key_velocity.len());
        let held = |k: &usize| c.key_velocity[*k] > 0;
        let chosen = if lo >= hi {
            None
        } else if c.flags & COUPLER_MELODY != 0 {
            (lo..hi).rev().find(held)
        } else {
            (lo..hi).find(held)
        };
        let chosen = chosen.map_or(-1, |k| k as i32);
        let (previous, shift) = (c.current, c.keyshift);
        self.couplers[coupler].current = chosen;
        if previous >= 0 && previous != chosen {
            self.coupler_out(coupler, previous + shift, 0);
        }
        if chosen >= 0 {
            let velocity = self.couplers[coupler].key_velocity[chosen as usize];
            self.coupler_out(coupler, chosen + shift, velocity);
        }
    }

    /// Does a key brought to `next`'s manual by `previous` travel on through `next`?
    fn forwards(&self, previous: usize, next: usize) -> bool {
        let flags = self.couplers[previous].flags;
        let n = &self.couplers[next];
        let shift = n.destination_keyshift;
        let inter = n.destination.is_some_and(|d| d != n.source);
        (flags & FLAG_UNISON_INTERMANUAL != 0 && shift == 0)
            || (flags & FLAG_DOWNWARD_INTRAMANUAL != 0 && shift < 0 && !inter)
            || (flags & FLAG_UPWARD_INTRAMANUAL != 0 && shift > 0 && !inter)
            || (flags & FLAG_DOWNWARD_INTERMANUAL != 0 && shift < 0 && inter)
            || (flags & FLAG_UPWARD_INTERMANUAL != 0 && shift > 0 && inter)
    }

    fn coupler_out(&mut self, coupler: usize, note: i32, velocity: i32) {
        let c = &mut self.couplers[coupler];
        if note < 0 || note as usize >= c.internal.len() {
            return;
        }
        if c.internal[note as usize] == velocity {
            return;
        }
        c.internal[note as usize] = velocity;
        if !c.engaged {
            return;
        }
        let state = if velocity > 0 { velocity - 1 } else { 0 };
        c.out[note as usize] = state;
        let (Some(destination), index) = (c.destination, c.index_in_destination) else { return };
        self.set_key_state(destination, note, state, index);
    }

    /// A coupler drawn or pushed in.
    pub fn coupler_set(&mut self, coupler: usize, on: bool) {
        let Some(c) = self.couplers.get_mut(coupler) else { return };
        if c.engaged == on {
            return;
        }
        c.engaged = on;
        let Some(destination) = c.destination else {
            let (source, first, count) = (c.source, c.first_logical_key, c.number_of_keys);
            self.unison_off(source, on, first, count);
            return;
        };
        let index = c.index_in_destination;
        for i in 0..self.couplers[coupler].internal.len() {
            let c = &mut self.couplers[coupler];
            let mut state = if on { c.internal[i] } else { 0 };
            if state > 0 {
                state -= 1;
            }
            if c.out[i] == state {
                continue;
            }
            c.out[i] = state;
            self.set_key_state(destination, i as i32, state, index);
        }
    }

    /// `first`, `count`: the logical keys (0-based) the unison off silences.
    fn unison_off(&mut self, manual: usize, on: bool, first: i32, count: i32) {
        let keys = self.manuals[manual].division.len().min(self.manuals[manual].unison_off.len());
        let lo = first.max(0) as usize;
        let hi = ((first.max(0) as i64 + count.max(0) as i64) as usize).min(keys);
        for k in lo..hi {
            let m = &mut self.manuals[manual];
            if on {
                m.unison_off[k] += 1;
                if m.unison_off[k] > 1 {
                    continue;
                }
            } else {
                m.unison_off[k] -= 1;
                if m.unison_off[k] > 0 {
                    continue;
                }
            }
            let velocity = if on { m.remote[k] } else { m.velocity[k].load(Ordering::Relaxed) };
            self.set_division(manual, k, velocity);
        }
    }

    fn set_division(&mut self, manual: usize, key: usize, velocity: i32) {
        let velocity = velocity >> 2;
        let m = &mut self.manuals[manual];
        if m.division[key] == velocity {
            return;
        }
        m.division[key] = velocity;
        for i in 0..self.manuals[manual].stops.len() {
            let s = self.manuals[manual].stops[i];
            self.stop_key(s, key as i32 + 1, velocity);
        }
    }

    /// A stop with a single one-pipe rank is an effect (bell, nightingale): it sounds while drawn.
    pub fn is_effect(&self, stop: usize) -> bool {
        self.stops.get(stop).is_some_and(|s| s.links.len() == 1 && self.ranks[s.links[0].rank].pipe_count == 1)
    }

    /// `manual_key`: 1-based logical key of the manual.
    fn stop_key(&mut self, stop: usize, manual_key: i32, velocity: i32) {
        let effect = self.is_effect(stop);
        let s = &mut self.stops[stop];
        if manual_key < s.first_key || manual_key >= s.first_key + s.count || effect {
            return;
        }
        let key = manual_key - s.first_key;
        if s.key_velocity[key as usize] == velocity {
            return;
        }
        s.key_velocity[key as usize] = velocity;
        if s.engaged {
            self.rank_key(stop, key, velocity);
        }
    }

    /// A stop drawn or pushed in.
    pub fn stop_set(&mut self, stop: usize, on: bool) {
        let Some(s) = self.stops.get_mut(stop) else { return };
        if s.engaged == on {
            return;
        }
        s.engaged = on;
        if self.is_effect(stop) {
            self.rank_key(stop, 0, if on { 0x7f } else { 0 });
            return;
        }
        for i in 0..self.stops[stop].count {
            let velocity = if on { self.stops[stop].key_velocity[i as usize] } else { 0 };
            self.rank_key(stop, i, velocity);
        }
    }

    fn rank_key(&mut self, stop: usize, key: i32, velocity: i32) {
        for i in 0..self.stops[stop].links.len() {
            let l = self.stops[stop].links[i];
            if key + 1 < l.first_key || key >= l.first_key + l.pipe_count {
                continue;
            }
            self.pipe_state(l.rank, key + l.first_pipe - l.first_key, velocity, l.stop_id);
        }
    }

    fn pipe_state(&mut self, rank: usize, pipe: i32, velocity: i32, stop_id: usize) {
        let r = &mut self.ranks[rank];
        if pipe < 0 || pipe as usize >= r.pipe_count {
            return;
        }
        let p = pipe as usize;
        r.by_stop[stop_id][p] = velocity;
        let max = r.by_stop.iter().map(|v| v[p]).max().unwrap_or(0).max(0);
        let was = r.sounding[p];
        r.sounding[p] = max;
        if let Some(Some((target, target_pipe, id))) = r.forward.get(p).copied() {
            // GOReferencePipe: the referenced pipe sounds, held by this pipe as one more source
            if was != max {
                self.pipe_state(target, target_pipe, max, id);
            }
            return;
        }
        let global = r.first_global + pipe;
        if was == 0 && max > 0 {
            self.pipe(true, global);
        } else if was > 0 && max == 0 {
            self.pipe(false, global);
        }
    }

    fn pipe(&mut self, on: bool, pipe: i32) {
        if self.engine.is_null() {
            self.events.push(ConsoleEvent { kind: if on { EVENT_PIPE_ON } else { EVENT_PIPE_OFF }, a: pipe, b: 0 });
        } else {
            let e = KeyEvent { kind: if on { KEY_PIPE_ON } else { KEY_PIPE_OFF }, index: pipe, ptr: std::ptr::null_mut(), due: 0 };
            // SAFETY: attached engines are detached before they are freed
            unsafe { (*self.engine).push_key(e) };
        }
    }

    /// Releases every key the player holds (panic, organ change); the drawn effect stops go on sounding.
    pub fn release_all(&mut self) {
        for manual in 0..self.manuals.len() {
            self.release_manual(manual);
        }
    }

    /// Releases every key the player holds on one manual.
    pub fn release_manual(&mut self, manual: usize) {
        if manual >= self.manuals.len() {
            return;
        }
        for i in 0..self.manuals[manual].midi_key.len() {
            if self.manuals[manual].midi_key[i] > 0 {
                let note = i as i32 + self.manuals[manual].first_accessible_midi;
                self.note(manual, note, 0);
            }
        }
    }

    pub fn is_sounding(&self, rank: i32, pipe: i32) -> bool {
        self.rank_index(rank).is_some_and(|r| usize::try_from(pipe).ok().and_then(|p| self.ranks[r].sounding.get(p)).is_some_and(|&v| v > 0))
    }

    /// The pipes held on now, by their number in the whole organ (references excluded: their target lists them).
    pub fn sounding(&self) -> Vec<i32> {
        let mut found = Vec::new();
        for r in &self.ranks {
            for (p, &v) in r.sounding.iter().enumerate() {
                if v > 0 && !matches!(r.forward.get(p), Some(Some(_))) {
                    found.push(r.first_global + p as i32);
                }
            }
        }
        found
    }

    pub fn manual_count(&self) -> usize {
        self.manuals.len()
    }

    /// The MIDI notes a manual's keys answer to: the first and how many (None = no such manual).
    pub fn manual_notes(&self, manual: usize) -> Option<(i32, i32)> {
        self.manuals.get(manual).map(|m| (m.first_accessible_midi, m.midi_key.len() as i32))
    }

    /// Is this key of the manual held by the player (not by a coupler)?
    #[cfg(test)]
    pub fn held(&self, manual: usize, midi_note: i32) -> bool {
        self.manuals.get(manual).is_some_and(|m| usize::try_from(midi_note - m.first_accessible_midi).ok().and_then(|i| m.midi_key.get(i)).is_some_and(|&v| v > 0))
    }
}

pub struct Console {
    inner: Mutex<Inner>,
}

impl Console {
    pub fn new() -> Arc<Console> {
        Arc::new(Console { inner: Mutex::new(Inner::new()) })
    }

    pub fn lock(&self) -> MutexGuard<'_, Inner> {
        self.inner.lock().unwrap_or_else(|e| e.into_inner())
    }

    /// The pipes go to this engine from here on (null = to the list of events).
    pub fn attach(&self, engine: *const Engine) {
        self.lock().engine = engine;
    }

    /// Lets go of `engine` if it is the one attached; after this it is never touched again.
    pub fn detach(&self, engine: *const Engine) {
        let mut inner = self.lock();
        if inner.engine == engine {
            inner.engine = std::ptr::null();
        }
    }

    /// Moves the oldest events into `out`; how many.
    pub fn drain(&self, out: &mut [ConsoleEvent]) -> usize {
        let mut inner = self.lock();
        let n = out.len().min(inner.events.len());
        out[..n].copy_from_slice(&inner.events[..n]);
        inner.events.drain(..n);
        n
    }

    /// The velocities of a manual's logical keys (above 0 = down), readable without the lock for as long as the
    /// console lives; null before `complete`.
    pub fn keys(&self, manual: usize) -> *const i32 {
        let inner = self.lock();
        match inner.manuals.get(manual) {
            Some(m) if !m.velocity.is_empty() => m.velocity.as_ptr() as *const i32,
            _ => std::ptr::null(),
        }
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    fn events(c: &Console) -> Vec<ConsoleEvent> {
        let mut out = [ConsoleEvent { kind: 0, a: 0, b: 0 }; 256];
        let n = c.drain(&mut out);
        out[..n].to_vec()
    }

    fn pipes(c: &Console) -> Vec<(bool, i32)> {
        events(c).into_iter().filter(|e| e.kind != EVENT_KEY).map(|e| (e.kind == EVENT_PIPE_ON, e.a)).collect()
    }

    /// Pedal (30 keys from 36) and Great (61 keys from 36), one 61-pipe rank each (pedal: pipes 0.., great: 100..).
    fn two_manuals() -> Arc<Console> {
        let c = Console::new();
        {
            let mut i = c.lock();
            let pedal_rank = i.add_rank(30, 0);
            let great_rank = i.add_rank(61, 100);
            let pedal = i.add_manual(30, 1, 36, 30);
            let great = i.add_manual(61, 1, 36, 61);
            let s = i.add_stop(pedal, 1, 30);
            i.stop_add_rank(s, pedal_rank, 1, 30, 1);
            let s = i.add_stop(great, 1, 61);
            i.stop_add_rank(s, great_rank, 1, 61, 1);
        }
        c
    }

    #[test]
    fn a_key_sounds_its_pipe_only_while_the_stop_is_drawn() {
        let c = two_manuals();
        c.lock().complete();
        c.lock().note(1, 60, 100);
        assert!(pipes(&c).is_empty());
        c.lock().stop_set(1, true);
        assert_eq!(pipes(&c), [(true, 124)]);
        c.lock().note(1, 60, 0);
        assert_eq!(pipes(&c), [(false, 124)]);
        assert!(!c.lock().is_sounding(1, 24));
    }

    #[test]
    fn a_coupler_brings_the_pedal_key_to_the_great_and_lets_go_when_pushed_in() {
        let c = two_manuals();
        let coupler = c.lock().add_coupler(0, 1, false, 12, 36, 30, 0);
        c.lock().complete();
        c.lock().stop_set(1, true);
        c.lock().coupler_set(coupler as usize, true);
        c.lock().note(0, 36, 100);
        assert_eq!(pipes(&c), [(true, 112)]);
        assert!(unsafe { *c.keys(1).add(12) } > 0);
        c.lock().coupler_set(coupler as usize, false);
        assert_eq!(pipes(&c), [(false, 112)]);
        c.lock().coupler_set(coupler as usize, true);
        assert_eq!(pipes(&c), [(true, 112)]);
        c.lock().release_all();
        assert_eq!(pipes(&c), [(false, 112)]);
    }

    #[test]
    fn two_stops_on_one_rank_release_the_pipe_when_the_last_lets_go() {
        let c = two_manuals();
        let second = c.lock().add_stop(1, 1, 61);
        c.lock().stop_add_rank(second, 1, 1, 61, 1);
        c.lock().complete();
        c.lock().stop_set(1, true);
        c.lock().stop_set(second as usize, true);
        c.lock().note(1, 36, 90);
        assert_eq!(pipes(&c), [(true, 100)]);
        c.lock().stop_set(1, false);
        assert!(pipes(&c).is_empty());
        c.lock().stop_set(second as usize, false);
        assert_eq!(pipes(&c), [(false, 100)]);
    }

    #[test]
    fn unison_off_silences_the_manuals_own_keys() {
        let c = two_manuals();
        let off = c.lock().add_coupler(1, -1, true, 0, 0, 0, 0);
        c.lock().complete();
        c.lock().stop_set(1, true);
        c.lock().note(1, 40, 100);
        assert_eq!(pipes(&c), [(true, 104)]);
        c.lock().coupler_set(off as usize, true);
        assert_eq!(pipes(&c), [(false, 104)]);
        c.lock().coupler_set(off as usize, false);
        assert_eq!(pipes(&c), [(true, 104)]);
    }

    #[test]
    fn an_effect_stop_sounds_while_drawn_and_a_reference_pipe_plays_its_target() {
        let c = two_manuals();
        let (bell, borrowed) = {
            let mut i = c.lock();
            let bell_rank = i.add_rank(1, 500);
            let bell = i.add_stop(1, 1, 61);
            i.stop_add_rank(bell, bell_rank, 1, 1, 1);
            let ref_rank = i.add_rank(61, 600);
            i.forward(ref_rank, 0, 1, 5);
            let borrowed = i.add_stop(1, 1, 61);
            i.stop_add_rank(borrowed, ref_rank, 1, 61, 1);
            i.complete();
            (bell as usize, borrowed as usize)
        };
        c.lock().stop_set(bell, true);
        assert_eq!(pipes(&c), [(true, 500)]);
        c.lock().release_all();
        assert_eq!(c.lock().sounding(), [500]);
        c.lock().stop_set(borrowed, true);
        c.lock().note(1, 36, 100);
        assert_eq!(pipes(&c), [(true, 105)]);
        assert_eq!(c.lock().sounding(), [105, 500]);
    }

    #[test]
    fn a_bass_coupler_passes_on_only_the_lowest_key_held() {
        let c = two_manuals();
        let bass = c.lock().add_coupler(1, 0, false, 0, 36, 30, COUPLER_BASS);
        c.lock().complete();
        c.lock().stop_set(0, true);
        c.lock().coupler_set(bass as usize, true);
        c.lock().note(1, 48, 100);
        assert_eq!(pipes(&c), [(true, 12)]);
        c.lock().note(1, 43, 100);
        assert_eq!(pipes(&c), [(false, 12), (true, 7)]);
        c.lock().note(1, 52, 100);
        assert!(pipes(&c).is_empty());
        c.lock().note(1, 43, 0);
        assert_eq!(pipes(&c), [(false, 7), (true, 12)]);
    }

    #[test]
    fn a_melody_coupler_passes_on_only_the_highest_key_held() {
        let c = two_manuals();
        let melody = c.lock().add_coupler(0, 1, false, 0, 36, 30, COUPLER_MELODY);
        c.lock().complete();
        c.lock().stop_set(1, true);
        c.lock().coupler_set(melody as usize, true);
        c.lock().note(0, 40, 100);
        c.lock().note(0, 45, 100);
        assert_eq!(pipes(&c), [(true, 104), (false, 104), (true, 109)]);
        c.lock().note(0, 45, 0);
        assert_eq!(pipes(&c), [(false, 109), (true, 104)]);
    }

    #[test]
    fn a_unison_off_for_its_keys_only_leaves_the_others_sounding() {
        let c = two_manuals();
        let off = c.lock().add_coupler(1, -1, true, 0, 37, 1, UNISON_OFF_KEYS_ONLY);
        c.lock().complete();
        c.lock().stop_set(1, true);
        c.lock().coupler_set(off as usize, true);
        c.lock().note(1, 37, 100);
        c.lock().note(1, 38, 100);
        assert_eq!(pipes(&c), [(true, 102)]);
        c.lock().coupler_set(off as usize, false);
        assert_eq!(pipes(&c), [(true, 101)]);
    }

    #[test]
    fn every_key_that_moves_is_told() {
        let c = two_manuals();
        c.lock().complete();
        c.lock().note(1, 38, 100);
        c.lock().note(1, 38, 100);
        c.lock().note(1, 20, 100);
        assert_eq!(events(&c), [ConsoleEvent { kind: EVENT_KEY, a: 1, b: 2 }]);
    }
}
