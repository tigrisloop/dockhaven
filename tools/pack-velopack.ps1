param(
    [Parameter(Mandatory)][string]$Version,
    [Parameter(Mandatory)][string]$PublishDirectory,
    [Parameter(Mandatory)][string]$ReleaseDirectory,
    # A signing command with {{file}} in it. vpk runs it for the app, its updater and the setup.
    [string]$SignTemplate,
    # Fail unless all of them show a valid signature afterwards.
    [switch]$RequireSignature
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$PublishDirectory = [IO.Path]::GetFullPath($PublishDirectory)
$ReleaseDirectory = [IO.Path]::GetFullPath($ReleaseDirectory)
# Libraries of other projects that come unsigned stay as they are: a signature says who built the file.
$upstream = '(^|[\\/])(QRCoder|Velopack)\.dll$'
$signing = @()
if ($SignTemplate) {
    if (!$SignTemplate.Contains('{{file}}')) { throw 'The signing command must contain {{file}}.' }
    $signing = '--signTemplate', $SignTemplate, '--signExclude', $upstream
} elseif ($RequireSignature) {
    throw 'Code signing is required, but no signing command is set.'
} else {
    Write-Warning 'No signing command: this package is unsigned.'
}
foreach ($file in 'Dockhaven.exe', 'Dockhaven Recovery.exe', 'dockhaven-shell.exe') {
    if (!(Test-Path -LiteralPath (Join-Path $PublishDirectory $file) -PathType Leaf)) { throw "Missing release file $file." }
}
foreach ($notice in 'LICENSE', 'THIRD_PARTY_NOTICES.md', 'docs/GOLDENGATE-LICENSE.txt') {
    Copy-Item -LiteralPath (Join-Path $root $notice) -Destination $PublishDirectory
}

Push-Location $root
try {
    dotnet tool run vpk pack -u tigrisloop.Dockhaven -v $Version -p $PublishDirectory -e Dockhaven.exe `
        --runtime win-x64 --packTitle Dockhaven --packAuthors 'Abbas Abdulkareem' --icon Assets/Dockhaven.ico `
        --shortcuts StartMenuRoot --aumid Dockhaven --noPortable -o $ReleaseDirectory @signing
    if ($LASTEXITCODE) { throw 'Velopack packaging failed.' }
} finally { Pop-Location }

$expected = 'tigrisloop.Dockhaven-win-Setup.exe', "tigrisloop.Dockhaven-$Version-full.nupkg", 'releases.win.json'
foreach ($file in $expected) {
    if (!(Test-Path -LiteralPath (Join-Path $ReleaseDirectory $file) -PathType Leaf)) { throw "Missing Velopack output $file." }
}
if (Get-ChildItem -LiteralPath $ReleaseDirectory -File -Filter '*Portable.zip') { throw 'A portable bundle was generated.' }

if ($RequireSignature) {
    $opened = Join-Path ([IO.Path]::GetTempPath()) "dockhaven-signatures-$([guid]::NewGuid().ToString('N'))"
    try {
        [IO.Compression.ZipFile]::ExtractToDirectory((Join-Path $ReleaseDirectory "tigrisloop.Dockhaven-$Version-full.nupkg"), $opened)
        $files = @(Get-ChildItem -LiteralPath (Join-Path $opened 'lib/app') -Recurse -File |
            Where-Object { $_.Extension -in '.exe', '.dll' -and $_.FullName -notmatch $upstream })
        $files += Get-Item -LiteralPath (Join-Path $ReleaseDirectory 'tigrisloop.Dockhaven-win-Setup.exe')
        # Windows sometimes says "not found" about a file that was just written (seen once in a test, cause unknown): ask again before giving up.
        function Test-Signed([string]$Path) {
            for ($try = 1; ; $try++) {
                try { return (Get-AuthenticodeSignature -LiteralPath $Path).Status -eq 'Valid' }
                catch { if ($try -ge 3) { throw }; Start-Sleep -Seconds 1 }
            }
        }
        $unsigned = @($files | Where-Object { !(Test-Signed $_.FullName) })
        if ($unsigned) { throw "No valid signature: $($unsigned.Name -join ', ')." }
    } finally {
        if (Test-Path -LiteralPath $opened) { [IO.Directory]::Delete($opened, $true) }
    }
}
