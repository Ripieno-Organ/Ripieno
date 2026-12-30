// The organ console: one pass, every piece of one material in one draw. A vertex names the node (key, knob, or 0 = the
// still parts) whose matrix places it, so a key going down is sixteen numbers rewritten, nothing rebuilt.

struct Frame {
    view_proj: mat4x4f,
    light_vp: mat4x4f,
    eye: vec4f,
    key_dir: vec4f,     // the way the key light travels
    key_col: vec4f,
    fill_dir: vec4f,
    fill_col: vec4f,
    ambient: vec4f,
    inv_view_proj: mat4x4f,
    options: vec4f,     // 1 = on: shadows, contact shading, reflections, wood relief
    viewport: vec4f,    // width, height (pixels), contact radius (mm), contact strength
}

struct Material {
    colour: vec4f,      // linear
    params: vec4f,      // gloss, metal, 1 = has a picture, 1 = has a normal map
}

@group(0) @binding(0) var<uniform> frame: Frame;
@group(0) @binding(1) var<storage, read> nodes: array<mat4x4f>;
@group(1) @binding(0) var<uniform> material: Material;
@group(1) @binding(1) var albedo: texture_2d<f32>;
@group(1) @binding(2) var albedo_sampler: sampler;
@group(1) @binding(3) var bumps: texture_2d<f32>;
@group(2) @binding(0) var shadow_map: texture_depth_2d;
@group(2) @binding(1) var shadow_sampler: sampler_comparison;
// (read as plain numbers, not as a depth texture: OpenGL cannot load a texel from one, and the 3D stayed black there)
@group(2) @binding(2) var picture_depth: texture_2d<f32>;

struct VertexIn {
    @location(0) position: vec3f,
    @location(1) normal: vec3f,
    @location(2) uv: vec2f,
    @location(3) node: u32,
}

struct VertexOut {
    @builtin(position) clip: vec4f,
    @location(0) world: vec3f,
    @location(1) normal: vec3f,
    @location(2) uv: vec2f,
}

@vertex
fn vs(v: VertexIn) -> VertexOut {
    let place = nodes[v.node];
    let world = place * vec4f(v.position, 1.0);
    var out: VertexOut;
    out.clip = frame.view_proj * world;
    out.world = world.xyz;
    out.normal = (place * vec4f(v.normal, 0.0)).xyz;
    out.uv = v.uv;
    return out;
}

@vertex
fn vs_shadow(v: VertexIn) -> @builtin(position) vec4f {
    return frame.light_vp * nodes[v.node] * vec4f(v.position, 1.0);
}

// The picture's own depth, drawn before the console: the contact shading reads its neighbours in it.
@vertex
fn vs_depth(v: VertexIn) -> @builtin(position) vec4f {
    return frame.view_proj * nodes[v.node] * vec4f(v.position, 1.0);
}

const PI: f32 = 3.14159265;
// How much of the light the wood gives back to the eye: set by eye against photos of consoles, not a physical unit.
const EXPOSURE: f32 = 0.74;

// The church the polished parts mirror: a dim warm vault, lighter upwards, and the tall window the key light comes from
// (a softer one opposite). `blur` widens the windows for rough surfaces.
fn church(r: vec3f, blur: f32) -> vec3f {
    let up = r.y * 0.5 + 0.5;
    var c = mix(vec3f(0.012, 0.010, 0.008), vec3f(0.075, 0.068, 0.060), up * up);
    let to_key = -frame.key_dir.xyz;
    let k = dot(r, to_key);
    c += frame.key_col.rgb * 2.2 * smoothstep(0.93 - 0.5 * blur, 0.985 - 0.2 * blur, k) / (1.0 + 6.0 * blur);
    let f = dot(r, -frame.fill_dir.xyz);
    c += frame.fill_col.rgb * 0.9 * smoothstep(0.90 - 0.5 * blur, 0.98 - 0.2 * blur, f) / (1.0 + 6.0 * blur);
    return c;
}

fn ggx(n_h: f32, rough: f32) -> f32 {
    let a = rough * rough;
    let a2 = a * a;
    let d = n_h * n_h * (a2 - 1.0) + 1.0;
    return a2 / (PI * d * d);
}

fn visibility(n_l: f32, n_v: f32, rough: f32) -> f32 {
    let k = (rough + 1.0) * (rough + 1.0) / 8.0;
    return 0.25 / ((n_l * (1.0 - k) + k) * (n_v * (1.0 - k) + k));
}

fn shadow(world: vec3f, n_l: f32) -> f32 {
    if (frame.options.x < 0.5) { return 1.0; }
    let p = frame.light_vp * vec4f(world, 1.0);
    let uv = vec2f(p.x * 0.5 + 0.5, 0.5 - p.y * 0.5);
    if (uv.x <= 0.0 || uv.x >= 1.0 || uv.y <= 0.0 || uv.y >= 1.0) { return 1.0; }
    let texel = 1.0 / f32(textureDimensions(shadow_map).x);
    let depth = p.z - 0.0009 - 0.0018 * (1.0 - n_l);
    var lit = 0.0;
    for (var y = -1; y <= 1; y++) {
        for (var x = -1; x <= 1; x++) {
            lit += textureSampleCompareLevel(shadow_map, shadow_sampler, uv + vec2f(f32(x), f32(y)) * texel * 1.3, depth);
        }
    }
    return lit / 9.0;
}

// Where the thing drawn at a pixel of the picture stands in the scene.
fn scene_at(pixel: vec2i) -> vec3f {
    let depth = textureLoad(picture_depth, pixel, 0).x;
    let ndc = vec2f((f32(pixel.x) + 0.5) / frame.viewport.x * 2.0 - 1.0, 1.0 - (f32(pixel.y) + 0.5) / frame.viewport.y * 2.0);
    let p = frame.inv_view_proj * vec4f(ndc, depth, 1.0);
    return p.xyz / p.w;
}

const CONTACT_SAMPLES: i32 = 8;

// Contact shading: how much of the light of the room reaches this point, 1 = all. The neighbours within a key's width
// that stand in front of the surface (between keys, under the sharps, where a knob meets the jamb) take some away.
// `mm_per_pixel`: how much of the scene one pixel covers here. No noise: the same picture every time.
// `own_depth`: the depth of this very point as it is being drawn.
fn contact(world: vec3f, n: vec3f, pixel: vec2f, mm_per_pixel: f32, own_depth: f32) -> f32 {
    if (frame.options.y < 0.5) { return 1.0; }
    let radius = frame.viewport.z;
    let reach = clamp(radius / mm_per_pixel, 2.0, 40.0);
    let size = vec2i(frame.viewport.xy);
    // A card that cannot read the depth back gives 0 at every pixel (a plain OpenGL ES 3.0 with wgpu 30): where this point
    // itself reads 0 though it is not on the lens, nothing is taken away. The organ is seen, without this shading; never
    // with a wrong one.
    let here = textureLoad(picture_depth, clamp(vec2i(pixel), vec2i(0), size - vec2i(1)), 0).x;
    if (here <= 0.0 && own_depth > 0.0001) { return 1.0; }
    // lifted a hair off the surface, so that a flat face does not shade itself
    let origin = world + n * 0.6;
    var taken = 0.0;
    for (var i = 0; i < CONTACT_SAMPLES; i++) {
        let turn = f32(i) * 2.399963;
        let out_by = reach * sqrt((f32(i) + 0.5) / f32(CONTACT_SAMPLES));
        let at = clamp(vec2i(pixel + vec2f(cos(turn), sin(turn)) * out_by), vec2i(0), size - vec2i(1));
        let toward = scene_at(at) - origin;
        let distance = length(toward) + 0.001;
        // only what stands well in front counts, and less the farther it is
        let front = max(dot(n, toward) / distance - 0.12, 0.0);
        taken += front * (1.0 - smoothstep(radius * 0.6, radius * 2.2, distance));
    }
    return clamp(1.0 - frame.viewport.w * taken / f32(CONTACT_SAMPLES) * 2.2, 0.0, 1.0);
}

@fragment
fn fs(in: VertexOut) -> @location(0) vec4f {
    // how the scene and the picture coordinates change from this pixel to the next (asked before any branch)
    let dp1 = dpdx(in.world);
    let dp2 = dpdy(in.world);
    let duv1 = dpdx(in.uv);
    let duv2 = dpdy(in.uv);
    let picture = textureSample(albedo, albedo_sampler, in.uv);
    let relief = textureSample(bumps, albedo_sampler, in.uv);

    let v = normalize(frame.eye.xyz - in.world);
    var flat_n = normalize(in.normal);
    // the model's faces are drawn from both sides: the normal always looks at the eye
    if (dot(flat_n, v) < 0.0) { flat_n = -flat_n; }

    var base = material.colour.rgb;
    if (material.params.z > 0.5) { base *= picture.rgb; }
    let gloss = material.params.x;
    let metal = material.params.y;
    var rough = mix(0.62 - 0.5 * gloss, 0.16, metal);

    // the small shape of the surface: slow waves under the varnish, pores and fibres of the wood; they break the
    // mirrored window from key to key and make the grain catch the light
    var n = flat_n;
    if (material.params.w > 0.5 && frame.options.w > 0.5) {
        let across = cross(dp2, flat_n);
        let along = cross(flat_n, dp1);
        let t = across * duv1.x + along * duv2.x;
        let b = across * duv1.y + along * duv2.y;
        let longest = max(dot(t, t), dot(b, b));
        if (longest > 1e-16) {
            let scale = inverseSqrt(longest);
            let tilt = relief.rgb * 2.0 - 1.0;
            n = normalize(t * scale * tilt.x + b * scale * tilt.y + flat_n * tilt.z);
        }
        rough = clamp(rough * clamp(1.0 + 1.6 * (relief.a * 255.0 - 128.0) / 128.0, 0.6, 2.5), 0.05, 1.0);
    }

    let f0 = mix(vec3f(0.04), base, metal);
    let diffuse = base * (1.0 - metal);
    let n_v = max(dot(n, v), 0.001);
    let room = contact(in.world, flat_n, in.clip.xy, max(min(length(dp1), length(dp2)), 0.01), in.clip.z);

    // key light, the only one that casts shadows
    let lk = -frame.key_dir.xyz;
    let n_lk = max(dot(n, lk), 0.0);
    let lit = shadow(in.world, max(dot(flat_n, lk), 0.0));
    let hk = normalize(lk + v);
    let fk = f0 + (1.0 - f0) * pow(1.0 - max(dot(hk, v), 0.0), 5.0);
    let spec_k = fk * ggx(max(dot(n, hk), 0.0), rough) * visibility(n_lk, n_v, rough);
    var colour = (diffuse * EXPOSURE + spec_k * PI) * frame.key_col.rgb * n_lk * lit * mix(1.0, room, 0.35);

    // fill light: wraps a little round the edges, no shadow
    let lf = -frame.fill_dir.xyz;
    let n_lf = max(dot(n, lf) * 0.8 + 0.2, 0.0);
    colour += diffuse * EXPOSURE * frame.fill_col.rgb * n_lf * room;

    // the room: more light from above than from the floor; the shadow of the key light dims it a little
    let sky = mix(0.55, 1.25, n.y * 0.5 + 0.5);
    colour += diffuse * EXPOSURE * frame.ambient.rgb * sky * mix(0.75, 1.0, lit) * room;

    // what the surface mirrors: varnish on wood (a thin clear coat), polished ebony and bone, tin
    if (frame.options.z > 0.5) {
        let r = reflect(-v, n);
        let fresnel = f0 + (max(vec3f(1.0 - rough), f0) - f0) * pow(1.0 - n_v, 5.0);
        let coat = mix(0.25 + 0.75 * gloss, 1.0, metal);
        colour += (church(r, rough) * mix(5.0, 6.0, metal) + metal * vec3f(0.16, 0.155, 0.15) * (0.35 + 0.65 * abs(r.x)))
            * fresnel * coat * mix(0.6, 1.0, lit) * mix(1.0, room, 0.6);
    } else {
        // without the mirrored room the tin would be black: a plain grey sheen instead
        colour += metal * base * 0.35 * (0.4 + 0.6 * n_v);
    }

    // filmic shoulder: bright bone and porcelain never burn out
    colour = colour / (1.0 + 0.18 * colour);
    return vec4f(colour, 1.0);
}
