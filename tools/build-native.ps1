# Builds native/ (Rust) and copies dockhaven_native.dll and dockhaven-shell.exe to native/out/. Dockhaven.csproj runs this
# before it collects files.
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
$release = Join-Path $native "target\$target\release"
$built = Join-Path $release 'dockhaven_native.dll'
$copy = Join-Path $out 'dockhaven_native.dll'
# Unchanged: leave the file and its date alone, so that nothing after this is rebuilt.
if (-not (Test-Path $copy) -or (Get-FileHash $built).Hash -ne (Get-FileHash $copy).Hash) { Copy-Item $built $copy -Force }

# SignPath signs only files that name their product and version (docs/CODE_SIGNING.md). Cargo writes no such resource, and
# a resource compiler is not on every PC, so it is written into the built helper here.
function Get-VersionBlock([string]$Key, [byte[]]$Value, [int]$ValueLength, [int]$Type, [object[]]$Children) {
    $bytes = [Collections.Generic.List[byte]]::new()
    $bytes.AddRange([byte[]]::new(6))
    $bytes.AddRange([Text.Encoding]::Unicode.GetBytes("$Key`0"))
    while ($bytes.Count % 4) { $bytes.Add(0) }
    if ($Value) { $bytes.AddRange($Value) }
    foreach ($child in $Children) {
        while ($bytes.Count % 4) { $bytes.Add(0) }
        $bytes.AddRange([byte[]]$child)
    }
    $lengths = $bytes.Count, $ValueLength, $Type
    for ($i = 0; $i -lt 3; $i++) {
        $bytes[2 * $i] = $lengths[$i] -band 0xFF
        $bytes[2 * $i + 1] = $lengths[$i] -shr 8
    }
    , $bytes.ToArray()
}

function Set-VersionResource([string]$File, [hashtable]$Strings, [version]$Version) {
    $high = [uint32](($Version.Major -shl 16) -bor $Version.Minor)
    $low = [uint32]($Version.Build -shl 16)
    # VS_FIXEDFILEINFO: signature, structure version, file and product version, flags, "Windows NT", "a program", no date.
    $fixed = [byte[]]@(foreach ($number in 4277077181, 65536, $high, $low, $high, $low, 63, 0, 262148, 1, 0, 0, 0) { [BitConverter]::GetBytes([uint32]$number) })
    $entries = @(foreach ($key in $Strings.Keys | Sort-Object) {
        , (Get-VersionBlock $key ([Text.Encoding]::Unicode.GetBytes("$($Strings[$key])`0")) ($Strings[$key].Length + 1) 1 @())
    })
    $table = Get-VersionBlock '040904b0' $null 0 1 $entries
    $names = Get-VersionBlock 'StringFileInfo' $null 0 1 @(, $table)
    $translation = Get-VersionBlock 'Translation' ([byte[]](9, 4, 0xB0, 4)) 4 0 @()
    $languages = Get-VersionBlock 'VarFileInfo' $null 0 1 @(, $translation)
    $resource = Get-VersionBlock 'VS_VERSION_INFO' $fixed $fixed.Length 0 @($names, $languages)

    Add-Type -Namespace Dockhaven -Name Resources -MemberDefinition @'
[DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] public static extern IntPtr BeginUpdateResource(string file, bool deleteExisting);
[DllImport("kernel32.dll", SetLastError = true)] public static extern bool UpdateResource(IntPtr update, IntPtr type, IntPtr name, ushort language, byte[] data, int size);
[DllImport("kernel32.dll", SetLastError = true)] public static extern bool EndUpdateResource(IntPtr update, bool discard);
'@
    # A virus scanner may still hold a file that was just written: ask a few times before giving up.
    for ($try = 1; ; $try++) {
        $update = [Dockhaven.Resources]::BeginUpdateResource($File, $false)
        if ($update -ne [IntPtr]::Zero -and
            [Dockhaven.Resources]::UpdateResource($update, [IntPtr]16, [IntPtr]1, 0x409, $resource, $resource.Length) -and
            [Dockhaven.Resources]::EndUpdateResource($update, $false)) { return }
        if ($try -ge 5) { throw "Could not write the version into $File (error $([Runtime.InteropServices.Marshal]::GetLastWin32Error()))." }
        Start-Sleep -Seconds 1
    }
}

$helper = Join-Path $release 'dockhaven-shell.exe'
$helperCopy = Join-Path $out 'dockhaven-shell.exe'
$version = ([xml](Get-Content (Join-Path $root 'Dockhaven.csproj') -Raw)).Project.PropertyGroup.Version
# The copy differs from what Cargo built (the resource), so remember what it was made from.
$stamp = "$helperCopy.from"
$from = "$((Get-FileHash $helper).Hash) $version $((Get-FileHash $PSCommandPath).Hash)"
if (-not (Test-Path $helperCopy) -or -not (Test-Path $stamp) -or (Get-Content $stamp -Raw).Trim() -ne $from) {
    $stamped = "$helperCopy.new"
    Copy-Item $helper $stamped -Force
    Set-VersionResource $stamped @{ CompanyName = 'Abbas Abdulkareem'; FileDescription = 'Dockhaven icon helper'; FileVersion = "$version"
        OriginalFilename = 'dockhaven-shell.exe'; ProductName = 'Dockhaven'; ProductVersion = "$version" } $version
    Move-Item $stamped $helperCopy -Force
    Set-Content $stamp $from
}

