//! Ripieno's 3D organ console, drawn by the graphics card through wgpu (DirectX 12 on Windows, Vulkan on Linux,
//! Metal on macOS): a renderer made for this one scene, not a general 3D library (26 Nov 2026, user: the first 3D was
//! «pessimo» on a GeForce GT 710). The program (C#) keeps the model and tells this library what to draw:
//! materials, meshes whose vertices name a node, the nodes' matrices, then pictures on request.
//!
//! Every function is plain C; none panics into .NET: errors come back as 0 / null and a text from `r3d_error`.
//! A panic from underneath (wgpu panics when the graphics card goes away) is stopped by `guard`: the call fails like any
//! other and that engine answers nothing any more; the program destroys it and makes another.

mod engine;

use engine::{Engine, Vertex};
use std::ffi::c_char;
use std::sync::Mutex;

/// The last error of a call that has no engine to keep it (creation).
static LAST: Mutex<String> = Mutex::new(String::new());

fn fail(text: String) -> i32 {
    *LAST.lock().unwrap_or_else(|e| e.into_inner()) = text;
    0
}

/// The engines a panic went through: what they hold may be half made, so they are not used again.
static DEAD: Mutex<Vec<usize>> = Mutex::new(Vec::new());

/// Runs a call on `engine`; a panic inside it becomes the failure `failed` and the engine is dead from then on.
fn guard<T>(engine: *const Engine, failed: T, call: impl FnOnce() -> T) -> T {
    let key = engine as usize;
    if key != 0 && DEAD.lock().unwrap_or_else(|e| e.into_inner()).contains(&key) {
        fail("the renderer stopped after an error".into());
        return failed;
    }
    match std::panic::catch_unwind(std::panic::AssertUnwindSafe(call)) {
        Ok(result) => result,
        Err(panic) => {
            let text = panic.downcast_ref::<&str>().map(|t| t.to_string()).or_else(|| panic.downcast_ref::<String>().cloned()).unwrap_or_default();
            if key != 0 {
                DEAD.lock().unwrap_or_else(|e| e.into_inner()).push(key);
            }
            fail(format!("panic: {text}"));
            failed
        }
    }
}

fn done(result: Result<(), String>) -> i32 {
    match result {
        Ok(()) => 1,
        Err(text) => fail(text),
    }
}

unsafe fn copy_text(text: &str, to: *mut c_char, size: usize) -> usize {
    if to.is_null() || size == 0 {
        return text.len();
    }
    let n = text.len().min(size - 1);
    unsafe {
        std::ptr::copy_nonoverlapping(text.as_ptr(), to as *mut u8, n);
        *to.add(n) = 0;
    }
    n
}

/// The version of this interface: the program refuses a library that speaks another one.
#[unsafe(no_mangle)]
pub extern "C" fn r3d_abi() -> u32 {
    3
}

/// Starts the renderer on the best graphics card; null when there is none (see `r3d_error`).
#[unsafe(no_mangle)]
pub extern "C" fn r3d_create() -> *mut Engine {
    guard(std::ptr::null(), std::ptr::null_mut(), || match Engine::new() {
        Ok(engine) => Box::into_raw(Box::new(engine)),
        Err(text) => {
            fail(text);
            std::ptr::null_mut()
        }
    })
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn r3d_destroy(engine: *mut Engine) {
    if !engine.is_null() {
        // (a dead engine is dropped all the same; if that panics too, what is left of it is let go)
        DEAD.lock().unwrap_or_else(|e| e.into_inner()).retain(|&dead| dead != engine as usize);
        guard(std::ptr::null(), (), || drop(unsafe { Box::from_raw(engine) }));
    }
}

/// The text of the last failed call (UTF-8, ended by a zero); returns its length.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn r3d_error(to: *mut c_char, size: usize) -> usize {
    let text = LAST.lock().unwrap_or_else(|e| e.into_inner()).clone();
    unsafe { copy_text(&text, to, size) }
}

/// The graphics card in use and how it is driven, e.g. «NVIDIA GeForce GT 710 (Dx12, DiscreteGpu)».
#[unsafe(no_mangle)]
pub unsafe extern "C" fn r3d_adapter(engine: *const Engine, to: *mut c_char, size: usize) -> usize {
    match unsafe { engine.as_ref() } {
        Some(engine) => unsafe { copy_text(&engine.adapter, to, size) },
        None => 0,
    }
}

/// Forgets the scene; the renderer stays ready for another.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn r3d_clear(engine: *mut Engine) {
    if let Some(engine) = unsafe { engine.as_mut() } {
        guard(engine, (), || engine.clear());
    }
}

/// All the nodes' matrices, 16 numbers each (a point as a row times the matrix, the offset last: the program's own
/// layout), node 0 = the still parts. To call before the meshes.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn r3d_set_nodes(engine: *mut Engine, matrices: *const [f32; 16], count: u32) -> i32 {
    let Some(engine) = (unsafe { engine.as_mut() }) else { return 0 };
    if matrices.is_null() {
        return fail("no matrices".into());
    }
    guard(engine, 0, || done(engine.set_nodes(unsafe { std::slice::from_raw_parts(matrices, count as usize) })))
}

/// One key or knob moved: its node's new matrix.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn r3d_set_node(engine: *mut Engine, index: u32, matrix: *const [f32; 16]) {
    if let (Some(engine), Some(matrix)) = (unsafe { engine.as_mut() }, unsafe { matrix.as_ref() }) {
        guard(engine, (), || engine.set_node(index as usize, *matrix));
    }
}

/// A material: linear colour (4 numbers), gloss 0..1, metal 0..1, its picture (blue-green-red-alpha, sRGB) or null,
/// and the small shape of its surface or null: a normal map (blue = z, green = y, red = x) with the roughness of each
/// point in the alpha (128 = the face's own). Returns its number, or -1.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn r3d_add_material(
    engine: *mut Engine,
    colour: *const [f32; 4],
    gloss: f32,
    metal: f32,
    pixels: *const u8,
    width: u32,
    height: u32,
    bumps: *const u8,
    bumps_width: u32,
    bumps_height: u32,
) -> i32 {
    let (Some(engine), Some(colour)) = (unsafe { engine.as_mut() }, unsafe { colour.as_ref() }) else { return -1 };
    let bytes = |from: *const u8, width: u32, height: u32| if from.is_null() { &[][..] } else { unsafe { std::slice::from_raw_parts(from, width as usize * height as usize * 4) } };
    guard(engine, -1, || engine.add_material(*colour, gloss, metal, bytes(pixels, width, height), width, height, bytes(bumps, bumps_width, bumps_height), bumps_width, bumps_height) as i32)
}

/// What is drawn, each 1 = on, 0 = off: the shadows, the contact shading, the mirrored room, the relief of the wood.
/// All on at the start; for a graphics card that cannot keep up.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn r3d_set_quality(engine: *mut Engine, shadows: i32, contact: i32, reflections: i32, relief: i32) {
    if let Some(engine) = unsafe { engine.as_mut() } {
        guard(engine, (), || engine.set_quality(shadows != 0, contact != 0, reflections != 0, relief != 0));
    }
}

/// Triangles of one material: vertices (36 bytes each: place, normal, picture coordinates, node) and indices.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn r3d_add_mesh(engine: *mut Engine, material: u32, vertices: *const Vertex, vertex_count: u32, indices: *const u32, index_count: u32) -> i32 {
    let Some(engine) = (unsafe { engine.as_mut() }) else { return 0 };
    if vertices.is_null() || indices.is_null() {
        return fail("no mesh".into());
    }
    let (vertices, indices) = unsafe { (std::slice::from_raw_parts(vertices, vertex_count as usize), std::slice::from_raw_parts(indices, index_count as usize)) };
    if indices.iter().any(|&i| i >= vertex_count) {
        return fail("mesh index out of range".into());
    }
    guard(engine, 0, || done(engine.add_mesh(material, vertices, indices)))
}

/// Draws one picture of `width` x `height`. `view_proj`: the camera (view times projection, depth 0..1, the program's
/// layout); `eye`: where it stands; `background`: linear red, green, blue. `out`: `width * height * 4` bytes that get
/// the picture (blue-green-red-alpha), or null to draw and wait for the card without reading it back.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn r3d_render(engine: *mut Engine, width: u32, height: u32, view_proj: *const [f32; 16], eye: *const [f32; 3], background: *const [f32; 3], out: *mut u8) -> i32 {
    let Some(engine) = (unsafe { engine.as_mut() }) else { return 0 };
    let (Some(view_proj), Some(eye), Some(background)) = (unsafe { view_proj.as_ref() }, unsafe { eye.as_ref() }, unsafe { background.as_ref() }) else {
        return fail("no camera".into());
    };
    let out = if out.is_null() { None } else { Some(unsafe { std::slice::from_raw_parts_mut(out, width as usize * height as usize * 4) }) };
    guard(engine, 0, || done(engine.render(width, height, *view_proj, *eye, *background, out)))
}

/// Draws into a window of the program from now on. `kind`: 0 = Windows (`window` = HWND), 1 = X11 (`window` = XID,
/// `display` = Display*), 2 = macOS (`window` = NSView). `vsync` 0 = do not wait for the screen (to time it).
#[unsafe(no_mangle)]
pub unsafe extern "C" fn r3d_attach(engine: *mut Engine, kind: u32, window: usize, display: usize, width: u32, height: u32, vsync: i32) -> i32 {
    let Some(engine) = (unsafe { engine.as_mut() }) else { return 0 };
    guard(engine, 0, || done(engine.attach(kind, window, display, width, height, vsync != 0)))
}

/// The attached window changed size (pixels).
#[unsafe(no_mangle)]
pub unsafe extern "C" fn r3d_resize(engine: *mut Engine, width: u32, height: u32) {
    if let Some(engine) = unsafe { engine.as_mut() } {
        guard(engine, (), || engine.resize(width, height));
    }
}

/// The window is going: nothing is drawn into it any more. To call before it is destroyed.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn r3d_detach(engine: *mut Engine) {
    if let Some(engine) = unsafe { engine.as_mut() } {
        guard(engine, (), || engine.detach());
    }
}

/// Draws one picture into the attached window and shows it. 1 = shown, 2 = not this time (covered, just resized: ask
/// again), 0 = failed (see `r3d_error`).
#[unsafe(no_mangle)]
pub unsafe extern "C" fn r3d_present(engine: *mut Engine, view_proj: *const [f32; 16], eye: *const [f32; 3], background: *const [f32; 3]) -> i32 {
    let Some(engine) = (unsafe { engine.as_mut() }) else { return 0 };
    let (Some(view_proj), Some(eye), Some(background)) = (unsafe { view_proj.as_ref() }, unsafe { eye.as_ref() }, unsafe { background.as_ref() }) else {
        return fail("no camera".into());
    };
    guard(engine, 0, || match engine.present(*view_proj, *eye, *background) {
        Ok(true) => 1,
        Ok(false) => 2,
        Err(text) => fail(text),
    })
}