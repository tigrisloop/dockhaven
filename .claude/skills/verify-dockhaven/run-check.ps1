# Usage: run-check.ps1 -Exe <published Dockhaven.exe> [-Mode newui|appbars|clocklooks|docklayout|settings|shots|icons|memory] [-Shots <folder>]
# No -Mode = the full suite. Closes the owner's dock, runs on a new temp data folder, always starts the dock again.
param([Parameter(Mandatory)][string]$Exe, [string]$Mode, [string]$Shots, [int]$Minutes = 20)
$own = "$env:LOCALAPPDATA\tigrisloop.Dockhaven\current\Dockhaven.exe"
$dir = Join-Path $env:TEMP ('dh-verify-' + [guid]::NewGuid().ToString('N').Substring(0, 8)); New-Item -ItemType Directory $dir | Out-Null
$report = Join-Path $dir 'report.txt'
try {
    Get-Process Dockhaven -EA 0 | Stop-Process -Force; Start-Sleep 2
    $env:DOCKHAVEN_DATA = $dir; $env:DOCKHAVEN_CHECK_ONLY = $Mode; $env:DOCKHAVEN_SHOTS = $Shots
    $p = Start-Process $Exe -ArgumentList "--check `"$report`"" -PassThru; $null = $p.Handle
    if (-not $p.WaitForExit($Minutes * 60000)) { $p.Kill(); $p.WaitForExit(); 'TIMEOUT' }
    "exit $($p.ExitCode)  report $report"
    if (Test-Path $report) { $l = Get-Content $report -Encoding UTF8; $l | Where-Object { $_ -match '^(FAIL|SKIP|ERROR)|Exception:' } | Select-Object -First 20; $l | Select-Object -Last 1 }
    else { 'no report'; Get-Content "$dir\app.log" -Tail 10 -EA 0 }
} finally {
    $env:DOCKHAVEN_DATA = $null; $env:DOCKHAVEN_CHECK_ONLY = $null; $env:DOCKHAVEN_SHOTS = $null
    if (-not (Get-Process Dockhaven -EA 0)) { Start-Process explorer.exe "`"$own`"" }
}
