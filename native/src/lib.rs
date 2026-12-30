//! Small native pieces of Dockhaven. Each one replaces something that would cost far more as a WPF object.
//! No Rust standard library in the shipped DLL: it would add most of a megabyte to do nothing.
#![cfg_attr(not(test), no_std)]
#![cfg(windows)]

pub mod corner;
pub mod sound;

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
