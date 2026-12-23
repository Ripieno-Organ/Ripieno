//! Zero-latency convolution reverb: the port of ConvolutionReverb.Process and Fft (src/Ripieno.Player.Engine/Sound).
//! The response arrives already prepared (delay in front, first partition trimmed, normalised): building it is slow
//! work that stays outside the audio thread, in C#. The first TAIL_START frames are convolved by the caller in
//! partitions of HEAD_PARTITION frames, the rest in partitions of TAIL_PARTITION frames on a worker thread that has a
//! whole partition of slack. Nothing allocates after construction.

use std::cell::UnsafeCell;
use std::sync::Arc;
use std::sync::atomic::{AtomicBool, AtomicI32, AtomicI64, Ordering};
use std::thread::{self, JoinHandle};

pub const HEAD_PARTITION: usize = 256;
pub const TAIL_PARTITION: usize = 4096;
/// Where the tail begins: two tail partitions, so the worker has one of slack.
pub const TAIL_START: usize = 2 * TAIL_PARTITION;
const TAIL_SLOTS: usize = 4;

/// In-place radix-2 complex FFT in single precision, re/im split; the inverse divides by N.
struct Fft {
    size: usize,
    cos: Vec<f32>, // stage with half-length h uses entries [h, 2h)
    sin: Vec<f32>,
    reverse: Vec<u32>,
}

impl Fft {
    fn new(size: usize) -> Fft {
        assert!(size >= 2 && size.is_power_of_two());
        let mut cos = vec![0.0f32; size];
        let mut sin = vec![0.0f32; size];
        let mut half = 1;
        while half < size {
            for k in 0..half {
                let a = -std::f64::consts::PI * k as f64 / half as f64;
                cos[half + k] = a.cos() as f32;
                sin[half + k] = a.sin() as f32;
            }
            half <<= 1;
        }
        let bits = size.trailing_zeros();
        let reverse = (0..size as u32).map(|i| i.reverse_bits() >> (32 - bits)).collect();
        Fft { size, cos, sin, reverse }
    }

    fn forward(&self, re: &mut [f32], im: &mut [f32]) {
        self.transform(re, im, 1.0);
    }

    fn inverse(&self, re: &mut [f32], im: &mut [f32]) {
        self.transform(re, im, -1.0);
        let scale = 1.0 / self.size as f32;
        for i in 0..self.size {
            re[i] *= scale;
            im[i] *= scale;
        }
    }

    fn transform(&self, re: &mut [f32], im: &mut [f32], sign: f32) {
        let n = self.size;
        let (re, im) = (&mut re[..n], &mut im[..n]);
        for i in 0..n {
            let j = self.reverse[i] as usize;
            if j > i {
                re.swap(i, j);
                im.swap(i, j);
            }
        }
        let mut half = 1;
        while half < n {
            let len = half << 1;
            let (cos, sin) = (&self.cos[half..len], &self.sin[half..len]);
            let mut start = 0;
            while start < n {
                let (ra, rb) = re[start..start + len].split_at_mut(half);
                let (ia, ib) = im[start..start + len].split_at_mut(half);
                for k in 0..half {
                    let (wr, wi) = (cos[k], sign * sin[k]);
                    let (xr, xi) = (rb[k], ib[k]);
                    let yr = xr * wr - xi * wi;
                    let yi = xr * wi + xi * wr;
                    rb[k] = ra[k] - yr;
                    ib[k] = ia[k] - yi;
                    ra[k] += yr;
                    ia[k] += yi;
                }
                start += len;
            }
            half = len;
        }
    }
}

/// Uniformly partitioned overlap-save convolution of a stereo signal with a stereo response, one call per partition
/// of input. Both channels ride one complex FFT (L in the real part, R in the imaginary one); the two spectra are
/// separated by Hermitian symmetry, multiplied and accumulated against the response's partitions (a frequency-domain
/// delay line), then recombined so one inverse FFT yields both channels.
struct PartitionedConvolver {
    size: usize,
    bins: usize,
    stride: usize,
    partitions: usize,
    fft: Fft,
    re: Vec<f32>,
    im: Vec<f32>,
    prev_l: Vec<f32>,
    prev_r: Vec<f32>,
    ir: Vec<Vec<f32>>,  // per partition: [Lre | Lim | Rre | Rim], stride each
    fdl: Vec<Vec<f32>>, // input spectra, same layout, ring of `partitions`
    acc: Vec<f32>,
    slot: usize,
}

impl PartitionedConvolver {
    fn new(size: usize, ir_left: &[f32], ir_right: &[f32]) -> PartitionedConvolver {
        let bins = size + 1;
        let stride = (bins + 15) & !15;
        let partitions = ((ir_left.len() + size - 1) / size).max(1);
        let mut c = PartitionedConvolver {
            size,
            bins,
            stride,
            partitions,
            fft: Fft::new(2 * size),
            re: vec![0.0; 2 * size],
            im: vec![0.0; 2 * size],
            prev_l: vec![0.0; size],
            prev_r: vec![0.0; size],
            ir: Vec::with_capacity(partitions),
            fdl: (0..partitions).map(|_| vec![0.0; 4 * stride]).collect(),
            acc: vec![0.0; 4 * stride],
            slot: 0,
        };
        for p in 0..partitions {
            c.re.fill(0.0);
            c.im.fill(0.0);
            let from = p * size;
            if from < ir_left.len() {
                let count = size.min(ir_left.len() - from);
                c.re[..count].copy_from_slice(&ir_left[from..from + count]);
                c.im[..count].copy_from_slice(&ir_right[from..from + count]);
            }
            c.fft.forward(&mut c.re, &mut c.im);
            let mut target = vec![0.0; 4 * stride];
            separate(&c.re, &c.im, &mut target, size, bins, stride);
            c.ir.push(target);
        }
        c
    }

    fn process(&mut self, in_l: &[f32], in_r: &[f32], out_l: &mut [f32], out_r: &mut [f32]) {
        let (size, n, s) = (self.size, 2 * self.size, self.stride);
        self.re[..size].copy_from_slice(&self.prev_l);
        self.re[size..].copy_from_slice(in_l);
        self.im[..size].copy_from_slice(&self.prev_r);
        self.im[size..].copy_from_slice(in_r);
        self.prev_l.copy_from_slice(in_l);
        self.prev_r.copy_from_slice(in_r);
        self.fft.forward(&mut self.re, &mut self.im);
        separate(&self.re, &self.im, &mut self.fdl[self.slot], size, self.bins, s);

        self.acc.fill(0.0);
        let mut slot = self.slot;
        for p in 0..self.partitions {
            multiply_accumulate(&self.fdl[slot], &self.ir[p], &mut self.acc, s);
            slot = if slot == 0 { self.partitions - 1 } else { slot - 1 };
        }
        self.slot = (self.slot + 1) % self.partitions;

        // Z = Y_L + i Y_R: one inverse FFT gives y_L in the real part and y_R in the imaginary one
        for k in 0..self.bins {
            let (lr, li, rr, ri) = (self.acc[k], self.acc[s + k], self.acc[2 * s + k], self.acc[3 * s + k]);
            self.re[k] = lr - ri;
            self.im[k] = li + rr;
            if k > 0 && k < size {
                self.re[n - k] = lr + ri;
                self.im[n - k] = rr - li;
            }
        }
        self.fft.inverse(&mut self.re, &mut self.im);
        out_l.copy_from_slice(&self.re[size..]);
        out_r.copy_from_slice(&self.im[size..]);
    }
}

/// Splits the packed spectrum in re/im into the L and R spectra (bins 0..size).
fn separate(re: &[f32], im: &[f32], target: &mut [f32], size: usize, bins: usize, s: usize) {
    let n = 2 * size;
    for k in 0..bins {
        let m = (n - k) & (n - 1);
        let (ar, ai, br, bi) = (re[k], im[k], re[m], im[m]);
        target[k] = 0.5 * (ar + br); // L re
        target[s + k] = 0.5 * (ai - bi); // L im
        target[2 * s + k] = 0.5 * (ai + bi); // R re
        target[3 * s + k] = 0.5 * (br - ar); // R im
    }
}

/// acc += x * h, complex, both channels, on the re/im-split padded layout.
fn multiply_accumulate(x: &[f32], h: &[f32], acc: &mut [f32], stride: usize) {
    for c in [0, 2 * stride] {
        let (xr, xi) = x[c..c + 2 * stride].split_at(stride);
        let (hr, hi) = h[c..c + 2 * stride].split_at(stride);
        let (ar, ai) = acc[c..c + 2 * stride].split_at_mut(stride);
        for k in 0..stride {
            ar[k] += xr[k] * hr[k] - xi[k] * hi[k];
            ai[k] += xr[k] * hi[k] + xi[k] * hr[k];
        }
    }
}

/// The tail convolver and its blocks in flight, shared with the worker thread.
struct Tail {
    conv: UnsafeCell<PartitionedConvolver>,
    in_l: [UnsafeCell<Vec<f32>>; TAIL_SLOTS],
    in_r: [UnsafeCell<Vec<f32>>; TAIL_SLOTS],
    out_l: [UnsafeCell<Vec<f32>>; TAIL_SLOTS],
    out_r: [UnsafeCell<Vec<f32>>; TAIL_SLOTS],
    /// Per slot: the block whose output it holds, -1 = none yet.
    ready: [AtomicI64; TAIL_SLOTS],
    /// Blocks handed to the worker so far.
    done: AtomicI64,
    stop: AtomicBool,
}

// SAFETY: the convolver is used by one thread only (the worker, or the caller when there is no worker); an input slot
// is written by the caller before its block is handed over and read by the worker after; an output slot is written by
// the worker before `ready` names its block and read by the caller after. Four slots are in flight, two are needed.
unsafe impl Sync for Tail {}
unsafe impl Send for Tail {}

impl Tail {
    fn compute(&self, block: i64) {
        let slot = (block % TAIL_SLOTS as i64) as usize;
        unsafe {
            (*self.conv.get()).process(&*self.in_l[slot].get(), &*self.in_r[slot].get(), &mut *self.out_l[slot].get(), &mut *self.out_r[slot].get());
        }
        self.ready[slot].store(block, Ordering::SeqCst);
    }
}

pub struct Reverb {
    head: PartitionedConvolver,
    head_in_l: Vec<f32>,
    head_in_r: Vec<f32>,
    head_out_l: Vec<f32>,
    head_out_r: Vec<f32>,
    head_pos: usize,
    tail: Option<Arc<Tail>>,
    worker: Option<JoinHandle<()>>,
    tail_write_block: i64,
    tail_write_pos: usize,
    tail_read_block: i64,
    tail_read_pos: usize,
    /// Index of the wet frame being produced (input frame - HEAD_PARTITION).
    out_frame: i64,
    late_blocks: AtomicI32,
}

impl Reverb {
    /// `left` and `right`: the prepared response, the same length. `background`: the tail runs on its own thread
    /// (false = on the caller's: deterministic, for tests and measurements).
    pub fn new(left: &[f32], right: &[f32], background: bool) -> Reverb {
        let frames = left.len();
        let head_frames = frames.min(TAIL_START);
        let head = PartitionedConvolver::new(HEAD_PARTITION, &left[..head_frames], &right[..head_frames]);
        let mut tail = None;
        let mut worker = None;
        if frames > TAIL_START {
            let slots = || std::array::from_fn(|_| UnsafeCell::new(vec![0.0f32; TAIL_PARTITION]));
            let shared = Arc::new(Tail {
                conv: UnsafeCell::new(PartitionedConvolver::new(TAIL_PARTITION, &left[TAIL_START..], &right[TAIL_START..])),
                in_l: slots(),
                in_r: slots(),
                out_l: slots(),
                out_r: slots(),
                ready: std::array::from_fn(|_| AtomicI64::new(-1)),
                done: AtomicI64::new(0),
                stop: AtomicBool::new(false),
            });
            if background {
                let t = Arc::clone(&shared);
                worker = thread::Builder::new()
                    .name("Ripieno reverb tail".into())
                    .spawn(move || {
                        let mut next = 0i64;
                        loop {
                            thread::park();
                            if t.stop.load(Ordering::SeqCst) {
                                break;
                            }
                            while next < t.done.load(Ordering::SeqCst) {
                                t.compute(next);
                                next += 1;
                            }
                        }
                    })
                    .ok();
            }
            tail = Some(shared);
        }
        Reverb {
            head,
            head_in_l: vec![0.0; HEAD_PARTITION],
            head_in_r: vec![0.0; HEAD_PARTITION],
            head_out_l: vec![0.0; HEAD_PARTITION],
            head_out_r: vec![0.0; HEAD_PARTITION],
            head_pos: 0,
            tail,
            worker,
            tail_write_block: 0,
            tail_write_pos: 0,
            tail_read_block: 0,
            tail_read_pos: 0,
            out_frame: -(HEAD_PARTITION as i64),
            late_blocks: AtomicI32::new(0),
        }
    }

    /// Tail blocks the worker had not finished when the caller needed them (skipped).
    pub fn late_tail_blocks(&self) -> i32 {
        self.late_blocks.load(Ordering::Relaxed)
    }

    /// Convolves `input` (interleaved stereo) into `wet` (same length, overwritten) with the response alone: no
    /// gains, no dry.
    pub fn process(&mut self, input: &[f32], wet: &mut [f32]) {
        let frames = input.len().min(wet.len()) / 2;
        for i in 0..frames {
            let (l, r) = (input[2 * i], input[2 * i + 1]);
            self.head_in_l[self.head_pos] = l;
            self.head_in_r[self.head_pos] = r;
            let (mut wl, mut wr) = (self.head_out_l[self.head_pos], self.head_out_r[self.head_pos]);

            if let Some(tail) = &self.tail {
                let slot = (self.tail_write_block % TAIL_SLOTS as i64) as usize;
                // SAFETY: see Tail: this slot is not the worker's until its block is handed over below
                unsafe {
                    (&mut *tail.in_l[slot].get())[self.tail_write_pos] = l;
                    (&mut *tail.in_r[slot].get())[self.tail_write_pos] = r;
                }
                self.tail_write_pos += 1;
                if self.tail_write_pos == TAIL_PARTITION {
                    self.tail_write_pos = 0;
                    let block = self.tail_write_block;
                    self.tail_write_block += 1;
                    match &self.worker {
                        Some(worker) => {
                            tail.done.store(block + 1, Ordering::SeqCst); // "blocks available" for the worker
                            worker.thread().unpark();
                        }
                        None => tail.compute(block),
                    }
                }

                if self.out_frame >= TAIL_START as i64 {
                    let rs = (self.tail_read_block % TAIL_SLOTS as i64) as usize;
                    if tail.ready[rs].load(Ordering::SeqCst) == self.tail_read_block {
                        // SAFETY: see Tail: the worker finished this slot before naming its block
                        unsafe {
                            wl += (&*tail.out_l[rs].get())[self.tail_read_pos];
                            wr += (&*tail.out_r[rs].get())[self.tail_read_pos];
                        }
                    } else if self.tail_read_pos == 0 {
                        self.late_blocks.fetch_add(1, Ordering::Relaxed);
                    }
                    self.tail_read_pos += 1;
                    if self.tail_read_pos == TAIL_PARTITION {
                        self.tail_read_pos = 0;
                        self.tail_read_block += 1;
                    }
                }
            }

            wet[2 * i] = wl;
            wet[2 * i + 1] = wr;
            self.out_frame += 1;
            self.head_pos += 1;
            if self.head_pos == HEAD_PARTITION {
                self.head_pos = 0;
                self.head.process(&self.head_in_l, &self.head_in_r, &mut self.head_out_l, &mut self.head_out_r);
            }
        }
    }
}

impl Drop for Reverb {
    fn drop(&mut self) {
        if let Some(tail) = &self.tail {
            tail.stop.store(true, Ordering::SeqCst);
        }
        if let Some(worker) = self.worker.take() {
            worker.thread().unpark();
            let _ = worker.join();
        }
    }
}
