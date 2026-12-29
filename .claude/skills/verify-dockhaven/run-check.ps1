# Usage: run-check.ps1 -Exe <published Dockhaven.exe> [-Mode newui|appbars|minimize|clocklooks|docklayout|settings|shots|icons|memory|genie|hotcorners|switcher|dockglass|compatibility] [-Shots <folder>]
# No -Mode = the full suite. Closes the owner's dock, runs on a new temp data folder, always starts the dock again.
param([Parameter(Mandatory)][string]$Exe, [string]$Mode, [string]$Shots, [int]$Minutes = 20)
$own = "$env:LOCALAPPDATA\tigrisloop.Dockhaven\current\Dockhaven.exe"
$dir = Join-Path $env:TEMP ('dh-verify-' + [guid]::NewGuid().ToString('N').Substring(0, 8)); New-Item -ItemType Directory $dir | Out-Null
$report = Join-Path $dir 'report.txt'
# The installed dock itself: not an MCP bridge (--mcp) and not a check run of another helper.
function Get-OwnDock { Get-CimInstance Win32_Process -Filter "Name = 'Dockhaven.exe'" | Where-Object { $_.ExecutablePath -eq $own -and $_.CommandLine -notmatch '--(mcp|check)' } }
$lock = New-Object Threading.Mutex($false, 'Local\dh-perf-lock')   # shared with the perf and check helpers
try { if (-not $lock.WaitOne(600000)) { 'another run holds the lock'; exit 1 } } catch [Threading.AbandonedMutexException] {}
$saved = @{}; $code = 1
try {
    Get-OwnDock | ForEach-Object { Stop-Process -Id $_.ProcessId -Force }; Start-Sleep 2
    foreach ($v in 'DOCKHAVEN_DATA', 'DOCKHAVEN_CHECK_ONLY', 'DOCKHAVEN_SHOTS', 'DOCKHAVEN_SKIP_TRANSFERS', 'DOCKHAVEN_SKIP_CLICKTHROUGH', 'DOCKHAVEN_SKIP_LENS') {
        $saved[$v] = [Environment]::GetEnvironmentVariable($v); [Environment]::SetEnvironmentVariable($v, $null)
    }
    $env:DOCKHAVEN_DATA = $dir; $env:DOCKHAVEN_CHECK_ONLY = $Mode; $env:DOCKHAVEN_SHOTS = $Shots
    $p = Start-Process $Exe -ArgumentList "--check `"$report`"" -PassThru; $null = $p.Handle
    if (-not $p.WaitForExit($Minutes * 60000)) { $p.Kill(); $p.WaitForExit(); 'TIMEOUT' }
    "exit $($p.ExitCode)  report $report"
    if (Test-Path $report) {
        $l = Get-Content $report -Encoding UTF8; $l | Where-Object { $_ -match '^(FAIL|SKIP|ERROR)|Exception:' } | Select-Object -First 20
        $last = $l | Where-Object { $_.Trim() } | Select-Object -Last 1; $last
        $want = if ($Mode) { "PASS all checks \(only $Mode\)\." } else { 'PASS all checks \(full suite\)\.' }
        if ($p.ExitCode -eq 0 -and $last -match "^$want") { $code = 0 }
    }
    else { 'no report'; Get-Content "$dir\app.log" -Tail 10 -EA 0 }
} finally {
    foreach ($v in $saved.Keys) { [Environment]::SetEnvironmentVariable($v, $saved[$v]) }
    if (-not (Get-OwnDock)) { Start-Process explorer.exe "`"$own`"" }
    $lock.ReleaseMutex()
}
exit $code
