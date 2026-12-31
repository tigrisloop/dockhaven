//! The music visualizer's sound: WASAPI loopback capture of the default output device, and the turning of its samples into a few
//! band levels. Each sample passes through the filters while its packet is read; it is never copied, kept or sent.
//! A handle belongs to the one thread that opened it. Nothing here may panic: there is no unwinding, a panic would end Dockhaven.

use crate::corner::sqrt;
use core::ffi::c_void;
use core::ptr::{null, null_mut};

/// The same number as `LoopbackLevels.Bands` in C#.
pub const BANDS: usize = 6;
/// Middle of each band in hertz, the bass first.
const CENTRES: [f32; BANDS] = [80.0, 200.0, 500.0, 1250.0, 3150.0, 8000.0];
/// 1 / Q of the band-pass filters: Q = 2 keeps neighbouring bars apart.
const DAMPING: f32 = 0.5;
/// How many doublings of loudness a bar shows (about 48 dB); anything quieter is the flat line.
const OCTAVES: f32 = 8.0;
/// How far a bar may fall from one reading to the next: from the top to the flat line in about half a second.
const FALL: f32 = 0.12;

/// One band-pass filter (a state-variable filter), the energy it let through since the last reading and the bar's height.
struct Band {
    a1: f32,
    a2: f32,
    a3: f32,
    s1: f32,
    s2: f32,
    energy: f32,
    level: f32,
}

/// The filter bank. All zeroes is a valid, silent one; `tune` sets it to a sample rate.
pub struct Bands {
    bands: [Band; BANDS],
    count: u32,
}

impl Bands {
    fn tune(&mut self, rate: u32) {
        for (band, centre) in self.bands.iter_mut().zip(CENTRES) {
            // A hands-free headset runs at 16 kHz or less: the top band moves down with it.
            let x = core::f32::consts::PI * centre.min(rate as f32 * 0.35) / rate as f32;
            let square = x * x;
            // tan(x) by its series, within 6 % up to the highest x used here.
            let g = x * (1.0 + square * (1.0 / 3.0 + square * (2.0 / 15.0 + square * (17.0 / 315.0))));
            band.a1 = 1.0 / (1.0 + g * (g + DAMPING));
            band.a2 = g * band.a1;
            band.a3 = g * band.a2;
        }
    }

    fn push(&mut self, sample: f32) {
        let sample = if sample.is_finite() { sample.clamp(-4.0, 4.0) } else { 0.0 };
        for band in &mut self.bands {
            let v3 = sample - band.s2;
            let v1 = band.a1 * band.s1 + band.a2 * v3;
            let v2 = band.s2 + band.a2 * band.s1 + band.a3 * v3;
            band.s1 = 2.0 * v1 - band.s1;
            band.s2 = 2.0 * v2 - band.s2;
            let out = DAMPING * v1; // 1 at the middle of the band
            band.energy += out * out;
        }
        self.count = self.count.saturating_add(1);
    }

    /// The bars since the last reading, 0 to 1 each. With no sound at all they fall to 0.
    ///
    /// # Safety
    /// `levels` has room for `BANDS` values.
    unsafe fn take(&mut self, levels: *mut f32) {
        let count = self.count as f32;
        for (index, band) in self.bands.iter_mut().enumerate() {
            let rms = if self.count > 0 { sqrt(band.energy / count) } else { 0.0 };
            // log2 read off the number's own bits: at most 0.09 off, far less than a bar can show.
            let loudness = if rms > 0.0 { 1.0 + (rms.to_bits() as f32 / 8_388_608.0 - 127.0) / OCTAVES } else { 0.0 };
            band.level = loudness.max(band.level - FALL).clamp(0.0, 1.0);
            band.energy = 0.0;
            // A filter ringing out ends in numbers the processor handles very slowly.
            if band.s1.abs() < 1e-15 && band.s2.abs() < 1e-15 {
                band.s1 = 0.0;
                band.s2 = 0.0;
            }
            // SAFETY: index < BANDS, and the caller gave room for BANDS values.
            unsafe { levels.add(index).write(band.level) };
        }
        self.count = 0;
    }

    /// Mixes the two front channels (or takes the only one) of every frame into the filters.
    ///
    /// # Safety
    /// `samples` holds `frames * channels` values.
    unsafe fn feed<T: Copy>(&mut self, samples: *const T, frames: u32, channels: u32, value: fn(T) -> f32) {
        if samples.is_null() || channels == 0 {
            return;
        }
        let right = if channels > 1 { 1 } else { 0 };
        for frame in 0..frames as usize {
            // SAFETY: inside the frames and channels the caller vouches for.
            let (left, right) = unsafe {
                let at = samples.add(frame * channels as usize);
                (value(at.read_unaligned()), value(at.add(right).read_unaligned()))
            };
            self.push((left + right) * 0.5);
        }
    }
}

/// Zeroed memory from the process heap, or null.
fn zeroed<T>() -> *mut T {
    // SAFETY: the process heap always exists; 8 is HEAP_ZERO_MEMORY.
    unsafe { HeapAlloc(GetProcessHeap(), 8, size_of::<T>()) as *mut T }
}

fn free<T>(memory: *mut T) {
    // SAFETY: only called with what `zeroed` returned, once.
    unsafe { HeapFree(GetProcessHeap(), 0, memory as *mut c_void) };
}

#[unsafe(no_mangle)]
pub extern "system" fn dh_bands_new(rate: u32) -> *mut Bands {
    if rate == 0 {
        return null_mut();
    }
    let bands = zeroed::<Bands>();
    // SAFETY: null or a fresh, zeroed (therefore valid) filter bank.
    if let Some(filters) = unsafe { bands.as_mut() } {
        filters.tune(rate);
    }
    bands
}

/// # Safety
/// `bands` is null or from `dh_bands_new`; `samples` holds `frames * channels` values.
#[unsafe(no_mangle)]
pub unsafe extern "system" fn dh_bands_feed(bands: *mut Bands, samples: *const f32, frames: u32, channels: u32) {
    // SAFETY: the caller's promise above.
    unsafe {
        if let Some(bands) = bands.as_mut() {
            bands.feed(samples, frames, channels, |sample| sample);
        }
    }
}

/// # Safety
/// `bands` is null or from `dh_bands_new`; `levels` has room for `BANDS` values.
#[unsafe(no_mangle)]
pub unsafe extern "system" fn dh_bands_take(bands: *mut Bands, levels: *mut f32) {
    // SAFETY: the caller's promise above.
    unsafe {
        if let Some(bands) = bands.as_mut()
            && !levels.is_null()
        {
            bands.take(levels);
        }
    }
}

/// # Safety
/// `bands` is null or from `dh_bands_new`, and not used again.
#[unsafe(no_mangle)]
pub unsafe extern "system" fn dh_bands_free(bands: *mut Bands) {
    if !bands.is_null() {
        free(bands);
    }
}

// ---- The device -----------------------------------------------------------------------------------------------------------------

/// A COM object: a pointer to a pointer to its table of functions.
type Com = *mut c_void;

/// One open loopback capture. All zeroes is a valid, closed one.
pub struct Sound {
    enumerator: Com,
    client: Com,
    capture: Com,
    device_id: *mut u16,
    channels: u32,
    float: bool,
    started: bool,
    uninitialize: bool,
    readings: u32,
    bands: Bands,
}

/// Opens the default output device for listening. Nothing is captured before the first `dh_sound_read`. Null when Windows refuses
/// (no device, a program has it for itself, the audio service is restarting).
#[unsafe(no_mangle)]
pub extern "system" fn dh_sound_open() -> *mut Sound {
    let memory = zeroed::<Sound>();
    // SAFETY: null or a fresh, zeroed (therefore valid) structure that nothing else holds.
    let Some(sound) = (unsafe { memory.as_mut() }) else {
        return null_mut();
    };
    if sound.open() {
        return memory;
    }
    // SAFETY: from this function, and not handed out.
    unsafe { dh_sound_close(memory) };
    null_mut()
}

/// Takes in everything that arrived since the last call and writes the bars. 0: the device is gone or no longer the default one;
/// close it and open again.
///
/// # Safety
/// `sound` is null or from `dh_sound_open` on this thread; `levels` has room for `BANDS` values.
#[unsafe(no_mangle)]
pub unsafe extern "system" fn dh_sound_read(sound: *mut Sound, levels: *mut f32) -> i32 {
    // SAFETY: the caller's promise above.
    unsafe {
        let Some(sound) = sound.as_mut() else { return 0 };
        if levels.is_null() || !sound.listen() {
            return 0;
        }
        sound.bands.take(levels);
    }
    1
}

/// Stops, releases everything and frees the handle.
///
/// # Safety
/// `sound` is null or from `dh_sound_open` on this thread, and not used again.
#[unsafe(no_mangle)]
pub unsafe extern "system" fn dh_sound_close(sound: *mut Sound) {
    // SAFETY: the caller's promise above; every member is null or an object this handle owns.
    unsafe {
        let Some(open) = sound.as_mut() else { return };
        if open.started {
            method::<unsafe extern "system" fn(Com) -> i32>(open.client, 11 /* Stop */)(open.client);
        }
        release(open.capture);
        release(open.client);
        release(open.enumerator);
        CoTaskMemFree(open.device_id as *mut c_void);
        if open.uninitialize {
            CoUninitialize();
        }
    }
    free(sound);
}

impl Sound {
    fn open(&mut self) -> bool {
        // SAFETY: plain COM calls with valid arguments; every result is checked before it is used.
        unsafe {
            self.uninitialize = CoInitializeEx(null_mut(), 0 /* multithreaded */) >= 0;
            if CoCreateInstance(&DEVICE_ENUMERATOR, null_mut(), 23 /* CLSCTX_ALL */, &IDEVICE_ENUMERATOR, &mut self.enumerator) < 0 {
                return false;
            }
            let device = self.default_device();
            if device.is_null() {
                return false;
            }
            let opened = self.open_device(device);
            release(device);
            opened
        }
    }

    /// The default playback device (the one the person hears), or null.
    ///
    /// # Safety
    /// `enumerator` is open.
    unsafe fn default_device(&self) -> Com {
        let mut device = null_mut();
        // SAFETY: IMMDeviceEnumerator::GetDefaultAudioEndpoint(eRender, eConsole, &device).
        unsafe {
            let get: unsafe extern "system" fn(Com, i32, i32, *mut Com) -> i32 = method(self.enumerator, 4);
            if get(self.enumerator, 0, 0, &mut device) < 0 {
                return null_mut();
            }
        }
        device
    }

    /// # Safety
    /// `device` is an IMMDevice.
    unsafe fn open_device(&mut self, device: Com) -> bool {
        // SAFETY: the calls of IMMDevice and IAudioClient in the order Windows documents; each object is checked before it is used.
        unsafe {
            self.device_id = id_of(device);
            let activate: unsafe extern "system" fn(Com, *const Guid, u32, *mut c_void, *mut Com) -> i32 = method(device, 3);
            if activate(device, &IAUDIO_CLIENT, 23, null_mut(), &mut self.client) < 0 {
                return false;
            }
            let mix_format: unsafe extern "system" fn(Com, *mut *mut u8) -> i32 = method(self.client, 8);
            let mut format: *mut u8 = null_mut();
            if mix_format(self.client, &mut format) < 0 || format.is_null() {
                return false;
            }
            let initialize: unsafe extern "system" fn(Com, i32, u32, i64, i64, *const u8, *const Guid) -> i32 = method(self.client, 3);
            // Shared mode, loopback, half a second of room (in units of 100 ns) for a reading that comes late.
            let ready = self.understand(format) && initialize(self.client, 0, 0x0002_0000, 5_000_000, 0, format, null()) >= 0;
            CoTaskMemFree(format as *mut c_void);
            if !ready {
                return false;
            }
            let service: unsafe extern "system" fn(Com, *const Guid, *mut Com) -> i32 = method(self.client, 14);
            service(self.client, &IAUDIO_CAPTURE_CLIENT, &mut self.capture) >= 0
        }
    }

    /// Reads the mix format (a WAVEFORMATEX, packed, possibly with its extension) and tunes the filters to it.
    ///
    /// # Safety
    /// `format` is what GetMixFormat returned.
    unsafe fn understand(&mut self, format: *const u8) -> bool {
        // SAFETY: the 18 bytes of WAVEFORMATEX are always there, and the extension when its size says so.
        unsafe {
            let word = |at: usize| (format.add(at) as *const u16).read_unaligned();
            let rate = (format.add(4) as *const u32).read_unaligned();
            let (channels, bits) = (word(2), word(14));
            let kind = if word(0) == 0xFFFE && word(16) >= 22 { word(24) } else { word(0) };
            self.float = kind == 3 && bits == 32;
            if !(self.float || (kind == 1 && bits == 16)) || channels == 0 || rate == 0 {
                return false;
            }
            self.channels = channels as u32;
            self.bands.tune(rate);
        }
        true
    }

    /// Starts on the first call, then feeds every waiting packet to the filters. False when the device must be opened again.
    ///
    /// # Safety
    /// The handle is open.
    unsafe fn listen(&mut self) -> bool {
        // SAFETY: IAudioClient::Start and the three calls of IAudioCaptureClient; a packet is used only between get and release.
        unsafe {
            if !self.started {
                if method::<unsafe extern "system" fn(Com) -> i32>(self.client, 10)(self.client) < 0 {
                    return false;
                }
                self.started = true;
            }
            // A new default device gives no error on the old one: ask about once a second.
            self.readings = self.readings.wrapping_add(1);
            if self.readings % 15 == 0 && !self.still_default() {
                return false;
            }
            let next: unsafe extern "system" fn(Com, *mut u32) -> i32 = method(self.capture, 5);
            let get: unsafe extern "system" fn(Com, *mut *const u8, *mut u32, *mut u32, *mut u64, *mut u64) -> i32 = method(self.capture, 3);
            let done: unsafe extern "system" fn(Com, u32) -> i32 = method(self.capture, 4);
            // Bounded, so that a device that fills faster than it is read cannot hold this thread.
            for _ in 0..200 {
                let mut frames = 0;
                if next(self.capture, &mut frames) < 0 {
                    return false;
                }
                if frames == 0 {
                    break;
                }
                let (mut data, mut flags) = (null(), 0);
                if get(self.capture, &mut data, &mut frames, &mut flags, null_mut(), null_mut()) < 0 {
                    return false;
                }
                if flags & 2 /* AUDCLNT_BUFFERFLAGS_SILENT */ != 0 {
                    for _ in 0..frames {
                        self.bands.push(0.0);
                    }
                } else if self.float {
                    self.bands.feed(data as *const f32, frames, self.channels, |sample| sample);
                } else {
                    self.bands.feed(data as *const i16, frames, self.channels, |sample| sample as f32 / 32768.0);
                }
                if done(self.capture, frames) < 0 {
                    return false;
                }
            }
        }
        true
    }

    /// # Safety
    /// The handle is open.
    unsafe fn still_default(&self) -> bool {
        // SAFETY: both strings end with a zero and are compared up to the first difference.
        unsafe {
            let device = self.default_device();
            if device.is_null() {
                return false;
            }
            let id = id_of(device);
            release(device);
            let mut same = !id.is_null() && !self.device_id.is_null();
            let mut at = 0;
            while same {
                let (old, new) = (*self.device_id.add(at), *id.add(at));
                same = old == new;
                if old == 0 {
                    break;
                }
                at += 1;
            }
            CoTaskMemFree(id as *mut c_void);
            same
        }
    }
}

/// The function at `index` of a COM object's table.
///
/// # Safety
/// `object` is a live COM object and `F` is the signature of that function.
unsafe fn method<F: Copy>(object: Com, index: usize) -> F {
    // SAFETY: the caller's promise; a function pointer has the size of a data pointer.
    unsafe {
        let table = *(object as *const *const *const c_void);
        core::mem::transmute_copy(&*table.add(index))
    }
}

/// # Safety
/// `object` is null or a COM object this code holds one reference to.
unsafe fn release(object: Com) {
    if !object.is_null() {
        // SAFETY: IUnknown::Release.
        unsafe { method::<unsafe extern "system" fn(Com) -> u32>(object, 2)(object) };
    }
}

/// IMMDevice::GetId: the device's name for itself, to free with CoTaskMemFree; null when Windows refuses.
///
/// # Safety
/// `device` is an IMMDevice.
unsafe fn id_of(device: Com) -> *mut u16 {
    let mut id = null_mut();
    // SAFETY: the caller's promise.
    unsafe {
        let get: unsafe extern "system" fn(Com, *mut *mut u16) -> i32 = method(device, 5);
        if get(device, &mut id) < 0 {
            return null_mut();
        }
    }
    id
}

#[repr(C)]
struct Guid(u32, u16, u16, [u8; 8]);

const DEVICE_ENUMERATOR: Guid = Guid(0xBCDE0395, 0xE52F, 0x467C, [0x8E, 0x3D, 0xC4, 0x57, 0x92, 0x91, 0x69, 0x2E]);
const IDEVICE_ENUMERATOR: Guid = Guid(0xA95664D2, 0x9614, 0x4F35, [0xA7, 0x46, 0xDE, 0x8D, 0xB6, 0x36, 0x17, 0xE6]);
const IAUDIO_CLIENT: Guid = Guid(0x1CB9AD4C, 0xDBFA, 0x4C32, [0xB1, 0x78, 0xC2, 0xF5, 0x68, 0xA7, 0x03, 0xB2]);
const IAUDIO_CAPTURE_CLIENT: Guid = Guid(0xC8ADBD64, 0xE71E, 0x48A0, [0xA4, 0xDE, 0x18, 0x5C, 0x39, 0x5C, 0xD3, 0x17]);

#[link(name = "kernel32")]
unsafe extern "system" {
    fn GetProcessHeap() -> *mut c_void;
    fn HeapAlloc(heap: *mut c_void, flags: u32, bytes: usize) -> *mut c_void;
    fn HeapFree(heap: *mut c_void, flags: u32, memory: *mut c_void) -> i32;
}

#[link(name = "ole32")]
unsafe extern "system" {
    fn CoInitializeEx(reserved: *mut c_void, model: u32) -> i32;
    fn CoUninitialize();
    fn CoCreateInstance(class: *const Guid, outer: *mut c_void, context: u32, interface: *const Guid, object: *mut Com) -> i32;
    fn CoTaskMemFree(memory: *mut c_void);
}
