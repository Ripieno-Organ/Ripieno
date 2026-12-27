//! How many threads mix a block: as few as keep it well in time. More of them end a block a little sooner and cost far
//! more processor: 26 Dec 2026, home PC (E3-1230 V2), about 500 voices in the real window, the mixing took 47 % of a core
//! on one thread and 107 % over four, for a block only a quarter shorter.
//! `Crew` knows only numbers, like the governor: how long the mix of a voice takes with each number of threads is learnt
//! apart for each, because the work itself grows with them. The governor goes on counting in blocks mixed by ALL the
//! threads allowed (`at_ceiling`): it never reduces the sound while a thread that could help is asleep.

/// Share of the block the mix and the rest should stay under: past it one more thread comes.
const TARGET: f64 = 0.5;
/// Fewer threads never tried, or not for long, only when they are thought to stay this far under the target: the search
/// itself must not make a late block.
const ROOM: f64 = 0.7;
/// Threads never tried yet are thought to help this much each.
const EFFICIENCY: f64 = 0.8;
/// A block still being mixed after this share of its time calls the threads left asleep (mixer.rs, `Reserve`): over the
/// target, so a block that goes as forecast never does.
pub(crate) const CALL_AT: f64 = 0.55;
/// Fewer threads only after this long without needing the ones there are: no waking and sleeping at every chord.
const DOWN_SECONDS: f64 = 0.5;
/// Blocks lighter than this teach nothing about a voice.
const MIN_WEIGHT: i32 = 32;
/// What was learnt with fewer threads than now loses its weight in some seconds (towards what a voice costs now, the least
/// it could be), so they are tried again: learnt in a loud chord only, two threads would be thought too slow for ever.
const FORGET_SECONDS: f64 = 5.0;
/// Never one alone when there are voices enough to share: 26 Dec 2026, home PC, all the six late blocks of a piece had one
/// thread and a forecast of 28-40 %: Windows slowed it down and nobody took its voices over. Over two or more, none in 7600.
const FEWEST: usize = 2;
const MOST: usize = 16;

pub(crate) struct Crew {
    /// Share of a block the mix takes for one voice with n threads, in 16-tap units; 0 = never tried.
    mix: [f64; MOST + 1],
    /// Share of a block that is not the mix (keys, reverb, limiter).
    base: f64,
    /// Threads of the last block, and the most any block has needed since `calm` began.
    now: usize,
    needed: usize,
    calm: f64,
}

impl Crew {
    pub(crate) fn new() -> Crew {
        Crew { mix: [0.0; MOST + 1], base: 0.0, now: 1, needed: 1, calm: 0.0 }
    }

    /// The mix of a voice with `n` threads: as learnt, else from the nearest number that was tried.
    fn cost(&self, n: usize) -> f64 {
        if self.mix[n] > 0.0 {
            return self.mix[n];
        }
        if let Some(m) = (1..n).rev().find(|&m| self.mix[m] > 0.0) {
            return self.mix[m] * (m as f64 / (n as f64 * EFFICIENCY)).min(1.0);
        }
        // Only more threads were tried: fewer take longer in proportion, at worst
        (n + 1..=MOST).find(|&m| self.mix[m] > 0.0).map_or(0.0, |m| self.mix[m] * m as f64 / n as f64)
    }

    /// Threads for a block of `weight` voices (`filter`: what the interpolation costs over the 16 taps), `ceiling` at most.
    /// Up at once, down slowly. Until something is known, all of them.
    pub(crate) fn choose(&mut self, weight: i32, filter: f64, ceiling: usize, block_seconds: f64) -> usize {
        let ceiling = ceiling.clamp(1, MOST);
        let load = |n: usize| self.base + weight as f64 * self.cost(n) * filter;
        let fewest = FEWEST.min(ceiling);
        let need = if ceiling == fewest {
            fewest
        } else if self.cost(fewest) <= 0.0 {
            ceiling
        } else {
            // None is enough: the fewest among those nearly as quick as the quickest
            let best = (fewest..=ceiling).map(load).fold(f64::MAX, f64::min);
            (fewest..=ceiling).find(|&n| load(n) <= if n < self.now { TARGET * ROOM } else { TARGET }).unwrap_or_else(|| (fewest..=ceiling).find(|&n| load(n) <= best * 1.05).unwrap_or(ceiling))
        };
        if need >= self.now {
            (self.now, self.needed, self.calm) = (need, 1, 0.0);
        } else {
            self.needed = self.needed.max(need);
            self.calm += block_seconds;
            if self.calm >= DOWN_SECONDS {
                (self.now, self.needed, self.calm) = (self.needed, 1, 0.0);
            }
        }
        self.now.min(ceiling)
    }

    /// After a block mixed by `n` threads: `mix` and `rest` are the shares of the block that went into the voices and into
    /// everything else.
    pub(crate) fn learn(&mut self, n: usize, weight: i32, filter: f64, mix: f64, rest: f64, block_seconds: f64) {
        let alpha = 1.0 - (-block_seconds / 0.5).exp();
        self.base += (rest.clamp(0.0, 0.5) - self.base) * alpha;
        if weight < MIN_WEIGHT || !(1..=MOST).contains(&n) || !mix.is_finite() {
            return;
        }
        let one = mix / weight as f64 / filter;
        let known = self.mix[n];
        // A block far longer than its voices explain was stopped by the system: it says little of them
        self.mix[n] = if known <= 0.0 { one } else { known + (one.min(known * 2.0) - known) * alpha };
        let (least, forget) = (self.mix[n], 1.0 - (-block_seconds / FORGET_SECONDS).exp());
        for old in self.mix[1..n].iter_mut().filter(|c| **c > least) {
            *old += (least - *old) * forget;
        }
    }

    /// A block came late with fewer threads than allowed: all of them from the next one, for a while.
    pub(crate) fn late(&mut self, ceiling: usize) {
        (self.now, self.needed, self.calm) = (ceiling.clamp(1, MOST), 1, 0.0);
    }

    /// What the mix that took `mix` with `n` threads would have taken with all of them: what the governor is told.
    pub(crate) fn at_ceiling(&self, n: usize, ceiling: usize, mix: f64) -> f64 {
        let (n, ceiling) = (n.clamp(1, MOST), ceiling.clamp(1, MOST));
        let (now, all) = (self.cost(n), self.cost(ceiling));
        if n >= ceiling || now <= 0.0 { mix } else { mix * (all / now).min(1.0) }
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    const BLOCK: f64 = 0.01;

    /// A made-up PC: a voice takes 0.001 of a block on one thread, and more threads help less than they should.
    fn mix(weight: i32, n: usize) -> f64 {
        weight as f64 * 0.001 / [0.0, 1.0, 1.4, 1.6, 1.7][n]
    }
    fn play(c: &mut Crew, weight: i32, blocks: usize) -> usize {
        let mut n = 0;
        for _ in 0..blocks {
            n = c.choose(weight, 1.0, 4, BLOCK);
            c.learn(n, weight, 1.0, mix(weight, n), 0.02, BLOCK);
        }
        n
    }

    #[test]
    fn as_few_as_the_block_needs() {
        let mut c = Crew::new();
        assert_eq!(c.choose(200, 1.0, 4, BLOCK), 4, "nothing known: all of them");
        assert_eq!(play(&mut Crew::new(), 40, 1), 4);
        assert_eq!(play(&mut c, 100, 200), 2, "never one alone");
        assert_eq!(play(&mut c, 400, 200), 2);
        assert_eq!(play(&mut c, 750, 200), 3);
        assert_eq!(play(&mut c, 1500, 200), 4, "never enough: the quickest");
    }

    #[test]
    fn up_at_once_and_down_after_a_while() {
        let mut c = Crew::new();
        play(&mut c, 100, 300);
        assert!(play(&mut c, 1500, 1) >= 3, "the very block that needs them");
        assert!(play(&mut c, 200, 40) >= 3, "0.4 s later they are still there");
        assert_eq!(play(&mut c, 100, 100), 2);
    }

    #[test]
    fn a_late_block_brings_them_all_and_the_ceiling_is_obeyed() {
        let mut c = Crew::new();
        play(&mut c, 200, 300);
        c.late(4);
        assert_eq!(c.choose(200, 1.0, 4, BLOCK), 4);
        assert_eq!(c.choose(5000, 1.0, 1, BLOCK), 1);
    }

    #[test]
    fn the_governor_hears_of_the_block_all_the_threads_would_make() {
        let mut c = Crew::new();
        play(&mut c, 100, 300); // light enough for every number of threads to be tried
        play(&mut c, 300, 300);
        play(&mut c, 1500, 300);
        play(&mut c, 200, 300); // tried again: what they cost was half forgotten
        let told = c.at_ceiling(2, 4, mix(300, 2));
        assert!((told - mix(300, 4)).abs() < 0.02, "{told}");
        assert_eq!(c.at_ceiling(4, 4, 0.5), 0.5);
    }
}
