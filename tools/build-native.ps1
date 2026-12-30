# Builds native/ (Rust) and copies dockhaven_native.dll to native/out/. Dockhaven.csproj runs this before it collects files.
# With Microsoft's C++ build tools the normal toolchain links it. Without them, Rust's GNU toolchain and its own bundled linker do:
#   rustup toolchain install stable-x86_64-pc-windows-gnu
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$native = Join-Path $root 'native'
$out = Join-Path $native 'out'
if (-not (Get-Command cargo -ErrorAction SilentlyContinue)) { throw 'Rust is needed to build Dockhaven: https://rustup.rs' }

$vswhere = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe"
$msvc = (Test-Path $vswhere) -and (& $vswhere -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath)
$toolchain = @()
if ($msvc) {
    $target = 'x86_64-pc-windows-msvc'
    $env:CARGO_TARGET_X86_64_PC_WINDOWS_MSVC_RUSTFLAGS = '-C target-feature=+crt-static'   # no Visual C++ runtime needed on the PC
} else {
    $target = 'x86_64-pc-windows-gnu'
    $toolchain = @('+stable-x86_64-pc-windows-gnu')
    $sysroot = & rustc @toolchain --print sysroot
    $linker = Join-Path $sysroot 'lib\rustlib\x86_64-pc-windows-gnu\bin\self-contained\x86_64-w64-mingw32-gcc.exe'
    if (-not (Test-Path $linker)) { throw 'Run: rustup toolchain install stable-x86_64-pc-windows-gnu' }
    $env:CARGO_TARGET_X86_64_PC_WINDOWS_GNU_LINKER = $linker
}
# Cargo writes its progress to stderr; only the exit code says whether it failed.
$ErrorActionPreference = 'Continue'
& cargo @toolchain build --release --quiet --target $target --manifest-path (Join-Path $native 'Cargo.toml') 2>&1 | ForEach-Object { "$_" }
if ($LASTEXITCODE -ne 0) { exit 1 }
New-Item -ItemType Directory -Force $out | Out-Null
$built = Join-Path $native "target\$target\release\dockhaven_native.dll"
$copy = Join-Path $out 'dockhaven_native.dll'
# Unchanged: leave the file and its date alone, so that nothing after this is rebuilt.
if (-not (Test-Path $copy) -or (Get-FileHash $built).Hash -ne (Get-FileHash $copy).Hash) { Copy-Item $built $copy -Force }
