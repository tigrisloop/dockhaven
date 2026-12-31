//! Small native pieces of Dockhaven. Each one replaces something that would cost far more as a WPF object.
//! No Rust standard library in the shipped DLL: it would add most of a megabyte to do nothing.
#![cfg_attr(not(test), no_std)]
#![cfg(windows)]

extern crate alloc;

pub mod corner;
pub mod names;
pub mod sound;

/// Memory for the file-name index: the process heap, so that no runtime library is needed.
///
/// A block of 1 MB is held spare. When the heap refuses, it is given back and the request made again, so the small things an
/// export needs do not fail halfway: an export takes the spare again before it starts, or says that there is no memory.
pub(crate) mod heap {
    use core::alloc::{GlobalAlloc, Layout};
    use core::ffi::c_void;
    use core::ptr::null_mut;
    use core::sync::atomic::{AtomicPtr, Ordering};

    const SPARE: usize = 1 << 20;
    static HELD: AtomicPtr<c_void> = AtomicPtr::new(null_mut());

    #[link(name = "kernel32")]
    unsafe extern "system" {
        fn GetProcessHeap() -> *mut c_void;
        fn HeapAlloc(heap: *mut c_void, flags: u32, bytes: usize) -> *mut c_void;
        fn HeapReAlloc(heap: *mut c_void, flags: u32, memory: *mut c_void, bytes: usize) -> *mut c_void;
        fn HeapFree(heap: *mut c_void, flags: u32, memory: *mut c_void) -> i32;
    }

    fn ask(bytes: usize) -> *mut c_void {
        #[cfg(test)]
        if !test::allows(bytes) {
            return null_mut();
        }
        // SAFETY: any size may be asked for; null says there is no memory.
        unsafe { HeapAlloc(GetProcessHeap(), 0, bytes) }
    }

    /// # Safety
    /// `memory` is a block of the process heap.
    unsafe fn ask_again(memory: *mut c_void, bytes: usize) -> *mut c_void {
        #[cfg(test)]
        if !test::allows(bytes) {
            return null_mut();
        }
        // SAFETY: the caller's promise; on null the block stays as it was.
        unsafe { HeapReAlloc(GetProcessHeap(), 0, memory, bytes) }
    }

    /// Holds the spare, taking it again if it was used. False: not even that much is left.
    pub fn ready() -> bool {
        if !HELD.load(Ordering::Acquire).is_null() {
            return true;
        }
        let block = ask(SPARE);
        if block.is_null() {
            return false;
        }
        if HELD.compare_exchange(null_mut(), block, Ordering::AcqRel, Ordering::Acquire).is_err() {
            // SAFETY: another thread's spare was there first; this block is still this call's own.
            unsafe { HeapFree(GetProcessHeap(), 0, block) };
        }
        true
    }

    /// Gives the spare back. False when none was held.
    pub fn release() -> bool {
        let block = HELD.swap(null_mut(), Ordering::AcqRel);
        if block.is_null() {
            return false;
        }
        // SAFETY: the block is of this heap, and the swap made it this call's own.
        unsafe { HeapFree(GetProcessHeap(), 0, block) };
        #[cfg(test)]
        test::given_back(SPARE);
        true
    }

    struct ProcessHeap;

    // SAFETY: the process heap gives blocks aligned to 16 bytes on x64 and may be used from any thread.
    unsafe impl GlobalAlloc for ProcessHeap {
        unsafe fn alloc(&self, layout: Layout) -> *mut u8 {
            if layout.align() > 16 {
                // Nothing of the DLL asks for more. The test harness does, and gets it from the standard library.
                #[cfg(test)]
                // SAFETY: the caller's layout, passed on.
                return unsafe { std::alloc::System.alloc(layout) };
                #[cfg(not(test))]
                return null_mut();
            }
            let mut block = ask(layout.size());
            if block.is_null() && release() {
                block = ask(layout.size());
            }
            block.cast()
        }
        unsafe fn dealloc(&self, memory: *mut u8, layout: Layout) {
            #[cfg(test)]
            if layout.align() > 16 {
                // SAFETY: it came from there.
                return unsafe { std::alloc::System.dealloc(memory, layout) };
            }
            #[cfg(test)]
            test::given_back(layout.size());
            let _ = layout;
            // SAFETY: the caller gives back a block of this heap.
            unsafe { HeapFree(GetProcessHeap(), 0, memory.cast()) };
        }
        unsafe fn realloc(&self, memory: *mut u8, layout: Layout, bytes: usize) -> *mut u8 {
            #[cfg(test)]
            if layout.align() > 16 {
                // SAFETY: it came from there.
                return unsafe { std::alloc::System.realloc(memory, layout, bytes) };
            }
            let _ = layout;
            // SAFETY: the block is of this heap, and its alignment fits.
            let mut block = unsafe { ask_again(memory.cast(), bytes) };
            if block.is_null() && release() {
                // SAFETY: as above; the first try left it as it was.
                block = unsafe { ask_again(memory.cast(), bytes) };
            }
            #[cfg(test)]
            if !block.is_null() {
                test::given_back(layout.size());
            }
            block.cast()
        }
    }

    #[global_allocator]
    static HEAP: ProcessHeap = ProcessHeap;

    /// For tests: a heap that has only so much left, for the thread that says so.
    #[cfg(test)]
    pub mod test {
        use std::cell::Cell;

        std::thread_local!(static LEFT: Cell<Option<usize>> = const { Cell::new(None) });

        pub fn left(bytes: Option<usize>) {
            LEFT.set(bytes);
        }

        pub(super) fn allows(bytes: usize) -> bool {
            match LEFT.get() {
                None => true,
                Some(left) if bytes <= left => {
                    LEFT.set(Some(left - bytes));
                    true
                }
                Some(_) => false,
            }
        }

        pub(super) fn given_back(bytes: usize) {
            LEFT.set(LEFT.get().map(|left| left + bytes));
        }
    }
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
