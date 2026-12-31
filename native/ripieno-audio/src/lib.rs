//! Ripieno's real-time audio engine, outside .NET (15 Nov 2026: a garbage collection longer than one audio buffer is
//! a click, and a native thread that never enters managed code is not stopped by it).
//!
//! Step 1: one voice. `ripieno_voice_mix` mixes one voice on its own (tests). It was checked bit for bit against the
//! C# engine it was ported from, removed on 21 Nov 2026: this is now the only engine and the reference.

#![cfg_attr(all(target_arch = "arm", target_os = "android"), feature(stdarch_arm_neon_intrinsics))]

mod back;
mod bake;
mod card;
mod console;
mod crew;
mod decoders;
mod demand;
mod engine;
#[cfg(test)]
mod engine_tests;
mod governor;
mod keys;
#[cfg(test)]
mod lane_trial;
mod lock;
mod midi;
mod mixer;
mod pack;
mod places;
mod post;
mod resample;
mod reverb;
mod rtkit;
mod signal;
mod stretch;
mod synth;
mod voice;
mod windlane;
mod wind;

use std::sync::OnceLock;

pub const TAPS: usize = 16;
pub const PHASES: usize = 1 << 12;
/// The fine interpolation (`Voice::polyphase` 2, the «Massima qualità» of the player): twice the taps, so the last
/// octave under the sample's Nyquist is as clean as the rest (PolyphaseTable.FineCoefs).
pub const FINE_TAPS: usize = 32;

/// Raised whenever `Voice` or an exported function changes shape; the C# side refuses another number.
pub const ABI_VERSION: i32 = 29;

/// The finest interpolation (`Voice::polyphase` 3, the player's «Massima qualità» since 29 Dec 2026): 64 taps, and the
/// two rows of the table nearest to the place are blended. With one row taken as it is (the other two filters) what is
/// not the tone stays 75-93 dB under it however many the taps, because the place is cut to a 4096th of a frame; blended,
/// 64 taps leave it 109-131 dB under. It costs twice the 32 taps.
pub const FINEST_TAPS: usize = 64;
/// Rows per frame of the finest table, which has one row more (the whole frame after) for the blend.
pub const FINEST_PHASES: usize = 1 << 10;

static TABLE: OnceLock<Box<[f32]>> = OnceLock::new();
static FINE_TABLE: OnceLock<Box<[f32]>> = OnceLock::new();
static FINEST_TABLE: OnceLock<Box<[f32]>> = OnceLock::new();

/// The polyphase coefficients given by `ripieno_audio_init` (phase-major, 16 per phase); empty before it.
pub(crate) fn table() -> &'static [f32] {
    TABLE.get().map_or(&[], |t| t)
}

/// The fine ones (phase-major, 32 per phase); empty before `ripieno_audio_init`.
pub(crate) fn fine_table() -> &'static [f32] {
    FINE_TABLE.get().map_or(&[], |t| t)
}

/// The finest ones (`FINEST_PHASES` + 1 rows of 64); empty until `ripieno_audio_finest`.
pub(crate) fn finest_table() -> &'static [f32] {
    FINEST_TABLE.get().map_or(&[], |t| t)
}

/// Takes a copy of the finest interpolation table (PolyphaseTable.FinestCoefs, its one owner). A voice asked for it
/// without it plays with the 32 taps. Returns 1, or 0 when the table has the wrong size.
///
/// # Safety
/// `coefs` must point to `count` floats.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ripieno_audio_finest(coefs: *const f32, count: i32) -> i32 {
    if coefs.is_null() || count as usize != (FINEST_PHASES + 1) * FINEST_TAPS {
        return 0;
    }
    let copy: Box<[f32]> = unsafe { std::slice::from_raw_parts(coefs, count as usize) }.into();
    let _ = FINEST_TABLE.set(copy);
    1
}

/// Takes a copy of the two interpolation tables (PolyphaseTable.Coefs and FineCoefs: computed once in C#, their one
/// owner). Returns the ABI version, or 0 when a table has the wrong size.
///
/// # Safety
/// `coefs` must point to `count` floats and `fine` to `fine_count`.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ripieno_audio_init(coefs: *const f32, count: i32, fine: *const f32, fine_count: i32) -> i32 {
    if coefs.is_null() || count as usize != PHASES * TAPS || fine.is_null() || fine_count as usize != PHASES * FINE_TAPS {
        return 0;
    }
    let copy: Box<[f32]> = unsafe { std::slice::from_raw_parts(coefs, count as usize) }.into();
    let _ = TABLE.set(copy);
    let copy: Box<[f32]> = unsafe { std::slice::from_raw_parts(fine, fine_count as usize) }.into();
    let _ = FINE_TABLE.set(copy);
    ABI_VERSION
}

/// Adds the voice into `out` (interleaved stereo, `frames` frames). Returns 1 while the voice goes on, 0 when it has
/// ended, -1 when the engine was not initialised or an argument is unusable.
///
/// # Safety
/// `voice` must point to a `Voice` whose `data` (and `low`, when not null) cover `read_end * channels` samples from
/// frame `offset`, and nobody else may touch it during the call; `out` must hold `2 * frames` floats.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ripieno_voice_mix(
    voice: *mut voice::Voice,
    out: *mut f32,
    frames: i32,
    target_gain: f32,
    target_pitch: f64,
    target_pan_l: f32,
    target_pan_r: f32,
    target_shade: f32,
) -> i32 {
    if voice.is_null() || out.is_null() || frames <= 0 || table().is_empty() {
        return -1;
    }
    let voice = unsafe { &mut *voice };
    // Samples only: a synthetic voice (data null) starts and plays in an engine
    if voice.data.is_null() || (voice.channels != 1 && voice.channels != 2) {
        return -1;
    }
    let out = unsafe { std::slice::from_raw_parts_mut(out, 2 * frames as usize) };
    voice.mix(out, target_gain, target_pitch, target_pan_l, target_pan_r, target_shade) as i32
}

/// The table of a synthetic pipe (synth.rs: the layout written by LiveTable.Make), read once per pipe at load; null
/// when the bytes are not one or the pipe has other than 1 or 2 channels. Slow: not for the audio thread.
/// Freed by its maker with `ripieno_synth_table_free` once no plan taken by a block names it any more (as the
/// samples), and after every voice made for it.
///
/// # Safety
/// `bytes` must point to `len` bytes.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ripieno_synth_table_new(bytes: *const u8, len: i32) -> *mut synth::PipeTable {
    if bytes.is_null() || len <= 0 {
        return std::ptr::null_mut();
    }
    match synth::PipeTable::parse(unsafe { std::slice::from_raw_parts(bytes, len as usize) }) {
        Some(t) if t.channels == 1 || t.channels == 2 => Box::into_raw(Box::new(t)),
        _ => std::ptr::null_mut(),
    }
}

/// # Safety
/// `table` must come from `ripieno_synth_table_new`, no plan of a running engine may name it, and it is not used again.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ripieno_synth_table_free(table: *mut synth::PipeTable) {
    if !table.is_null() {
        drop(unsafe { Box::from_raw(table) });
    }
}

/// What the control side needs of a table: 0 = its sample rate, 1 = channels, 2 = harmonics (what a voice costs
/// grows with them: a low pipe about 4 times a high one), 3 = frames a release lasts.
///
/// # Safety
/// `table` must come from `ripieno_synth_table_new`; `info` must hold 4 numbers.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ripieno_synth_table_info(table: *const synth::PipeTable, info: *mut i32) {
    if table.is_null() || info.is_null() {
        return;
    }
    let t = unsafe { &*table };
    let all = [t.rate, t.channels, t.harmonics, t.release_frames()];
    for (i, v) in all.iter().enumerate() {
        unsafe { *info.add(i) = (*v).min(i32::MAX as usize) as i32 };
    }
}

/// The sounding state of one synthetic voice of `table`, all its memory taken here (control side). It goes in the
/// `synth` of one voice of a plan (with `synth_table` = `table`) and starts when a block takes it as a new voice;
/// `key_up` = 1 lets it die in the same voice. Freed with `ripieno_synth_voice_free` once no plan taken by a block
/// names it; it can be handed to a later voice of the same table instead (it starts again from the beginning).
///
/// # Safety
/// `table` must come from `ripieno_synth_table_new` and outlive the voice.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ripieno_synth_voice_new(table: *const synth::PipeTable) -> *mut synth::SynthVoice {
    if table.is_null() {
        return std::ptr::null_mut();
    }
    Box::into_raw(Box::new(synth::SynthVoice::new(unsafe { &*table })))
}

/// # Safety
/// `voice` must come from `ripieno_synth_voice_new`, no plan of a running engine may name it, and it is not used again.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ripieno_synth_voice_free(voice: *mut synth::SynthVoice) {
    if !voice.is_null() {
        drop(unsafe { Box::from_raw(voice) });
    }
}

/// The engine that renders whole blocks by itself (see engine.rs), for `max_voices` voices at most.
#[unsafe(no_mangle)]
pub extern "C" fn ripieno_engine_new(max_voices: i32) -> *mut engine::Engine {
    if max_voices <= 0 || table().is_empty() {
        return std::ptr::null_mut();
    }
    Box::into_raw(Box::new(engine::Engine::new(max_voices as usize)))
}

/// Stops the engine's mixing threads and frees it (not the responses handed to it: those are their maker's).
///
/// # Safety
/// `engine` must come from `ripieno_engine_new`; no block may be running or come after.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ripieno_engine_free(engine: *mut engine::Engine) {
    if !engine.is_null() {
        drop(unsafe { Box::from_raw(engine) });
    }
}

/// The places of the simulated stereo (see places.rs): `count` places, for each place and side the frames the direct
/// sound waits (`late`) and how many taps it has (`counts`), the taps one after the other in `delays` and `gains`
/// (`taps` of them). Null when the numbers do not agree or there are more places than the engine has lanes for.
///
/// # Safety
/// `late` and `counts` must hold `2 * count` numbers, `delays` and `gains` `taps`.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ripieno_places_new(count: i32, late: *const i32, counts: *const i32, delays: *const i32, gains: *const f32, taps: i32) -> *mut places::Places {
    if count <= 0 || count as usize > engine::MAX_PLACES || taps < 0 || late.is_null() || counts.is_null() || delays.is_null() || gains.is_null() {
        return std::ptr::null_mut();
    }
    let (n, taps) = (2 * count as usize, taps as usize);
    let made = unsafe {
        places::Places::new(count as usize, std::slice::from_raw_parts(late, n), std::slice::from_raw_parts(counts, n), std::slice::from_raw_parts(delays, taps), std::slice::from_raw_parts(gains, taps))
    };
    made.map_or(std::ptr::null_mut(), |p| Box::into_raw(Box::new(p)))
}

/// # Safety
/// `places` must come from `ripieno_places_new`, no plan of a running engine may name it, and it is not used again.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ripieno_places_free(places: *mut places::Places) {
    if !places.is_null() {
        drop(unsafe { Box::from_raw(places) });
    }
}

/// The governor's numbers the caller shows or tests by (governor.rs, their one owner): 0 = the highest level,
/// 1 = the fewest voices ever budgeted, 2 = the load the budget aims at, 3 = the load under which the level comes
/// back, 4 = what a voice costs with the 32 taps over the 16.
///
/// # Safety
/// `numbers` must hold 5 numbers.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ripieno_governor_numbers(numbers: *mut f64) {
    if numbers.is_null() {
        return;
    }
    let all = [governor::MAX_LEVEL as f64, governor::MIN_VOICE_BUDGET as f64, governor::TARGET_LOAD, governor::CALM_LOAD, governor::FINE_COST];
    for (i, v) in all.iter().enumerate() {
        unsafe { *numbers.add(i) = *v };
    }
}

/// The sizes of the structures shared with the caller, so a caller built for another layout refuses to go on:
/// voice state, plan entry, plan header, published block, what is set for a windchest, then what describes an organ:
/// tremulant, pipe, attack, release, sample, loop, and an event handed back (12 numbers).
#[unsafe(no_mangle)]
pub extern "C" fn ripieno_engine_sizes(sizes: *mut i32) {
    if sizes.is_null() {
        return;
    }
    let all = [
        size_of::<voice::Voice>(),
        size_of::<engine::PlanEntry>(),
        size_of::<engine::PlanHeader>(),
        size_of::<engine::Published>(),
        size_of::<wind::ChestSet>(),
        size_of::<wind::TremulantDesc>(),
        size_of::<keys::PipeDesc>(),
        size_of::<keys::AttackDesc>(),
        size_of::<keys::ReleaseDesc>(),
        size_of::<keys::SampleDesc>(),
        size_of::<keys::LoopDesc>(),
        size_of::<back::Event>(),
    ];
    for (i, s) in all.iter().enumerate() {
        unsafe { *sizes.add(i) = *s as i32 };
    }
}

/// The plan to fill for the next block: its header and its entries (as many as the engine's voices).
///
/// # Safety
/// Control side only, one thread at a time; the pointers are good until `ripieno_engine_plan_commit`.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ripieno_engine_plan_begin(engine: *const engine::Engine, header: *mut *mut engine::PlanHeader, entries: *mut *mut engine::PlanEntry) {
    let (h, e) = unsafe { (*engine).begin_plan() };
    unsafe {
        *header = h;
        *entries = e;
    }
}

/// The windchests of the plan being filled (see `ChestSet`): where to write them, and how many there is room for
/// (returned).
///
/// # Safety
/// After `ripieno_engine_plan_begin`, same thread; the pointer is good until `ripieno_engine_plan_commit`.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ripieno_engine_plan_chests(engine: *const engine::Engine, chests: *mut *mut wind::ChestSet) -> i32 {
    let (c, room) = unsafe { (*engine).plan_chests() };
    unsafe { *chests = c };
    room as i32
}

/// The gains of the two sides for a place of the simulated stereo (`engine::pan_gains`).
///
/// # Safety
/// `left` and `right` must each point to a float.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ripieno_pan_gains(pan: f32, left: *mut f32, right: *mut f32) {
    let (l, r) = engine::pan_gains(pan);
    unsafe {
        *left = l;
        *right = r;
    }
}

/// A key for the next block, from any thread (see the `KEY_*` kinds in keys.rs): a pipe on or off, every note off,
/// the organ that plays from here on (`ptr` from `ripieno_organ_new`, null = none), another pipe in the place of
/// one (`ptr` from `ripieno_pipe_new`), a tremulant switched (`ptr` not null = on). Returns 0 when the queue is full
/// and the key is lost.
///
/// # Safety
/// `engine` must come from `ripieno_engine_new`; an organ or a pipe handed over must outlive its use (see their makers).
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ripieno_engine_key(engine: *const engine::Engine, kind: i32, index: i32, ptr: *mut core::ffi::c_void) -> i32 {
    if engine.is_null() {
        return 0;
    }
    unsafe { (*engine).push_key(keys::KeyEvent { kind, index, ptr, due: 0 }) as i32 }
}

/// The card holds `frames` of sound beyond the block it asks for (0 = none known): see `Engine::set_reserve`.
///
/// # Safety
/// `engine` must come from `ripieno_engine_new`.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ripieno_engine_reserve(engine: *const engine::Engine, frames: i32) {
    if !engine.is_null() {
        unsafe { (*engine).set_reserve(frames.max(0) as u32) }
    }
}

/// 1: this library reckons a note's pitch from what its sample was baked by (`SampleDesc::baked_cents`, keys.rs). A caller
/// bakes only when this answers; an older library has no such function, and would play baked samples out of tune.
#[unsafe(no_mangle)]
pub extern "C" fn ripieno_audio_bakes() -> i32 {
    1
}

/// How a sample of `frames` frames with the loop `loop_start..=loop_end` (-1 = none) is baked `cents` sharper (bake.rs).
/// 0 when there is nothing to bake.
///
/// # Safety
/// `plan` must point to a `bake::Plan`.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ripieno_bake_plan(frames: i32, loop_start: i32, loop_end: i32, cents: f64, plan: *mut bake::Plan) -> i32 {
    match bake::Plan::new(frames, (loop_start >= 0).then_some((loop_start, loop_end)), cents) {
        Some(p) if !plan.is_null() => {
            unsafe { *plan = p };
            1
        }
        _ => 0,
    }
}

/// Where frame `at` of the source (a cue point, the start of a release) is in the sample baked by `plan`.
///
/// # Safety
/// `plan` must point to a plan made by `ripieno_bake_plan`.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ripieno_bake_place(plan: *const bake::Plan, at: i32) -> i32 {
    if plan.is_null() { at } else { unsafe { (*plan).place(at) } }
}

/// Bakes a sample by `plan`: `data` (interleaved, the plan's source frames, `low` null or as long) into `out` (the
/// plan's frames; `out_low` as `low`). 0 when it could not: `out` is then not to be played.
///
/// # Safety
/// The four buffers must hold what the plan says for `channels` channels.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ripieno_bake(plan: *const bake::Plan, data: *const i16, low: *const u8, channels: i32, out: *mut i16, out_low: *mut u8) -> i32 {
    if plan.is_null() || data.is_null() || out.is_null() || !(1..=2).contains(&channels) || low.is_null() != out_low.is_null() {
        return 0;
    }
    let (plan, channels) = (unsafe { &*plan }, channels as usize);
    if plan.source_frames <= 0 || plan.frames <= 0 {
        return 0;
    }
    let (from, to) = (plan.source_frames as usize * channels, plan.frames as usize * channels);
    unsafe {
        let low_in = (!low.is_null()).then(|| std::slice::from_raw_parts(low, from));
        let low_out = (!out_low.is_null()).then(|| std::slice::from_raw_parts_mut(out_low, to));
        bake::bake(plan, std::slice::from_raw_parts(data, from), low_in, channels, std::slice::from_raw_parts_mut(out, to), low_out) as i32
    }
}

/// Whether the notes from here on may share a wind lane (windlane.rs): the wind's pitch on the lane, the voices copy.
///
/// # Safety
/// `engine` must come from `ripieno_engine_new`.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ripieno_engine_wind_lanes(engine: *const engine::Engine, on: i32) {
    if !engine.is_null() {
        unsafe { (*engine).set_wind_lanes(on != 0) }
    }
}

/// Voices the governor has taken for lack of time since the engine was made (`Engine::taken_for_time`).
///
/// # Safety
/// `engine` must come from `ripieno_engine_new`.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ripieno_engine_taken(engine: *const engine::Engine) -> u64 {
    if engine.is_null() { 0 } else { unsafe { (*engine).taken_for_time() } }
}

/// Frames the engine has rendered since it was made: the clock of `ripieno_engine_keys_due`.
///
/// # Safety
/// `engine` must come from `ripieno_engine_new`.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ripieno_engine_clock(engine: *const engine::Engine) -> i64 {
    if engine.is_null() { 0 } else { unsafe { (*engine).keys().clock() } }
}

/// The keys pushed from now on are due at `frame` of the engine's clock (0 = at the next block, as ever); `obey` 0 = the
/// time is only written down (`ripieno_engine_key_times`).
///
/// # Safety
/// `engine` must come from `ripieno_engine_new`.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ripieno_engine_keys_due(engine: *const engine::Engine, frame: i64, obey: i32) {
    if !engine.is_null() {
        unsafe { (*engine).keys().set_due(frame, obey != 0) }
    }
}

/// Of the last keys that had a time, oldest first: pipe * 2 + 1 (on) or + 0 (off), the frame due, the frame taken.
/// Returns how many, three numbers each.
///
/// # Safety
/// `engine` must come from `ripieno_engine_new`; `out` must have room for `room` numbers.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ripieno_engine_key_times(engine: *const engine::Engine, out: *mut i64, room: i32) -> i32 {
    if engine.is_null() || out.is_null() || room <= 0 {
        return 0;
    }
    unsafe { (*engine).keys().times(std::slice::from_raw_parts_mut(out, room as usize)) as i32 }
}

/// Keys pushed that no block has taken yet.
///
/// # Safety
/// `engine` must come from `ripieno_engine_new`.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ripieno_engine_keys_waiting(engine: *const engine::Engine) -> i32 {
    if engine.is_null() { 0 } else { unsafe { (*engine).keys_waiting() as i32 } }
}

/// Takes the keys waiting now with `settings`, for a block of `frames` frames, and publishes the voices they
/// start without rendering: for whoever asks the blocks itself and plans each after its keys.
///
/// # Safety
/// Where the blocks are asked from, never while one runs; `settings` must point to a `KeySettings`.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ripieno_engine_take_keys(engine: *const engine::Engine, settings: *const keys::KeySettings, frames: i32) {
    if engine.is_null() || settings.is_null() {
        return;
    }
    unsafe { (*engine).take_keys(&*settings, frames.max(1) as usize) };
}

/// # Safety
/// Every pointer must hold as many items as the number after it says.
unsafe fn flat<'a>(
    attacks: *const keys::AttackDesc,
    attack_count: i32,
    releases: *const keys::ReleaseDesc,
    release_count: i32,
    samples: *const keys::SampleDesc,
    sample_count: i32,
    loops: *const keys::LoopDesc,
    loop_count: i32,
    aligners: *const i32,
    aligner_ints: i32,
) -> keys::Flat<'a> {
    unsafe fn slice<'a, T>(p: *const T, n: i32) -> &'a [T] {
        if p.is_null() || n <= 0 { &[] } else { unsafe { std::slice::from_raw_parts(p, n as usize) } }
    }
    unsafe { keys::Flat { attacks: slice(attacks, attack_count), releases: slice(releases, release_count), samples: slice(samples, sample_count), loops: slice(loops, loop_count), aligners: slice(aligners, aligner_ints) } }
}

/// An organ as the keys need it (keys.rs): every pipe with its attacks, releases, samples, loops and phase tables,
/// copied from the flat arrays given (an attack names its sample and its phase table by index, a pipe its attacks
/// and releases by first index and count, a sample its loops), and its wind (wind.rs): `windchests` reservoirs, the
/// tremulants, and which act on which windchest (`links`: `link_count` pairs windchest, tremulant).
/// The samples' memory is the caller's: it must stay
/// where it is until the organ is freed. Slow (allocates): not for the audio thread.
/// Freed with `ripieno_organ_free` once the engine has taken the install of another organ (`Published::epoch`).
///
/// # Safety
/// Every pointer must hold as many items as the number after it says.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ripieno_organ_new(
    pipes: *const keys::PipeDesc,
    pipe_count: i32,
    attacks: *const keys::AttackDesc,
    attack_count: i32,
    releases: *const keys::ReleaseDesc,
    release_count: i32,
    samples: *const keys::SampleDesc,
    sample_count: i32,
    loops: *const keys::LoopDesc,
    loop_count: i32,
    aligners: *const i32,
    aligner_ints: i32,
    windchests: i32,
    tremulants: *const wind::TremulantDesc,
    tremulant_count: i32,
    links: *const i32,
    link_count: i32,
) -> *mut keys::Organ {
    let flat = unsafe { flat(attacks, attack_count, releases, release_count, samples, sample_count, loops, loop_count, aligners, aligner_ints) };
    let pipes = if pipes.is_null() || pipe_count <= 0 { &[] } else { unsafe { std::slice::from_raw_parts(pipes, pipe_count as usize) } };
    let tremulants = if tremulants.is_null() || tremulant_count <= 0 { &[] } else { unsafe { std::slice::from_raw_parts(tremulants, tremulant_count as usize) } };
    let links = if links.is_null() || link_count <= 0 { &[] } else { unsafe { std::slice::from_raw_parts(links, 2 * link_count as usize) } };
    Box::into_raw(Box::new(keys::Organ::new(pipes, &flat, windchests.max(0) as usize, tremulants, links)))
}

/// The pipes of `organ` described again, as for `ripieno_organ_new`, after something was measured on them: the gain
/// of each pipe, how its releases cut short go on and the smoothing of its loops are taken; nothing else changes.
/// While the organ plays, from any thread but one at a time.
///
/// # Safety
/// `organ` must come from `ripieno_organ_new` and be alive; every pointer must hold as many items as the number after it says.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ripieno_organ_update(
    organ: *const keys::Organ,
    pipes: *const keys::PipeDesc,
    pipe_count: i32,
    attacks: *const keys::AttackDesc,
    attack_count: i32,
    releases: *const keys::ReleaseDesc,
    release_count: i32,
    samples: *const keys::SampleDesc,
    sample_count: i32,
    loops: *const keys::LoopDesc,
    loop_count: i32,
) {
    if organ.is_null() || pipes.is_null() || pipe_count <= 0 {
        return;
    }
    let flat = unsafe { flat(attacks, attack_count, releases, release_count, samples, sample_count, loops, loop_count, std::ptr::null(), 0) };
    unsafe { (*organ).update(std::slice::from_raw_parts(pipes, pipe_count as usize), &flat) };
}

/// # Safety
/// `organ` must come from `ripieno_organ_new`, no engine may still play it, and it is not used again.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ripieno_organ_free(organ: *mut keys::Organ) {
    if !organ.is_null() {
        drop(unsafe { Box::from_raw(organ) });
    }
}

/// The wind an organ brings with it (wind.rs, `RealWind`): for each of its `pipes` pipes the compartment it draws from
/// (-1 = none), the air it takes and how much of the wind's pitch and loudness it follows (1 = all, 0 = none), and the
/// shape of each of the `count` compartments. Without this call, or with
/// figures that make no sense, the organ has the classic wind. Returns 1 when taken.
///
/// # Safety
/// `organ` must come from `ripieno_organ_new` and no engine may play it yet; `of_pipe`, `need`, `pitch_share` and
/// `level_share` hold `pipes` items, `shapes` `count`.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ripieno_organ_wind(
    organ: *mut keys::Organ,
    of_pipe: *const i32,
    need: *const f32,
    pitch_share: *const f32,
    level_share: *const f32,
    pipes: i32,
    shapes: *const wind::WindShape,
    count: i32,
) -> i32 {
    if organ.is_null() || of_pipe.is_null() || need.is_null() || pitch_share.is_null() || level_share.is_null() || shapes.is_null() || pipes <= 0 || count <= 0 {
        return 0;
    }
    unsafe {
        let n = pipes as usize;
        (*organ).bring_wind(
            std::slice::from_raw_parts(of_pipe, n),
            std::slice::from_raw_parts(need, n),
            std::slice::from_raw_parts(pitch_share, n),
            std::slice::from_raw_parts(level_share, n),
            std::slice::from_raw_parts(shapes, count as usize),
        );
        (*organ).has_real_wind() as i32
    }
}

/// The pipe at `index` of an organ as it was made (null = none): for its pool of synthetic states.
///
/// # Safety
/// `organ` must come from `ripieno_organ_new`.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ripieno_organ_pipe(organ: *const keys::Organ, index: i32) -> *mut keys::Pipe {
    if organ.is_null() || index < 0 { std::ptr::null_mut() } else { unsafe { (*organ).pipe(index as usize) } }
}

/// One pipe on its own, described as for `ripieno_organ_new`, to take the place of a pipe of the organ playing
/// (`ripieno_engine_key`, KEY_SET_PIPE): from then on it belongs to that organ and is freed with it.
///
/// # Safety
/// Every pointer must hold as many items as the number after it says; `pipe` one.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ripieno_pipe_new(
    pipe: *const keys::PipeDesc,
    attacks: *const keys::AttackDesc,
    attack_count: i32,
    releases: *const keys::ReleaseDesc,
    release_count: i32,
    samples: *const keys::SampleDesc,
    sample_count: i32,
    loops: *const keys::LoopDesc,
    loop_count: i32,
    aligners: *const i32,
    aligner_ints: i32,
) -> *mut keys::Pipe {
    if pipe.is_null() {
        return std::ptr::null_mut();
    }
    let flat = unsafe { flat(attacks, attack_count, releases, release_count, samples, sample_count, loops, loop_count, aligners, aligner_ints) };
    Box::into_raw(Box::new(flat.pipe(unsafe { &*pipe })))
}

/// A sounding state (`ripieno_synth_voice_new`, of the pipe's table) for the next note of a synthetic pipe; 0 when
/// the pipe has no room for another (the caller keeps it).
///
/// # Safety
/// `pipe` must come from `ripieno_organ_pipe` or `ripieno_pipe_new` and be alive.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ripieno_pipe_synth_put(pipe: *const keys::Pipe, state: *mut synth::SynthVoice) -> i32 {
    if pipe.is_null() { 0 } else { unsafe { (*pipe).put_synth(state) as i32 } }
}

/// States waiting in the pipe for a note: those put there and those the block put back when their note ended.
///
/// # Safety
/// As `ripieno_pipe_synth_put`.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ripieno_pipe_synth_waiting(pipe: *const keys::Pipe) -> i32 {
    if pipe.is_null() { 0 } else { unsafe { (*pipe).waiting() as i32 } }
}

/// The next thing the block has to tell (back.rs, `Event`) into `event`; 0 when there is none.
///
/// # Safety
/// `engine` must come from `ripieno_engine_new`, `event` must hold one; one reader.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ripieno_engine_take_event(engine: *const engine::Engine, event: *mut back::Event) -> i32 {
    if engine.is_null() || event.is_null() {
        return 0;
    }
    match unsafe { (*engine).back().events.pop() } {
        Some(e) => {
            unsafe { *event = e };
            1
        }
        None => 0,
    }
}

/// The next synthetic pipe of the organ playing left with few states waiting (its index), -1 when there is none.
///
/// # Safety
/// `engine` must come from `ripieno_engine_new`; one reader.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ripieno_engine_take_low(engine: *const engine::Engine) -> i32 {
    if engine.is_null() { -1 } else { unsafe { (*engine).back().low.pop().unwrap_or(-1) } }
}

/// A sounding state whose note ended and whose pipe had no room for it (null = none): the caller frees it
/// (`ripieno_synth_voice_free`).
///
/// # Safety
/// `engine` must come from `ripieno_engine_new`; one reader.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ripieno_engine_take_spare(engine: *const engine::Engine) -> *mut synth::SynthVoice {
    if engine.is_null() { std::ptr::null_mut() } else { unsafe { (*engine).back().spare.pop().map_or(std::ptr::null_mut(), |s| s.0) } }
}

/// Takes back a state that waits in the pipe (null = none): to free them before the pipe goes.
///
/// # Safety
/// As `ripieno_pipe_synth_put`.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ripieno_pipe_synth_take(pipe: *const keys::Pipe) -> *mut synth::SynthVoice {
    if pipe.is_null() { std::ptr::null_mut() } else { unsafe { (*pipe).take_synth() } }
}

/// Hands the plan just filled to the next block.
///
/// # Safety
/// After `ripieno_engine_plan_begin`, same thread.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ripieno_engine_plan_commit(engine: *const engine::Engine) {
    unsafe { (*engine).commit_plan() };
}

/// Renders `frames` interleaved stereo frames into `out` (overwritten).
///
/// # Safety
/// One block at a time; `out` must hold `2 * frames` floats; every sample a plan names must stay readable until a
/// later block has taken a plan that no longer names it.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ripieno_engine_block(engine: *const engine::Engine, out: *mut f32, frames: i32) {
    if engine.is_null() || out.is_null() || frames <= 0 {
        return;
    }
    unsafe { (*engine).block(std::slice::from_raw_parts_mut(out, 2 * frames as usize)) };
}

/// Renders `frames` frames of `channels` channels into `out` (overwritten): every bus of the plan to the channels
/// its matrix says. `downmix` (may be null) gets the stereo sum of the buses, `2 * frames` floats.
///
/// # Safety
/// As `ripieno_engine_block`; `out` must hold `channels * frames` floats.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ripieno_engine_block_wide(engine: *const engine::Engine, out: *mut f32, frames: i32, channels: i32, downmix: *mut f32) {
    if engine.is_null() || out.is_null() || frames <= 0 || channels < 2 || channels as usize > engine::MAX_OUT {
        return;
    }
    let n = frames as usize;
    let down = if downmix.is_null() { None } else { Some(unsafe { std::slice::from_raw_parts_mut(downmix, 2 * n) }) };
    unsafe { (*engine).block_wide(std::slice::from_raw_parts_mut(out, channels as usize * n), channels as usize, down) };
}

/// Copies what the last finished block published: the header, and for every slot in use its state and whether its
/// voice goes on. Returns 0 when `capacity` is smaller than the slots in use.
///
/// # Safety
/// `states` and `alive` must hold `capacity` items.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ripieno_engine_read(engine: *const engine::Engine, header: *mut engine::Published, states: *mut voice::Voice, alive: *mut i32, capacity: i32) -> i32 {
    if engine.is_null() || header.is_null() || capacity < 0 {
        return 0;
    }
    let n = capacity as usize;
    // No room for the voices = the totals alone
    let voices = (!states.is_null() && !alive.is_null()).then(|| unsafe { (std::slice::from_raw_parts_mut(states, n), std::slice::from_raw_parts_mut(alive, n)) });
    unsafe { (*engine).read(&mut *header, voices) as i32 }
}

/// A response the engine no longer uses, to be freed by who made it; null when there is none.
///
/// # Safety
/// `engine` must come from `ripieno_engine_new`; one reader.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ripieno_engine_take_retired(engine: *const engine::Engine) -> *mut reverb::Reverb {
    if engine.is_null() { std::ptr::null_mut() } else { unsafe { (*engine).take_retired() } }
}

/// A Windows event to set at the end of every block (null = none); on Linux/macOS a `ripieno_signal_new` signal.
///
/// # Safety
/// The handle must stay open while blocks are rendered.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ripieno_engine_set_signal(engine: *const engine::Engine, handle: *mut core::ffi::c_void) {
    if !engine.is_null() {
        unsafe { (*engine).set_signal(handle) };
    }
}
/// Where the engine says that a block is being rendered: `count` is raised for the length of every block and
/// `idle` (a manual-reset Windows event, on Linux/macOS a manual `ripieno_signal_new` signal) is set while it is zero. Nulls = nowhere.
///
/// # Safety
/// Not while a block runs; `count` and `idle` must stay good while blocks are rendered.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ripieno_engine_set_gap(engine: *const engine::Engine, count: *mut i32, idle: *mut core::ffi::c_void) {
    if !engine.is_null() {
        unsafe { (*engine).set_gap(count, idle) };
    }
}

/// The card's side of an engine (see card.rs), with a ring of `ring_frames` frames for whoever records.
///
/// # Safety
/// `engine` must come from `ripieno_engine_new` and outlive the card.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ripieno_card_new(engine: *const engine::Engine, ring_frames: i32) -> *mut card::Card {
    if engine.is_null() || ring_frames <= 0 {
        return std::ptr::null_mut();
    }
    Box::into_raw(Box::new(card::Card::new(engine, ring_frames as usize)))
}

/// Starts (`on` 1) or stops counting how the frames of the voices are made, and gives what was counted since the last
/// call, which starts again from nothing: for attacks then for releases, frames copied, filtered in stretches, worked
/// out one by one, and frames in stretches whose level stood still; then the nanoseconds of the blocks and those spent
/// on the voices (`voice::TALLY`). For the checks, not the player.
/// # Safety
/// `out` holds `count` values (10 are written at most), or is null.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ripieno_lane_counts(on: i32, out: *mut u64, count: i32) {
    use std::sync::atomic::Ordering;
    voice::TALLY.on.store(on != 0, Ordering::Relaxed);
    for (k, c) in voice::TALLY.frames.iter().enumerate() {
        let n = c.swap(0, Ordering::Relaxed);
        if !out.is_null() && (k as i32) < count {
            unsafe { *out.add(k) = n };
        }
    }
}

/// 1 when what is rendered at `from` Hz can be given to a card at `to` Hz (`ripieno_card_rates`), 0 otherwise.
#[unsafe(no_mangle)]
pub extern "C" fn ripieno_rates_can(from: i32, to: i32) -> i32 {
    (from > 0 && to > 0 && resample::Resampler::new(from as usize, to as usize, 2).is_some()) as i32
}

/// The engine of this card renders at `engine_rate`, the card plays at `card_rate`: from now on the card is given
/// its own rate (resample.rs). Call after `ripieno_card_channels` and before the stream starts. Returns 1 when
/// done, 0 when the pair of rates cannot be done here (the engine must then be made at the card's rate).
/// New on 27 Dec 2026 without a change of ABI: nothing old calls it, and who calls it must be ready not to find it.
///
/// # Safety
/// `card` must come from `ripieno_card_new` and not be playing.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ripieno_card_rates(card: *const card::Card, engine_rate: i32, card_rate: i32) -> i32 {
    match unsafe { card.as_ref() } {
        Some(card) if engine_rate > 0 && card_rate > 0 => card.set_rates(engine_rate as usize, card_rate as usize) as i32,
        _ => 0,
    }
}

/// # Safety
/// `card` must come from `ripieno_card_new`; the stream that calls it must be closed.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ripieno_card_free(card: *mut card::Card) {
    if !card.is_null() {
        drop(unsafe { Box::from_raw(card) });
    }
}

/// The channels of the stream the card's callback is given to (2..=8; default 2). Before the stream starts.
///
/// # Safety
/// `card` must come from `ripieno_card_new`.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ripieno_card_channels(card: *const card::Card, channels: i32) {
    if !card.is_null() {
        unsafe { (*card).set_channels(channels.max(2) as usize) };
    }
}

/// The address of the function to give PortAudio as the stream callback (user data = the card).
#[unsafe(no_mangle)]
pub extern "C" fn ripieno_card_portaudio() -> *const core::ffi::c_void {
    card::ripieno_card_portaudio_callback as *const core::ffi::c_void
}

/// What to do with the card: 0 = play, 1 = stop (silence, and the callback asks the stream to end).
///
/// # Safety
/// `card` must come from `ripieno_card_new`.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ripieno_card_stop(card: *const card::Card, stop: i32) {
    if !card.is_null() {
        unsafe { (*card).stop(stop != 0) };
    }
}

/// Whether what is played is kept in the ring for `ripieno_card_read`.
///
/// # Safety
/// `card` must come from `ripieno_card_new`.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ripieno_card_tap(card: *const card::Card, on: i32) {
    if !card.is_null() {
        unsafe { (*card).set_tapped(on != 0) };
    }
}

/// Takes up to `frames` frames of what was played (interleaved stereo); returns how many. One reader.
///
/// # Safety
/// `out` must hold `2 * frames` floats.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ripieno_card_read(card: *const card::Card, out: *mut f32, frames: i32) -> i32 {
    if card.is_null() || out.is_null() || frames <= 0 {
        return 0;
    }
    unsafe { (*card).read(std::slice::from_raw_parts_mut(out, 2 * frames as usize)) as i32 }
}

/// Queues `frames` frames of sound to be added to what the engine renders (the metronome); returns how many were
/// taken. One writer.
///
/// # Safety
/// `stereo` must hold `2 * frames` floats.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ripieno_card_extra_write(card: *const card::Card, stereo: *const f32, frames: i32) -> i32 {
    if card.is_null() || stereo.is_null() || frames <= 0 {
        return 0;
    }
    unsafe { (*card).extra_write(std::slice::from_raw_parts(stereo, 2 * frames as usize)) as i32 }
}

/// Whether the extra sound is recorded too (added before what was played is kept for `ripieno_card_read`).
///
/// # Safety
/// `card` must come from `ripieno_card_new`.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ripieno_card_extra_recorded(card: *const card::Card, on: i32) {
    if !card.is_null() {
        unsafe { (*card).set_extra_recorded(on != 0) };
    }
}

/// Counters of the card: 0 = buffers the driver reported as underflows, 1 = buffers rendered, 2 = frames the ring
/// had no room for, 3 = frames of extra sound queued and not played yet.
///
/// # Safety
/// `card` must come from `ripieno_card_new`.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ripieno_card_count(card: *const card::Card, which: i32) -> u64 {
    if card.is_null() {
        return 0;
    }
    let card = unsafe { &*card };
    match which {
        0 => card.underruns() as u64,
        1 => card.blocks(),
        3 => card.extra_queued() as u64,
        _ => card.dropped(),
    }
}

/// Renders `blocks` buffers of `frames` frames, one every `period_micros`, on the calling thread (which stays
/// outside .NET for the whole run) into `capture` (`capture_frames` frames of room; may be null). Returns the
/// longest a buffer took, in nanoseconds. With a card of more than two channels `capture` holds as many a frame.
///
/// # Safety
/// `capture` must hold `channels * capture_frames` floats when not null.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ripieno_card_run(card: *const card::Card, capture: *mut f32, capture_frames: i32, frames: i32, blocks: i32, period_micros: i32) -> u64 {
    if card.is_null() || frames <= 0 || blocks <= 0 {
        return 0;
    }
    let mut none: [f32; 0] = [];
    let capture = if capture.is_null() || capture_frames <= 0 { &mut none[..] } else { unsafe { std::slice::from_raw_parts_mut(capture, (*card).channels() * capture_frames as usize) } };
    unsafe { (*card).run(capture, frames as usize, blocks as usize, std::time::Duration::from_micros(period_micros.max(0) as u64)) }
}

/// The brightness tilt of the mix (see post.rs); freed with `ripieno_tilt_free`.
#[unsafe(no_mangle)]
pub extern "C" fn ripieno_tilt_new() -> *mut post::Tilt {
    Box::into_raw(Box::new(post::Tilt::default()))
}

/// # Safety
/// `tilt` must come from `ripieno_tilt_new` and not be used again.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ripieno_tilt_free(tilt: *mut post::Tilt) {
    if !tilt.is_null() {
        drop(unsafe { Box::from_raw(tilt) });
    }
}

/// Tilts `frames` interleaved stereo frames in place.
///
/// # Safety
/// `tilt` must come from `ripieno_tilt_new`; `stereo` must hold `2 * frames` floats.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ripieno_tilt_process(tilt: *mut post::Tilt, stereo: *mut f32, frames: i32, tilt_db: f32, rate: i32) {
    if tilt.is_null() || stereo.is_null() || frames <= 0 || rate <= 0 {
        return;
    }
    let stereo = unsafe { std::slice::from_raw_parts_mut(stereo, 2 * frames as usize) };
    unsafe { (*tilt).process(stereo, tilt_db, rate) };
}

/// The limiter at the end of the mix (see post.rs); freed with `ripieno_limiter_free`.
#[unsafe(no_mangle)]
pub extern "C" fn ripieno_limiter_new() -> *mut post::Limiter {
    Box::into_raw(Box::new(post::Limiter::default()))
}

/// # Safety
/// `limiter` must come from `ripieno_limiter_new` and not be used again.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ripieno_limiter_free(limiter: *mut post::Limiter) {
    if !limiter.is_null() {
        drop(unsafe { Box::from_raw(limiter) });
    }
}

/// Limits `frames` interleaved stereo frames in place; `gain` and `trim` (when not null) get the gain of the last
/// frame and the slow trim, for the meters.
///
/// # Safety
/// `limiter` must come from `ripieno_limiter_new`; `stereo` must hold `2 * frames` floats.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ripieno_limiter_process(limiter: *mut post::Limiter, stereo: *mut f32, frames: i32, rate: i32, gain: *mut f32, trim: *mut f32) {
    if limiter.is_null() || stereo.is_null() || frames <= 0 || rate <= 0 {
        return;
    }
    let stereo = unsafe { std::slice::from_raw_parts_mut(stereo, 2 * frames as usize) };
    unsafe {
        (*limiter).process(stereo, rate);
        if !gain.is_null() {
            *gain = (*limiter).gain();
        }
        if !trim.is_null() {
            *trim = (*limiter).trim();
        }
    }
}

/// A convolution reverb over a prepared response of `frames` frames (see reverb.rs). `background` != 0: the long tail
/// of the response runs on its own thread. Null when the arguments are unusable. Slow (the FFTs of the whole
/// response): not for the audio thread.
///
/// # Safety
/// `left` and `right` must each point to `frames` floats.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ripieno_reverb_new(left: *const f32, right: *const f32, frames: i32, background: i32) -> *mut reverb::Reverb {
    if left.is_null() || right.is_null() || frames <= 0 {
        return std::ptr::null_mut();
    }
    let (left, right) = unsafe { (std::slice::from_raw_parts(left, frames as usize), std::slice::from_raw_parts(right, frames as usize)) };
    Box::into_raw(Box::new(reverb::Reverb::new(left, right, background != 0)))
}

/// Stops the reverb's thread and frees it.
///
/// # Safety
/// `reverb` must come from `ripieno_reverb_new`, not be in use, and not be used again.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ripieno_reverb_free(reverb: *mut reverb::Reverb) {
    if !reverb.is_null() {
        drop(unsafe { Box::from_raw(reverb) });
    }
}

/// Convolves `frames` interleaved stereo frames of `input` into `wet` (overwritten): the response alone, no gains.
///
/// # Safety
/// `reverb` must come from `ripieno_reverb_new`, one call at a time; `input` and `wet` must each hold `2 * frames`
/// floats and not overlap.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ripieno_reverb_process(reverb: *mut reverb::Reverb, input: *const f32, wet: *mut f32, frames: i32) {
    if reverb.is_null() || input.is_null() || wet.is_null() || frames <= 0 {
        return;
    }
    let n = 2 * frames as usize;
    unsafe { (*reverb).process(std::slice::from_raw_parts(input, n), std::slice::from_raw_parts_mut(wet, n)) };
}

/// Tail blocks the worker had not finished when they were needed (skipped), since the reverb was made.
///
/// # Safety
/// `reverb` must come from `ripieno_reverb_new`.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ripieno_reverb_late_tail_blocks(reverb: *const reverb::Reverb) -> i32 {
    if reverb.is_null() { 0 } else { unsafe { (*reverb).late_tail_blocks() } }
}

/// A wake-up the engine can set where Windows events do not exist (signal.rs): `manual` 1 = stays set until reset,
/// 0 = one wait takes it. Exported on every system (the tests use it on Windows too); no ABI change, nothing old calls it.
#[unsafe(no_mangle)]
pub extern "C" fn ripieno_signal_new(manual: i32, initially: i32) -> *mut signal::Signal {
    Box::into_raw(Box::new(signal::Signal::new(manual != 0, initially != 0)))
}

/// # Safety
/// `signal` must come from `ripieno_signal_new`, no engine may still hold it and nobody may be waiting on it.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ripieno_signal_free(signal: *mut signal::Signal) {
    if !signal.is_null() {
        drop(unsafe { Box::from_raw(signal) });
    }
}

/// # Safety
/// `signal` must come from `ripieno_signal_new`.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ripieno_signal_set(signal: *const signal::Signal, on: i32) {
    if !signal.is_null() {
        unsafe { (*signal).set(on != 0) };
    }
}

/// Waits until set, at most `millis` ms (negative = for ever): 1 = set, 0 = time out.
///
/// # Safety
/// `signal` must come from `ripieno_signal_new`.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ripieno_signal_wait(signal: *const signal::Signal, millis: i32) -> i32 {
    if signal.is_null() { 0 } else { unsafe { (*signal).wait(millis) as i32 } }
}

// ---------------------------------------------------------------------- the console (console.rs)

/// A console to build (`ripieno_console_add_*`, then `ripieno_console_complete`). Counted: `ripieno_console_free`
/// lets go of this reference, a router that plays it keeps its own.
#[unsafe(no_mangle)]
pub extern "C" fn ripieno_console_new() -> *const console::Console {
    std::sync::Arc::into_raw(console::Console::new())
}

/// # Safety
/// `console` must come from `ripieno_console_new`, once.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ripieno_console_free(console: *const console::Console) {
    if !console.is_null() {
        unsafe { drop(std::sync::Arc::from_raw(console)) };
    }
}

/// Building (`what`): 0 = a rank (a = pipes, b = its first pipe in the whole organ); 1 = a manual (a = logical
/// keys, b = first accessible logical key, c = its MIDI note, d = accessible keys); 2 = a stop (a = manual, b = the
/// 1-based key under its first pipe, c = pipes); 3 = a rank under a stop (a = stop, b = rank, c = 1-based first
/// pipe, d = pipes, e = 1-based key of the stop where the rank starts); 4 = a coupler (a = source manual, b =
/// destination or -1, c = 1 for a unison off, d = destination keyshift, e = first MIDI note, f = keys, g = flags);
/// 5 = a reference pipe (a = rank, b = pipe, c = the rank it plays, d = its pipe); 6 = everything is in.
/// Returns the number of what was added (0 where nothing is).
///
/// # Safety
/// `console` must come from `ripieno_console_new`.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ripieno_console_build(console: *const console::Console, what: i32, a: i32, b: i32, c: i32, d: i32, e: i32, f: i32, g: i32) -> i32 {
    if console.is_null() {
        return -1;
    }
    let mut inner = unsafe { (*console).lock() };
    match what {
        0 => inner.add_rank(a, b),
        1 => inner.add_manual(a, b, c, d),
        2 => inner.add_stop(a, b, c),
        3 => {
            inner.stop_add_rank(a, b, c, d, e);
            0
        }
        4 => inner.add_coupler(a, b, c != 0, d, e, f, g),
        5 => {
            inner.forward(a, b, c, d);
            0
        }
        6 => {
            inner.complete();
            0
        }
        _ => -1,
    }
}

/// Playing (`what`): 0 = a key (a = manual, b = MIDI note, c = velocity, 0 = released); 1 = a stop on or off
/// (a = stop, b = 1 on); 2 = a coupler on or off; 3 = the keys of manual `a` released (a < 0: of every manual). Asking: 4 = is the stop an effect, 5 = does
/// the pipe sound (a = rank, b = pipe).
///
/// # Safety
/// `console` must come from `ripieno_console_new`.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ripieno_console_do(console: *const console::Console, what: i32, a: i32, b: i32, c: i32) -> i32 {
    if console.is_null() {
        return 0;
    }
    let mut inner = unsafe { (*console).lock() };
    if a < 0 {
        if what == 3 {
            inner.release_all();
        }
        return 0;
    }
    match what {
        0 => inner.note(a as usize, b, c),
        1 => inner.stop_set(a as usize, b != 0),
        2 => inner.coupler_set(a as usize, b != 0),
        3 => inner.release_manual(a as usize),
        4 => return inner.is_effect(a as usize) as i32,
        5 => return inner.is_sounding(a, b) as i32,
        _ => {}
    }
    0
}

/// The pipes held on now into `out` (at most `capacity`); returns how many there are in all.
///
/// # Safety
/// `console` must come from `ripieno_console_new`; `out` must hold `capacity` numbers.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ripieno_console_sounding(console: *const console::Console, out: *mut i32, capacity: i32) -> i32 {
    if console.is_null() {
        return 0;
    }
    let found = unsafe { (*console).lock().sounding() };
    if !out.is_null() && capacity > 0 {
        let n = found.len().min(capacity as usize);
        unsafe { std::slice::from_raw_parts_mut(out, n).copy_from_slice(&found[..n]) };
    }
    found.len() as i32
}

/// The velocities of a manual's logical keys (above 0 = down): readable at any time while the console lives.
///
/// # Safety
/// `console` must come from `ripieno_console_new`.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ripieno_console_keys(console: *const console::Console, manual: i32) -> *const i32 {
    if console.is_null() || manual < 0 { std::ptr::null() } else { unsafe { (*console).keys(manual as usize) } }
}

/// The pipes of this console go straight to `engine`'s keys from here on (null = into the console's events).
/// With `only_if` not null: lets go of the engine only if `only_if` is the one attached.
///
/// # Safety
/// `console` must come from `ripieno_console_new`; an engine attached must be detached before it is freed.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ripieno_console_attach(console: *const console::Console, engine: *const engine::Engine, only_if: *const engine::Engine) {
    if console.is_null() {
        return;
    }
    unsafe {
        if only_if.is_null() { (*console).attach(engine) } else { (*console).detach(only_if) }
    }
}

/// Moves the oldest events (console.rs `ConsoleEvent`: pipes with no engine attached, keys that moved) into `out`.
///
/// # Safety
/// `console` must come from `ripieno_console_new`; `out` must hold `capacity` events.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ripieno_console_drain(console: *const console::Console, out: *mut console::ConsoleEvent, capacity: i32) -> i32 {
    if console.is_null() || out.is_null() || capacity <= 0 {
        return 0;
    }
    unsafe { (*console).drain(std::slice::from_raw_parts_mut(out, capacity as usize)) as i32 }
}

// ---------------------------------------------------------------------- MIDI input (midi.rs)

#[unsafe(no_mangle)]
pub extern "C" fn ripieno_midi_router_new() -> *const midi::Router {
    std::sync::Arc::into_raw(midi::Router::new())
}

/// # Safety
/// `router` must come from `ripieno_midi_router_new`, once, with nobody waiting on it; its ports closed or not (each
/// keeps the router alive for itself).
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ripieno_midi_router_free(router: *const midi::Router) {
    if !router.is_null() {
        unsafe { drop(std::sync::Arc::from_raw(router)) };
    }
}

/// The organ the notes play (null = none), where each of its manuals listens and the transposer in semitones.
///
/// # Safety
/// `router` and `console` must come from their makers; `bindings` must hold `count` items.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ripieno_midi_router_route(router: *const midi::Router, console: *const console::Console, bindings: *const midi::ManualBinding, count: i32, transpose: i32) {
    if router.is_null() {
        return;
    }
    let console = if console.is_null() {
        None
    } else {
        unsafe {
            std::sync::Arc::increment_strong_count(console);
            Some(std::sync::Arc::from_raw(console))
        }
    };
    let bindings = if bindings.is_null() || count <= 0 { &[][..] } else { unsafe { std::slice::from_raw_parts(bindings, count as usize) } };
    unsafe { (*router).route(console, bindings, transpose) };
}

/// The helps of «Una tastiera sola» (midi.rs `Helps`; null = none).
///
/// # Safety
/// `router` must come from `ripieno_midi_router_new`; `helps` is null or points to one `Helps`.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ripieno_midi_router_help(router: *const midi::Router, helps: *const midi::Helps) {
    if router.is_null() {
        return;
    }
    unsafe { (*router).help(if helps.is_null() { midi::Helps::NONE } else { *helps }) };
}

/// `what`: 0 = a message from a device (`a` = slot, `b` = raw), as the driver's thread would bring it; 1 = play a
/// message that was left to the caller; 2 = hold the notes (`a` = 1) for a listener, or stop holding; 3 = wake the
/// waiter.
///
/// # Safety
/// `router` must come from `ripieno_midi_router_new`.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ripieno_midi_router_do(router: *const midi::Router, what: i32, a: i32, b: i32) {
    if router.is_null() {
        return;
    }
    let router = unsafe { &*router };
    match what {
        0 => router.feed(a, b),
        1 => router.play(a, b),
        2 => router.hold(a != 0),
        3 => router.wake(),
        _ => {}
    }
}

/// Waits for a message at most `millis`, then moves the oldest into `out`; how many.
///
/// # Safety
/// `router` must come from `ripieno_midi_router_new`; `out` must hold `capacity` events.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ripieno_midi_router_take(router: *const midi::Router, millis: i32, out: *mut midi::MidiEvent, capacity: i32) -> i32 {
    if router.is_null() || out.is_null() || capacity <= 0 {
        return 0;
    }
    unsafe {
        (*router).wait(millis);
        (*router).drain(std::slice::from_raw_parts_mut(out, capacity as usize)) as i32
    }
}

/// MIDI input devices of the system (Windows; 0 elsewhere, where the C# side opens them).
#[unsafe(no_mangle)]
pub extern "C" fn ripieno_midi_in_count() -> i32 {
    midi::count()
}

/// The product name of input `device` as UTF-16 into `out`; how many units.
///
/// # Safety
/// `out` must hold `capacity` units.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ripieno_midi_in_name(device: i32, out: *mut u16, capacity: i32) -> i32 {
    if out.is_null() || capacity <= 0 {
        return 0;
    }
    midi::name(device, unsafe { std::slice::from_raw_parts_mut(out, capacity as usize) }) as i32
}

/// Opens input `device`: its messages go to `router` as coming from `slot`. Null when the device refuses (busy, gone).
///
/// # Safety
/// `router` must come from `ripieno_midi_router_new`.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ripieno_midi_in_open(router: *const midi::Router, device: i32, slot: i32) -> *mut midi::Port {
    if router.is_null() {
        return std::ptr::null_mut();
    }
    let router = unsafe {
        std::sync::Arc::increment_strong_count(router);
        std::sync::Arc::from_raw(router)
    };
    midi::open(router, device, slot)
}

/// # Safety
/// `port` must come from `ripieno_midi_in_open`, once.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ripieno_midi_in_close(port: *mut midi::Port) {
    if !port.is_null() {
        unsafe { midi::close(port) };
    }
}

/// In trial: the organs made from here on keep the starts of their samples read on demand locked in RAM (lock.rs).
#[unsafe(no_mangle)]
pub extern "C" fn ripieno_lock_starts(on: i32) {
    lock::set(on != 0);
}

/// Bytes of sample starts locked in RAM now, the most there were at once, and bytes the system refused to lock
/// since the start (lock.rs).
///
/// # Safety
/// The pointers must be valid.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ripieno_lock_numbers(locked: *mut u64, most: *mut u64, refused: *mut u64) {
    let (l, m, r) = lock::numbers();
    unsafe {
        *locked = l;
        *most = m;
        *refused = r;
    }
}

/// Milliseconds of the engine's clock (demand.rs): what `ripieno_rest_last_used` answers in.
#[unsafe(no_mangle)]
pub extern "C" fn ripieno_now_ms() -> i64 {
    demand::now_ms()
}

/// The decoders of the samples of one organ read on demand (decoders.rs): `full` = the low bits of 24-bit material
/// too, `reserve` = the RAM the PC keeps free (0 = the memory is not looked at), `floor` = under this much free RAM
/// nothing new is decoded, `head` = the seconds of every sample always in memory, `gap_count` and `gap_idle` = the
/// count of engines rendering a block and the event set while none does (nulls = the pauses are not waited for).
/// Closed and freed with `ripieno_decoders_free`.
///
/// # Safety
/// `gap_count` must point to an int that lives as long as the decoders, `gap_idle` be an event `set_event` takes.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ripieno_decoders_new(full: i32, mono: i32, reserve: i64, floor: i64, head: f64, gap_count: *mut i32, gap_idle: *mut core::ffi::c_void) -> *const decoders::Decoders {
    let count = gap_count as *const std::sync::atomic::AtomicI32;
    std::sync::Arc::into_raw(std::sync::Arc::new(decoders::Decoders::new(full != 0, mono != 0, reserve, floor, head, count, gap_idle)))
}

/// The decoders stop, every sample goes back to its start and the handle is let go.
///
/// # Safety
/// `decoders` must come from `ripieno_decoders_new` and not be used again.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ripieno_decoders_free(decoders: *const decoders::Decoders) {
    if !decoders.is_null() {
        let decoders = unsafe { std::sync::Arc::from_raw(decoders) };
        decoders.close();
    }
}

/// A package file the samples are read from (its path in UTF-8); its number for `Place::file`.
///
/// # Safety
/// `decoders` must come from `ripieno_decoders_new`; `path` must point to `length` bytes.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ripieno_decoders_file(decoders: *const decoders::Decoders, path: *const u8, length: i32) -> i32 {
    if decoders.is_null() || path.is_null() || length < 0 {
        return -1;
    }
    let bytes = unsafe { std::slice::from_raw_parts(path, length as usize) };
    unsafe { (*decoders).file(String::from_utf8_lossy(bytes).into_owned().into()) }
}

/// A sample read on demand: its number, and in `rest` what the engine knows it by (named by the sample's
/// description, `SampleDesc::rest`; freed by the caller with `ripieno_rest_free`).
///
/// # Safety
/// `decoders` must come from `ripieno_decoders_new`; `place` and `rest` must point to one each.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ripieno_decoders_add(decoders: *const decoders::Decoders, place: *const decoders::Place, rest: *mut *const demand::Rest) -> i32 {
    if decoders.is_null() || place.is_null() || rest.is_null() {
        return -1;
    }
    let (id, made) = unsafe { (*decoders).add(*place) };
    unsafe { *rest = std::sync::Arc::into_raw(made) };
    id
}

/// Bakes by `plan` the start of a sample: `have` frames of its source in `data` (`low` null or as long) into `out`
/// (`out_low` as `low`), which have room for `room` frames. Returns the baked frames made: the first of the whole
/// baking, bit for bit.
///
/// # Safety
/// The buffers must hold what is said for `channels` channels.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ripieno_bake_start(plan: *const bake::Plan, data: *const i16, low: *const u8, channels: i32, have: i32, out: *mut i16, out_low: *mut u8, room: i32) -> i32 {
    if plan.is_null() || data.is_null() || out.is_null() || !(1..=2).contains(&channels) || low.is_null() != out_low.is_null() || have <= 0 || room <= 0 {
        return 0;
    }
    let (plan, channels) = (unsafe { &*plan }, channels as usize);
    let (from, to) = (have as usize * channels, room as usize * channels);
    unsafe {
        let low_in = (!low.is_null()).then(|| std::slice::from_raw_parts(low, from));
        let low_out = (!out_low.is_null()).then(|| std::slice::from_raw_parts_mut(out_low, to));
        bake::Stream::new().advance(plan, std::slice::from_raw_parts(data, from), low_in, channels, have as usize, std::slice::from_raw_parts_mut(out, to), low_out) as i32
    }
}

/// Bakes by `plan` a stretch past the loop: `count` frames of the source from its frame `first` in `data` into
/// `out` (room for `room` frames), from baked frame `from` on (`bake::part`). Returns the baked frames made.
///
/// # Safety
/// The buffers must hold what is said for `channels` channels.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ripieno_bake_part(plan: *const bake::Plan, data: *const i16, low: *const u8, channels: i32, first: i32, count: i32, from: i32, out: *mut i16, out_low: *mut u8, room: i32) -> i32 {
    if plan.is_null() || data.is_null() || out.is_null() || !(1..=2).contains(&channels) || low.is_null() != out_low.is_null() || count <= 0 || room <= 0 || first < 0 || from < 0 {
        return 0;
    }
    let (plan, channels) = (unsafe { &*plan }, channels as usize);
    let (source, to) = (count as usize * channels, room as usize * channels);
    unsafe {
        let low_in = (!low.is_null()).then(|| std::slice::from_raw_parts(low, source));
        let low_out = (!out_low.is_null()).then(|| std::slice::from_raw_parts_mut(out_low, to));
        bake::part(plan, std::slice::from_raw_parts(data, source), low_in, channels, first as usize, from as usize, std::slice::from_raw_parts_mut(out, to), low_out) as i32
    }
}

/// From here on sample `id` is baked by `plan` (`ripieno_bake_plan`) while the decoders decode it: its frames in
/// memory, and its length, are the baked sample's. 0 when it cannot be.
///
/// # Safety
/// `decoders` must come from `ripieno_decoders_new`, `plan` point to a plan.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ripieno_decoders_bake(decoders: *const decoders::Decoders, id: i32, plan: *const bake::Plan) -> i32 {
    match (unsafe { decoders.as_ref() }, unsafe { plan.as_ref() }) {
        (Some(decoders), Some(plan)) => decoders.bake(id, *plan) as i32,
        _ => 0,
    }
}

/// Starts `threads` decoders; `priorities` (one for each sample, by number) orders the decoding ahead of play,
/// lower first; `slowdown` > 1 makes every piece take that many times as long (tests); `ahead` 0 = nothing is
/// decoded ahead of play.
///
/// # Safety
/// `decoders` must come from `ripieno_decoders_new`; `priorities` must point to `count` numbers.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ripieno_decoders_start(decoders: *const decoders::Decoders, priorities: *const f64, count: i32, threads: i32, slowdown: f64, ahead: i32) {
    if decoders.is_null() {
        return;
    }
    let priorities = if priorities.is_null() { &[][..] } else { unsafe { std::slice::from_raw_parts(priorities, count.max(0) as usize) } };
    let decoders = unsafe {
        std::sync::Arc::increment_strong_count(decoders);
        std::sync::Arc::from_raw(decoders)
    };
    decoders.start(priorities, decoders::Start { threads: threads.max(0) as usize, slowdown, ahead: ahead != 0 });
}

/// One thing told to the decoders: 0 = the PC has `value` bytes of RAM free now, 1 = offline rendering on (`value`
/// not 0) or off, 2 = offline: decode now what the block asked, 3 = from here on the whole samples are decoded at
/// 16 bit.
///
/// # Safety
/// `decoders` must come from `ripieno_decoders_new`.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ripieno_decoders_tell(decoders: *const decoders::Decoders, what: i32, value: i64) {
    let Some(decoders) = (unsafe { decoders.as_ref() }) else { return };
    match what {
        0 => decoders.tell_free(value),
        1 => decoders.set_offline(value != 0),
        2 => decoders.serve_now(),
        3 => decoders.decode_whole_in_16(),
        _ => {}
    }
}

/// These samples may sound soon (their stop was just drawn): read from the package now, ahead of the keys
/// (decoders.rs, `soon`).
///
/// # Safety
/// `decoders` must come from `ripieno_decoders_new`; `ids` must point to `count` numbers.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ripieno_decoders_soon(decoders: *const decoders::Decoders, ids: *const i32, count: i32) {
    let Some(decoders) = (unsafe { decoders.as_ref() }) else { return };
    if !ids.is_null() && count > 0 {
        decoders.soon(unsafe { std::slice::from_raw_parts(ids, count as usize) });
    }
}

/// Asks for a sample as the block does (`want`: 1 = it will sound soon, 2 = a release plays it, 3 = a note held;
/// `seconds` = how long its voice can still play what is in memory): for who needs it from the caller's side.
///
/// # Safety
/// `decoders` must come from `ripieno_decoders_new`.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ripieno_decoders_ask(decoders: *const decoders::Decoders, id: i32, want: i32, seconds: f64) {
    if let Some(decoders) = unsafe { decoders.as_ref() } {
        decoders.ask(id, want, seconds);
    }
}

/// What a sample is doing (`Decoders::state`: 1 whole in memory, 2 in the decoders' hands, 4 for a note held,
/// 8 asked for ahead, 16 decoded in part, 32 its whole has the low bits).
///
/// # Safety
/// `decoders` must come from `ripieno_decoders_new`.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ripieno_decoders_state(decoders: *const decoders::Decoders, id: i32) -> i32 {
    unsafe { decoders.as_ref() }.map_or(0, |d| d.state(id))
}

/// Keeps the whole sample in memory until `ripieno_decoders_unhold`, decoding it now if it is not: 1 = decoded
/// here, 0 = it was there (or the package does not give it: `data` is then null and the hold counts all the same),
/// -1 = no memory, nothing held. `data`, `low` (null without low bits) and `length` (samples) say where it is.
///
/// # Safety
/// `decoders` must come from `ripieno_decoders_new`; the three last must point to one each.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ripieno_decoders_hold(decoders: *const decoders::Decoders, id: i32, data: *mut *mut i16, low: *mut *mut u8, length: *mut i32) -> i32 {
    let Some(decoders) = (unsafe { decoders.as_ref() }) else { return -1 };
    match decoders.hold(id) {
        Ok((mine, d, l, n)) => {
            unsafe {
                *data = d;
                *low = l;
                *length = n as i32;
            }
            mine as i32
        }
        Err(_) => -1,
    }
}

/// Ends a hold: `mine` = what `ripieno_decoders_hold` answered; a sample decoded by the hold goes back to its start
/// when no voice played it since `since` (`ripieno_now_ms`), or anyway with `give_back`.
///
/// # Safety
/// `decoders` must come from `ripieno_decoders_new`; nothing reads the memory of the hold any more.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ripieno_decoders_unhold(decoders: *const decoders::Decoders, id: i32, mine: i32, give_back: i32, since: i64) {
    if let Some(decoders) = unsafe { decoders.as_ref() } {
        decoders.unhold(id, mine > 0, give_back != 0, since);
    }
}

/// The work done so far (`decoders::Numbers`).
///
/// # Safety
/// `decoders` must come from `ripieno_decoders_new`; `numbers` must point to one.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ripieno_decoders_numbers(decoders: *const decoders::Decoders, numbers: *mut decoders::Numbers) {
    if let Some(decoders) = unsafe { decoders.as_ref() } {
        unsafe { *numbers = decoders.numbers() };
    }
}

/// The codec of the packages (pack.rs), for what the caller reads from a package by itself. Every function answers
/// 0, or 1 when the bytes are damaged (nothing is read or written outside what was given), 2 without memory.
fn told(done: Result<(), pack::Wrong>) -> i32 {
    match done {
        Ok(()) => 0,
        Err(pack::Wrong::NoMemory) => 2,
        Err(_) => 1,
    }
}

/// The next `count` samples of a single-channel stream, from where `cursor` was left.
///
/// # Safety
/// `encoded` must point to `length` bytes, `out` to `count` samples, `cursor` to one.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ripieno_pack_next(encoded: *const u8, length: i32, cursor: *mut pack::Cursor, out: *mut i16, count: i32) -> i32 {
    if length < 0 || count <= 0 {
        return 0;
    }
    let (encoded, out) = unsafe { (std::slice::from_raw_parts(encoded, length as usize), std::slice::from_raw_parts_mut(out, count as usize)) };
    told(pack::decode_next(encoded, unsafe { &mut *cursor }, out))
}

/// A stream that holds its `channels` one after the other, into `count` interleaved samples.
///
/// # Safety
/// `encoded` must point to `length` bytes, `out` to `count` samples.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ripieno_pack_whole(encoded: *const u8, length: i32, out: *mut i16, count: i32, channels: i32) -> i32 {
    if length < 0 || count <= 0 || channels <= 0 {
        return 0;
    }
    let (encoded, out) = unsafe { (std::slice::from_raw_parts(encoded, length as usize), std::slice::from_raw_parts_mut(out, count as usize)) };
    told(pack::decode(encoded, out, channels as usize))
}

/// What `ripieno_pack_split` and `ripieno_pack_plain` are told of a sample: keep the order.
#[repr(C)]
pub struct PackSample {
    pub channels: i32,
    pub frames: i32,
    /// Split: the low bits are wanted and part 3 is there. Plain: the package holds them.
    pub low: i32,
    /// Plain only: the low bits are wanted.
    pub full: i32,
    pub mono: i32,
    pub part1: i32,
    pub part2: i32,
    pub part3: i32,
}

/// Frames `from..to` of a split sample (pack.rs, `split_step`) into `data` and `low`, each `count` samples long.
///
/// # Safety
/// `bytes` must point to `length` bytes, `sample`, `first` and `second` to one each, `data` to `count` samples and
/// `low` to as many bytes (it may be null when the low bits are not wanted).
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ripieno_pack_split(
    bytes: *const u8, length: i32, sample: *const PackSample, first: *mut pack::Cursor, second: *mut pack::Cursor, from: i32, to: i32,
    data: *mut i16, low: *mut u8, count: i32,
) -> i32 {
    let s = unsafe { &*sample };
    if length < 0 || count < 0 || from < 0 || to < from || s.channels < 1 || s.channels > 2 {
        return 1;
    }
    let split = pack::Split {
        channels: s.channels as usize,
        low: s.low != 0 && !low.is_null(),
        mono: s.mono != 0,
        part1: s.part1.max(0) as usize,
        part2: s.part2.max(0) as usize,
        part3: s.part3.max(0) as usize,
    };
    if count == 0 {
        return (to > 0) as i32;
    }
    let (bytes, data) = unsafe { (std::slice::from_raw_parts(bytes, length as usize), std::slice::from_raw_parts_mut(data, count as usize)) };
    let low = if split.low { unsafe { std::slice::from_raw_parts_mut(low, count as usize) } } else { &mut [][..] };
    told(pack::split_step(bytes, &split, unsafe { &mut *first }, unsafe { &mut *second }, from as usize, to as usize, data, low))
}

/// A whole plain sample (pack.rs, `plain`) into `data` and `low`, each `count` samples long.
///
/// # Safety
/// As `ripieno_pack_split`.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ripieno_pack_plain(bytes: *const u8, length: i32, sample: *const PackSample, data: *mut i16, low: *mut u8, count: i32) -> i32 {
    let s = unsafe { &*sample };
    if length < 0 || count < 0 || s.channels < 1 || s.frames < 0 {
        return 1;
    }
    let plain = pack::Plain {
        channels: s.channels as usize,
        frames: s.frames as usize,
        has_low: s.low != 0,
        full: s.full != 0 && !low.is_null(),
        mono: s.mono != 0,
        part1: s.part1.max(0) as usize,
        part2: s.part2.max(0) as usize,
        part3: s.part3.max(0) as usize,
    };
    if count == 0 {
        return (plain.frames > 0) as i32;
    }
    let (bytes, data) = unsafe { (std::slice::from_raw_parts(bytes, length as usize), std::slice::from_raw_parts_mut(data, count as usize)) };
    let low = if plain.low() { unsafe { std::slice::from_raw_parts_mut(low, count as usize) } } else { &mut [][..] };
    told(pack::plain(bytes, &plain, data, low))
}

/// # Safety
/// `rest` must come from `ripieno_decoders_add` and not be used again by the caller.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ripieno_rest_free(rest: *const demand::Rest) {
    if !rest.is_null() {
        drop(unsafe { std::sync::Arc::from_raw(rest) });
    }
}

/// The sample is played now (or will be soon): it is not to be given back meanwhile.
///
/// # Safety
/// `rest` must come from `ripieno_decoders_add`.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ripieno_rest_touch(rest: *const demand::Rest) {
    if !rest.is_null() {
        unsafe { (*rest).touch(demand::now_ms()) };
    }
}

/// When a voice last played the sample, in `ripieno_now_ms` (far in the past = never).
///
/// # Safety
/// `rest` must come from `ripieno_decoders_add`.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ripieno_rest_last_used(rest: *const demand::Rest) -> i64 {
    if rest.is_null() { i64::MIN / 2 } else { unsafe { (*rest).last_used() } }
}
