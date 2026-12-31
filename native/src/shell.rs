//! dockhaven-shell.exe draws file icons and thumbnails in a process of its own. Shell add-ons of other programs are
//! loaded by these calls; when one crashes or hangs, this process is lost and the dock is not.
//! Services/ShellHelper.cs is the other end. Requests and replies, little-endian, one at a time:
//!   request: u32 length of the rest, u8 op, u32 size, u32 flags, path in UTF-16
//!   reply:   u8 0, u32 width, u32 height, width*height*4 bytes of premultiplied BGRA, top row first; or u8 1: no picture
//! It exits when its input closes, or after the idle time given as the first argument (milliseconds).
#![cfg(windows)]
#![windows_subsystem = "windows"]

use std::ffi::c_void;
use std::fs::File;
use std::io::{self, Read, Write};
use std::os::windows::io::FromRawHandle;
use std::os::windows::process::CommandExt;
use std::process::Stdio;
use std::ptr::{null, null_mut};
use std::sync::mpsc;

const HEADER: usize = 9;
const LONGEST_PATH: usize = 32_767;
const LARGEST_SIDE: u32 = 1024;

struct Request {
    op: u8,
    size: u32,
    flags: u32,
    /// Ends with a zero, ready for Windows.
    path: Vec<u16>,
}

struct Image {
    width: u32,
    height: u32,
    pixels: Vec<u8>,
}

fn invalid() -> io::Error {
    io::ErrorKind::InvalidData.into()
}

/// The next request, or None when the input has ended between two requests. Every length is checked before it is used.
fn read_request(input: &mut impl Read) -> io::Result<Option<Request>> {
    let mut length = [0; 4];
    if input.read(&mut length[..1])? == 0 {
        return Ok(None);
    }
    input.read_exact(&mut length[1..])?;
    let length = u32::from_le_bytes(length) as usize;
    if !(HEADER + 2..=HEADER + 2 * LONGEST_PATH).contains(&length) || (length - HEADER) % 2 != 0 {
        return Err(invalid());
    }
    let mut body = vec![0; length];
    input.read_exact(&mut body)?;
    let number = |at: usize| u32::from_le_bytes([body[at], body[at + 1], body[at + 2], body[at + 3]]);
    let mut path: Vec<u16> = body[HEADER..].chunks_exact(2).map(|pair| u16::from_le_bytes([pair[0], pair[1]])).collect();
    let (op, size, flags) = (body[0], number(1), number(5));
    if size > LARGEST_SIDE || path.contains(&0) {
        return Err(invalid());
    }
    path.push(0);
    Ok(Some(Request { op, size, flags, path }))
}

fn write_reply(output: &mut impl Write, image: Option<Image>) -> io::Result<()> {
    let Some(image) = image else { return output.write_all(&[1]) };
    let mut header = [0; 9];
    header[1..5].copy_from_slice(&image.width.to_le_bytes());
    header[5..9].copy_from_slice(&image.height.to_le_bytes());
    output.write_all(&header)?;
    output.write_all(&image.pixels)
}

fn premultiply(pixels: &mut [u8]) {
    for pixel in pixels.chunks_exact_mut(4) {
        let alpha = pixel[3] as u32;
        for colour in &mut pixel[..3] {
            *colour = ((*colour as u32 * alpha + 127) / 255) as u8;
        }
    }
}

/// Windows hands over some bitmaps with plain and some with premultiplied transparency. A colour stronger than its own
/// opacity can only be plain. A picture without any opacity (a thumbnail without an alpha channel) is solid.
fn normalize(pixels: &mut [u8]) {
    if pixels.chunks_exact(4).all(|p| p[3] == 0) {
        if pixels.iter().any(|&byte| byte != 0) {
            pixels.chunks_exact_mut(4).for_each(|p| p[3] = 255);
        }
    } else if pixels.chunks_exact(4).any(|p| p[0] > p[3] || p[1] > p[3] || p[2] > p[3]) {
        premultiply(pixels);
    }
}

#[repr(C)]
struct FileInfo {
    icon: isize,
    index: i32,
    attributes: u32,
    display_name: [u16; 260],
    type_name: [u16; 80],
}

#[repr(C)]
struct IconInfo {
    is_icon: i32,
    x: u32,
    y: u32,
    mask: isize,
    colour: isize,
}

#[repr(C)]
struct Bitmap {
    kind: i32,
    width: i32,
    height: i32,
    width_bytes: i32,
    planes: u16,
    bits_per_pixel: u16,
    bits: *mut c_void,
}

#[repr(C)]
struct BitmapHeader {
    size: u32,
    width: i32,
    height: i32,
    planes: u16,
    bit_count: u16,
    compression: u32,
    size_image: u32,
    x_per_meter: i32,
    y_per_meter: i32,
    colours_used: u32,
    colours_important: u32,
    masks: [u32; 3],
}

#[repr(C)]
#[derive(Clone, Copy)]
struct Size {
    width: i32,
    height: i32,
}

#[repr(C)]
struct Message {
    window: isize,
    message: u32,
    wparam: usize,
    lparam: isize,
    time: u32,
    x: i32,
    y: i32,
}

#[repr(C)]
struct Guid(u32, u16, u16, [u8; 8]);

/// IShellItemImageFactory, BCC18B79-BA16-442F-80C4-8A59C30C463B.
const IMAGE_FACTORY: Guid = Guid(0xBCC1_8B79, 0xBA16, 0x442F, [0x80, 0xC4, 0x8A, 0x59, 0xC3, 0x0C, 0x46, 0x3B]);

#[repr(C)]
struct ImageFactory {
    query_interface: usize,
    add_ref: usize,
    release: unsafe extern "system" fn(*mut *const ImageFactory) -> u32,
    get_image: unsafe extern "system" fn(*mut *const ImageFactory, Size, u32, *mut isize) -> i32,
}

#[link(name = "kernel32")]
unsafe extern "system" {
    fn GetStdHandle(which: u32) -> *mut c_void;
    fn SetStdHandle(which: u32, handle: *mut c_void) -> i32;
    fn SetErrorMode(mode: u32) -> u32;
    fn GetCurrentThreadId() -> u32;
    fn GetCurrentProcess() -> *mut c_void;
    fn TerminateProcess(process: *mut c_void, code: u32) -> i32;
    fn SetHandleInformation(handle: *mut c_void, mask: u32, flags: u32) -> i32;
    fn RaiseException(code: u32, flags: u32, count: u32, arguments: *const usize);
    fn FlsAlloc(callback: unsafe extern "system" fn(*mut c_void)) -> u32;
    fn FlsSetValue(slot: u32, value: *const c_void) -> i32;
}

#[link(name = "user32")]
unsafe extern "system" {
    fn SetProcessDpiAwarenessContext(context: isize) -> i32;
    fn PeekMessageW(message: *mut Message, window: isize, first: u32, last: u32, remove: u32) -> i32;
    fn GetMessageW(message: *mut Message, window: isize, first: u32, last: u32) -> i32;
    fn DispatchMessageW(message: *const Message) -> isize;
    fn PostThreadMessageW(thread: u32, message: u32, wparam: usize, lparam: isize) -> i32;
    fn SetTimer(window: isize, id: usize, milliseconds: u32, callback: usize) -> usize;
    fn GetIconInfo(icon: isize, info: *mut IconInfo) -> i32;
    fn DestroyIcon(icon: isize) -> i32;
    fn GetDC(window: isize) -> isize;
    fn ReleaseDC(window: isize, context: isize) -> i32;
}

#[link(name = "gdi32")]
unsafe extern "system" {
    fn GetObjectW(object: isize, size: i32, out: *mut c_void) -> i32;
    fn GetDIBits(context: isize, bitmap: isize, start: u32, lines: u32, bits: *mut u8, info: *mut BitmapHeader, usage: u32) -> i32;
    fn DeleteObject(object: isize) -> i32;
}

#[link(name = "shell32")]
unsafe extern "system" {
    fn SHGetFileInfoW(path: *const u16, attributes: u32, info: *mut FileInfo, size: u32, flags: u32) -> usize;
    fn SHParseDisplayName(name: *const u16, context: *mut c_void, item: *mut *mut u16, mask: u32, attributes: *mut u32) -> i32;
    fn SHCreateItemFromParsingName(path: *const u16, context: *mut c_void, iid: *const Guid, out: *mut *mut *const ImageFactory) -> i32;
}

#[link(name = "ole32")]
unsafe extern "system" {
    fn CoInitializeEx(reserved: *mut c_void, model: u32) -> i32;
    fn CoTaskMemFree(memory: *mut c_void);
}

/// Size in pixels of a bitmap, when it is one this program passes on.
fn dimensions(bitmap: isize) -> Option<(u32, u32)> {
    // SAFETY: GetObjectW writes at most the size given into the zeroed struct.
    let mut found: Bitmap = unsafe { std::mem::zeroed() };
    if unsafe { GetObjectW(bitmap, size_of::<Bitmap>() as i32, (&raw mut found).cast()) } == 0 {
        return None;
    }
    let (width, height) = (found.width.unsigned_abs(), found.height.unsigned_abs());
    ((1..=LARGEST_SIDE).contains(&width) && (1..=2 * LARGEST_SIDE).contains(&height)).then_some((width, height))
}

/// The bitmap as 32-bit BGRA, top row first, whatever its own depth and row order are.
fn read_bitmap(bitmap: isize, width: u32, height: u32) -> Option<Vec<u8>> {
    let mut pixels = vec![0; width as usize * height as usize * 4];
    // SAFETY: the header asks for 32-bit rows of this width, `height` of them; the buffer holds exactly that.
    unsafe {
        let mut header: BitmapHeader = std::mem::zeroed();
        header.size = 40;
        header.width = width as i32;
        header.height = -(height as i32);
        header.planes = 1;
        header.bit_count = 32;
        let screen = GetDC(0);
        let lines = GetDIBits(screen, bitmap, 0, height, pixels.as_mut_ptr(), &mut header, 0);
        ReleaseDC(0, screen);
        (lines == height as i32).then_some(pixels)
    }
}

/// The picture of an icon with premultiplied transparency. The icon stays the caller's.
fn icon_image(icon: isize) -> Option<Image> {
    // SAFETY: GetIconInfo fills the zeroed struct with two bitmaps that are ours to delete.
    let mut info: IconInfo = unsafe { std::mem::zeroed() };
    if unsafe { GetIconInfo(icon, &mut info) } == 0 {
        return None;
    }
    let image = (|| {
        if info.colour == 0 {
            // A black and white icon: the mask holds two pictures, one above the other (what stays, what flips).
            let (width, both) = dimensions(info.mask)?;
            let bits = read_bitmap(info.mask, width, both)?;
            let (and, xor) = bits.split_at(width as usize * (both / 2) as usize * 4);
            let pixels = and.chunks_exact(4).zip(xor.chunks_exact(4)).flat_map(|(and, xor)| match (and[0] != 0, xor[0] != 0) {
                (false, white) => [if white { 255 } else { 0 }; 3].into_iter().chain([255]).collect::<Vec<u8>>(),
                (true, flips) => vec![0, 0, 0, if flips { 255 } else { 0 }],
            });
            return Some(Image { width, height: both / 2, pixels: pixels.collect() });
        }
        let (width, height) = dimensions(info.colour)?;
        let mut pixels = read_bitmap(info.colour, width, height)?;
        if pixels.chunks_exact(4).all(|p| p[3] == 0) {
            // No alpha channel: the mask says what is see-through.
            let mask = read_bitmap(info.mask, width, height)?;
            for (pixel, mask) in pixels.chunks_exact_mut(4).zip(mask.chunks_exact(4)) {
                if mask[0] == 0 { pixel[3] = 255 } else { pixel.fill(0) }
            }
        } else {
            premultiply(&mut pixels);
        }
        Some(Image { width, height, pixels })
    })();
    // SAFETY: both bitmaps came from GetIconInfo; zero is ignored.
    unsafe {
        DeleteObject(info.colour);
        DeleteObject(info.mask);
    }
    image
}

/// What SHGetFileInfo draws for a path, a PIDL (flag 0x8) or a kind of file (flag 0x10).
fn shell_icon(path: *const u16, attributes: u32, flags: u32) -> Option<Image> {
    // SAFETY: `path` is a zero-ended string or a PIDL, as `flags` says; the struct has the size passed.
    unsafe {
        let mut info: FileInfo = std::mem::zeroed();
        if SHGetFileInfoW(path, attributes, &mut info, size_of::<FileInfo>() as u32, 0x100 | flags) == 0 || info.icon == 0 {
            return None;
        }
        let image = icon_image(info.icon);
        DestroyIcon(info.icon);
        image
    }
}

/// The icon of a name of the shell's own, such as "shell:AppsFolder\...".
fn name_icon(name: &[u16]) -> Option<Image> {
    let (mut item, mut attributes) = (null_mut(), 0);
    // SAFETY: the name is zero-ended; the PIDL returned is freed once.
    unsafe {
        if SHParseDisplayName(name.as_ptr(), null_mut(), &mut item, 0, &mut attributes) != 0 || item.is_null() {
            return None;
        }
        let image = shell_icon(item, 0, 0x8);
        CoTaskMemFree(item.cast());
        image
    }
}

/// IShellItemImageFactory: an icon or a thumbnail of the size asked for, by the SIIGBF flags given.
fn item_image(name: &[u16], size: u32, flags: u32) -> Option<Image> {
    let mut factory: *mut *const ImageFactory = null_mut();
    let mut bitmap = 0;
    // SAFETY: the name is zero-ended. On success `factory` is a COM object of this interface, released once.
    unsafe {
        if SHCreateItemFromParsingName(name.as_ptr(), null_mut(), &IMAGE_FACTORY, &mut factory) < 0 || factory.is_null() {
            return None;
        }
        let asked = Size { width: size as i32, height: size as i32 };
        let result = ((**factory).get_image)(factory, asked, flags, &mut bitmap);
        ((**factory).release)(factory);
        if result < 0 || bitmap == 0 {
            return None;
        }
    }
    let image = dimensions(bitmap).filter(|&(_, height)| height <= LARGEST_SIDE).and_then(|(width, height)| {
        let mut pixels = read_bitmap(bitmap, width, height)?;
        normalize(&mut pixels);
        Some(Image { width, height, pixels })
    });
    // SAFETY: the bitmap came from GetImage and is ours.
    unsafe { DeleteObject(bitmap) };
    image
}

unsafe extern "system" fn never_return(_: *mut c_void) {
    loop {
        std::thread::sleep(std::time::Duration::from_secs(60));
    }
}

/// The only way out. A normal exit still runs the closing code of every add-on that was loaded, and one that sticks
/// there would keep the process alive.
fn quit(code: u32) -> ! {
    // SAFETY: ends this process at once; nothing here needs to be flushed or closed by hand.
    unsafe { TerminateProcess(GetCurrentProcess(), code) };
    std::process::abort()
}

fn draw(request: &Request) -> Option<Image> {
    let path = request.path.as_ptr();
    match request.op {
        1 => shell_icon(path, 0, 0),
        2 => name_icon(&request.path),
        3 => shell_icon(path, 0x80 /* a file */, 0x10),
        4 => shell_icon(path, 0x10 /* a folder */, 0x10),
        5 => item_image(&request.path, request.size, request.flags),
        // For the tests of the other end: what a broken add-on does.
        102 => {
            // SAFETY: the value is never read; the callback takes any pointer. Windows calls it while the process is shut down.
            unsafe { FlsSetValue(FlsAlloc(never_return), std::ptr::without_provenance(1)) };
            None
        }
        103 => {
            // An add-on that starts a program, which inherits every handle that may be inherited, and then crashes.
            let _ = std::process::Command::new("ping.exe")
                .args(["-n", "12", "127.0.0.1"])
                .stdin(Stdio::null())
                .stdout(Stdio::null())
                .stderr(Stdio::null())
                .creation_flags(0x0800_0000 /* no window */)
                .spawn();
            // SAFETY: as below.
            unsafe { RaiseException(0xC000_0005, 1, 0, null()) };
            None
        }
        100 => {
            // SAFETY: raises an access violation that nothing handles; the process ends here.
            unsafe { RaiseException(0xC000_0005, 1, 0, null()) };
            None
        }
        101 => loop {
            std::thread::sleep(std::time::Duration::from_secs(60));
        },
        _ => quit(2),
    }
}

fn main() {
    const WM_TIMER: u32 = 0x113;
    const WM_APP: u32 = 0x8000;
    let idle: u32 = std::env::args().nth(1).and_then(|text| text.parse().ok()).unwrap_or(60_000);

    // SAFETY: plain process settings; the two handles are the pipes of the parent and live as long as the process.
    let (mut input, mut output) = unsafe {
        SetErrorMode(0x0001 | 0x0002 | 0x8000); // no error boxes: a crash just ends the process, at once
        SetProcessDpiAwarenessContext(-4); // per monitor, as the dock: icon sizes follow from it
        let (input, output) = (GetStdHandle(-10i32 as u32), GetStdHandle(-11i32 as u32));
        // A program that an add-on starts must not inherit the pipes: the other end would not see this process end.
        for pipe in [input, output] {
            SetHandleInformation(pipe, 0x1 /* HANDLE_FLAG_INHERIT */, 0);
        }
        let (input, output) = (File::from_raw_handle(input), File::from_raw_handle(output));
        // An add-on that prints must not write into the replies.
        for which in [-10i32, -11, -12] {
            SetStdHandle(which as u32, null_mut());
        }
        CoInitializeEx(null_mut(), 0x2 /* apartment threaded */ | 0x4 /* no OLE1 DDE */);
        (input, output)
    };

    // SAFETY: an all-zero MSG is a valid one. PeekMessage makes this thread's queue before the reader posts to it.
    let mut message: Message = unsafe { std::mem::zeroed() };
    unsafe { PeekMessageW(&mut message, 0, 0, 0, 0) };
    let main_thread = unsafe { GetCurrentThreadId() };
    let (send, requests) = mpsc::channel();
    // The pipe is read on a thread of its own, so that this thread can pump messages, as add-ons expect of it, and so that
    // the process ends when the parent goes away, also while an add-on hangs.
    std::thread::spawn(move || loop {
        match read_request(&mut input) {
            Ok(Some(request)) => {
                if send.send(request).is_err() {
                    quit(2);
                }
                // SAFETY: posting a message without pointers to a thread of this process.
                unsafe { PostThreadMessageW(main_thread, WM_APP, 0, 0) };
            }
            Ok(None) => quit(0),
            Err(_) => quit(2),
        }
    });

    let mut timer = 0;
    loop {
        // Looked at before every wait, not only on the reader's message: a modal loop inside an add-on can swallow that one.
        if let Ok(request) = requests.try_recv() {
            if write_reply(&mut output, draw(&request)).is_err() {
                quit(0);
            }
            // SAFETY: a thread timer; passing the id of the running one starts its time again.
            timer = unsafe { SetTimer(0, timer, idle, 0) };
            continue;
        }
        if timer == 0 {
            timer = unsafe { SetTimer(0, 0, idle, 0) };
        }
        // SAFETY: the message struct is ours.
        if unsafe { GetMessageW(&mut message, 0, 0, 0) } <= 0 {
            quit(0);
        }
        if message.message == WM_TIMER && message.window == 0 && message.wparam == timer {
            quit(0); // idle: exit code 0 tells the other end that nothing went wrong
        }
        unsafe { DispatchMessageW(&message) };
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    fn frame(length: u32, op: u8, size: u32, path: &[u16]) -> Vec<u8> {
        let mut bytes = length.to_le_bytes().to_vec();
        bytes.push(op);
        bytes.extend(size.to_le_bytes());
        bytes.extend(0u32.to_le_bytes());
        bytes.extend(path.iter().flat_map(|unit| unit.to_le_bytes()));
        bytes
    }

    fn read(bytes: &[u8]) -> io::Result<Option<Request>> {
        read_request(&mut &bytes[..])
    }

    #[test]
    fn a_whole_request_is_read_and_ended_with_a_zero() {
        let request = read(&frame(13, 5, 64, &[b'a' as u16, b'b' as u16])).unwrap().unwrap();
        assert_eq!((request.op, request.size, request.path.as_slice()), (5, 64, &[97, 98, 0][..]));
        assert!(read(&[]).unwrap().is_none());
    }

    #[test]
    fn impossible_lengths_are_refused() {
        for length in [0, 9, 10, 12, 9 + 2 * 32_767 + 2, u32::MAX] {
            assert!(read(&frame(length, 1, 0, &[97, 98])).is_err(), "{length}");
        }
        assert!(read(&frame(13, 1, 0, &[97])).is_err(), "cut off");
        assert!(read(&frame(11, 1, LARGEST_SIDE + 1, &[97])).is_err(), "too large a picture");
        assert!(read(&frame(13, 1, 0, &[97, 0])).is_err(), "a zero inside the path");
    }

    #[test]
    fn transparency_is_premultiplied_once() {
        let mut plain = [200, 100, 0, 128];
        normalize(&mut plain);
        assert_eq!(plain, [100, 50, 0, 128]);
        normalize(&mut plain);
        assert_eq!(plain, [100, 50, 0, 128]);
        let mut solid = [1, 2, 3, 0];
        normalize(&mut solid);
        assert_eq!(solid, [1, 2, 3, 255]);
        let mut empty = [0, 0, 0, 0];
        normalize(&mut empty);
        assert_eq!(empty, [0, 0, 0, 0]);
    }
}
