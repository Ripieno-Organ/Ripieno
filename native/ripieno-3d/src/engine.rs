//! The renderer: the device, the scene as the program handed it over, and one picture drawn on request.
//! No window here yet (step 1): pictures are drawn off screen and read back, which is also what the keyboards
//! «in prospettiva» and the previews need.

use glam::{Mat4, Vec3};
use std::sync::{Arc, Mutex};

/// One corner of a triangle, as the program sends it.
#[repr(C)]
#[derive(Clone, Copy, bytemuck::Pod, bytemuck::Zeroable)]
pub struct Vertex {
    pub position: [f32; 3],
    pub normal: [f32; 3],
    pub uv: [f32; 2],
    /// Whose matrix places it: 0 = the still parts, others = a key or a knob.
    pub node: u32,
}

#[repr(C)]
#[derive(Clone, Copy, bytemuck::Pod, bytemuck::Zeroable)]
struct FrameUniform {
    view_proj: [f32; 16],
    light_vp: [f32; 16],
    eye: [f32; 4],
    key_dir: [f32; 4],
    key_col: [f32; 4],
    fill_dir: [f32; 4],
    fill_col: [f32; 4],
    ambient: [f32; 4],
    /// From the picture back to the scene (the contact shading finds where its neighbours stand).
    inv_view_proj: [f32; 16],
    /// 1 = on: shadows, contact shading, reflections, wood relief.
    options: [f32; 4],
    /// Width and height of the picture in pixels, radius of the contact shading (mm), its strength.
    viewport: [f32; 4],
}

#[repr(C)]
#[derive(Clone, Copy, bytemuck::Pod, bytemuck::Zeroable)]
struct MaterialUniform {
    colour: [f32; 4],
    params: [f32; 4],
}

/// The light of the console: warm key light from above, a little left and from the front (it casts the shadows), cool
/// fill, little ambient. The same values the first 3D used, so the two can be compared.
const KEY_DIR: Vec3 = Vec3::new(0.35, -1.0, -0.6);
const FILL_DIR: Vec3 = Vec3::new(-0.6, -0.3, -0.75);
const KEY_COLOUR: [f32; 4] = [1.45, 1.37, 1.24, 1.0];
const FILL_COLOUR: [f32; 4] = [0.42, 0.46, 0.54, 1.0];
const AMBIENT: [f32; 4] = [0.17, 0.155, 0.14, 1.0];

/// Contact shading: how far round a point its neighbours darken it (millimetres, about a key's width) and how much.
const CONTACT_RADIUS: f32 = 24.0;
const CONTACT_STRENGTH: f32 = 1.25;

const MAX_NODES: usize = 4096;
const SHADOW_SIZE: u32 = 2048;
const SAMPLES: u32 = 4;
const COLOUR_FORMAT: wgpu::TextureFormat = wgpu::TextureFormat::Bgra8UnormSrgb;
const DEPTH_FORMAT: wgpu::TextureFormat = wgpu::TextureFormat::Depth32Float;

struct Material {
    bind: wgpu::BindGroup,
    vertices: Vec<Vertex>,
    indices: Vec<u32>,
    buffers: Option<(wgpu::Buffer, wgpu::Buffer)>,
}

struct Target {
    width: u32,
    height: u32,
    colour: wgpu::TextureView,
    depth: wgpu::TextureView,
    prepass: wgpu::TextureView,
    bind: wgpu::BindGroup,
    resolved: wgpu::Texture,
    resolved_view: wgpu::TextureView,
    readback: wgpu::Buffer,
    row_bytes: u32,
}

/// The window of the program the pictures go into, when one is attached.
struct Screen {
    surface: wgpu::Surface<'static>,
    config: wgpu::SurfaceConfiguration,
    /// The multisampled colour and depth the console is drawn into before it is resolved into the window, the depth
    /// drawn first for the contact shading, and the group that hands it (with the shadows) to the console's shader.
    attachments: Option<(wgpu::TextureView, wgpu::TextureView, wgpu::TextureView, wgpu::BindGroup)>,
}

pub struct Engine {
    device: wgpu::Device,
    queue: wgpu::Queue,
    pub adapter: String,
    main: wgpu::RenderPipeline,
    shadow: wgpu::RenderPipeline,
    frame_buffer: wgpu::Buffer,
    nodes_buffer: wgpu::Buffer,
    frame_bind: wgpu::BindGroup,
    material_layout: wgpu::BindGroupLayout,
    sampler: wgpu::Sampler,
    white: wgpu::TextureView,
    shadow_view: wgpu::TextureView,
    shadow_layout: wgpu::BindGroupLayout,
    shadow_sampler: wgpu::Sampler,
    depth_only: wgpu::RenderPipeline,
    flat: wgpu::TextureView,
    options: [f32; 4],
    nodes: Vec<[f32; 16]>,
    nodes_dirty: bool,
    shadow_dirty: bool,
    materials: Vec<Material>,
    low: Vec3,
    high: Vec3,
    target: Option<Target>,
    instance: wgpu::Instance,
    card: wgpu::Adapter,
    screen: Option<Screen>,
    /// What the graphics card complained about since the last call (it never panics into the program).
    pub errors: Arc<Mutex<String>>,
}

/// The program instance a Windows window belongs to (GWLP_HINSTANCE); 0 elsewhere.
#[cfg(windows)]
fn window_instance(window: isize) -> isize {
    #[link(name = "user32")]
    unsafe extern "system" {
        fn GetWindowLongPtrW(window: isize, index: i32) -> isize;
    }
    #[link(name = "kernel32")]
    unsafe extern "system" {
        fn GetModuleHandleW(name: *const u16) -> isize;
    }
    // a window made without naming its program answers 0: then the program itself
    match unsafe { GetWindowLongPtrW(window, -6) } {
        0 => unsafe { GetModuleHandleW(std::ptr::null()) },
        instance => instance,
    }
}

#[cfg(not(windows))]
fn window_instance(_window: isize) -> isize {
    0
}

const IDENTITY: [f32; 16] = [1.0, 0.0, 0.0, 0.0, 0.0, 1.0, 0.0, 0.0, 0.0, 0.0, 1.0, 0.0, 0.0, 0.0, 0.0, 1.0];

impl Engine {
    pub fn new() -> Result<Engine, String> {
        // On Windows DirectX 12 first (the system's own way, there on every PC), Vulkan and OpenGL only where it fails;
        // elsewhere what the system has (Vulkan on Linux, Metal on macOS). WGPU_BACKEND=dx12|vulkan|gl forces one.
        let forced = std::env::var_os("WGPU_BACKEND").is_some();
        let ask = |descriptor: wgpu::InstanceDescriptor| {
            let instance = wgpu::Instance::new(descriptor);
            let adapter = pollster::block_on(instance.request_adapter(&wgpu::RequestAdapterOptions {
                power_preference: wgpu::PowerPreference::HighPerformance,
                ..Default::default()
            }));
            adapter.map(|adapter| (instance, adapter))
        };
        let mut found = None;
        if cfg!(windows) && !forced {
            let mut descriptor = wgpu::InstanceDescriptor::new_without_display_handle();
            descriptor.backends = wgpu::Backends::DX12;
            found = ask(descriptor).ok();
        }
        let (instance, adapter) = match found {
            Some(found) => found,
            None => ask(wgpu::InstanceDescriptor::new_without_display_handle_from_env()).map_err(|e| format!("no graphics card for the 3D: {e}"))?,
        };
        let info = adapter.get_info();
        // What the picture cannot do without, asked before anything is made (as Bevy and Ruffle do): the places of the
        // parts reach the vertex stage in a storage buffer, which an old OpenGL (3.3, ES 3.0) does not have. Said in
        // words here; otherwise the card refuses later with a text nobody can read.
        if !adapter.get_downlevel_capabilities().flags.contains(wgpu::DownlevelFlags::VERTEX_STORAGE) {
            return Err(format!("the graphics card is too old for the 3D ({}, {:?}): no storage buffers in the vertex stage", info.name, info.backend));
        }
        let (device, queue) = pollster::block_on(adapter.request_device(&wgpu::DeviceDescriptor {
            label: Some("ripieno-3d"),
            required_limits: wgpu::Limits::downlevel_defaults().using_resolution(adapter.limits()),
            ..Default::default()
        }))
        .map_err(|e| format!("the graphics card refused the 3D: {e}"))?;

        let errors = Arc::new(Mutex::new(String::new()));
        let sink = errors.clone();
        device.on_uncaptured_error(Arc::new(move |error| {
            if let Ok(mut text) = sink.lock() {
                if text.len() < 4000 {
                    text.push_str(&error.to_string());
                    text.push('\n');
                }
            }
        }));

        let shader = device.create_shader_module(wgpu::ShaderModuleDescriptor {
            label: Some("console"),
            source: wgpu::ShaderSource::Wgsl(include_str!("shader.wgsl").into()),
        });

        let uniform = |binding, visibility| wgpu::BindGroupLayoutEntry {
            binding,
            visibility,
            ty: wgpu::BindingType::Buffer { ty: wgpu::BufferBindingType::Uniform, has_dynamic_offset: false, min_binding_size: None },
            count: None,
        };
        let frame_layout = device.create_bind_group_layout(&wgpu::BindGroupLayoutDescriptor {
            label: Some("frame"),
            entries: &[
                uniform(0, wgpu::ShaderStages::VERTEX_FRAGMENT),
                wgpu::BindGroupLayoutEntry {
                    binding: 1,
                    visibility: wgpu::ShaderStages::VERTEX,
                    ty: wgpu::BindingType::Buffer {
                        ty: wgpu::BufferBindingType::Storage { read_only: true },
                        has_dynamic_offset: false,
                        min_binding_size: None,
                    },
                    count: None,
                },
            ],
        });
        let material_layout = device.create_bind_group_layout(&wgpu::BindGroupLayoutDescriptor {
            label: Some("material"),
            entries: &[
                uniform(0, wgpu::ShaderStages::FRAGMENT),
                wgpu::BindGroupLayoutEntry {
                    binding: 1,
                    visibility: wgpu::ShaderStages::FRAGMENT,
                    ty: wgpu::BindingType::Texture {
                        sample_type: wgpu::TextureSampleType::Float { filterable: true },
                        view_dimension: wgpu::TextureViewDimension::D2,
                        multisampled: false,
                    },
                    count: None,
                },
                wgpu::BindGroupLayoutEntry {
                    binding: 2,
                    visibility: wgpu::ShaderStages::FRAGMENT,
                    ty: wgpu::BindingType::Sampler(wgpu::SamplerBindingType::Filtering),
                    count: None,
                },
                // the small shape of the surface (normal map) with its roughness in the alpha
                wgpu::BindGroupLayoutEntry {
                    binding: 3,
                    visibility: wgpu::ShaderStages::FRAGMENT,
                    ty: wgpu::BindingType::Texture {
                        sample_type: wgpu::TextureSampleType::Float { filterable: true },
                        view_dimension: wgpu::TextureViewDimension::D2,
                        multisampled: false,
                    },
                    count: None,
                },
            ],
        });
        let shadow_layout = device.create_bind_group_layout(&wgpu::BindGroupLayoutDescriptor {
            label: Some("shadow"),
            entries: &[
                wgpu::BindGroupLayoutEntry {
                    binding: 0,
                    visibility: wgpu::ShaderStages::FRAGMENT,
                    ty: wgpu::BindingType::Texture {
                        sample_type: wgpu::TextureSampleType::Depth,
                        view_dimension: wgpu::TextureViewDimension::D2,
                        multisampled: false,
                    },
                    count: None,
                },
                wgpu::BindGroupLayoutEntry {
                    binding: 1,
                    visibility: wgpu::ShaderStages::FRAGMENT,
                    ty: wgpu::BindingType::Sampler(wgpu::SamplerBindingType::Comparison),
                    count: None,
                },
                // the depth of the picture itself, drawn first: the contact shading reads its neighbours in it, texel by
                // texel, as plain numbers (28 Dec 2026: «textureLoad from depth textures is not supported in GLSL», and
                // without Vulkan the 3D was black)
                wgpu::BindGroupLayoutEntry {
                    binding: 2,
                    visibility: wgpu::ShaderStages::FRAGMENT,
                    ty: wgpu::BindingType::Texture {
                        sample_type: wgpu::TextureSampleType::Float { filterable: false },
                        view_dimension: wgpu::TextureViewDimension::D2,
                        multisampled: false,
                    },
                    count: None,
                },
            ],
        });

        let vertex_layout = wgpu::VertexBufferLayout {
            array_stride: std::mem::size_of::<Vertex>() as u64,
            step_mode: wgpu::VertexStepMode::Vertex,
            attributes: &wgpu::vertex_attr_array![0 => Float32x3, 1 => Float32x3, 2 => Float32x2, 3 => Uint32],
        };
        let depth_state = |bias: wgpu::DepthBiasState| wgpu::DepthStencilState {
            format: DEPTH_FORMAT,
            depth_write_enabled: Some(true),
            depth_compare: Some(wgpu::CompareFunction::Less),
            stencil: wgpu::StencilState::default(),
            bias,
        };
        let primitive = wgpu::PrimitiveState { cull_mode: None, ..Default::default() };

        let main_layout = device.create_pipeline_layout(&wgpu::PipelineLayoutDescriptor {
            label: Some("main"),
            bind_group_layouts: &[Some(&frame_layout), Some(&material_layout), Some(&shadow_layout)],
            immediate_size: 0,
        });
        let main = device.create_render_pipeline(&wgpu::RenderPipelineDescriptor {
            label: Some("main"),
            layout: Some(&main_layout),
            vertex: wgpu::VertexState {
                module: &shader,
                entry_point: Some("vs"),
                buffers: &[Some(vertex_layout.clone())],
                compilation_options: Default::default(),
            },
            fragment: Some(wgpu::FragmentState {
                module: &shader,
                entry_point: Some("fs"),
                targets: &[Some(COLOUR_FORMAT.into())],
                compilation_options: Default::default(),
            }),
            primitive,
            depth_stencil: Some(depth_state(wgpu::DepthBiasState::default())),
            multisample: wgpu::MultisampleState { count: SAMPLES, ..Default::default() },
            multiview_mask: None,
            cache: None,
        });
        let shadow_pipeline_layout = device.create_pipeline_layout(&wgpu::PipelineLayoutDescriptor {
            label: Some("shadow"),
            bind_group_layouts: &[Some(&frame_layout)],
            immediate_size: 0,
        });
        let shadow = device.create_render_pipeline(&wgpu::RenderPipelineDescriptor {
            label: Some("shadow"),
            layout: Some(&shadow_pipeline_layout),
            vertex: wgpu::VertexState {
                module: &shader,
                entry_point: Some("vs_shadow"),
                buffers: &[Some(vertex_layout.clone())],
                compilation_options: Default::default(),
            },
            fragment: None,
            primitive,
            depth_stencil: Some(depth_state(wgpu::DepthBiasState { constant: 2, slope_scale: 2.0, clamp: 0.0 })),
            multisample: Default::default(),
            multiview_mask: None,
            cache: None,
        });

        // the picture's own depth, drawn before the console (one sample a pixel) for the contact shading
        let depth_only = device.create_render_pipeline(&wgpu::RenderPipelineDescriptor {
            label: Some("depth"),
            layout: Some(&shadow_pipeline_layout),
            vertex: wgpu::VertexState {
                module: &shader,
                entry_point: Some("vs_depth"),
                buffers: &[Some(vertex_layout)],
                compilation_options: Default::default(),
            },
            fragment: None,
            primitive,
            depth_stencil: Some(depth_state(wgpu::DepthBiasState::default())),
            multisample: Default::default(),
            multiview_mask: None,
            cache: None,
        });

        let frame_buffer = device.create_buffer(&wgpu::BufferDescriptor {
            label: Some("frame"),
            size: std::mem::size_of::<FrameUniform>() as u64,
            usage: wgpu::BufferUsages::UNIFORM | wgpu::BufferUsages::COPY_DST,
            mapped_at_creation: false,
        });
        let nodes_buffer = device.create_buffer(&wgpu::BufferDescriptor {
            label: Some("nodes"),
            size: (MAX_NODES * 64) as u64,
            usage: wgpu::BufferUsages::STORAGE | wgpu::BufferUsages::COPY_DST,
            mapped_at_creation: false,
        });
        let frame_bind = device.create_bind_group(&wgpu::BindGroupDescriptor {
            label: Some("frame"),
            layout: &frame_layout,
            entries: &[
                wgpu::BindGroupEntry { binding: 0, resource: frame_buffer.as_entire_binding() },
                wgpu::BindGroupEntry { binding: 1, resource: nodes_buffer.as_entire_binding() },
            ],
        });

        let sampler = device.create_sampler(&wgpu::SamplerDescriptor {
            label: Some("wood"),
            address_mode_u: wgpu::AddressMode::Repeat,
            address_mode_v: wgpu::AddressMode::Repeat,
            mag_filter: wgpu::FilterMode::Linear,
            min_filter: wgpu::FilterMode::Linear,
            mipmap_filter: wgpu::MipmapFilterMode::Linear,
            anisotropy_clamp: 8,
            ..Default::default()
        });
        let shadow_texture = device.create_texture(&wgpu::TextureDescriptor {
            label: Some("shadow"),
            size: wgpu::Extent3d { width: SHADOW_SIZE, height: SHADOW_SIZE, depth_or_array_layers: 1 },
            mip_level_count: 1,
            sample_count: 1,
            dimension: wgpu::TextureDimension::D2,
            format: DEPTH_FORMAT,
            usage: wgpu::TextureUsages::RENDER_ATTACHMENT | wgpu::TextureUsages::TEXTURE_BINDING,
            view_formats: &[],
        });
        let shadow_view = shadow_texture.create_view(&Default::default());
        let shadow_sampler = device.create_sampler(&wgpu::SamplerDescriptor {
            label: Some("shadow"),
            mag_filter: wgpu::FilterMode::Linear,
            min_filter: wgpu::FilterMode::Linear,
            compare: Some(wgpu::CompareFunction::LessEqual),
            ..Default::default()
        });
        let flat = device
            .create_texture(&wgpu::TextureDescriptor {
                label: None,
                size: wgpu::Extent3d { width: 1, height: 1, depth_or_array_layers: 1 },
                mip_level_count: 1,
                sample_count: 1,
                dimension: wgpu::TextureDimension::D2,
                format: wgpu::TextureFormat::Bgra8Unorm,
                usage: wgpu::TextureUsages::TEXTURE_BINDING | wgpu::TextureUsages::COPY_DST,
                view_formats: &[],
            })
            .create_view(&Default::default());
        let mut engine = Engine {
            adapter: format!("{} ({:?}, {:?})", info.name, info.backend, info.device_type),
            white: device.create_texture(&wgpu::TextureDescriptor {
                label: None,
                size: wgpu::Extent3d { width: 1, height: 1, depth_or_array_layers: 1 },
                mip_level_count: 1,
                sample_count: 1,
                dimension: wgpu::TextureDimension::D2,
                format: COLOUR_FORMAT,
                usage: wgpu::TextureUsages::TEXTURE_BINDING | wgpu::TextureUsages::COPY_DST,
                view_formats: &[],
            })
            .create_view(&Default::default()),
            device,
            queue,
            main,
            shadow,
            frame_buffer,
            nodes_buffer,
            frame_bind,
            material_layout,
            sampler,
            shadow_view,
            shadow_layout,
            shadow_sampler,
            depth_only,
            flat,
            options: [1.0; 4],
            nodes: vec![IDENTITY],
            nodes_dirty: true,
            shadow_dirty: true,
            materials: Vec::new(),
            low: Vec3::splat(f32::MAX),
            high: Vec3::splat(f32::MIN),
            target: None,
            instance,
            card: adapter,
            screen: None,
            errors,
        };
        engine.clear();
        // A shader or a pipeline the card's own language cannot say (28 Dec 2026: OpenGL and the depth read) is refused
        // while it is made: told now as the reason the 3D does not start, never left as a black picture.
        engine.take_errors().map_err(|e| format!("the graphics card cannot draw the 3D ({}, {:?}): {e}", info.name, info.backend))?;
        Ok(engine)
    }

    /// Forgets the scene (another organ, another look); the device and the pipelines stay.
    pub fn clear(&mut self) {
        self.materials.clear();
        self.nodes = vec![IDENTITY];
        self.nodes_dirty = true;
        self.shadow_dirty = true;
        self.low = Vec3::splat(f32::MAX);
        self.high = Vec3::splat(f32::MIN);
    }

    /// What is drawn: shadows, contact shading, reflections, wood relief (each on or off). All on at the start.
    pub fn set_quality(&mut self, shadows: bool, contact: bool, reflections: bool, relief: bool) {
        let flag = |on: bool| if on { 1.0 } else { 0.0 };
        self.options = [flag(shadows), flag(contact), flag(reflections), flag(relief)];
        self.shadow_dirty = true;
    }

    /// The depth of the picture drawn first (one sample a pixel) and the group that hands it, with the shadows, to the
    /// console's shader.
    fn prepass(&self, width: u32, height: u32) -> (wgpu::TextureView, wgpu::BindGroup) {
        let view = self
            .device
            .create_texture(&wgpu::TextureDescriptor {
                label: Some("prepass"),
                size: wgpu::Extent3d { width, height, depth_or_array_layers: 1 },
                mip_level_count: 1,
                sample_count: 1,
                dimension: wgpu::TextureDimension::D2,
                format: DEPTH_FORMAT,
                usage: wgpu::TextureUsages::RENDER_ATTACHMENT | wgpu::TextureUsages::TEXTURE_BINDING,
                view_formats: &[],
            })
            .create_view(&Default::default());
        let bind = self.device.create_bind_group(&wgpu::BindGroupDescriptor {
            label: Some("shadow"),
            layout: &self.shadow_layout,
            entries: &[
                wgpu::BindGroupEntry { binding: 0, resource: wgpu::BindingResource::TextureView(&self.shadow_view) },
                wgpu::BindGroupEntry { binding: 1, resource: wgpu::BindingResource::Sampler(&self.shadow_sampler) },
                wgpu::BindGroupEntry { binding: 2, resource: wgpu::BindingResource::TextureView(&view) },
            ],
        });
        (view, bind)
    }

    /// Every node's matrix at once (node 0 first); must come before the meshes, whose size is measured with them.
    pub fn set_nodes(&mut self, matrices: &[[f32; 16]]) -> Result<(), String> {
        if matrices.len() > MAX_NODES {
            return Err(format!("too many moving parts: {} (at most {MAX_NODES})", matrices.len()));
        }
        self.nodes = matrices.to_vec();
        if self.nodes.is_empty() {
            self.nodes.push(IDENTITY);
        }
        self.nodes_dirty = true;
        self.shadow_dirty = true;
        Ok(())
    }

    /// One key or knob moved.
    pub fn set_node(&mut self, index: usize, matrix: [f32; 16]) {
        if index < self.nodes.len() {
            self.nodes[index] = matrix;
            // a knob drawn out throws another shadow: the shadows are drawn again with the next picture
            self.shadow_dirty = true;
            self.queue.write_buffer(&self.nodes_buffer, (index * 64) as u64, bytemuck::bytes_of(&matrix));
        }
    }

    /// `pixels`: the picture of the surface (wood, lettering), blue-green-red-alpha in sRGB, or empty for a plain colour.
    /// `bumps`: the small shape of the surface as a normal map (x in red, y in green, z in blue; the roughness of each
    /// point in the alpha, 128 = the face's own), or empty.
    pub fn add_material(&mut self, colour: [f32; 4], gloss: f32, metal: f32, pixels: &[u8], width: u32, height: u32, bumps: &[u8], bumps_width: u32, bumps_height: u32) -> u32 {
        let whole = |pixels: &[u8], width: u32, height: u32| width > 0 && height > 0 && pixels.len() as u64 >= width as u64 * height as u64 * 4;
        let has_picture = whole(pixels, width, height);
        let has_bumps = whole(bumps, bumps_width, bumps_height);
        let picture = has_picture.then(|| self.picture(pixels, width, height, COLOUR_FORMAT));
        let relief = has_bumps.then(|| self.picture(bumps, bumps_width, bumps_height, wgpu::TextureFormat::Bgra8Unorm));
        let flag = |on: bool| if on { 1.0 } else { 0.0 };
        let uniform = MaterialUniform { colour, params: [gloss, metal, flag(has_picture), flag(has_bumps)] };
        let buffer = wgpu::util::DeviceExt::create_buffer_init(
            &self.device,
            &wgpu::util::BufferInitDescriptor { label: Some("material"), contents: bytemuck::bytes_of(&uniform), usage: wgpu::BufferUsages::UNIFORM },
        );
        let bind = self.device.create_bind_group(&wgpu::BindGroupDescriptor {
            label: Some("material"),
            layout: &self.material_layout,
            entries: &[
                wgpu::BindGroupEntry { binding: 0, resource: buffer.as_entire_binding() },
                wgpu::BindGroupEntry { binding: 1, resource: wgpu::BindingResource::TextureView(picture.as_ref().unwrap_or(&self.white)) },
                wgpu::BindGroupEntry { binding: 2, resource: wgpu::BindingResource::Sampler(&self.sampler) },
                wgpu::BindGroupEntry { binding: 3, resource: wgpu::BindingResource::TextureView(relief.as_ref().unwrap_or(&self.flat)) },
            ],
        });
        self.materials.push(Material { bind, vertices: Vec::new(), indices: Vec::new(), buffers: None });
        (self.materials.len() - 1) as u32
    }

    /// The picture on the card with its smaller copies (mip levels): far wood neither glitters nor crawls when turned.
    fn picture(&self, pixels: &[u8], width: u32, height: u32, format: wgpu::TextureFormat) -> wgpu::TextureView {
        let levels = 32 - width.max(height).leading_zeros();
        let texture = self.device.create_texture(&wgpu::TextureDescriptor {
            label: Some("picture"),
            size: wgpu::Extent3d { width, height, depth_or_array_layers: 1 },
            mip_level_count: levels,
            sample_count: 1,
            dimension: wgpu::TextureDimension::D2,
            format,
            usage: wgpu::TextureUsages::TEXTURE_BINDING | wgpu::TextureUsages::COPY_DST,
            view_formats: &[],
        });
        let (mut w, mut h) = (width, height);
        let mut level = pixels[..(width * height * 4) as usize].to_vec();
        for mip in 0..levels {
            self.queue.write_texture(
                wgpu::TexelCopyTextureInfo { texture: &texture, mip_level: mip, origin: wgpu::Origin3d::ZERO, aspect: wgpu::TextureAspect::All },
                &level,
                wgpu::TexelCopyBufferLayout { offset: 0, bytes_per_row: Some(w * 4), rows_per_image: Some(h) },
                wgpu::Extent3d { width: w, height: h, depth_or_array_layers: 1 },
            );
            let (nw, nh) = ((w / 2).max(1), (h / 2).max(1));
            let mut next = vec![0u8; (nw * nh * 4) as usize];
            for y in 0..nh {
                for x in 0..nw {
                    let (x0, y0) = ((x * 2).min(w - 1), (y * 2).min(h - 1));
                    let (x1, y1) = ((x * 2 + 1).min(w - 1), (y * 2 + 1).min(h - 1));
                    for c in 0..4 {
                        let at = |px: u32, py: u32| level[((py * w + px) * 4 + c) as usize] as u32;
                        next[((y * nw + x) * 4 + c) as usize] = ((at(x0, y0) + at(x1, y0) + at(x0, y1) + at(x1, y1) + 2) / 4) as u8;
                    }
                }
            }
            level = next;
            w = nw;
            h = nh;
        }
        texture.create_view(&Default::default())
    }

    pub fn add_mesh(&mut self, material: u32, vertices: &[Vertex], indices: &[u32]) -> Result<(), String> {
        let nodes = &self.nodes;
        let Some(m) = self.materials.get_mut(material as usize) else {
            return Err(format!("unknown material {material}"));
        };
        let base = m.vertices.len() as u32;
        for v in vertices {
            let place = Mat4::from_cols_array(nodes.get(v.node as usize).unwrap_or(&IDENTITY));
            let p = place.transform_point3(Vec3::from(v.position));
            self.low = self.low.min(p);
            self.high = self.high.max(p);
        }
        m.vertices.extend_from_slice(vertices);
        m.indices.extend(indices.iter().map(|i| i + base));
        m.buffers = None;
        self.shadow_dirty = true;
        Ok(())
    }

    fn target(&mut self, width: u32, height: u32) {
        if matches!(&self.target, Some(t) if t.width == width && t.height == height) {
            return;
        }
        let size = wgpu::Extent3d { width, height, depth_or_array_layers: 1 };
        let texture = |label, format, samples, usage| {
            self.device.create_texture(&wgpu::TextureDescriptor {
                label: Some(label),
                size,
                mip_level_count: 1,
                sample_count: samples,
                dimension: wgpu::TextureDimension::D2,
                format,
                usage,
                view_formats: &[],
            })
        };
        let resolved = texture("picture", COLOUR_FORMAT, 1, wgpu::TextureUsages::RENDER_ATTACHMENT | wgpu::TextureUsages::COPY_SRC);
        let row_bytes = (width * 4).div_ceil(256) * 256;
        let (prepass, bind) = self.prepass(width, height);
        self.target = Some(Target {
            prepass,
            bind,
            width,
            height,
            colour: texture("colour", COLOUR_FORMAT, SAMPLES, wgpu::TextureUsages::RENDER_ATTACHMENT).create_view(&Default::default()),
            depth: texture("depth", DEPTH_FORMAT, SAMPLES, wgpu::TextureUsages::RENDER_ATTACHMENT).create_view(&Default::default()),
            resolved_view: resolved.create_view(&Default::default()),
            resolved,
            readback: self.device.create_buffer(&wgpu::BufferDescriptor {
                label: Some("readback"),
                size: row_bytes as u64 * height as u64,
                usage: wgpu::BufferUsages::COPY_DST | wgpu::BufferUsages::MAP_READ,
                mapped_at_creation: false,
            }),
            row_bytes,
        });
    }

    /// The light's own view of the whole scene, for the shadows.
    fn light(&self) -> Mat4 {
        if self.low.x > self.high.x {
            return Mat4::IDENTITY;
        }
        let centre = (self.low + self.high) / 2.0;
        let radius = ((self.high - self.low).length() / 2.0).max(1.0);
        let direction = KEY_DIR.normalize();
        let view = Mat4::look_at_rh(centre - direction * radius * 2.0, centre, Vec3::Z);
        Mat4::orthographic_rh(-radius, radius, -radius, radius, 0.1, radius * 4.0) * view
    }

    /// What every picture needs first: the moved matrices and the new meshes on the card, the camera and the lights.
    fn prepare(&mut self, view_proj: [f32; 16], eye: [f32; 3], width: u32, height: u32) {
        if self.nodes_dirty {
            self.queue.write_buffer(&self.nodes_buffer, 0, bytemuck::cast_slice(&self.nodes));
            self.nodes_dirty = false;
        }
        for m in &mut self.materials {
            if m.buffers.is_none() && !m.indices.is_empty() {
                let make = |contents, usage| wgpu::util::DeviceExt::create_buffer_init(&self.device, &wgpu::util::BufferInitDescriptor { label: None, contents, usage });
                m.buffers = Some((make(bytemuck::cast_slice(&m.vertices), wgpu::BufferUsages::VERTEX), make(bytemuck::cast_slice(&m.indices), wgpu::BufferUsages::INDEX)));
            }
        }
        let dir = |v: Vec3| { let n = v.normalize(); [n.x, n.y, n.z, 0.0] };
        let frame = FrameUniform {
            view_proj,
            light_vp: self.light().to_cols_array(),
            eye: [eye[0], eye[1], eye[2], 1.0],
            key_dir: dir(KEY_DIR),
            key_col: KEY_COLOUR,
            fill_dir: dir(FILL_DIR),
            fill_col: FILL_COLOUR,
            ambient: AMBIENT,
            inv_view_proj: Mat4::from_cols_array(&view_proj).inverse().to_cols_array(),
            options: self.options,
            viewport: [width as f32, height as f32, CONTACT_RADIUS, CONTACT_STRENGTH],
        };
        self.queue.write_buffer(&self.frame_buffer, 0, bytemuck::bytes_of(&frame));
    }

    /// The shadows (only when what they depend on changed: never for a camera turning) and the console, drawn into
    /// `colour` and `depth` and resolved into `resolved`.
    #[allow(clippy::too_many_arguments)]
    fn passes(&mut self, encoder: &mut wgpu::CommandEncoder, colour: &wgpu::TextureView, depth: &wgpu::TextureView, prepass: &wgpu::TextureView, bind: &wgpu::BindGroup, resolved: &wgpu::TextureView, background: [f32; 3]) {
        if self.shadow_dirty {
            let mut pass = encoder.begin_render_pass(&wgpu::RenderPassDescriptor {
                label: Some("shadow"),
                color_attachments: &[],
                depth_stencil_attachment: Some(wgpu::RenderPassDepthStencilAttachment {
                    view: &self.shadow_view,
                    depth_ops: Some(wgpu::Operations { load: wgpu::LoadOp::Clear(1.0), store: wgpu::StoreOp::Store }),
                    stencil_ops: None,
                }),
                ..Default::default()
            });
            pass.set_pipeline(&self.shadow);
            pass.set_bind_group(0, &self.frame_bind, &[]);
            Self::draw(&mut pass, &self.materials, false);
        }
        self.shadow_dirty = false;
        if self.options[1] > 0.5 {
            let mut pass = encoder.begin_render_pass(&wgpu::RenderPassDescriptor {
                label: Some("depth"),
                color_attachments: &[],
                depth_stencil_attachment: Some(wgpu::RenderPassDepthStencilAttachment {
                    view: prepass,
                    depth_ops: Some(wgpu::Operations { load: wgpu::LoadOp::Clear(1.0), store: wgpu::StoreOp::Store }),
                    stencil_ops: None,
                }),
                ..Default::default()
            });
            pass.set_pipeline(&self.depth_only);
            pass.set_bind_group(0, &self.frame_bind, &[]);
            Self::draw(&mut pass, &self.materials, false);
        }
        let clear = wgpu::Color { r: background[0] as f64, g: background[1] as f64, b: background[2] as f64, a: 1.0 };
        let mut pass = encoder.begin_render_pass(&wgpu::RenderPassDescriptor {
            label: Some("console"),
            color_attachments: &[Some(wgpu::RenderPassColorAttachment {
                view: colour,
                depth_slice: None,
                resolve_target: Some(resolved),
                ops: wgpu::Operations { load: wgpu::LoadOp::Clear(clear), store: wgpu::StoreOp::Discard },
            })],
            depth_stencil_attachment: Some(wgpu::RenderPassDepthStencilAttachment {
                view: depth,
                depth_ops: Some(wgpu::Operations { load: wgpu::LoadOp::Clear(1.0), store: wgpu::StoreOp::Discard }),
                stencil_ops: None,
            }),
            ..Default::default()
        });
        pass.set_pipeline(&self.main);
        pass.set_bind_group(0, &self.frame_bind, &[]);
        pass.set_bind_group(2, bind, &[]);
        Self::draw(&mut pass, &self.materials, true);
    }

    fn take_errors(&self) -> Result<(), String> {
        let mut errors = self.errors.lock().unwrap();
        if errors.is_empty() { Ok(()) } else { Err(std::mem::take(&mut *errors)) }
    }

    /// Draws one picture off screen. `out`: where to write it (blue-green-red-alpha, `width * height * 4` bytes), or
    /// None to draw only and wait for the card (to time it).
    pub fn render(&mut self, width: u32, height: u32, view_proj: [f32; 16], eye: [f32; 3], background: [f32; 3], out: Option<&mut [u8]>) -> Result<(), String> {
        if width == 0 || height == 0 {
            return Err("empty picture".into());
        }
        self.target(width, height);
        self.prepare(view_proj, eye, width, height);
        let (colour, depth, prepass, bind, resolved) = {
            let t = self.target.as_ref().unwrap();
            (t.colour.clone(), t.depth.clone(), t.prepass.clone(), t.bind.clone(), t.resolved_view.clone())
        };
        let mut encoder = self.device.create_command_encoder(&Default::default());
        self.passes(&mut encoder, &colour, &depth, &prepass, &bind, &resolved, background);
        let target = self.target.as_ref().unwrap();
        if out.is_some() {
            encoder.copy_texture_to_buffer(
                wgpu::TexelCopyTextureInfo { texture: &target.resolved, mip_level: 0, origin: wgpu::Origin3d::ZERO, aspect: wgpu::TextureAspect::All },
                wgpu::TexelCopyBufferInfo {
                    buffer: &target.readback,
                    layout: wgpu::TexelCopyBufferLayout { offset: 0, bytes_per_row: Some(target.row_bytes), rows_per_image: Some(height) },
                },
                wgpu::Extent3d { width, height, depth_or_array_layers: 1 },
            );
        }
        self.queue.submit([encoder.finish()]);

        if let Some(out) = out {
            if out.len() < (width * height * 4) as usize {
                return Err("picture buffer too small".into());
            }
            let slice = target.readback.slice(..);
            slice.map_async(wgpu::MapMode::Read, |_| {});
            let read = self.wait().and_then(|_| {
                let data = slice.get_mapped_range().map_err(|e| e.to_string())?;
                let row = (width * 4) as usize;
                for y in 0..height as usize {
                    let from = y * target.row_bytes as usize;
                    out[y * row..(y + 1) * row].copy_from_slice(&data[from..from + row]);
                }
                Ok(())
            });
            // Also when it failed: a buffer left mapped made every later picture fail
            target.readback.unmap();
            read?;
        } else {
            self.wait()?;
        }
        self.take_errors()
    }

    /// Draws straight into a window of the program from now on (`present`): the picture never leaves the card.
    /// `kind`: 0 = Windows (`window` is the HWND), 1 = X11 (`window` the XID, `display` the Display*), 2 = macOS
    /// (`window` is the NSView). `vsync`: wait for the screen at every picture (the normal way), or not (to time it).
    pub fn attach(&mut self, kind: u32, window: usize, display: usize, width: u32, height: u32, vsync: bool) -> Result<(), String> {
        use std::ffi::c_void;
        use std::ptr::NonNull;
        use wgpu::rwh::*;
        self.screen = None;
        let none = || "no window to draw into".to_string();
        let (raw_window, raw_display) = match kind {
            0 => {
                let mut handle = Win32WindowHandle::new(std::num::NonZeroIsize::new(window as isize).ok_or_else(none)?);
                // Vulkan also wants the program the window belongs to
                handle.hinstance = std::num::NonZeroIsize::new(window_instance(window as isize));
                (RawWindowHandle::Win32(handle), RawDisplayHandle::Windows(WindowsDisplayHandle::new()))
            }
            1 => (
                RawWindowHandle::Xlib(XlibWindowHandle::new(window as _)),
                RawDisplayHandle::Xlib(XlibDisplayHandle::new(NonNull::new(display as *mut c_void), 0)),
            ),
            2 => (
                RawWindowHandle::AppKit(AppKitWindowHandle::new(NonNull::new(window as *mut c_void).ok_or_else(none)?)),
                RawDisplayHandle::AppKit(AppKitDisplayHandle::new()),
            ),
            _ => return Err(format!("unknown kind of window: {kind}")),
        };
        let surface = unsafe {
            self.instance.create_surface_unsafe(wgpu::SurfaceTargetUnsafe::RawHandle { raw_display_handle: Some(raw_display), raw_window_handle: raw_window })
        }
        .map_err(|e| format!("the window cannot be drawn into: {e}"))?;
        let caps = surface.get_capabilities(&self.card);
        // the pipelines write sRGB: a window that only offers the plain format is drawn through an sRGB view of it
        let format = if caps.formats.contains(&COLOUR_FORMAT) {
            COLOUR_FORMAT
        } else if caps.formats.contains(&wgpu::TextureFormat::Bgra8Unorm) {
            wgpu::TextureFormat::Bgra8Unorm
        } else {
            return Err(format!("the window offers no usable format: {:?}", caps.formats));
        };
        let free = [wgpu::PresentMode::Immediate, wgpu::PresentMode::Mailbox];
        let present_mode = if vsync { None } else { free.into_iter().find(|m| caps.present_modes.contains(m)) }.unwrap_or(wgpu::PresentMode::Fifo);
        let config = wgpu::SurfaceConfiguration {
            usage: wgpu::TextureUsages::RENDER_ATTACHMENT,
            format,
            width: 1,
            height: 1,
            present_mode,
            desired_maximum_frame_latency: 1,
            color_space: Default::default(),
            alpha_mode: caps.alpha_modes.first().copied().unwrap_or(wgpu::CompositeAlphaMode::Auto),
            view_formats: if format == COLOUR_FORMAT { vec![] } else { vec![COLOUR_FORMAT] },
        };
        self.screen = Some(Screen { surface, config, attachments: None });
        self.resize(width, height);
        self.take_errors()
    }

    /// The window changed size (pixels).
    pub fn resize(&mut self, width: u32, height: u32) {
        let Some(screen) = &mut self.screen else { return };
        screen.config.width = width.max(1);
        screen.config.height = height.max(1);
        screen.surface.configure(&self.device, &screen.config);
        let size = wgpu::Extent3d { width: screen.config.width, height: screen.config.height, depth_or_array_layers: 1 };
        let make = |format| {
            self.device
                .create_texture(&wgpu::TextureDescriptor {
                    label: Some("screen"),
                    size,
                    mip_level_count: 1,
                    sample_count: SAMPLES,
                    dimension: wgpu::TextureDimension::D2,
                    format,
                    usage: wgpu::TextureUsages::RENDER_ATTACHMENT,
                    view_formats: &[],
                })
                .create_view(&Default::default())
        };
        let (colour, depth) = (make(COLOUR_FORMAT), make(DEPTH_FORMAT));
        let (width, height) = (size.width, size.height);
        let (prepass, bind) = self.prepass(width, height);
        if let Some(screen) = &mut self.screen {
            screen.attachments = Some((colour, depth, prepass, bind));
        }
    }

    /// No window any more (it is closing): to call before the window goes.
    pub fn detach(&mut self) {
        self.screen = None;
    }

    /// Draws one picture into the attached window and shows it. Ok(false): nothing shown this time (the window is
    /// covered or was just resized), to ask again.
    pub fn present(&mut self, view_proj: [f32; 16], eye: [f32; 3], background: [f32; 3]) -> Result<bool, String> {
        let Some(screen) = &self.screen else { return Err("no window attached".into()) };
        let frame = match screen.surface.get_current_texture() {
            wgpu::CurrentSurfaceTexture::Success(frame) | wgpu::CurrentSurfaceTexture::Suboptimal(frame) => frame,
            wgpu::CurrentSurfaceTexture::Outdated | wgpu::CurrentSurfaceTexture::Lost => {
                screen.surface.configure(&self.device, &screen.config);
                return Ok(false);
            }
            wgpu::CurrentSurfaceTexture::Timeout | wgpu::CurrentSurfaceTexture::Occluded => return Ok(false),
            wgpu::CurrentSurfaceTexture::Validation => return self.take_errors().map(|_| false),
        };
        let Some((colour, depth, prepass, bind)) = screen.attachments.clone() else { return Ok(false) };
        let (width, height) = (screen.config.width, screen.config.height);
        let resolved = frame.texture.create_view(&wgpu::TextureViewDescriptor { format: Some(COLOUR_FORMAT), ..Default::default() });
        self.prepare(view_proj, eye, width, height);
        let mut encoder = self.device.create_command_encoder(&Default::default());
        self.passes(&mut encoder, &colour, &depth, &prepass, &bind, &resolved, background);
        self.queue.submit([encoder.finish()]);
        self.queue.present(frame);
        self.take_errors().map(|_| true)
    }
    fn wait(&self) -> Result<(), String> {
        // Never for ever: a card that hangs kept the caller (and whoever waited for it) inside this call
        self.device.poll(wgpu::PollType::Wait { submission_index: None, timeout: Some(std::time::Duration::from_secs(20)) }).map(|_| ()).map_err(|e| e.to_string())
    }

    fn draw(pass: &mut wgpu::RenderPass<'_>, materials: &[Material], with_material: bool) {
        for m in materials {
            let Some((vertices, indices)) = &m.buffers else { continue };
            if with_material {
                pass.set_bind_group(1, &m.bind, &[]);
            }
            pass.set_vertex_buffer(0, vertices.slice(..));
            pass.set_index_buffer(indices.slice(..), wgpu::IndexFormat::Uint32);
            pass.draw_indexed(0..m.indices.len() as u32, 0, 0..1);
        }
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    /// The renderer starts on this machine's card and draws an empty picture.
    #[test]
    fn starts_and_draws() {
        let mut engine = Engine::new().expect("engine");
        println!("card: {}", engine.adapter);
        let mut out = vec![0u8; 64 * 64 * 4];
        engine.render(64, 64, IDENTITY, [0.0; 3], [0.0, 0.5, 0.0], Some(&mut out)).expect("render");
        assert!(out[1] > 100, "the background was not drawn");
    }
}
