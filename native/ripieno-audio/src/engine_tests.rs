//! The whole engine on fixed plans: sample voices must render bit for bit as before a change (the number below was
//! taken from the engine of 1c516be, ABI 12), and a synthetic voice must sound through it as `SynthVoice` alone.

use crate::engine::Engine;
use crate::keys::KeySettings;
use crate::places::Places;
use crate::synth::{PipeTable, SynthVoice};
use crate::voice::Voice;
use crate::{FINE_TAPS, FINEST_PHASES, FINEST_TAPS, PHASES, TAPS};

/// Any polyphase table will do for the checks, as long as it is always the same: a Hann-windowed sinc.
fn hann_table(taps: usize) -> Vec<f32> {
    hann_rows(taps, PHASES, PHASES)
}

/// `rows` rows of it, `phases` to a frame.
fn hann_rows(taps: usize, phases: usize, rows: usize) -> Vec<f32> {
    let mut coefs = vec![0f32; rows * taps];
    for p in 0..rows {
        let frac = p as f64 / phases as f64;
        for k in 0..taps {
            let x = k as f64 - (taps / 2 - 1) as f64 - frac;
            let sinc = if x.abs() < 1e-9 { 1.0 } else { (std::f64::consts::PI * x).sin() / (std::f64::consts::PI * x) };
            let w = 0.5 + 0.5 * (std::f64::consts::PI * x / (taps / 2) as f64).cos();
            coefs[p * taps + k] = (sinc * w) as f32;
        }
    }
    coefs
}

pub(crate) fn init_table() {
    let (coefs, fine) = (hann_table(TAPS), hann_table(FINE_TAPS));
    unsafe { crate::ripieno_audio_init(coefs.as_ptr(), coefs.len() as i32, fine.as_ptr(), fine.len() as i32) };
    let finest = hann_rows(FINEST_TAPS, FINEST_PHASES, FINEST_PHASES + 1);
    assert_eq!(unsafe { crate::ripieno_audio_finest(finest.as_ptr(), finest.len() as i32) }, 1);
}

/// The fine filter on every path (mono, stereo, 16 and 24 bit, the edges and a loop's wrap): a sine a quarter tone
/// sharp must come out a sine, as with the 16 taps, and the two must agree where both are clean.
#[test]
fn fine_filter_plays_what_the_normal_one_plays() {
    init_table();
    let frames = 4000usize;
    for channels in [1usize, 2] {
        for fine_bits in [false, true] {
            // 67 whole periods in the loop's 2000 frames: the wrap is seamless
            let w = std::f64::consts::TAU * 67.0 / 2000.0;
            let data: Vec<i16> = (0..frames * channels).map(|k| (((k / channels) as f64 * w).sin() * 12000.0) as i16).collect();
            let low = vec![0u8; frames * channels];
            let render = |polyphase: i32| {
                let mut v = Voice::empty();
                v.data = data.as_ptr();
                v.low = if fine_bits { low.as_ptr() } else { std::ptr::null() };
                v.channels = channels as i32;
                v.loop_start = 1000;
                v.loop_end = 2999;
                v.end = frames as i32;
                v.read_end = frames as i32;
                v.ext_start = -1;
                v.hold_low = -1.0;
                v.step = 1.0293;
                v.last_pitch = 1.0;
                v.direction = 1;
                v.polyphase = polyphase;
                v.last_gain = 1.0;
                v.fade = 1.0;
                v.decay = 1.0;
                v.demand_gain = 1.0;
                v.last_pan_l = f32::NAN;
                v.last_shade = f32::NAN;
                let mut out = vec![0f32; 2 * 6000];
                assert!(v.mix(&mut out, 1.0, 1.0, 1.0, 1.0, 0.0));
                out
            };
            let (normal, fine, finest) = (render(1), render(2), render(3));
            let worst = normal.iter().zip(&fine).skip(64).map(|(a, b)| (a - b).abs()).fold(0f32, f32::max);
            assert!(worst < 0.01,"channels {channels}, 24 bit {fine_bits}: fine differs from normal by {worst}");
            // The finest (64 taps, rows blended) on the same paths: the same sine, and not the fine one's own numbers
            let worst = fine.iter().zip(&finest).skip(64).map(|(a, b)| (a - b).abs()).fold(0f32, f32::max);
            assert!(worst < 0.01,"channels {channels}, 24 bit {fine_bits}: finest differs from fine by {worst}");
            assert!(fine != finest);
            assert!(fine.iter().any(|s| s.abs() > 0.3));
        }
    }
}

pub(crate) struct Dice(pub(crate) u64);
impl Dice {
    pub(crate) fn next(&mut self) -> u32 {
        self.0 = self.0.wrapping_mul(6364136223846793005).wrapping_add(1442695040888963407);
        (self.0 >> 33) as u32
    }
    pub(crate) fn unit(&mut self) -> f32 {
        self.next() as f32 / (1u64 << 31) as f32
    }
}

/// A sample: a few partials plus noise, `frames` frames of `channels` channels, with the low bits of 24-bit material.
pub(crate) fn sample(d: &mut Dice, frames: usize, channels: usize, period: f64) -> (Vec<i16>, Vec<u8>) {
    let mut data = Vec::with_capacity(frames * channels);
    let mut low = Vec::with_capacity(frames * channels);
    for n in 0..frames {
        for c in 0..channels {
            let t = n as f64 / period + c as f64 * 0.3;
            let v = 9000.0 * (std::f64::consts::TAU * t).sin() + 3000.0 * (std::f64::consts::TAU * 3.0 * t).sin() + (d.unit() as f64 - 0.5) * 800.0;
            data.push(v as i16);
            low.push((d.next() & 0xFF) as u8);
        }
    }
    (data, low)
}

pub(crate) fn sample_voice(data: &[i16], low: Option<&[u8]>, channels: i32, generation: u32) -> Voice {
    let frames = data.len() as i32 / channels;
    let mut v = Voice::empty();
    v.data = data.as_ptr();
    v.low = low.map_or(std::ptr::null(), |l| l.as_ptr());
    v.channels = channels;
    v.pos = 20.0;
    v.step = 1.0;
    v.last_pitch = 1.0;
    v.loop_start = frames / 4;
    v.loop_end = frames - 40;
    v.end = frames;
    v.read_end = frames;
    v.ext_start = -1;
    v.polyphase = 1;
    v.direction = 1;
    v.last_gain = 0.5;
    v.fade = 1.0;
    v.decay = 1.0;
    v.last_pan_l = f32::NAN;
    v.last_pan_r = f32::NAN;
    v.last_shade = f32::NAN;
    v.ext_gain = 1.0;
    v.hold_low = -1.0;
    v.demand_gain = 1.0;
    v.last_peak = f32::MAX;
    v.shade_coefficient = 0.2;
    v.sample_rate = 48000;
    v.generation = generation;
    v
}

/// One byte that says «this pipe feeds the simulated microphones»: a plan that names it mixes two lanes.
static FEED: [u8; 1] = [1];

fn hash(out: &[f32], h: &mut u64) {
    for v in out {
        for b in v.to_bits().to_le_bytes() {
            *h ^= b as u64;
            *h = h.wrapping_mul(0x100_0000_01b3);
        }
    }
}

/// Mono and stereo, 16 and 24 bit, 16 taps and Hermite, loops, a release that dies, a fade-in, the swell box, pans,
/// the second lane and the places of the simulated stereo; blocks of two sizes, plans changing the targets.
fn render_sample_plans() -> u64 {
    init_table();
    let mut d = Dice(3);
    let samples: Vec<(Vec<i16>, Vec<u8>, i32)> = (0..12)
        .map(|k| {
            let channels = if k % 3 == 2 { 2 } else { 1 };
            let (data, low) = sample(&mut d, 3000 + 517 * k, channels, 37.0 + 11.0 * k as f64);
            (data, low, channels as i32)
        })
        .collect();
    let places = Places::new(2, &[3, 0, 0, 5], &[1, 2, 0, 1], &[40, 7, 90, 33], &[0.3, -0.2, 0.25, 0.1]).unwrap();
    let places = Box::into_raw(Box::new(places));
    let engine = Engine::new(32);
    let mut h = 0xcbf2_9ce4_8422_2325u64;
    let mut out = vec![0f32; 2 * 256];
    for round in 0..24usize {
        plan(&engine, round as u64 + 1, 1, if round >= 8 { places } else { std::ptr::null_mut() }, true);
        for (k, (data, low, channels)) in samples.iter().enumerate() {
            // Voices come and go: slot k is new at round k/2, its generation raised every 9 rounds
            if round < k / 2 {
                continue;
            }
            let generation = 1 + (round / 9) as u32;
            let mut v = sample_voice(data, if k % 2 == 0 { Some(low) } else { None }, *channels, generation);
            v.polyphase = (k % 4 != 3) as i32;
            if k == 5 {
                v.loop_end = -1; // a release, extended past its end
                v.is_release = 1;
                v.ext_start = -1;
                v.decay_delta = -1.0 / 6000.0;
            }
            if k == 6 {
                v.fade = 0.0;
                v.fade_delta = 1.0 / 700.0;
            }
            if k == 7 {
                v.smooth_loop = 1;
                v.loop_crossfade = 64;
            }
            let shade = if k % 3 == 0 { 0.1 * (round % 5) as f32 } else { 0.0 };
            let pan = (0.4 + 0.05 * k as f32, 0.9 - 0.03 * (k + round) as f32);
            let lane = (k % 2) as i32 + if round >= 8 { 2 * (k % 3) as i32 } else { 0 };
            let pitch = 1.0 + 0.002 * ((round + k) % 7) as f64;
            engine.test_voice(k, v, [0.3 + 0.02 * ((round * k) % 9) as f32, pan.0, pan.1, shade], pitch, lane);
        }
        let frames = if round % 2 == 0 { 256 } else { 100 };
        engine.block(&mut out[..2 * frames]);
        hash(&out[..2 * frames], &mut h);
        assert!(out[..2 * frames].iter().any(|v| v.abs() > 0.01), "round {round} is silent");
    }
    drop(engine);
    drop(unsafe { Box::from_raw(places) });
    h
}

#[test]
fn sample_voices_render_as_before() {
    let h = render_sample_plans();
    println!("impronta dei campioni: {h:#018x}");
    assert_eq!(h, SAMPLES_BEFORE, "sample voices no longer render bit for bit as before");
}

/// `render_sample_plans` on the engine of 1c516be (ABI 12), before the synthetic voice.
const SAMPLES_BEFORE: u64 = 0xc971_7e84_8c87_299d;

/// Every kind of voice in stretches against the same one frame by frame: the bits of the sound and the state left behind.
#[test]
fn stretches_play_the_same_bits_as_frame_by_frame() {
    init_table();
    // SAFETY: a plain C structure read as the bytes it is made of
    let bytes = |v: &Voice| unsafe { std::slice::from_raw_parts(v as *const Voice as *const u8, size_of::<Voice>()).to_vec() };
    // Twice: with this processor's own lanes, then with the plain ones every other processor plays (a phone)
    for plain in [false, true] {
    crate::stretch::PLAIN.store(plain, std::sync::atomic::Ordering::Relaxed);
    let mut d = Dice(11);
    let (mut held, mut late) = (0, 0);
    for ch in [1usize, 2] {
        for case in 0..600usize {
            let (a, l) = sample(&mut d, 2500 + 37 * (case % 50), ch, 21.0 + case as f64);
            let mut v = sample_voice(&a, if case % 2 == 0 { Some(&l) } else { None }, ch as i32, 1);
            // One in five with the finest filter, whose rows are blended for every frame
            v.polyphase = if case % 5 == 4 { 3 } else { (case % 3) as i32 };
            v.pos = (d.next() % 900) as f64 + 0.37;
            v.step = 0.3 + 1.9 * d.unit() as f64;
            // One voice in three plays its sample frame for frame while the pitch stands still (`whole`): copied
            let frame_for_frame = case % 3 == 1;
            if frame_for_frame {
                v.pos = v.pos.floor();
                v.step = 1.0;
                v.last_pitch = 1.0;
            }
            match case % 7 {
                0 => { v.smooth_loop = 1; v.loop_crossfade = 100; }
                1 => { v.loop_end = -1; v.is_release = 1; v.decay_delta = -1.0 / 3000.0; }
                2 => { v.fade = 0.0; v.fade_delta = 1.0 / 700.0; }
                3 => { v.fade_delta = -1.0 / 900.0; }
                4 => { v.loop_end = -1; v.is_release = 1; v.ext_start = 1200; v.ext_decay = 0.0004; }
                5 => { v.pending = 1; v.read_end = 1900; v.loop_end = -1; v.is_release = (case % 2) as i32; }
                // A note held on its start: read back and forth over 0.15 s of a sample at 4000 Hz, until the rest comes
                _ => { v.pending = 1; v.read_end = 1900; v.sample_rate = 4000; }
            }
            let mut o = v;
            for b in 0..14 {
                let n = [512, 100, 256, 7, 480][(b + case) % 5];
                let (mut x, mut y) = (vec![0.01f32; 2 * n], vec![0.01f32; 2 * n]);
                let (g, mut p, s) = (0.4 + 0.1 * d.unit(), 0.98 + 0.04 * d.unit() as f64, if case % 4 == 0 { 0.5 * d.unit() } else { 0.0 });
                // ...until the wind moves it, from the ninth block on: from there it is worked out like any other
                if frame_for_frame && b < 8 { p = 1.0; }
                let (r1, r2) = (v.mix(&mut x, g, p, 0.7, 0.8, s), o.mix_as::<false>(&mut y, g, p, 0.7, 0.8, s));
                assert_eq!(r1, r2, "channels {ch}, case {case}, block {b}: the end");
                for k in 0..2 * n {
                    assert_eq!(x[k].to_bits(), y[k].to_bits(), "channels {ch}, case {case}, block {b}, sample {k}: {} {}", x[k], y[k]);
                }
                // The whole state, byte by byte (no padding in it): position, fades, peaks, envelope, shade, counters of what came late
                assert!(bytes(&v) == bytes(&o), "channels {ch}, case {case}, block {b}: the state left behind");
                if v.pending == 1 && b == 7 { v.pending = 0; o.pending = 0; v.read_end = v.end; o.read_end = v.end; }
                if !r1 { break; }
            }
            held += v.held_frames;
            late += v.missed_frames + v.cut_releases as i64;
        }
    }
    assert!(held > 0 && late > 0, "the cases of a sample that comes late were not met: held {held}, late {late}");
    }
    crate::stretch::PLAIN.store(false, std::sync::atomic::Ordering::Relaxed);
}

/// What the plain lanes (a phone's) give against one frame at a time, which is what a phone played until 29 Dec 2026:
/// `cargo test --release cost_on_the_plain_lanes -- --ignored --nocapture --test-threads 1`. On an x86 PC it only says
/// the order of the gain; the phone's own figure is to be read there.
#[test]
#[ignore]
fn cost_on_the_plain_lanes() {
    init_table();
    let (voices, frames, blocks, length) = (1000usize, 512usize, 40usize, 40_000usize);
    let mut d = Dice(5);
    let samples: Vec<(Vec<i16>, Vec<u8>)> = (0..voices).map(|k| sample(&mut d, length, 2, 30.0 + k as f64)).collect();
    for (name, step, decay, polyphase) in [("copied, level still", 1.0, 0.0f32, 2), ("copied, decay moving", 1.0, -1e-7, 2), ("4 points", 1.0003, 0.0, 0), ("16 taps", 1.0003, 0.0, 1), ("32 taps", 1.0003, 0.0, 2)] {
        let mut best = [f64::MAX; 3];
        for _ in 0..3 {
            for (way, slot) in [(0, 0usize), (1, 1), (2, 2)] {
                crate::stretch::PLAIN.store(way == 1, std::sync::atomic::Ordering::Relaxed);
                let mut all: Vec<Voice> = (0..voices).map(|k| {
                    let (a, l) = &samples[k];
                    let mut v = sample_voice(a, Some(l), 2, k as u32 + 1);
                    (v.loop_end, v.is_release, v.polyphase, v.step, v.decay_delta, v.last_gain) = (-1, 1, polyphase, step, decay, 0.4);
                    v
                }).collect();
                let mut out = vec![0.0f32; 2 * frames];
                let t = std::time::Instant::now();
                for _ in 0..blocks {
                    out.fill(0.0);
                    for v in all.iter_mut() {
                        let alive = if way == 2 { v.mix_as::<false>(&mut out, 0.4, 1.0, 1.0, 1.0, 0.0) } else { v.mix(&mut out, 0.4, 1.0, 1.0, 1.0, 0.0) };
                        assert!(alive);
                    }
                }
                best[slot] = best[slot].min(t.elapsed().as_secs_f64() * 1e9 / (voices * blocks * frames) as f64);
            }
        }
        crate::stretch::PLAIN.store(false, std::sync::atomic::Ordering::Relaxed);
        println!("24 bit, {name}: this processor's lanes {:.2} ns, the plain lanes {:.2}, one frame at a time {:.2}", best[0], best[1], best[2]);
    }
}

/// A sample played at its own pitch with the wind still sounds its frames as they are, whatever filter was asked for:
/// nothing is worked out. One frame off a whole position, or a pitch that moves, and the filter is back.
#[test]
fn a_voice_on_its_own_frames_plays_them_as_they_are() {
    init_table();
    let mut d = Dice(5);
    for low in [false, true] {
        for polyphase in 0..4 {
            let (a, l) = sample(&mut d, 3000, 2, 33.0);
            let mut v = sample_voice(&a, low.then_some(&l[..]), 2, 1);
            v.polyphase = polyphase;
            let mut x = vec![0.0f32; 2 * 512];
            assert!(v.mix(&mut x, 0.5, 1.0, 1.0, 1.0, 0.0));
            assert_eq!(v.pos, 20.0 + 512.0);
            for f in 0..512 {
                for c in 0..2 {
                    let at = 2 * (20 + f) + c;
                    let frame = a[at] as f32 + if low { l[at] as f32 / 256.0 } else { 0.0 };
                    assert_eq!(x[2 * f + c].to_bits(), (frame * (0.5 / 32768.0)).to_bits(), "low {low}, filter {polyphase}, frame {f}, channel {c}");
                }
            }
            // Half a frame off: every value is worked out from its neighbours again
            let mut off = sample_voice(&a, low.then_some(&l[..]), 2, 1);
            off.polyphase = polyphase;
            off.pos = 20.5;
            let mut y = vec![0.0f32; 2 * 512];
            assert!(off.mix(&mut y, 0.5, 1.0, 1.0, 1.0, 0.0));
            assert!(x.iter().zip(&y).filter(|(p, q)| p != q).count() > 900);
        }
    }
}

/// A voice playing a synthetic pipe, put in slot `slot`.
#[allow(clippy::too_many_arguments)]
fn synth_voice(engine: &Engine, slot: usize, lane: i32, gain: f32, pan: (f32, f32), shade: (f32, f32), key_up: bool, generation: u32, synth: *mut SynthVoice, table: &PipeTable) {
    let mut v = Voice::empty();
    v.synth = synth;
    v.synth_table = table;
    v.channels = table.channels as i32;
    v.step = 1.0;
    v.last_pitch = 1.0;
    v.last_gain = gain;
    v.fade = 1.0;
    v.decay = 1.0;
    v.last_pan_l = f32::NAN;
    v.last_pan_r = f32::NAN;
    v.last_shade = f32::NAN;
    v.key_up = key_up as i32;
    v.generation = generation;
    v.shade_coefficient = shade.1;
    engine.test_voice(slot, v, [gain, pan.0, pan.1, shade.0], 1.0, lane);
}

/// Commits a plan that lists no voice (one thread unless `threads`), places optional; `two_lanes`: the second lane
/// is mixed apart.
fn plan(engine: &Engine, seq: u64, threads: i32, places: *mut Places, two_lanes: bool) {
    let (header, _) = engine.begin_plan();
    let header = unsafe { &mut *header };
    *header = unsafe { std::mem::zeroed() };
    header.keys = KeySettings::none();
    header.seq = seq;
    header.threads = threads;
    header.places = places;
    if two_lanes || !places.is_null() {
        header.feed = FEED.as_ptr();
        header.feed_len = 1;
    }
    engine.commit_plan();
}

/// The tables to play: a made-up stereo pipe, and the real ones of RIPIENO_SYNTH_CHECK when it is set.
fn tables() -> Vec<(String, PipeTable)> {
    let mut all = vec![("inventata".to_string(), crate::synth::tests::made_up(2, 21))];
    if let Ok(folder) = std::env::var("RIPIENO_SYNTH_CHECK") {
        let mut files: Vec<_> = std::fs::read_dir(&folder).unwrap().map(|e| e.unwrap().path()).filter(|p| p.extension().is_some_and(|e| e == "tavola")).collect();
        files.sort();
        for f in files {
            all.push((f.file_stem().unwrap().to_string_lossy().into_owned(), PipeTable::parse(&std::fs::read(&f).unwrap()).unwrap()));
        }
    }
    all
}

/// One synthetic pipe through the whole engine (plan, mixer, lanes, tilt, reverb, limiter) is the very sound of
/// `SynthVoice` alone times its gain, bit for bit: held, let go in the same voice, died away. The peaks the governor
/// reads are there.
#[test]
fn a_synthetic_pipe_sounds_through_the_engine_as_alone() {
    init_table();
    const BLOCK: usize = 256;
    const GAIN: f32 = 0.25;
    for (name, t) in tables() {
        let held_blocks = 48000 / BLOCK;
        let total = held_blocks + t.release_frames() / BLOCK + 4;
        // Alone
        let mut alone = SynthVoice::new(&t);
        alone.start(&t, false);
        let mut want = vec![0f32; 2 * BLOCK * total];
        let mut part = vec![0f32; t.channels * BLOCK];
        for b in 0..total {
            if b == held_blocks {
                alone.release();
            }
            part.fill(0.0);
            alone.render(&t, &mut part, 1.0);
            for f in 0..BLOCK {
                let (l, r) = if t.channels == 1 { (part[f], part[f]) } else { (part[2 * f], part[2 * f + 1]) };
                want[2 * (b * BLOCK + f)] = l * GAIN;
                want[2 * (b * BLOCK + f) + 1] = r * GAIN;
            }
        }
        // Through the engine: the key goes up with a plan at the same block
        let engine = Engine::new(4);
        let synth = Box::into_raw(Box::new(SynthVoice::new(&t)));
        let mut got = vec![0f32; 2 * BLOCK * total];
        let mut published = crate::engine::Published::default();
        let (mut states, mut alive) = (vec![Voice::empty(); 4], vec![0i32; 4]);
        let mut peak_seen = 0f32;
        for b in 0..total {
            if b == 0 || b == held_blocks {
                plan(&engine, b as u64 + 1, 1, std::ptr::null_mut(), false);
                synth_voice(&engine, 0, 0, GAIN, (1.0, 1.0), (0.0, 0.0), b == held_blocks, 1, synth, &t);
            }
            engine.block(&mut got[2 * BLOCK * b..2 * BLOCK * (b + 1)]);
            assert!(engine.read(&mut published, Some((&mut states, &mut alive))));
            if b < held_blocks {
                assert_eq!(alive[0], 1, "{name}: died while held");
            }
            peak_seen = peak_seen.max(states[0].last_peak);
        }
        let differing = want.iter().zip(&got).filter(|(a, b)| a.to_bits() != b.to_bits()).count();
        println!("tavola {name}: {} campioni, {differing} diversi, picco pubblicato {peak_seen:.4}, inviluppo {:.5}", want.len(), states[0].envelope);
        assert_eq!(differing, 0, "{name}: the engine does not play the pipe as it sounds alone");
        assert_eq!(alive[0], 0, "{name}: still alive after its release");
        let loudest = want.iter().fold(0f32, |p, v| p.max(v.abs()));
        assert!(peak_seen > 0.5 * loudest && peak_seen <= loudest * 1.0001, "{name}: peak {peak_seen} against {loudest}");
        assert!(states[0].life_peak >= peak_seen);
        // Its note over, the state is handed back: with no pipe to go back to, to the control side, which frees it
        assert_eq!(published.active, 0, "{name}: no voice sounds any more");
        assert_eq!(engine.back().spare.pop().map(|s| s.0), Some(synth), "{name}: the state was not handed back");
        assert!(engine.back().spare.pop().is_none());
        drop(unsafe { Box::from_raw(synth) });
        drop(engine);
    }
}

/// A mono pipe is panned as a mono sample; a synthetic voice named with a place of the simulated stereo plays as
/// without places (it has its own stereo); the swell box darkens it.
#[test]
fn a_synthetic_pipe_takes_pan_and_box_and_no_place() {
    init_table();
    let t = crate::synth::tests::made_up(1, 15);
    let places = Box::into_raw(Box::new(Places::new(2, &[3, 0, 0, 5], &[1, 2, 0, 1], &[40, 7, 90, 33], &[0.3, -0.2, 0.25, 0.1]).unwrap()));
    let run = |lane: i32, places: *mut Places, shade: f32| -> Vec<f32> {
        let engine = Engine::new(2);
        let synth = Box::into_raw(Box::new(SynthVoice::new(&t)));
        plan(&engine, 1, 1, places, false);
        synth_voice(&engine, 0, lane, 0.5, (0.3, 0.8), (shade, 0.05), false, 1, synth, &t);
        let mut out = vec![0f32; 2 * 256 * 40];
        for block in out.chunks_mut(512) {
            engine.block(block);
        }
        drop(engine); // (the sounding state is the engine's since its voice took it: freed with it)
        out
    };
    let plain = run(0, std::ptr::null_mut(), 0.0);
    assert_eq!(run(2, places, 0.0), plain, "a place changed the synthetic voice");
    let (l, r): (f32, f32) = (plain.iter().step_by(2).map(|v| v.abs()).sum(), plain.iter().skip(1).step_by(2).map(|v| v.abs()).sum());
    assert!(((l / r) - 0.3 / 0.8).abs() < 1e-4, "pan {l} / {r}");
    let shut = run(0, std::ptr::null_mut(), 0.9);
    let energy = |s: &[f32]| s.iter().map(|v| (*v as f64).powi(2)).sum::<f64>();
    assert!(energy(&shut) < 0.9 * energy(&plain), "the box did not darken the pipe");
    drop(unsafe { Box::from_raw(places) });
}

/// Many synthetic voices over the mixer's threads (each renders on its own thread's stack) sum to what they make
/// alone, as far as the order of the sums allows.
#[test]
fn many_synthetic_pipes_over_the_threads() {
    init_table();
    let t = crate::synth::tests::made_up(2, 9);
    const VOICES: usize = 64;
    let engine = Engine::new(VOICES);
    let voices: Vec<*mut SynthVoice> = (0..VOICES).map(|_| Box::into_raw(Box::new(SynthVoice::new(&t)))).collect();
    plan(&engine, 1, 0, std::ptr::null_mut(), false);
    for (k, v) in voices.iter().enumerate() {
        synth_voice(&engine, k, 0, 0.01 + 0.001 * k as f32, (1.0, 1.0), (0.0, 0.0), false, 1, *v, &t);
    }
    let mut got = vec![0f32; 2 * 256 * 20];
    for block in got.chunks_mut(512) {
        engine.block(block);
    }
    let mut want = vec![0f64; got.len()];
    for k in 0..VOICES {
        let mut alone = SynthVoice::new(&t);
        alone.start(&t, false);
        let mut part = vec![0f32; 512];
        for b in 0..20 {
            part.fill(0.0);
            alone.render(&t, &mut part, 1.0);
            for (w, p) in want[512 * b..512 * (b + 1)].iter_mut().zip(&part) {
                *w += (*p * (0.01 + 0.001 * k as f32)) as f64;
            }
        }
    }
    let worst = want.iter().zip(&got).fold(0f64, |m, (w, g)| m.max((w - *g as f64).abs()));
    let loudest = want.iter().fold(0f64, |m, w| m.max(w.abs()));
    println!("{VOICES} voci sintetiche: scarto massimo {worst:.2e} su {loudest:.3}");
    assert!(worst < 1e-5 * loudest.max(1e-3), "{worst} against {loudest}");
    drop(engine); // (and the states with it)
}

/// A block on two threads that is behind wakes the others, and every voice is still mixed once; one in time wakes nobody.
#[test]
fn a_block_behind_calls_the_threads_left_asleep() {
    use crate::mixer::{Job, Mixer, Reserve};
    init_table();
    let mut d = Dice(5);
    let (a, _) = sample(&mut d, 4000, 2, 40.0);
    let play = |threads: i32, reserve: Option<Reserve>| {
        let mut mixer = Mixer::new();
        let mut voices: Vec<Voice> = (0..300).map(|_| sample_voice(&a, None, 2, 1)).collect();
        let mut out = vec![0f32; 2 * 256];
        for _ in 0..20 {
            out.fill(0.0);
            let mut jobs: Vec<Job> = voices.iter_mut().map(|v| Job { voice: v, target_pitch: 1.0, target_gain: 0.5, target_pan_l: 0.7, target_pan_r: 0.7, target_shade: 0.0, lane: 0, alive: 1, frames: 0 }).collect();
            // SAFETY: every job has its own voice and the one lane fits
            assert_eq!(unsafe { mixer.mix(&mut jobs, &mut out, 256, threads, reserve) }, 300);
        }
        (out, mixer.called())
    };
    let (alone, _) = play(1, None);
    for (after, called) in [(0.0, true), (1000.0, false)] {
        let (out, was) = play(2, Some(Reserve { threads: 8, after }));
        if std::thread::available_parallelism().map_or(1, |n| n.get()) > 1 {
            assert_eq!(was, called);
        }
        for (x, y) in out.iter().zip(&alone) {
            assert!((x - y).abs() < 1e-3 * (1.0 + y.abs()), "{x} {y}");
        }
    }
}

/// The first buffer of a card, still silent, makes the mixer's threads: the first notes find them there. Without a card
/// a silent engine makes none.
#[test]
fn the_first_buffer_of_a_card_makes_the_threads_ready() {
    let mut out = vec![0f32; 2 * 256];
    let engine = Engine::new(16);
    engine.block(&mut out);
    assert_eq!(engine.mixer_threads(), 0);
    let card = crate::card::Card::new(&engine, 1024);
    assert!(card.render(&mut out));
    let cores = std::thread::available_parallelism().map_or(1, |n| n.get());
    assert_eq!(engine.mixer_threads() > 0, cores > 1);
    assert!(out.iter().all(|x| *x == 0.0));
}

/// What a voice costs, each on memory of its own as in an organ: copying, copying with its level moving, filtered.
/// First the voice alone, then through the engine's block (jobs, wind, governor, what is published), one thread:
/// `cargo test --release cost_of_a_voice -- --ignored --nocapture`.
#[test]
#[ignore]
fn cost_of_a_voice() {
    init_table();
    let (voices, frames, blocks, length) = (1000usize, 512usize, 60usize, 40_000usize);
    let mut d = Dice(5);
    let samples: Vec<(Vec<i16>, Vec<u8>)> = (0..voices).map(|k| sample(&mut d, length, 2, 30.0 + k as f64)).collect();
    let make = |k: usize, low: bool, step: f64, decay: f32, polyphase: i32| {
        let (a, l) = &samples[k];
        let mut v = sample_voice(a, if low { Some(l) } else { None }, 2, k as u32 + 1);
        (v.loop_end, v.is_release, v.polyphase, v.step, v.decay_delta, v.last_gain) = (-1, 1, polyphase, step, decay, 0.4);
        v
    };
    let per = |t: std::time::Instant| t.elapsed().as_secs_f64() * 1e9 / (voices * blocks * frames) as f64;
    for low in [false, true] {
        for (name, step, decay, gain_to, polyphase) in [
            ("copied, level still", 1.0, 0.0, 0.4f32, 2),
            ("copied, gain moving", 1.0, 0.0, 0.41, 2),
            ("copied, decay moving", 1.0, -1e-7, 0.4, 2),
            ("16 taps", 1.0003, 0.0, 0.4, 1),
            ("32 taps", 1.0003, 0.0, 0.4, 2),
            ("64 taps, rows blended", 1.0003, 0.0, 0.4, 3),
        ] {
            let mut best = (f64::MAX, f64::MAX);
            for _ in 0..3 {
                let mut all: Vec<Voice> = (0..voices).map(|k| make(k, low, step, decay, polyphase)).collect();
                let mut out = vec![0.0f32; 2 * frames];
                let t = std::time::Instant::now();
                for _ in 0..blocks {
                    out.fill(0.0);
                    for v in all.iter_mut() {
                        assert!(v.mix(&mut out, gain_to, 1.0, 1.0, 1.0, 0.0));
                    }
                }
                best.0 = best.0.min(per(t));
                let engine = crate::engine::Engine::new(voices);
                for k in 0..voices {
                    engine.test_voice(k, make(k, low, step, decay, polyphase), [gain_to, 1.0, 1.0, 0.0], 1.0, 0);
                }
                engine.inside().threads = 1;
                let t = std::time::Instant::now();
                for _ in 0..blocks {
                    engine.block(&mut out);
                }
                best.1 = best.1.min(per(t));
            }
            println!("{} bit, {name}: {:.2} ns per voice and frame alone, {:.2} in the engine's block", if low { 24 } else { 16 }, best.0, best.1);
        }
    }
}
