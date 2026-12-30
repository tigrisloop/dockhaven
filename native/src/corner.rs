//! One rounded screen corner: a tiny topmost, click-through layered window whose picture Windows keeps.
//! No render target, no timer and no bitmap stay behind, unlike a transparent WPF window.
//! Every call belongs on the thread that runs the message loop (Dockhaven's window thread).

use core::ffi::c_void;
use core::ptr::{null, null_mut};
use core::sync::atomic::{AtomicUsize, Ordering};

type Hwnd = *mut c_void;
type Handle = *mut c_void;
/// Called when the window must be placed again: the displays or the DPI changed, or something minimized it.
type Notify = extern "system" fn();

/// The window's own place for its `Notify`: two owners of corners never call each other's.
const USER_DATA: i32 = -21;

static CLASS: AtomicUsize = AtomicUsize::new(0);

/// Alpha of one pixel of a corner as a premultiplied black pixel (0xAARRGGBB): opaque outside the quarter circle, clear
/// inside, edge smoothed. `corner`: 0 top left, 1 top right, 2 bottom left, 3 bottom right.
pub fn pixel(corner: u32, size: usize, x: usize, y: usize) -> u32 {
    let radius = size as f32;
    // Mirrored so that every corner is computed as the top left one.
    let from_left = if corner == 1 || corner == 3 { size - 1 - x } else { x };
    let from_top = if corner >= 2 { size - 1 - y } else { y };
    let dx = radius - (from_left as f32 + 0.5);
    let dy = radius - (from_top as f32 + 0.5);
    let covered = (sqrt(dx * dx + dy * dy) - radius + 0.5).clamp(0.0, 1.0);
    ((covered * 255.0 + 0.5) as u32) << 24
}

pub(crate) fn sqrt(value: f32) -> f32 {
    // SAFETY: SSE is part of every x86-64 processor, the only kind Dockhaven is built for.
    unsafe {
        use core::arch::x86_64::{_mm_cvtss_f32, _mm_set_ss, _mm_sqrt_ss};
        _mm_cvtss_f32(_mm_sqrt_ss(_mm_set_ss(value)))
    }
}

/// Creates the window of one corner, shown and in its place. Returns null when Windows refuses.
#[unsafe(no_mangle)]
pub extern "system" fn dh_corner_create(corner: u32, x: i32, y: i32, size: i32, notify: Notify) -> Hwnd {
    let class = wide("DockhavenCorner");
    let title = wide("Dockhaven Screen Corner");
    // SAFETY: the strings outlive the calls, the structure is fully set, and a second registration of the class is skipped.
    unsafe {
        let instance = GetModuleHandleW(null());
        if CLASS.load(Ordering::Relaxed) == 0 {
            let info = WndClassExW {
                size: size_of::<WndClassExW>() as u32,
                style: 0,
                proc: window_proc,
                class_extra: 0,
                window_extra: 0,
                instance,
                icon: null_mut(),
                cursor: null_mut(),
                background: null_mut(),
                menu: null(),
                name: class.as_ptr(),
                small_icon: null_mut(),
            };
            let atom = RegisterClassExW(&info);
            if atom == 0 {
                return null_mut();
            }
            CLASS.store(atom as usize, Ordering::Relaxed);
        }
        let window = CreateWindowExW(
            LAYERED | TRANSPARENT | TOOLWINDOW | NOACTIVATE | TOPMOST,
            class.as_ptr(),
            title.as_ptr(),
            POPUP,
            x,
            y,
            size,
            size,
            null_mut(),
            null_mut(),
            instance,
            null_mut(),
        );
        if window.is_null() {
            return null_mut();
        }
        SetWindowLongPtrW(window, USER_DATA, notify as usize as isize);
        if dh_corner_draw(window, corner, x, y, size) == 0 {
            DestroyWindow(window);
            return null_mut();
        }
        ShowWindow(window, SHOW_NO_ACTIVATE);
        window
    }
}

/// Moves the window and draws its picture for that size. Returns 0 when Windows refuses.
#[unsafe(no_mangle)]
pub extern "system" fn dh_corner_draw(window: Hwnd, corner: u32, x: i32, y: i32, size: i32) -> i32 {
    if size < 1 || size > 4096 {
        return 0;
    }
    // SAFETY: the bitmap has exactly size * size 32-bit pixels, and every GDI object made here is freed before returning.
    unsafe {
        let screen = GetDC(null_mut());
        if screen.is_null() {
            return 0;
        }
        let memory = CreateCompatibleDC(screen);
        let header = BitmapInfoHeader {
            size: size_of::<BitmapInfoHeader>() as u32,
            width: size,
            height: -size, // top row first
            planes: 1,
            bits: 32,
            compression: 0,
            image_size: 0,
            x_per_meter: 0,
            y_per_meter: 0,
            used: 0,
            important: 0,
        };
        let mut bits: *mut u32 = null_mut();
        let bitmap = CreateDIBSection(memory, &header, 0, &mut bits, null_mut(), 0);
        let mut ok = 0;
        if !bitmap.is_null() && !bits.is_null() {
            let side = size as usize;
            for row in 0..side {
                for column in 0..side {
                    bits.add(row * side + column).write(pixel(corner, side, column, row));
                }
            }
            let old = SelectObject(memory, bitmap);
            let at = Point { x, y };
            let area = Point { x: size, y: size };
            let from = Point { x: 0, y: 0 };
            let blend = Blend { op: 0, flags: 0, constant_alpha: 255, alpha_format: 1 };
            ok = UpdateLayeredWindow(window, screen, &at, &area, memory, &from, 0, &blend, 2 /* ULW_ALPHA */);
            SelectObject(memory, old);
        }
        if !bitmap.is_null() {
            DeleteObject(bitmap);
        }
        DeleteDC(memory);
        ReleaseDC(null_mut(), screen);
        ok
    }
}

fn notify(window: Hwnd) {
    // SAFETY: the window is ours, and asking for its own value has no other effect.
    let address = unsafe { GetWindowLongPtrW(window, USER_DATA) } as usize;
    if address != 0 {
        // SAFETY: only dh_corner_create stores there, and it stores a `Notify`.
        let call: Notify = unsafe { core::mem::transmute::<usize, Notify>(address) };
        call();
    }
}

unsafe extern "system" fn window_proc(window: Hwnd, message: u32, wparam: usize, lparam: isize) -> isize {
    match message {
        // Another program may ask every window of Dockhaven to close; the owner alone takes corners away.
        0x0010 /* WM_CLOSE */ => 0,
        0x0112 /* WM_SYSCOMMAND */ if wparam & 0xFFF0 == 0xF020 /* SC_MINIMIZE */ => 0,
        0x007E /* WM_DISPLAYCHANGE */ | 0x02E0 /* WM_DPICHANGED */ => {
            notify(window);
            0
        }
        0x0005 /* WM_SIZE */ if wparam == 1 /* SIZE_MINIMIZED */ => {
            notify(window);
            0
        }
        // SAFETY: the arguments are passed on unchanged.
        _ => unsafe { DefWindowProcW(window, message, wparam, lparam) },
    }
}

/// The text as UTF-16 with its closing zero; ASCII only, shorter than 64.
fn wide(text: &str) -> [u16; 64] {
    let mut out = [0u16; 64];
    for (slot, byte) in out.iter_mut().take(63).zip(text.bytes()) {
        *slot = byte as u16;
    }
    out
}

const POPUP: u32 = 0x8000_0000;
const LAYERED: u32 = 0x0008_0000;
const TRANSPARENT: u32 = 0x0000_0020;
const TOOLWINDOW: u32 = 0x0000_0080;
const NOACTIVATE: u32 = 0x0800_0000;
const TOPMOST: u32 = 0x0000_0008;
const SHOW_NO_ACTIVATE: i32 = 4;

#[repr(C)]
struct WndClassExW {
    size: u32,
    style: u32,
    proc: unsafe extern "system" fn(Hwnd, u32, usize, isize) -> isize,
    class_extra: i32,
    window_extra: i32,
    instance: Handle,
    icon: Handle,
    cursor: Handle,
    background: Handle,
    menu: *const u16,
    name: *const u16,
    small_icon: Handle,
}

#[repr(C)]
struct Point {
    x: i32,
    y: i32,
}

#[repr(C)]
struct Blend {
    op: u8,
    flags: u8,
    constant_alpha: u8,
    alpha_format: u8,
}

#[repr(C)]
struct BitmapInfoHeader {
    size: u32,
    width: i32,
    height: i32,
    planes: u16,
    bits: u16,
    compression: u32,
    image_size: u32,
    x_per_meter: i32,
    y_per_meter: i32,
    used: u32,
    important: u32,
}

#[link(name = "kernel32")]
unsafe extern "system" {
    fn GetModuleHandleW(name: *const u16) -> Handle;
}

#[link(name = "user32")]
unsafe extern "system" {
    fn RegisterClassExW(info: *const WndClassExW) -> u16;
    fn CreateWindowExW(ex: u32, class: *const u16, title: *const u16, style: u32, x: i32, y: i32, width: i32, height: i32, parent: Hwnd, menu: Handle, instance: Handle, param: *mut c_void) -> Hwnd;
    fn DestroyWindow(window: Hwnd) -> i32;
    fn SetWindowLongPtrW(window: Hwnd, index: i32, value: isize) -> isize;
    fn GetWindowLongPtrW(window: Hwnd, index: i32) -> isize;
    fn ShowWindow(window: Hwnd, command: i32) -> i32;
    fn DefWindowProcW(window: Hwnd, message: u32, wparam: usize, lparam: isize) -> isize;
    fn GetDC(window: Hwnd) -> Handle;
    fn ReleaseDC(window: Hwnd, dc: Handle) -> i32;
    fn UpdateLayeredWindow(window: Hwnd, screen: Handle, at: *const Point, size: *const Point, source: Handle, from: *const Point, key: u32, blend: *const Blend, flags: u32) -> i32;
}

#[link(name = "gdi32")]
unsafe extern "system" {
    fn CreateCompatibleDC(dc: Handle) -> Handle;
    fn DeleteDC(dc: Handle) -> i32;
    fn CreateDIBSection(dc: Handle, info: *const BitmapInfoHeader, usage: u32, bits: *mut *mut u32, section: Handle, offset: u32) -> Handle;
    fn SelectObject(dc: Handle, object: Handle) -> Handle;
    fn DeleteObject(object: Handle) -> i32;
}

#[cfg(test)]
mod tests {
    use super::*;

    fn pixels(corner: u32, size: usize) -> Vec<u32> {
        (0..size * size).map(|i| pixel(corner, size, i % size, i / size)).collect()
    }

    fn alpha(p: u32) -> u32 {
        p >> 24
    }

    #[test]
    fn the_outer_pixel_is_black_and_the_inner_one_clear() {
        let size = 12;
        for (corner, outer_x, outer_y) in [(0, 0, 0), (1, 11, 0), (2, 0, 11), (3, 11, 11)] {
            let p = pixels(corner, size);
            assert_eq!(alpha(p[outer_y * size + outer_x]), 255, "corner {corner}");
            assert_eq!(alpha(p[(size - 1 - outer_y) * size + (size - 1 - outer_x)]), 0, "corner {corner}");
        }
    }

    #[test]
    fn corners_are_mirrors_of_each_other_and_only_black() {
        let size = 17;
        let top_left = pixels(0, size);
        let bottom_right = pixels(3, size);
        for y in 0..size {
            for x in 0..size {
                assert_eq!(top_left[y * size + x], bottom_right[(size - 1 - y) * size + (size - 1 - x)]);
                assert_eq!(top_left[y * size + x] & 0x00FF_FFFF, 0);
            }
        }
    }

    #[test]
    fn one_pixel_is_a_valid_size() {
        assert_eq!(pixels(0, 1).len(), 1);
    }
}
