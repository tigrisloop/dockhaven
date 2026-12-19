use std::{env, io, path::PathBuf, process::Command};

fn main() -> io::Result<()> {
    println!("cargo:rerun-if-changed=app.manifest");
    println!("cargo:rerun-if-changed=app.rc");
    let output = PathBuf::from(env::var_os("OUT_DIR").expect("Cargo output directory"));
    let gnu = env::var("CARGO_CFG_TARGET_ENV").as_deref() == Ok("gnu");
    let resource = output.join(if gnu { "app.o" } else { "app.res" });
    let status = if gnu {
        Command::new("windres")
            .args(["-O", "coff", "-i", "app.rc", "-o"])
            .arg(&resource)
            .status()?
    } else {
        Command::new("rc")
            .args(["/nologo", "/fo"])
            .arg(&resource)
            .arg("app.rc")
            .status()?
    };
    if !status.success() {
        return Err(io::Error::other(
            "Could not compile the Dockhaven Lite resources",
        ));
    }
    println!("cargo:rustc-link-arg={}", resource.display());
    Ok(())
}
