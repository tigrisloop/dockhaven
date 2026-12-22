param(
    [Parameter(Mandatory)][string]$Version,
    [Parameter(Mandatory)][string]$PublishDirectory,
    [Parameter(Mandatory)][string]$ReleaseDirectory
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$PublishDirectory = [IO.Path]::GetFullPath($PublishDirectory)
$ReleaseDirectory = [IO.Path]::GetFullPath($ReleaseDirectory)
foreach ($file in 'Dockhaven.exe', 'Dockhaven Recovery.exe') {
    if (!(Test-Path -LiteralPath (Join-Path $PublishDirectory $file) -PathType Leaf)) { throw "Missing release file $file." }
}
foreach ($notice in 'LICENSE', 'THIRD_PARTY_NOTICES.md', 'docs/GOLDENGATE-LICENSE.txt') {
    Copy-Item -LiteralPath (Join-Path $root $notice) -Destination $PublishDirectory
}

Push-Location $root
try {
    dotnet tool run vpk pack -u tigrisloop.Dockhaven -v $Version -p $PublishDirectory -e Dockhaven.exe `
        --runtime win-x64 --packTitle Dockhaven --packAuthors 'Abbas Abdulkareem' --icon Assets/Dockhaven.ico `
        --shortcuts StartMenuRoot --aumid Dockhaven --noPortable -o $ReleaseDirectory
    if ($LASTEXITCODE) { throw 'Velopack packaging failed.' }
} finally { Pop-Location }

$expected = 'tigrisloop.Dockhaven-win-Setup.exe', "tigrisloop.Dockhaven-$Version-full.nupkg", 'releases.win.json'
foreach ($file in $expected) {
    if (!(Test-Path -LiteralPath (Join-Path $ReleaseDirectory $file) -PathType Leaf)) { throw "Missing Velopack output $file." }
}
if (Get-ChildItem -LiteralPath $ReleaseDirectory -File -Filter '*Portable.zip') { throw 'A portable bundle was generated.' }
