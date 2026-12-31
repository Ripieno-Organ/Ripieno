//! The wind and the tremulants, inside the block (11 Dec 2026). Until now the control side (C#) worked out where
//! every windchest was for each block and sent a forecast of the next 200 ms with its plan, for the times it was
//! stopped. Now the reservoirs and the tremulants live here, with the organ they belong to, and move on at the start
//! of every block by the block's own length: nothing of .NET stands between a chord and the sag it causes, and a
//! tremulant beats on whatever the control side is doing. The plan only says what is *set*: the gain of every
//! windchest (its enclosures), how far its swell box darkens, and the settings of the wind model.
//!
//! The wind model is the thing Hauptwerk has and GrandOrgue has not: when many pipes of one windchest speak together
//! the reservoir cannot keep up, the pressure sags a little and recovers, and with it the pipes get slightly softer
//! and flatter. This file is its one owner (WindReservoir and TremulantState in C# before).

use crate::engine::Audio;
use crate::keys::NetRandom;

/// A tremulant as the organ describes it. Same layout as NativeTremulantDesc in C#.
#[repr(C)]
#[derive(Clone, Copy)]
pub struct TremulantDesc {
    /// 1 = a wave tremulant: it only switches the notes to the samples recorded with the tremulant.
    pub wave: i32,
    pub period_ms: i32,
    /// The ODF rates 1..100: 8 (GrandOrgue's default) = a quarter second to full depth.
    pub start_rate: i32,
    pub stop_rate: i32,
    pub amp_mod_depth: i32,
}

/// What is set for a windchest, in the plan. Same layout as NativeChestSet in C#.
#[repr(C)]
#[derive(Clone, Copy)]
pub struct ChestSet {
    /// The product of its enclosures, 0..1.
    pub gain: f32,
    /// SwellBox: share of the low-passed copy.
    pub shade: f32,
}

/// Where a windchest is in the block being rendered.
#[derive(Clone, Copy)]
pub struct ChestNow {
    /// Pitch ratio: wind sag times tremulant vibrato.
    pub pitch: f64,
    /// Enclosures, wind, tremulant.
    pub gain: f32,
    pub shade: f32,
}

impl ChestNow {
    /// A windchest no plan has told of yet: silent.
    pub const NONE: ChestNow = ChestNow { pitch: 1.0, gain: 0.0, shade: 0.0 };
}

/// The settings of the wind model, as the last plan said them.
#[derive(Clone, Copy)]
pub struct WindSet {
    pub on: bool,
    /// 0 = no sag at all, 1 = twice the natural sag; 0.5 is natural (about -6 cents, -0.6 dB at full load).
    pub depth: f32,
    /// Wind the reservoir of a windchest supplies without strain, in "average pipes" (`pipe_need`). At this load the
    /// sag is half the maximum.
    pub capacity: f32,
    /// The pitch is held still: the wind goes on making the pipes softer under load, it no longer makes them flatter.
    /// A voice whose pitch does not move can copy its sample instead of working every frame out (voice.rs, `whole`):
    /// asked for when the PC does not keep up, or by the organist (27 Dec 2026).
    pub still: bool,
}

/// Seconds the pitch takes to come to rest when it is held, and to move again when it is let go: never a step.
const HOLD_SECONDS: f32 = 1.0;

/// Flattening in cents at full sag with depth 0.5; twice that at depth 1.
const CENTS_AT_FULL_SAG: f32 = 6.0;
/// Softening in dB at full sag with depth 0.5; twice that at depth 1.
const DB_AT_FULL_SAG: f32 = 0.6;
/// Random flutter of the wind, peak cents at depth 1 (a tenth of a cent: felt, not heard).
const FLUTTER_CENTS: f32 = 0.1;

const SAG_SECONDS: f32 = 0.05; // the pressure drops in about 50 ms when a chord lands
const RECOVER_SECONDS: f32 = 0.12; // and comes back in 120 ms plus the spring's settling
const FREE_SHARE: f32 = 0.1; // demand up to this share of the capacity costs nothing
const SPRING_HZ: f32 = 3.5; // the reservoir's own bounce
const DAMPING: f32 = 0.6; // slightly underdamped: one soft overshoot, no wobble
const MAX_STEP: f32 = 0.005; // integration substep, keeps big audio blocks stable
const FLUTTER_HZ: f32 = 0.7; // the flutter wanders about this slowly

/// A real tremulant shakes the wind, so the pitch wavers with the volume (vibrato in phase with the tremolo): cents
/// either way at 100 % depth.
const VIBRATO_CENTS_AT_FULL_DEPTH: f32 = 10.0;

/// How a reservoir answers: how much air it gives without strain and how quickly it sags and comes back. Same layout as
/// NativeWindShape in C#. `CLASSIC` is the rule for an organ that says nothing of its wind (every GrandOrgue organ): the
/// figures this file always had. An organ that brings its own wind (a Hauptwerk one: compartments, linkages, the air of
/// each pipe) has a shape for each compartment its pipes draw from, worked out from its data when it is loaded
/// (`RealWind`); the depth, its ceiling and how pitch and level follow the pressure stay ours (user, 29 Dec 2026: «prendi
/// i dati dell'organo ma li usi per regolare il nostro vento»).
#[repr(C)]
#[derive(Clone, Copy)]
pub struct WindShape {
    /// The demand at which the sag is half the greatest, in the unit the pipes' needs are given in; 0 = what the plan says
    /// (`WindSet::capacity`, in average pipes).
    pub capacity: f32,
    pub sag_seconds: f32,
    pub recover_seconds: f32,
    /// 1 = a weighted reservoir that bounces (`SPRING_HZ`); 0 = the pressure follows with no bounce.
    pub spring: i32,
}

impl WindShape {
    pub const CLASSIC: WindShape = WindShape { capacity: 0.0, sag_seconds: SAG_SECONDS, recover_seconds: RECOVER_SECONDS, spring: 1 };
}

/// The capacity a plan says when the organist has not moved it (WindSettings.Capacity in C#): an organ's own capacity is
/// scaled by how far the plan's is from this.
pub const USUAL_CAPACITY: f32 = 25.0;

/// The wind an organ brings with it: for every pipe the compartment it draws from (-1 = none: it follows nothing) and the
/// air it takes, and a reservoir for each compartment.
pub struct RealWind {
    of_pipe: Vec<i32>,
    need: Vec<f32>,
    /// How much of the wind's pitch and of its loudness each pipe follows (the organ says it pipe by pipe: on many
    /// organs the pitch must not move at all): 1 = all of it, 0 = none.
    pitch_share: Vec<f32>,
    level_share: Vec<f32>,
    shapes: Vec<WindShape>,
    reservoirs: Vec<Reservoir>,
    demand: Vec<f32>,
}

/// Wind a pipe draws, in "average pipes": one octave down doubles the pipe's cross-section roughly every two
/// octaves, clamped between a tiny treble pipe and a 16' bass.
pub fn pipe_need(midi_key: i32) -> f32 {
    2f32.powf((60 - midi_key) as f32 / 24.0).clamp(0.25, 4.0)
}

/// The reservoir of one windchest: the demand of the speaking pipes pushes the pressure down with a bellows-like
/// response (a quick first-order sag, a slower recovery, and a lightly damped spring, as a weighted reservoir
/// bounces) and the pressure sets an amplitude factor and a pitch ratio.
pub struct Reservoir {
    random: NetRandom,
    smoothed: f32, // first-order follower of the load
    pressure: f32, // the spring's position (1 = nominal)
    velocity: f32,
    flutter: f32,
    flutter_goal: f32,
    /// Multiply the windchest gain by this.
    pub amplitude: f32,
    /// Multiply the playback step of every voice on the windchest by this.
    pub pitch: f32,
    /// How far the pitch is held (`WindSet::still`): 0 = it follows the wind, 1 = at rest, exactly.
    held: f32,
}

impl Reservoir {
    pub fn new(seed: i32) -> Reservoir {
        Reservoir { random: NetRandom::new(seed), smoothed: 1.0, pressure: 1.0, velocity: 0.0, flutter: 0.0, flutter_goal: 0.0, amplitude: 1.0, pitch: 1.0, held: 0.0 }
    }

    /// Pressure relative to nominal, 1 = unloaded.
    #[cfg(test)]
    pub fn pressure(&self) -> f32 {
        self.pressure
    }

    fn reset(&mut self) {
        self.smoothed = 1.0;
        self.pressure = 1.0;
        self.velocity = 0.0;
        self.flutter = 0.0;
        self.flutter_goal = 0.0;
        self.amplitude = 1.0;
        self.pitch = 1.0;
    }

    /// Advances the reservoir by one block under `demand` (sum of `pipe_need` times envelope).
    pub fn advance(&mut self, demand: f32, seconds: f32, set: &WindSet) {
        self.advance_as(demand, seconds, set, &WindShape::CLASSIC);
    }

    /// The same for a reservoir of the given `shape`.
    pub fn advance_as(&mut self, demand: f32, seconds: f32, set: &WindSet, shape: &WindShape) {
        let depth = set.depth.clamp(0.0, 1.0);
        if !set.on || depth <= 0.0 {
            self.reset(); // switched back on, it starts from rest
            return;
        }

        // A few pipes are nothing to the reservoir (a solo stop stays rock steady); beyond that a smooth
        // saturation: at demand = capacity the sag is half the maximum, it never exceeds it
        let capacity = if shape.capacity > 0.0 { shape.capacity * (set.capacity.max(1.0) / USUAL_CAPACITY) } else { set.capacity.max(1.0) };
        let strain = (demand - capacity * FREE_SHARE).max(0.0);
        let target = 1.0 - depth * strain / (strain + capacity);

        let steps = ((seconds / MAX_STEP).ceil() as i32).max(1);
        let dt = seconds / steps as f32;
        let w0 = 2.0 * std::f32::consts::PI * SPRING_HZ;
        for _ in 0..steps {
            let tau = if target < self.smoothed { shape.sag_seconds } else { shape.recover_seconds };
            self.smoothed += (target - self.smoothed) * (dt / (tau + dt));
            if shape.spring == 0 {
                (self.pressure, self.velocity) = (self.smoothed, 0.0);
                continue;
            }
            let acceleration = w0 * w0 * (self.smoothed - self.pressure) - 2.0 * DAMPING * w0 * self.velocity;
            self.velocity += acceleration * dt;
            self.pressure += self.velocity * dt;
        }

        // Flutter: a slow random wander of the pressure, never a step
        if (self.random.unit() as f32) < seconds * FLUTTER_HZ * 2.0 {
            self.flutter_goal = self.random.unit() as f32 * 2.0 - 1.0;
        }
        self.flutter += (self.flutter_goal - self.flutter) * (seconds * FLUTTER_HZ * 2.0).min(1.0);

        let drop = (1.0 - self.pressure) / 0.5; // 1 = full sag at depth 0.5
        let wobble = depth * self.flutter;
        let cents = -CENTS_AT_FULL_SAG * drop + FLUTTER_CENTS * wobble;
        let db = -DB_AT_FULL_SAG * drop + FLUTTER_CENTS * 0.5 * wobble;
        let goal = if set.still { 1.0f32 } else { 0.0 };
        let stride = seconds / HOLD_SECONDS;
        self.held = if self.held < goal { goal.min(self.held + stride) } else { goal.max(self.held - stride) };
        // At rest it is 1 and nothing else: a voice compares it with 1 to know it may copy
        self.pitch = if self.held >= 1.0 { 1.0 } else { 2f32.powf(cents * (1.0 - self.held) / 1200.0) };
        self.amplitude = 10f32.powf(db / 20.0);
    }
}

/// A tremulant as it beats. A synth tremulant modulates the amplitude and the pitch of its windchests; a wave
/// tremulant only says which samples the notes play.
struct Tremulant {
    d: TremulantDesc,
    on: bool,
    phase: f32,
    level: f32,
    /// Amplitude multiplier for this block: 1 when off, swinging by `amp_mod_depth` % when on.
    modulation: f32,
    /// Pitch ratio for this block.
    pitch: f64,
}

impl Tremulant {
    fn advance(&mut self, seconds: f32) {
        if self.d.wave != 0 {
            return;
        }
        let target = if self.on { 1.0f32 } else { 0.0 };
        // Seconds to reach full depth, or to stop: 2 over the ODF rate
        let rate = seconds / (2.0 / (if self.on { self.d.start_rate } else { self.d.stop_rate }).max(1) as f32);
        self.level = if self.level < target { target.min(self.level + rate) } else { target.max(self.level - rate) };
        self.phase += seconds * 1000.0 / self.d.period_ms.max(10) as f32;
        if self.phase >= 1.0 {
            self.phase -= self.phase.floor();
        }
        let swing = self.d.amp_mod_depth as f32 / 100.0 * self.level;
        if swing == 0.0 {
            self.modulation = 1.0;
            self.pitch = 1.0;
            return;
        }
        let sin = (self.phase * 2.0 * std::f32::consts::PI).sin();
        self.modulation = 1.0 + swing * 0.5 * sin;
        self.pitch = 2f64.powf((swing * VIBRATO_CENTS_AT_FULL_DEPTH * sin) as f64 / 1200.0);
    }
}

/// The reservoirs and the tremulants of one organ: made with it (off the audio thread), moved by the block only.
pub struct Winds {
    reservoirs: Vec<Reservoir>,
    tremulants: Vec<Tremulant>,
    /// The tremulants of every windchest.
    of_chest: Vec<Vec<u32>>,
    /// Wind drawn this block per windchest (scratch).
    demand: Vec<f32>,
    /// The organ's own wind, when it brings one (`ripieno_organ_wind`): then the windchests' reservoirs stay at rest.
    real: Option<RealWind>,
}

impl Winds {
    /// `links`: pairs (windchest, tremulant), in the order the tremulants act on each windchest.
    pub fn new(windchests: usize, tremulants: &[TremulantDesc], links: &[i32]) -> Winds {
        let mut of_chest = vec![Vec::new(); windchests];
        for pair in links.chunks_exact(2) {
            if let (Ok(w), Ok(t)) = (usize::try_from(pair[0]), u32::try_from(pair[1])) {
                if w < windchests && (t as usize) < tremulants.len() {
                    of_chest[w].push(t);
                }
            }
        }
        Winds {
            reservoirs: (0..windchests).map(|w| Reservoir::new(w as i32 + 1)).collect(),
            tremulants: tremulants.iter().map(|d| Tremulant { d: *d, on: false, phase: 0.0, level: 0.0, modulation: 1.0, pitch: 1.0 }).collect(),
            of_chest,
            demand: vec![0.0; windchests],
            real: None,
        }
    }

    /// The organ's own wind: `of_pipe` and `need` for every pipe, a shape for each compartment. Before the organ plays.
    /// A compartment out of range is none; nothing usable = the classic wind as it was.
    pub fn bring(&mut self, of_pipe: &[i32], need: &[f32], pitch_share: &[f32], level_share: &[f32], shapes: &[WindShape]) {
        let usable = |s: &WindShape| s.capacity > 0.0 && s.capacity.is_finite() && s.sag_seconds > 0.0 && s.recover_seconds > 0.0;
        let share = |all: &[f32]| all.iter().map(|x| if x.is_finite() { x.clamp(0.0, 4.0) } else { 1.0 }).collect::<Vec<f32>>();
        if shapes.is_empty() || of_pipe.len() != need.len() || pitch_share.len() != need.len() || level_share.len() != need.len() || !shapes.iter().all(usable) {
            self.real = None;
            return;
        }
        self.real = Some(RealWind {
            of_pipe: of_pipe.iter().map(|c| if *c >= 0 && (*c as usize) < shapes.len() { *c } else { -1 }).collect(),
            need: need.iter().map(|n| if n.is_finite() { n.max(0.0) } else { 0.0 }).collect(),
            pitch_share: share(pitch_share),
            level_share: share(level_share),
            shapes: shapes.to_vec(),
            reservoirs: (0..shapes.len()).map(|c| Reservoir::new(1000 + c as i32)).collect(),
            demand: vec![0.0; shapes.len()],
        });
    }

    /// The pitch and the amplitude the wind gives `pipe` on top of its windchest's: its compartment's when the organ
    /// brings its own wind and the pipe draws from one, else nothing (1, 1).
    pub fn of_pipe(&self, pipe: usize) -> (f64, f32) {
        let Some(real) = &self.real else { return (1.0, 1.0) };
        match real.of_pipe.get(pipe).and_then(|c| usize::try_from(*c).ok()) {
            Some(c) => {
                let (r, pitch, level) = (&real.reservoirs[c], real.pitch_share[pipe], real.level_share[pipe]);
                // A pipe that follows all of it takes the reservoir's own figures; one that follows no pitch is at 1
                // exactly, so it can copy its sample (voice.rs, `whole`)
                let p = if pitch == 1.0 { r.pitch as f64 } else if pitch == 0.0 { 1.0 } else { (r.pitch as f64).powf(pitch as f64) };
                let a = if level == 1.0 { r.amplitude } else if level == 0.0 { 1.0 } else { r.amplitude.powf(level) };
                (p, a)
            }
            None => (1.0, 1.0),
        }
    }

    /// What of the organ's own wind two pipes must share to get the same pitch from it: the compartment + 1 and the
    /// share of its pitch the pipe follows (its bits); 0 and 0 for a pipe that takes its pitch from its windchest alone.
    pub fn class_of(&self, pipe: usize) -> (u32, u32) {
        let Some(real) = &self.real else { return (0, 0) };
        match real.of_pipe.get(pipe).and_then(|c| usize::try_from(*c).ok()) {
            Some(c) if real.pitch_share[pipe] != 0.0 => (c as u32 + 1, real.pitch_share[pipe].to_bits()),
            _ => (0, 0),
        }
    }

    pub fn chests(&self) -> usize {
        self.reservoirs.len()
    }

    pub fn has_real(&self) -> bool {
        self.real.is_some()
    }

    /// A tremulant switched (a key of the queue); nothing for one the organ has not.
    pub fn switch(&mut self, tremulant: i32, on: bool) {
        if let Some(t) = usize::try_from(tremulant).ok().and_then(|t| self.tremulants.get_mut(t)) {
            t.on = on;
        }
    }

    /// A wave tremulant of the windchest is on: its notes play the samples recorded with the tremulant.
    pub fn wave(&self, windchest: usize) -> bool {
        self.of_chest.get(windchest).is_some_and(|all| all.iter().any(|t| self.tremulants[*t as usize].d.wave != 0 && self.tremulants[*t as usize].on))
    }

    /// Where windchest `w` is now, with what is set for it.
    fn now(&self, w: usize, set: &ChestSet) -> ChestNow {
        let reservoir = &self.reservoirs[w];
        let mut gain = set.gain * reservoir.amplitude;
        let mut pitch = reservoir.pitch as f64;
        for t in &self.of_chest[w] {
            let t = &self.tremulants[*t as usize];
            if t.d.wave == 0 {
                gain *= t.modulation;
                pitch *= t.pitch;
            }
        }
        ChestNow { pitch, gain, shade: set.shade }
    }
}

impl Audio {
    /// The wind of the block about to be rendered, before its keys: the tremulants beat on, every reservoir feels
    /// the pipes speaking on its windchest (not their releases) and each windchest gets its gain and its pitch.
    /// Nothing while no plan has told of the windchests of the organ playing.
    pub(crate) fn blow(&mut self, frames: usize) {
        let Some(winds) = self.winds() else { return };
        let chests = self.chest_count.min(winds.chests());
        if chests == 0 {
            return;
        }
        let seconds = frames as f32 / self.rate.max(1) as f32;
        for t in &mut winds.tremulants {
            t.advance(seconds);
        }
        let set = self.wind;
        if let Some(real) = &mut winds.real {
            // The organ's own wind: each speaking pipe takes its air from its compartment; the windchests stay at rest
            // (their enclosures and tremulants act as ever)
            real.demand.fill(0.0);
            for s in 0..self.high {
                let v = &self.slots[s];
                if !self.alive[s] || v.is_release != 0 {
                    continue;
                }
                let Ok(pipe) = usize::try_from(v.pipe) else { continue };
                if let Some(c) = real.of_pipe.get(pipe).and_then(|c| usize::try_from(*c).ok()) {
                    real.demand[c] += real.need[pipe] * v.fade * v.decay;
                }
            }
            for c in 0..real.reservoirs.len() {
                real.reservoirs[c].advance_as(real.demand[c], seconds, &set, &real.shapes[c]);
            }
            for w in 0..chests {
                winds.reservoirs[w].reset();
                self.chests[w] = winds.now(w, &self.chest_sets[w]);
            }
            return;
        }
        winds.demand.fill(0.0);
        for s in 0..self.high {
            let v = &self.slots[s];
            if !self.alive[s] || v.is_release != 0 {
                continue;
            }
            let meta = &self.meta[s];
            if let Some(d) = usize::try_from(meta.windchest).ok().and_then(|w| winds.demand.get_mut(w)) {
                *d += meta.wind_need * v.fade * v.decay;
            }
        }
        for w in 0..chests {
            winds.reservoirs[w].advance(winds.demand[w], seconds, &set);
            self.chests[w] = winds.now(w, &self.chest_sets[w]);
        }
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    const NATURAL: WindSet = WindSet { on: true, depth: 0.5, capacity: 25.0, still: false };

    #[test]
    fn the_classic_shape_is_the_reservoir_as_it_always_was() {
        let (mut a, mut b) = (Reservoir::new(3), Reservoir::new(3));
        for step in 0..400 {
            let demand = if step % 97 < 60 { 40.0 } else { 3.0 };
            a.advance(demand, 0.0107, &NATURAL);
            b.advance_as(demand, 0.0107, &NATURAL, &WindShape::CLASSIC);
            assert_eq!((a.pitch.to_bits(), a.amplitude.to_bits(), a.pressure.to_bits()), (b.pitch.to_bits(), b.amplitude.to_bits(), b.pressure.to_bits()), "step {step}");
        }
    }

    #[test]
    fn an_organs_own_reservoir_sags_by_its_own_capacity_and_time_and_never_past_our_depth() {
        // Air in kg/s as a Hauptwerk organ gives it: half the greatest sag at 0.06 kg/s, quick, no bounce
        let shape = WindShape { capacity: 0.06, sag_seconds: 0.02, recover_seconds: 0.03, spring: 0 };
        let mut r = Reservoir::new(1);
        // A few pipes are nothing to it
        for _ in 0..100 { r.advance_as(0.004, 0.01, &NATURAL, &shape); }
        assert!(r.pressure() > 0.9999);
        // At its capacity: about half the greatest sag (a tenth of the capacity is free), reached in a few blocks, no overshoot
        let mut lowest = 1.0f32;
        for step in 0..100 {
            r.advance_as(0.06, 0.01, &NATURAL, &shape);
            lowest = lowest.min(r.pressure());
            if step == 5 { assert!(r.pressure() < 0.80, "after 60 ms it is nearly there: {}", r.pressure()); }
        }
        assert!((r.pressure() - (1.0 - 0.5 * 0.054 / 0.114)).abs() < 0.002, "{}", r.pressure());
        assert!(lowest >= r.pressure() - 1e-6, "no bounce: {lowest} {}", r.pressure());
        // Ten times its capacity: never past our depth (6 cents and 0.6 dB at 0.5)
        for _ in 0..300 { r.advance_as(0.6, 0.01, &NATURAL, &shape); }
        assert!(r.pressure() > 0.5 && r.pitch > 2f32.powf(-6.0 / 1200.0) && r.amplitude > 10f32.powf(-0.6 / 20.0));
        // The organist's capacity setting scales the organ's own
        let roomy = WindSet { capacity: 50.0, ..NATURAL };
        let (mut usual, mut wide) = (Reservoir::new(1), Reservoir::new(1));
        for _ in 0..300 { usual.advance_as(0.06, 0.01, &NATURAL, &shape); wide.advance_as(0.06, 0.01, &roomy, &shape); }
        assert!(wide.pressure() > usual.pressure() + 0.05);
    }

    #[test]
    fn an_organ_brings_its_wind_only_with_figures_that_make_sense() {
        let mut winds = Winds::new(2, &[], &[]);
        assert_eq!(winds.of_pipe(0), (1.0, 1.0));
        let good = WindShape { capacity: 0.06, sag_seconds: 0.02, recover_seconds: 0.03, spring: 0 };
        winds.bring(&[0, 0, -1, 7], &[0.001, 0.0005, 0.002, 0.001], &[1.0, 0.0, 1.0, 1.0], &[1.0, 0.5, 1.0, 1.0], &[good]);
        assert!(winds.has_real());
        // Under load the first pipe follows all the wind, the second none of its pitch and half its loudness (in dB)
        let real = winds.real.as_mut().unwrap();
        for _ in 0..200 { real.reservoirs[0].advance_as(0.6, 0.01, &NATURAL, &good); }
        let (all, part, none) = (winds.of_pipe(0), winds.of_pipe(1), winds.of_pipe(2));
        assert!(all.0 < 0.999 && all.1 < 0.97);
        assert_eq!(part.0, 1.0);
        assert!((part.1 - all.1.sqrt()).abs() < 1e-6);
        assert_eq!(none, (1.0, 1.0));
        // A compartment the organ has not got is none
        assert_eq!(winds.real.as_ref().unwrap().of_pipe, vec![0, 0, -1, -1]);
        for bad in [WindShape { capacity: 0.0, ..good }, WindShape { capacity: f32::NAN, ..good }, WindShape { sag_seconds: 0.0, ..good }] {
            winds.bring(&[0], &[0.001], &[1.0], &[1.0], &[bad]);
            assert!(!winds.has_real());
        }
        winds.bring(&[0, 0], &[0.001], &[1.0], &[1.0], &[good]);
        assert!(!winds.has_real());
    }

    #[test]
    fn held_still_the_pitch_comes_to_rest_in_a_second_and_the_loudness_goes_on_sagging() {
        let (mut free, mut held) = (Reservoir::new(1), Reservoir::new(1));
        let still = WindSet { still: true, ..NATURAL };
        for _ in 0..50 {
            free.advance(1000.0, 0.01, &NATURAL);
            held.advance(1000.0, 0.01, &NATURAL);
        }
        assert!(held.pitch < 0.999 && held.pitch == free.pitch);
        let mut before = held.pitch;
        for step in 0..120 {
            free.advance(1000.0, 0.01, &NATURAL);
            held.advance(1000.0, 0.01, &still);
            assert!(held.pitch >= before && held.pitch <= 1.0, "step {step}: it glides up to rest, never past it");
            assert_eq!(held.amplitude, free.amplitude, "step {step}: the loudness is the wind's, as before");
            before = held.pitch;
        }
        assert_eq!(held.pitch, 1.0);
        assert!(free.pitch < 0.999 && held.amplitude < 0.99);
        // Let go, it follows the wind again, as slowly
        free.advance(1000.0, 0.01, &NATURAL);
        held.advance(1000.0, 0.01, &NATURAL);
        assert!(held.pitch < 1.0 && held.pitch > free.pitch);
        for _ in 0..120 {
            free.advance(1000.0, 0.01, &NATURAL);
            held.advance(1000.0, 0.01, &NATURAL);
        }
        assert_eq!(held.pitch, free.pitch);
    }

    #[test]
    fn the_reservoir_sags_under_load_with_a_bellows_response_and_recovers() {
        let mut reservoir = Reservoir::new(1);
        let mut pressure = [0f32; 100];
        for p in &mut pressure {
            reservoir.advance(1000.0, 0.01, &NATURAL);
            *p = reservoir.pressure();
        }
        assert!((0.85..=1.0).contains(&pressure[2]), "30 ms in it is only starting to sag: {}", pressure[2]);
        assert!((0.5..=0.6).contains(&pressure[20]), "200 ms: near full sag (0.5 at depth 0.5): {}", pressure[20]);
        let lowest = pressure.iter().fold(f32::MAX, |a, b| a.min(*b));
        assert!((0.47..=0.52).contains(&lowest), "a small overshoot at most: {lowest}");
        assert!((2f32.powf(-6.5 / 1200.0)..=2f32.powf(-5.5 / 1200.0)).contains(&reservoir.pitch), "{}", reservoir.pitch);
        assert!((10f32.powf(-0.7 / 20.0)..=10f32.powf(-0.5 / 20.0)).contains(&reservoir.amplitude), "{}", reservoir.amplitude);

        for _ in 0..50 {
            reservoir.advance(0.0, 0.01, &NATURAL);
        }
        assert!((0.98..=1.02).contains(&reservoir.pressure()), "back within 0.5 s: {}", reservoir.pressure());
        for _ in 0..30 {
            reservoir.advance(0.0, 0.01, &NATURAL);
        }
        assert!((0.995..=1.005).contains(&reservoir.pressure()), "settled by 0.8 s: {}", reservoir.pressure());
    }

    #[test]
    fn switched_off_or_at_zero_depth_the_reservoir_is_exactly_at_rest() {
        for set in [WindSet { on: false, ..NATURAL }, WindSet { depth: 0.0, ..NATURAL }] {
            let mut reservoir = Reservoir::new(1);
            reservoir.advance(1000.0, 0.01, &NATURAL);
            assert!(reservoir.pitch < 1.0);
            reservoir.advance(1000.0, 0.01, &set);
            assert_eq!((reservoir.pitch, reservoir.amplitude, reservoir.pressure()), (1.0, 1.0, 1.0));
        }
    }

    #[test]
    fn a_few_pipes_are_nothing_to_the_reservoir() {
        let mut reservoir = Reservoir::new(1);
        for _ in 0..200 {
            reservoir.advance(2.0, 0.01, &NATURAL);
        }
        // Only the flutter moves it: a twentieth of a cent at most at this depth
        assert!((reservoir.pitch.log2() * 1200.0).abs() < 0.06, "{}", reservoir.pitch);
    }

    #[test]
    fn bass_pipes_need_more_wind_than_treble_pipes() {
        assert_eq!(pipe_need(60), 1.0);
        assert!((pipe_need(36) - 2.0).abs() < 1e-3);
        assert_eq!(pipe_need(12), 4.0);
        assert_eq!(pipe_need(0), 4.0);
        assert_eq!(pipe_need(120), 0.25);
    }

    fn tremulant(wave: i32) -> TremulantDesc {
        TremulantDesc { wave, period_ms: 200, start_rate: 100, stop_rate: 100, amp_mod_depth: 40 }
    }

    #[test]
    fn a_synth_tremulant_swings_the_gain_and_the_pitch_of_its_windchests_only() {
        let mut winds = Winds::new(2, &[tremulant(0)], &[0, 0]);
        winds.switch(0, true);
        winds.switch(7, true); // not of this organ: nothing
        let set = ChestSet { gain: 0.5, shade: 0.25 };
        let (mut low, mut high, mut flat, mut sharp) = (f32::MAX, 0f32, f64::MAX, 0f64);
        for _ in 0..200 {
            for t in &mut winds.tremulants {
                t.advance(0.005);
            }
            let now = winds.now(0, &set);
            low = low.min(now.gain);
            high = high.max(now.gain);
            flat = flat.min(now.pitch);
            sharp = sharp.max(now.pitch);
            let other = winds.now(1, &set);
            assert_eq!((other.gain, other.pitch, other.shade), (0.5, 1.0, 0.25));
        }
        // 40 % depth: the gain swings by 20 % either way, the pitch by 4 cents
        assert!((low - 0.4).abs() < 0.005 && (high - 0.6).abs() < 0.005, "{low} {high}");
        assert!((flat.log2() * 1200.0 + 4.0).abs() < 0.1 && (sharp.log2() * 1200.0 - 4.0).abs() < 0.1, "{flat} {sharp}");
        assert!(!winds.wave(0));

        // Switched off it comes to rest (2 / 100 s) and multiplies by exactly 1
        winds.switch(0, false);
        for _ in 0..10 {
            winds.tremulants[0].advance(0.005);
        }
        let now = winds.now(0, &set);
        assert_eq!((now.gain, now.pitch), (0.5, 1.0));
    }

    #[test]
    fn a_wave_tremulant_only_says_which_samples_play() {
        let mut winds = Winds::new(2, &[tremulant(1)], &[1, 0, 5, 0, 0, 9]);
        assert!(!winds.wave(1));
        winds.switch(0, true);
        winds.tremulants[0].advance(0.05);
        assert!(winds.wave(1) && !winds.wave(0) && !winds.wave(3));
        let now = winds.now(1, &ChestSet { gain: 1.0, shade: 0.0 });
        assert_eq!((now.gain, now.pitch), (1.0, 1.0));
    }
}
