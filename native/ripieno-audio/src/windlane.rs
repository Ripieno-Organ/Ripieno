//! The wind's pitch applied once on a lane, not on every voice (30 Dec 2026; the trial that came first is lane_trial.rs,
//! the measures in docs/claude-memory/lane-per-windchest-trial-30dec.md). The voices that get the same pitch from the
//! wind - the same windchest, the same compartment and share of the organ's own wind, the same step of the random
//! detune - and go to the same place of the output copy their frames into a lane (voice.rs, `whole`: step 1, pitch 1),
//! and the lane alone is read at that pitch with the filter a voice would have used. A filter is a sum, so the sum of
//! the voices filtered is the filter of their sum: the same sound, one filter instead of hundreds.
//!
//! A lane asks its voices for the frames it is about to read (as many as the block, one more or less) and keeps half
//! the longest filter ahead: a note on a lane sounds 34 frames later (`LEAD`: 0.7 ms at 48 kHz), whatever the filter.
//! Nothing is allocated while playing: the lanes are made with the engine.

use crate::{FINE_TAPS, FINEST_PHASES, FINEST_TAPS, PHASES, TAPS, fine_table, finest_table, table};

/// Frames kept before the place read: what the longest filter (64 taps) reaches back.
pub const AHEAD: usize = FINEST_TAPS / 2 - 1;
/// Frames a lane is born with beyond the place read, silent: what it keeps there ever after, so its first notes sound
/// as late as every later one.
pub const LEAD: usize = FINEST_TAPS / 2 + 2;
/// The longest block a lane serves: the engine cuts a longer one (engine.rs, `block`).
pub const MOST_FRAMES: usize = 2048;
/// Frames a lane holds: the history, a block read a little sharp, the filter's reach after it.
pub const ROOM: usize = AHEAD + MOST_FRAMES + MOST_FRAMES / 8 + 2 * FINEST_TAPS;
/// The lanes of an engine. A voice that finds none free is mixed by itself, as before.
pub const MOST: usize = 48;
/// The pitch a lane may be read at (a wind that asks for more is not a wind: the lane keeps to these).
const PITCH: (f64, f64) = (0.9, 1.1);
/// The steps the random detune of a note takes on a lane, each side of 0 (GrandOrgue draws any value up to the cents
/// of the settings; here the nearest of five, so that the notes of a step share a lane).
pub const DETUNE_STEPS: f32 = 2.0;

/// Which filter reads the lane: the one the block's voices would have used (never less than 16 taps: one stream can
/// afford them).
#[derive(Clone, Copy, PartialEq)]
pub enum Filter {
    /// 64 taps, two rows blended (`Voice::polyphase` 3).
    Finest,
    /// 32 taps (2).
    Fine,
    /// 16 taps.
    Normal,
}

impl Filter {
    /// For the block's `polyphase`, with the tables that were given.
    pub fn of(polyphase: i32) -> Option<Filter> {
        if polyphase >= 3 && !finest_table().is_empty() {
            Some(Filter::Finest)
        } else if polyphase >= 2 && !fine_table().is_empty() {
            Some(Filter::Fine)
        } else if !table().is_empty() {
            Some(Filter::Normal)
        } else {
            None
        }
    }
}

/// What makes two voices share a lane.
#[derive(Clone, Copy, PartialEq, Debug)]
pub struct Key {
    /// Where the lane is added in the output: lane and bus as the plan says them (engine.rs, `targets`).
    pub place: i32,
    pub windchest: i32,
    /// The compartment of the organ's own wind + 1 and the share of its pitch the pipe follows; 0 and 0 without.
    pub wind: (u32, u32),
    /// The step of the random detune, in cents (its bits).
    pub detune: u32,
}

pub struct WindLane {
    /// None = free.
    pub key: Option<Key>,
    /// Interleaved stereo: the frames kept for the filter, then the new ones.
    sum: Box<[f32]>,
    /// Frames in `sum`.
    have: usize,
    /// Where the next frame given is read, in frames of `sum`.
    pos: f64,
    last_pitch: f64,
    // This block:
    /// Voices mixed into it.
    pub users: u32,
    /// The pitch it goes to, the frames its voices add and where they are mixed (floats from the start of the mix).
    pub target: f64,
    pub want: usize,
    pub region: usize,
    /// Where it is added (floats from the start of the output lanes).
    pub out: usize,
    /// Frames given since its last voice.
    idle: usize,
}

impl WindLane {
    pub fn new() -> WindLane {
        WindLane { key: None, sum: vec![0.0; 2 * ROOM].into_boxed_slice(), have: AHEAD + LEAD, pos: AHEAD as f64, last_pitch: 1.0, users: 0, target: 1.0, want: 0, region: 0, out: 0, idle: 0 }
    }

    /// Taken for the voices of `key`, silent, its pitch at `pitch` (a lane is born where its wind is, it does not glide there).
    pub fn begin(&mut self, key: Key, pitch: f64) {
        self.sum[..2 * (AHEAD + LEAD)].fill(0.0);
        (self.key, self.have, self.pos, self.last_pitch, self.idle, self.users) = (Some(key), AHEAD + LEAD, AHEAD as f64, pitch.clamp(PITCH.0, PITCH.1), 0, 0);
    }

    /// The frames the voices must add before `frames` frames can be given with the pitch going to `target` (two to
    /// spare: this is worked out in one go, the positions are added up frame by frame).
    pub fn need(&self, frames: usize, target: f64) -> usize {
        let target = target.clamp(PITCH.0, PITCH.1);
        let n = frames.saturating_sub(1) as f64;
        let step = (target - self.last_pitch) / frames.max(1) as f64;
        let last = self.pos + n * self.last_pitch + step * n * (n - 1.0) / 2.0;
        (last as usize + FINEST_TAPS / 2 + 3).saturating_sub(self.have).min(ROOM - self.have)
    }

    /// The new frames, as the voices mixed them at pitch 1 (interleaved; as many as `need` said, or fewer).
    pub fn take(&mut self, new: &[f32]) {
        let n = (new.len() / 2).min(ROOM - self.have);
        self.sum[2 * self.have..2 * (self.have + n)].copy_from_slice(&new[..2 * n]);
        self.have += n;
    }

    /// As many silent frames (a lane whose voices have all ended still holds the last of them).
    pub fn take_silence(&mut self, frames: usize) {
        let n = frames.min(ROOM - self.have);
        self.sum[2 * self.have..2 * (self.have + n)].fill(0.0);
        self.have += n;
    }

    /// Adds the lane into `out`, its pitch going from where it was to `target` as a voice's does (voice.rs, `mix_as`).
    pub fn give(&mut self, out: &mut [f32], target: f64, filter: Filter) {
        #[cfg(target_arch = "x86_64")]
        if std::is_x86_feature_detected!("avx2") && std::is_x86_feature_detected!("fma") {
            // SAFETY: the processor has the instructions asked for
            return unsafe { self.give_wide(out, target, filter) };
        }
        self.give_plain(out, target, filter)
    }

    #[cfg(target_arch = "x86_64")]
    #[target_feature(enable = "avx2,fma")]
    unsafe fn give_wide(&mut self, out: &mut [f32], target: f64, filter: Filter) {
        self.give_plain(out, target, filter)
    }

    #[inline(always)]
    fn give_plain(&mut self, out: &mut [f32], target: f64, filter: Filter) {
        let target = target.clamp(PITCH.0, PITCH.1);
        let frames = out.len() / 2;
        let step = (target - self.last_pitch) / frames.max(1) as f64;
        let (mut pos, mut pitch) = (self.pos, self.last_pitch);
        // The last place a filter may read from (never passed: `need` asked for what the block reads)
        let last = self.have.saturating_sub(FINEST_TAPS / 2 + 1);
        if self.last_pitch == 1.0 && target == 1.0 && pos == pos as usize as f64 {
            // The wind at rest on a whole place: the frames as they are (a filter's row there is the frame itself)
            let i = (pos as usize).min(last);
            let n = frames.min(self.have - i);
            for (o, s) in out[..2 * n].iter_mut().zip(&self.sum[2 * i..2 * (i + n)]) {
                *o += *s;
            }
            pos += frames as f64;
        } else {
            let (normal, fine, finest) = (table(), fine_table(), finest_table());
            let mut row = [0.0f32; FINEST_TAPS];
            for pair in out.chunks_exact_mut(2) {
                let i = (pos as usize).min(last);
                let part = (pos - i as f64).clamp(0.0, 1.0 - f64::EPSILON);
                let (l, r) = match filter {
                    Filter::Finest => {
                        let place = part * FINEST_PHASES as f64;
                        let p = place as usize;
                        let t = (place - p as f64) as f32;
                        let (a, b) = (&finest[p * FINEST_TAPS..(p + 1) * FINEST_TAPS], &finest[(p + 1) * FINEST_TAPS..(p + 2) * FINEST_TAPS]);
                        for ((y, a), b) in row.iter_mut().zip(a).zip(b) {
                            *y = a + (b - a) * t;
                        }
                        stereo::<FINEST_TAPS>(&self.sum[2 * (i - (FINEST_TAPS / 2 - 1))..], &row)
                    }
                    Filter::Fine => stereo::<FINE_TAPS>(&self.sum[2 * (i - (FINE_TAPS / 2 - 1))..], &fine[(part * PHASES as f64) as usize * FINE_TAPS..]),
                    Filter::Normal => stereo::<TAPS>(&self.sum[2 * (i - (TAPS / 2 - 1))..], &normal[(part * PHASES as f64) as usize * TAPS..]),
                };
                pair[0] += l;
                pair[1] += r;
                pos += pitch;
                pitch += step;
            }
        }
        self.last_pitch = target;
        // What no later frame reads goes
        let gone = (pos as usize).min(self.have).saturating_sub(AHEAD);
        self.sum.copy_within(2 * gone..2 * self.have, 0);
        self.have -= gone;
        self.pos = pos - gone as f64;
    }

    /// A block of `frames` is over: a lane no voice has used since its last frames were given is free again.
    pub fn end_block(&mut self, frames: usize) {
        if self.key.is_none() {
            return;
        }
        self.idle = if self.users > 0 { 0 } else { self.idle + frames };
        self.users = 0;
        if self.idle >= 2 * (AHEAD + LEAD + 2) {
            self.key = None;
        }
    }

    /// The frames kept ahead of the place read (tests).
    #[cfg(test)]
    pub(crate) fn ahead(&self) -> f64 {
        self.have as f64 - self.pos
    }

    #[cfg(test)]
    pub(crate) fn lead(&self) -> (f64, usize) {
        (self.pos, self.have)
    }

    #[cfg(test)]
    pub(crate) fn set_pitch(&mut self, pitch: f64) {
        self.last_pitch = pitch;
    }
}

/// N taps of a stereo stretch (L R L R...), eight partial sums: what the compiler turns into the processor's own lanes.
#[inline(always)]
fn stereo<const N: usize>(x: &[f32], h: &[f32]) -> (f32, f32) {
    let (x, h) = (&x[..2 * N], &h[..N]);
    let mut acc = [0.0f32; 8];
    for q in 0..N / 4 {
        let c = &h[4 * q..4 * q + 4];
        let coef = [c[0], c[0], c[1], c[1], c[2], c[2], c[3], c[3]];
        let x = &x[8 * q..8 * q + 8];
        for j in 0..8 {
            acc[j] += x[j] * coef[j];
        }
    }
    ((acc[0] + acc[2]) + (acc[4] + acc[6]), (acc[1] + acc[3]) + (acc[5] + acc[7]))
}

/// The lane of `key`, or a free one begun for it at `pitch`; None when all are taken.
pub fn find(lanes: &mut [WindLane], key: Key, pitch: f64) -> Option<usize> {
    if let Some(l) = lanes.iter().position(|l| l.key == Some(key)) {
        return Some(l);
    }
    let l = lanes.iter().position(|l| l.key.is_none())?;
    lanes[l].begin(key, pitch);
    Some(l)
}

#[cfg(test)]
mod tests {
    use super::*;

    const KEY: Key = Key { place: 0, windchest: 1, wind: (0, 0), detune: 0 };

    /// A block of `frames` through the lane: what its voices copied, then what it gives.
    fn block(lane: &mut WindLane, new: impl Fn(usize) -> f32, from: usize, frames: usize, target: f64, filter: Filter) -> (Vec<f32>, usize) {
        let want = lane.need(frames, target);
        let copied: Vec<f32> = (0..2 * want).map(|k| new(from + k / 2) * if k % 2 == 0 { 1.0 } else { -1.0 }).collect();
        lane.take(&copied);
        let mut out = vec![0f32; 2 * frames];
        lane.give(&mut out, target, filter);
        (out, want)
    }

    /// With the wind at rest a lane is a wait and nothing else: the frames come out as they went in, `LEAD` frames
    /// later, the first note as late as every other.
    #[test]
    fn at_rest_a_lane_gives_the_frames_as_they_are_a_little_later() {
        crate::engine_tests::init_table();
        let mut lane = WindLane::new();
        lane.begin(KEY, 1.0);
        let tone = |n: usize| ((n * 37 % 101) as f32 - 50.0) / 64.0;
        let (mut all, mut from) = (Vec::new(), 0);
        for frames in [512usize, 64, 200, 16, 512] {
            let (out, taken) = block(&mut lane, tone, from, frames, 1.0, Filter::Fine);
            from += taken;
            all.extend(out);
        }
        for (n, pair) in all.chunks_exact(2).enumerate() {
            let want = if n < LEAD { 0.0 } else { tone(n - LEAD) };
            assert_eq!((pair[0], pair[1]), (want, -want), "frame {n}");
        }
    }

    /// Read flat or sharp, a lane asks for as many frames as it reads and stays a filter's reach ahead, block after block.
    #[test]
    fn a_lane_keeps_its_lead_whatever_the_wind() {
        crate::engine_tests::init_table();
        for filter in [Filter::Normal, Filter::Fine, Filter::Finest] {
            let mut lane = WindLane::new();
            lane.begin(KEY, 0.996);
            let (mut from, mut given) = (0usize, 0.0f64);
            for b in 0..400 {
                let target = 1.0 + 0.012 * (b as f64 * 0.37).sin();
                let (out, taken) = block(&mut lane, |n| (n as f32 * 0.05).sin(), from, 256, target, filter);
                from += taken;
                given += 256.0;
                assert!(out.iter().all(|s| s.is_finite() && s.abs() < 1.5));
                assert!((FINEST_TAPS as f64 / 2.0..FINEST_TAPS as f64 / 2.0 + 4.0).contains(&lane.ahead()), "block {b}: {} ahead", lane.ahead());
            }
            // Some 400 blocks of wind that comes and goes: as many frames taken as given, give or take the wind
            assert!((from as f64 - given).abs() < 0.02 * given, "{from} taken for {given} given");
        }
    }

    /// The voices of a key share a lane, others get their own, and a lane whose voices ended is free once it has given
    /// the last frames it held.
    #[test]
    fn a_lane_is_found_by_its_key_and_freed_when_it_has_emptied() {
        crate::engine_tests::init_table();
        let mut lanes: Vec<WindLane> = (0..3).map(|_| WindLane::new()).collect();
        let other = |k: i32| Key { windchest: k, ..KEY };
        assert_eq!(find(&mut lanes, KEY, 1.0), Some(0));
        assert_eq!(find(&mut lanes, other(2), 1.0), Some(1));
        assert_eq!(find(&mut lanes, KEY, 1.0), Some(0));
        assert_eq!(find(&mut lanes, Key { detune: 0.5f32.to_bits(), ..KEY }, 1.0), Some(2));
        assert_eq!(find(&mut lanes, other(3), 1.0), None);
        // The first lane plays a click and then nothing: the click comes out, then the lane is free for another key
        let lane = &mut lanes[0];
        lane.users = 1;
        lane.take(&[1.0, 1.0]);
        let mut heard = 0.0f32;
        for _ in 0..40 {
            let want = lane.need(16, 1.0);
            lane.take_silence(want);
            let mut out = [0f32; 32];
            lane.give(&mut out, 1.0, Filter::Fine);
            heard += out.iter().sum::<f32>();
            lane.end_block(16);
            if lane.key.is_none() {
                break;
            }
            assert!(lane.users == 0);
        }
        assert_eq!(heard, 2.0);
        assert_eq!(lanes[0].key, None);
        assert_eq!(find(&mut lanes, other(3), 1.0), Some(0));
    }
}
