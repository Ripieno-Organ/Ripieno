//! Simulated stereo for mono samples, second kind (21 Nov 2026, heard on WAVs first: `RipienoSintesi stereosim`).
//! The pipes stand in a few places from left to right. The voices of a place are mixed into its own lane, each side
//! already at its level; here each side of each place gets the direct sound (late on the side away from the pipes) and
//! a long, thin tail of its own, so every harmonic of a held note comes out with its own level on the two sides.
//! A fixed cost whatever the voices: a place nobody plays in costs nothing.
//! The taps come from the control side (StereoPlaces in C#), which also sets each pipe's level from them.

/// The longest block a line takes in one go (the engine's lanes are no longer than this).
const ROOM: usize = 16384;
/// The A/B switch glides to the plain sound over this many milliseconds.
const BYPASS_MS: usize = 20;

struct Line {
    /// The last `history` frames fed, then room for the block: taps read a straight slice.
    buffer: Vec<f32>,
    at: usize,
    /// Frames of silence fed in a row; past the history the line is skipped.
    quiet: usize,
    stale: bool,
    late: usize,
    taps: Vec<(usize, f32)>,
}

pub struct Places {
    count: usize,
    history: usize,
    /// By (fed lane or not, place, side).
    lines: Vec<Line>,
    sum: Vec<f32>,
    bypass: f32,
}

impl Places {
    /// `late`: frames the direct sound waits, by place and side. `counts`: taps of each place and side, in the same
    /// order; `delays` (frames) and `gains` hold them one after the other.
    pub fn new(count: usize, late: &[i32], counts: &[i32], delays: &[i32], gains: &[f32]) -> Option<Places> {
        if count == 0 || late.len() != 2 * count || counts.len() != 2 * count || delays.len() != gains.len() {
            return None;
        }
        if counts.iter().map(|c| (*c).max(0) as usize).sum::<usize>() != delays.len() || late.iter().chain(delays).any(|d| *d < 0) {
            return None;
        }
        let history = late.iter().chain(delays).map(|d| *d as usize).max().unwrap_or(0) + 1;
        let mut lines = Vec::with_capacity(4 * count);
        for _fed in 0..2 {
            let mut first = 0;
            for k in 0..2 * count {
                let n = counts[k] as usize;
                let taps = (first..first + n).map(|i| (delays[i] as usize, gains[i])).collect();
                first += n;
                lines.push(Line { buffer: vec![0.0; history + 2 * ROOM], at: history, quiet: usize::MAX / 2, stale: false, late: late[k] as usize, taps });
            }
        }
        Some(Places { count, history, lines, sum: vec![0.0; ROOM], bypass: 0.0 })
    }

    pub fn count(&self) -> usize {
        self.count
    }

    /// Where the A/B switch will be after a block of `frames`: 0 = the places, 1 = the lanes as they are.
    pub fn glide(&mut self, bypass: bool, frames: usize, rate: i32) -> (f32, f32) {
        let step = frames as f32 / (BYPASS_MS * rate.max(1) as usize / 1000).max(1) as f32;
        let from = self.bypass;
        self.bypass = if bypass { (from + step).min(1.0) } else { (from - step).max(0.0) };
        (from, self.bypass)
    }

    /// The lane of one place (interleaved stereo) added into `out`. `fed`: the lane that goes on to the simulated
    /// microphones, which has lines of its own. `bypass`: the switch at the start and at the end of the block.
    pub fn process(&mut self, fed: bool, place: usize, lane: &[f32], out: &mut [f32], bypass: (f32, f32)) {
        let frames = lane.len() / 2;
        if place >= self.count || frames == 0 || frames > ROOM || out.len() < lane.len() {
            return;
        }
        for side in 0..2 {
            let line = &mut self.lines[(fed as usize * self.count + place) * 2 + side];
            if lane.iter().skip(side).step_by(2).all(|x| *x == 0.0) {
                // Silent for longer than the longest tap: nothing can come out any more
                if line.quiet >= self.history {
                    line.stale = true;
                    continue;
                }
                line.quiet = line.quiet.saturating_add(frames);
            } else {
                line.quiet = 0;
            }
            if line.stale {
                line.buffer.fill(0.0);
                line.at = self.history;
                line.stale = false;
            }
            if line.at + frames > line.buffer.len() {
                let at = line.at;
                line.buffer.copy_within(at - self.history..at, 0);
                line.at = self.history;
            }
            let at = line.at;
            for (to, from) in line.buffer[at..at + frames].iter_mut().zip(lane.iter().skip(side).step_by(2)) {
                *to = *from;
            }
            let sum = &mut self.sum[..frames];
            sum.copy_from_slice(&line.buffer[at - line.late..at - line.late + frames]);
            for (delay, gain) in line.taps.iter() {
                let from = &line.buffer[at - delay..at - delay + frames];
                for (s, x) in sum.iter_mut().zip(from) {
                    *s += gain * x;
                }
            }
            line.at += frames;
            if bypass == (0.0, 0.0) {
                for (o, s) in out.iter_mut().skip(side).step_by(2).zip(sum.iter()) {
                    *o += *s;
                }
            } else {
                let step = (bypass.1 - bypass.0) / frames as f32;
                let mut plain = bypass.0;
                for ((o, s), x) in out.iter_mut().skip(side).step_by(2).zip(sum.iter()).zip(lane.iter().skip(side).step_by(2)) {
                    plain += step;
                    *o += *s + (*x - *s) * plain;
                }
            }
        }
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    fn two() -> Places {
        // Place 0: left late by 2, a tap at 5 on the left; place 1: nothing but the direct sound
        Places::new(2, &[2, 0, 0, 0], &[1, 0, 0, 0], &[5], &[0.5]).unwrap()
    }

    #[test]
    fn a_click_comes_out_late_and_with_its_tail() {
        let mut p = two();
        let mut lane = vec![0.0f32; 32];
        lane[0] = 1.0;
        lane[1] = 1.0;
        let mut out = vec![0.0f32; 32];
        p.process(false, 0, &lane, &mut out, (0.0, 0.0));
        let left: Vec<f32> = out.iter().step_by(2).copied().collect();
        let right: Vec<f32> = out.iter().skip(1).step_by(2).copied().collect();
        assert_eq!(left[2], 1.0);
        assert_eq!(left[5], 0.5);
        assert_eq!(left.iter().filter(|x| **x != 0.0).count(), 2);
        assert_eq!(right[0], 1.0);
        assert_eq!(right.iter().filter(|x| **x != 0.0).count(), 1);
    }

    #[test]
    fn the_tail_goes_on_over_the_blocks_and_after_a_silence() {
        let mut p = two();
        let mut lane = vec![0.0f32; 8];
        lane[6] = 1.0; // frame 3, left
        let mut out = vec![0.0f32; 8];
        p.process(false, 0, &lane, &mut out, (0.0, 0.0));
        let mut next = vec![0.0f32; 8];
        p.process(false, 0, &[0.0; 8], &mut next, (0.0, 0.0));
        assert_eq!(next[2], 1.0); // frame 5 = 3 + 2
        let mut third = vec![0.0f32; 8];
        p.process(false, 0, &[0.0; 8], &mut third, (0.0, 0.0));
        assert_eq!(third[0], 0.5); // frame 8 = 3 + 5
        // A long silence, then the line starts clean
        for _ in 0..4 {
            p.process(false, 0, &[0.0; 8], &mut third, (0.0, 0.0));
        }
        let mut again = vec![0.0f32; 8];
        p.process(false, 0, &lane, &mut again, (0.0, 0.0));
        assert!(again.iter().all(|x| *x == 0.0)); // frame 3 + 2 falls in the next block
    }

    #[test]
    fn the_switch_gives_the_lane_as_it_is() {
        let mut p = two();
        let lane: Vec<f32> = (0..16).map(|i| i as f32).collect();
        let mut out = vec![0.0f32; 16];
        p.process(true, 0, &lane, &mut out, (1.0, 1.0));
        assert_eq!(out, lane);
    }
}
