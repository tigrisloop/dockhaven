//! Small native pieces of Dockhaven. Each one replaces something that would cost far more as a WPF object.
//! No Rust standard library in the shipped DLL: it would add most of a megabyte to do nothing.
#![cfg_attr(not(test), no_std)]
#![cfg(windows)]

extern crate alloc;

pub mod corner;
pub mod names;
pub mod sound;

/// Memory for the file-name index: the process heap, so that no runtime library is needed.
#[cfg(not(test))]
mod heap {
    use core::alloc::{GlobalAlloc, Layout};
    use core::ffi::c_void;
    use core::ptr::null_mut;

    #[link(name = "kernel32")]
    unsafe extern "system" {
        fn GetProcessHeap() -> *mut c_void;
        fn HeapAlloc(heap: *mut c_void, flags: u32, bytes: usize) -> *mut c_void;
        fn HeapReAlloc(heap: *mut c_void, flags: u32, memory: *mut c_void, bytes: usize) -> *mut c_void;
        fn HeapFree(heap: *mut c_void, flags: u32, memory: *mut c_void) -> i32;
    }

    struct ProcessHeap;

    // SAFETY: the process heap gives blocks aligned to 16 bytes on x64 and may be used from any thread.
    unsafe impl GlobalAlloc for ProcessHeap {
        unsafe fn alloc(&self, layout: Layout) -> *mut u8 {
            // SAFETY: any size may be asked for; null says there is no memory.
            if layout.align() > 16 { null_mut() } else { unsafe { HeapAlloc(GetProcessHeap(), 0, layout.size()).cast() } }
        }
        unsafe fn dealloc(&self, memory: *mut u8, _: Layout) {
            // SAFETY: the caller gives back a block of this heap.
            unsafe { HeapFree(GetProcessHeap(), 0, memory.cast()) };
        }
        unsafe fn realloc(&self, memory: *mut u8, _: Layout, bytes: usize) -> *mut u8 {
            // SAFETY: the block is of this heap, and its alignment fits.
            unsafe { HeapReAlloc(GetProcessHeap(), 0, memory.cast(), bytes).cast() }
        }
    }

    #[global_allocator]
    static HEAP: ProcessHeap = ProcessHeap;
}

#[cfg(not(test))]
#[panic_handler]
fn panic(_: &core::panic::PanicInfo) -> ! {
    // Nothing here is meant to panic. If it ever does, stopping is safer than unwinding into .NET.
    #[link(name = "kernel32")]
    unsafe extern "system" {
        fn ExitProcess(code: u32) -> !;
    }
    // SAFETY: ExitProcess takes any code and does not return.
    unsafe { ExitProcess(0xD0C4) }
}
