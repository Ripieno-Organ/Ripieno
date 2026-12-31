//! The TRIAL that came before the engine's wind lanes (windlane.rs; 30 Dec 2026, the user: «questa mi piace, costruisci qualcosa per verificarla»). The idea:
//! the wind's pitch applied ONCE on a lane per windchest instead of on every voice. The voices of a windchest copy
//! their frames into the lane (as they do today with the wind held, voice.rs `whole`), and the lane alone is read at
//! the wind's pitch with the filter a voice would have used. A filter is a sum, so the sum of the voices filtered is
//! the filter of their sum: the same sound, one filter instead of hundreds.
//! Nothing here is called by the engine. Two measures, both to be asked for by name:
//!   cargo test --release lane_sound -- --ignored --nocapture     how far from today's sound
//!   cargo test --release lane_cost  -- --ignored --nocapture     what it costs against today
//! What a real lane would also need and this does not try: who is on which lane (windchest, the wind's compartment,
//! the share of the pitch each pipe follows, its tremulants), the random detune drawn at every note (it gives every
//! voice a pitch of its own: none, or a few lanes a windchest), voices that are retuned (they stay filtered one by one
//! unless baked at the load), the mixing threads, the tails' level followed in the lane's time.

use crate::engine_tests::{Dice, init_table, sample, sample_voice};
use crate::voice::Voice;
use crate::FINEST_TAPS;
use crate::windlane::{Filter, Key, WindLane};

/// A lane as the trial uses it: the engine's own (windlane.rs), its new frames mixed into a buffer first.
struct Lane {
    lane: WindLane,
    filter: Filter,
    new: Vec<f32>,
}

impl Lane {
    fn new(taps: usize) -> Lane {
        let mut lane = WindLane::new();
        lane.begin(Key { place: 0, windchest: 0, wind: (0, 0), detune: 0 }, 1.0);
        Lane { lane, filter: if taps == FINEST_TAPS { Filter::Finest } else { Filter::Fine }, new: Vec::new() }
    }

    fn need(&self, frames: usize, target: f64) -> usize {
        self.lane.need(frames, target)
    }

    /// Room for `n` new frames, silent: the voices of the lane are mixed into it at pitch 1.
    fn room(&mut self, n: usize) -> &mut [f32] {
        self.new.clear();
        self.new.resize(2 * n, 0.0);
        &mut self.new
    }

    fn give(&mut self, out: &mut [f32], target: f64) {
        self.lane.take(&self.new);
        self.lane.give(out, target, self.filter);
    }
}

/// The wind of a block: a sag that comes and goes (6 cents) and a tremulant on top (10 cents, 6 Hz at 512 frames).
fn wind(block: usize) -> f64 {
    let sag = -6.0 * (0.5 - 0.5 * (block as f64 * std::f64::consts::TAU / 150.0).cos());
    let tremulant = 10.0 * (block as f64 * std::f64::consts::TAU / 15.6).sin();
    2f64.powf((sag + tremulant) / 1200.0)
}

/// A looping sample that begins in silence. `joined`: every partial turns a whole number of times in the loop
/// (`sample_voice`: from a quarter of it to 40 frames from its end), as a real pipe's loop is cut; otherwise the loop
/// jumps, with noise on top.
fn looping(d: &mut Dice, frames: usize, period: f64, joined: bool) -> (Vec<i16>, Vec<u8>) {
    let (mut data, mut low) = if joined { (Vec::new(), Vec::new()) } else { sample(d, frames, 2, period) };
    if joined {
        let (start, turn) = (frames / 4, (frames - 40 - frames / 4 + 1) as f64);
        let turns = |share: f64| (turn * share).round() / turn;
        let (one, three, high) = (turns(1.0 / period), turns(3.0 / period), turns(0.35));
        for n in 0..frames {
            for c in 0..2 {
                let m = n as f64 - start as f64 + c as f64 * 7.0;
                let tau = std::f64::consts::TAU;
                data.push((9000.0 * (tau * one * m).sin() + 3000.0 * (tau * three * m).sin() + 1500.0 * (tau * high * m).sin()) as i16);
                low.push(((n + 2 * frames - start) % turn as usize * 37 + c) as u8);
            }
        }
    }
    data[..600].fill(0);
    low[..600].fill(0);
    (data, low)
}

/// Forty looping voices that begin one after the other, the wind moving all the time: each filtered by itself (today)
/// against all copied into one lane that is filtered once. A note in a lane begins on a frame of the lane, so less
/// than a frame away from where it begins today (and later by half the filter, the same for all): today's voice is
/// given that same beginning, and what is left is the difference of the sound itself.
/// Where a loop turns, today's filter reads the frames BEFORE the loop's start (the attack's) for half its length; a
/// lane reads what was really played, the loop's last frames. On a loop that joins the two are the same frames.
#[test]
#[ignore]
fn lane_sound() {
    init_table();
    let (voices, frames, blocks) = (40usize, 512usize, 400usize);
    for joined in [true, false] {
    let mut d = Dice(11);
    let samples: Vec<(Vec<i16>, Vec<u8>)> = (0..voices).map(|k| looping(&mut d, 30_000 + 777 * k, 23.0 + 3.1 * k as f64, joined)).collect();
    for (taps, polyphase, low) in [(64usize, 3, false), (64, 3, true), (32, 2, false), (32, 2, true)] {
        let make = |k: usize, polyphase: i32| {
            let (a, l) = &samples[k];
            let mut v = sample_voice(a, if low { Some(l) } else { None }, 2, k as u32 + 1);
            (v.pos, v.polyphase, v.last_gain) = (100.0, polyphase, 0.1 + 0.01 * k as f32);
            v
        };
        let mut lane = Lane::new(taps);
        let (mut today, mut copied): (Vec<Voice>, Vec<Voice>) = (Vec::new(), Vec::new());
        let (mut error, mut power, mut worst, mut loudest) = (0f64, 0f64, 0f32, 0f32);
        let (mut a, mut b) = (vec![0f32; 2 * frames], vec![0f32; 2 * frames]);
        let mut pitch = 1.0;
        for block in 0..blocks {
            let target = wind(block);
            if block % 5 == 0 && copied.len() < voices {
                let k = copied.len();
                copied.push(make(k, polyphase));
                // The new note's first frame is the lane's frame `have`: today's voice begins where the lane reads now
                let mut v = make(k, polyphase);
                let (pos, have) = lane.lane.lead();
                v.pos += pos - have as f64;
                v.last_pitch = pitch;
                today.push(v);
            }
            a.fill(0.0);
            b.fill(0.0);
            for v in today.iter_mut() {
                let gain = v.last_gain;
                assert!(v.mix(&mut a, gain, target, 1.0, 1.0, 0.0));
            }
            let n = lane.need(frames, target);
            let room = lane.room(n);
            for v in copied.iter_mut() {
                let gain = v.last_gain;
                assert!(v.mix(room, gain, 1.0, 1.0, 1.0, 0.0));
            }
            lane.give(&mut b, target);
            pitch = target;
            for (x, y) in a.iter().zip(&b) {
                error += ((x - y) as f64).powi(2);
                power += (*x as f64).powi(2);
                worst = worst.max((x - y).abs());
                loudest = loudest.max(x.abs());
            }
        }
        println!("{}, {taps} taps, {} bit: the lane differs from today's voices by {:.1} dB (worst frame {worst:.2e} against {loudest:.2}); {:.1} frames ahead",
            if joined { "loops that join" } else { "loops that jump" }, if low { 24 } else { 16 }, 10.0 * (error / power).log10(), lane.lane.ahead());
    }
    }
}

/// A thousand voices, each on memory of its own, one thread, the wind moving: today (every voice filtered), the wind
/// held (every voice copies: the floor), and the voices copied into 1..250 lanes that are filtered.
#[test]
#[ignore]
fn lane_cost() {
    init_table();
    let (voices, frames, blocks, length) = (1000usize, 512usize, 60usize, 40_000usize);
    let mut d = Dice(5);
    let samples: Vec<(Vec<i16>, Vec<u8>)> = (0..voices).map(|k| sample(&mut d, length, 2, 30.0 + k as f64)).collect();
    let make = |k: usize, low: bool, polyphase: i32, pitch: f64| {
        let (a, l) = &samples[k];
        let mut v = sample_voice(a, if low { Some(l) } else { None }, 2, k as u32 + 1);
        (v.loop_end, v.is_release, v.polyphase, v.last_pitch, v.last_gain) = (-1, 1, polyphase, pitch, 0.4);
        v
    };
    let target = |block: usize| 0.997 + 0.0005 * (block as f64).sin();
    let per = |t: std::time::Instant| t.elapsed().as_secs_f64() * 1e9 / (voices * blocks * frames) as f64;
    for low in [false, true] {
        let bits = if low { 24 } else { 16 };
        let mut out = vec![0.0f32; 2 * frames];
        let mut plain = |polyphase: i32, moving: bool| {
            let mut best = f64::MAX;
            for _ in 0..3 {
                let mut all: Vec<Voice> = (0..voices).map(|k| make(k, low, polyphase, if moving { 0.997 } else { 1.0 })).collect();
                let t = std::time::Instant::now();
                for block in 0..blocks {
                    out.fill(0.0);
                    let to = if moving { target(block) } else { 1.0 };
                    for v in all.iter_mut() {
                        assert!(v.mix(&mut out, 0.4, to, 1.0, 1.0, 0.0));
                    }
                }
                best = best.min(per(t));
            }
            best
        };
        let (copy, fine, finest) = (plain(2, false), plain(2, true), plain(3, true));
        println!("{bits} bit, today: wind held (all copy) {copy:.2} ns per voice and frame; wind free 32 taps {fine:.2}, 64 taps blended {finest:.2}");
        for (taps, today) in [(32usize, fine), (64, finest)] {
                for count in [1usize, 4, 16, 64, 250] {
                    let mut best = f64::MAX;
                    for _ in 0..3 {
                        let mut all: Vec<Voice> = (0..voices).map(|k| make(k, low, 2, 1.0)).collect();
                        let mut lanes: Vec<Lane> = (0..count).map(|_| Lane::new(taps)).collect();
                        for l in lanes.iter_mut() {
                            l.lane.set_pitch(0.997);
                        }
                        let each = voices / count;
                        let t = std::time::Instant::now();
                        for block in 0..blocks {
                            out.fill(0.0);
                            let to = target(block);
                            for (l, lane) in lanes.iter_mut().enumerate() {
                                let n = lane.need(frames, to);
                                let room = lane.room(n);
                                for v in all[l * each..(l + 1) * each].iter_mut() {
                                    assert!(v.mix(room, 0.4, 1.0, 1.0, 1.0, 0.0));
                                }
                                lane.give(&mut out, to);
                            }
                        }
                        best = best.min(per(t));
                    }
                    let a_lane = (best - copy) * voices as f64 / count as f64;
                    println!("{bits} bit, {taps} taps, {} lanes{}: {best:.2} ns per voice and frame ({:.1} times less than today); a lane costs {a_lane:.1} ns a frame, pays from {:.1} voices on",
                        count, "", today / best, a_lane / (today - copy));
            }
        }
    }
}
