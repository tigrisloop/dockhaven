param(
    [Parameter(Mandatory=$true)][string]$Setup,
    [Parameter(Mandatory=$true)][string]$Exe,
    [int]$InteractionTimeoutSeconds = 90,
    [scriptblock]$OnInstalled
)
$ErrorActionPreference = 'Stop'
$Setup = (Resolve-Path -LiteralPath $Setup).Path
$Exe = (Resolve-Path -LiteralPath $Exe).Path
$key = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\{4DF57B34-B5AF-4A42-BA85-C44A88C5C3EE}_is1'
if ((Test-Path $key) -or (Get-Process dockhaven-lite -ErrorAction SilentlyContinue)) {
    throw 'Use a test account with no existing Dockhaven Lite installation or running instance.'
}

function Invoke-Checked([string]$Path, [string]$Arguments) {
    $process = Start-Process -FilePath $Path -ArgumentList $Arguments -PassThru -Wait
    if ($process.ExitCode -ne 0) {
        $details = if (Test-Path -LiteralPath $setupLog) { (Get-Content -LiteralPath $setupLog | Select-Object -Last 18) -join [Environment]::NewLine }
        throw "$Path exited with code $($process.ExitCode). $details"
    }
}

$directory = Join-Path $env:LOCALAPPDATA ('Programs\Dockhaven Lite Setup Test ' + [guid]::NewGuid())
$installed = Join-Path $directory 'dockhaven-lite.exe'
$uninstaller = Join-Path $directory 'unins000.exe'
$link = Join-Path ([Environment]::GetFolderPath('Programs')) 'Dockhaven Lite\Dockhaven Lite.lnk'
$testSettings = Join-Path ([IO.Path]::GetTempPath()) ('Dockhaven Lite Settings Test ' + [guid]::NewGuid())
$oldData = $env:DOCKHAVEN_LITE_DATA
$uninstallStarted = $false
$setupLog = Join-Path ([IO.Path]::GetTempPath()) ("Dockhaven-Lite-Setup-" + [guid]::NewGuid() + ".log")
$setupArguments = '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /SP- /DIR="' + $directory + '" /LOG="' + $setupLog + '"'
$removeArguments = '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /LOG="' + $setupLog + '"'
if (Test-Path -LiteralPath $link) { throw 'The Dockhaven Lite Start menu shortcut already exists.' }
try {
    $env:DOCKHAVEN_LITE_DATA = $testSettings
    New-Item -ItemType Directory -Path $testSettings | Out-Null
    $settingsFile = Join-Path $testSettings 'settings.json'
    $sample = '{"pins":[],"auto_hide":true}'
    [IO.File]::WriteAllText($settingsFile, $sample)
    Invoke-Checked $Setup $setupArguments
    if ([Convert]::ToBase64String([IO.File]::ReadAllBytes($Exe)) -ne [Convert]::ToBase64String([IO.File]::ReadAllBytes($installed))) {
        throw 'Installer payload does not match the portable executable.'
    }
    if (-not (Test-Path $key) -or -not (Test-Path -LiteralPath $link)) {
        throw 'Uninstall registration or Start menu shortcut is missing.'
    }
    $shortcut = (New-Object -ComObject WScript.Shell).CreateShortcut($link)
    if ($shortcut.TargetPath -ne $installed) { throw 'The Start menu shortcut points at the wrong executable.' }

    if ($OnInstalled) { & $OnInstalled $installed }
    & (Join-Path (Split-Path -Parent $MyInvocation.MyCommand.Path) 'smoke.ps1') -Exe $installed -IdleSeconds 5 -InteractionTimeoutSeconds $InteractionTimeoutSeconds
    Invoke-Checked $Setup $setupArguments
    if (([IO.File]::ReadAllText($settingsFile)) -ne $sample) { throw 'Reinstall changed the settings.' }

    $uninstallStarted = $true
    Invoke-Checked $uninstaller $removeArguments
    # The original uninstaller can exit while its temporary copy removes files.
    $deadline = [DateTime]::UtcNow.AddSeconds($InteractionTimeoutSeconds)
    while ((Test-Path -LiteralPath $uninstaller) -and [DateTime]::UtcNow -lt $deadline) {
        Start-Sleep -Milliseconds 100
    }
    if ((Test-Path -LiteralPath $installed) -or (Test-Path $key) -or (Test-Path -LiteralPath $link)) {
        throw 'Uninstall left the executable, registration, or shortcut behind.'
    }
    if (([IO.File]::ReadAllText($settingsFile)) -ne $sample) { throw 'Uninstall changed the settings.' }
    'Installer checks passed: install, exact payload, shortcut, launch, reinstall, uninstall, settings retained.'
} finally {
    $env:DOCKHAVEN_LITE_DATA = $oldData
    if (-not $uninstallStarted -and (Test-Path $key) -and (Test-Path -LiteralPath $uninstaller)) {
        try { Invoke-Checked $uninstaller $removeArguments }
        catch { Write-Warning "Cleanup failed. $_" }
    }
    try { [IO.File]::Delete($setupLog) } catch { Write-Warning "Setup log retained at $setupLog." }
    [IO.File]::Delete((Join-Path $testSettings 'settings.json'))
    if (Test-Path -LiteralPath $testSettings) { [IO.Directory]::Delete($testSettings) }
}
