# Release gate. -Quick: build, tests, languages. -Full: adds warnings, publish, --check (full suite plus the named real-window modes),
# updater, installer, perf, clean tree.
# One line per step (PASS / FAIL / INCOMPLETE). Full logs in artifacts/gate/.
# Exit 1 on any FAIL. Exit 2 when nothing failed but a required step did not run or ran narrower than asked (INCOMPLETE): that is NOT a pass.
# -AllowSkip transfers,clickthrough,lens  runs --check with those known-flaky parts skipped; the gate then ends INCOMPLETE, never PASS.
param([switch]$Quick, [switch]$Full, [string[]]$AllowSkip = @())
$ErrorActionPreference = 'Continue'
if (-not ($Quick -or $Full)) { $Quick = $true }
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root
$logs = Join-Path $root 'artifacts/gate'
New-Item -ItemType Directory -Force $logs | Out-Null
# -Quick on a commit that already passed returns at once: only when the tree is clean and nothing outside docs/tickets changed since.
$passFile = Join-Path $logs 'quick-pass.json'
if ($Quick -and -not $Full -and (Test-Path $passFile) -and -not (git status --porcelain)) {
    $last = (Get-Content -Raw $passFile | ConvertFrom-Json).commit
    $changed = git diff --name-only --no-renames $last HEAD 2>$null
    if ($LASTEXITCODE -eq 0 -and -not ($changed | Where-Object { $_ -notlike 'docs/tickets/*' })) {
        Write-Output "GATE PASS (quick checks already passed at $last)"
        exit 0
    }
}
# The commit a pass may be recorded for: the one this run started on, clean.
$startCommit = if (-not (git status --porcelain)) { "$(git rev-parse HEAD)" }
$script:failed = $false
$script:incomplete = $false

function Report($name, $state, $note = '') {
    if ($state -eq 'FAIL') { $script:failed = $true }
    if ($state -eq 'INCOMPLETE') { $script:incomplete = $true }
    "{0,-8} {1}{2}" -f $state, $name, $(if ($note) { " - $note" } else { '' })
}
function Run($name, $log, [scriptblock]$cmd) {
    $path = Join-Path $logs $log
    & $cmd *>&1 | Out-File -Encoding utf8 $path
    $code = $LASTEXITCODE
    $text = Get-Content -Raw $path
    return @{ Code = $code; Text = $text; Path = $path }
}

# 1 build
$b = Run 'build' 'build.log' { dotnet build -c Release }
Report 'build' $(if ($b.Code -eq 0) { 'PASS' } else { 'FAIL' }) $(if ($b.Code) { $b.Path })
$warnCount = if ($b.Text -match '(\d+) Warning\(s\)') { [int]$Matches[1] } else { -1 }

# 2 tests (the test host sometimes crashes: rerun once)
$t = Run 'tests' 'tests.log' { dotnet test Tests/Dockhaven.Tests.csproj -c Release --blame-hang-timeout 5m }
if ($t.Code -ne 0 -and $t.Text -match 'Test host process crashed|hang') {
    $t = Run 'tests' 'tests-retry.log' { dotnet test Tests/Dockhaven.Tests.csproj -c Release --blame-hang-timeout 5m }
}
$passed = if ($t.Text -match 'Passed:\s+(\d+)') { $Matches[1] } else { '?' }
Report 'tests' $(if ($t.Code -eq 0) { 'PASS' } else { 'FAIL' }) $(if ($t.Code) { $t.Path } else { "$passed passed" })

# 3 languages
$l = Run 'languages' 'lang.log' { python tools/check_lang.py }
Report 'languages' $(if ($l.Code -eq 0) { 'PASS' } else { 'FAIL' }) $(if ($l.Code) { $l.Path })

if ($Full) {
    # 4 warnings vs baseline
    $wf = Join-Path $root 'docs/baseline/warnings.txt'
    if ($warnCount -lt 0) { Report 'warnings' 'FAIL' 'could not read the warning count' }
    elseif (-not (Test-Path $wf)) { Set-Content $wf $warnCount; Report 'warnings' 'PASS' "baseline saved: $warnCount" }
    else {
        $base = [int](Get-Content $wf -TotalCount 1)
        Report 'warnings' $(if ($warnCount -le $base) { 'PASS' } else { 'FAIL' }) "$warnCount now, baseline $base"
    }

    # The app is single-instance (mutex Local\Dockhaven): --check and the probe need the user's dock closed.
    $dockRunning = [bool](Get-Process Dockhaven -ErrorAction SilentlyContinue)

    # 5 publish (the self-contained Velopack payload)
    $pub = Join-Path $logs 'publish'
    if (Test-Path $pub) { Remove-Item -Recurse -Force $pub }
    $p = Run 'publish' 'publish.log' { dotnet publish -c Release -p:PublishProfile=WindowsInstaller -p:PublishSingleFile=false -p:EnableCompressionInSingleFile=false -o $pub }
    $exe = Join-Path $pub 'Dockhaven.exe'
    $pubOk = ($p.Code -eq 0) -and (Test-Path $exe)
    Report 'publish' $(if ($pubOk) { 'PASS' } else { 'FAIL' }) $(if ($pubOk) { '{0:N1} MB' -f ((Get-ChildItem $pub -Recurse -File | Measure-Object Length -Sum).Sum / 1MB) } else { $p.Path })

    # One --check run. The report is deleted first (a report from an older run must never count), the exit code must be 0, and the
    # last line must name the suite: "(full suite)" for the whole run, "(only <mode>)" for a DOCKHAVEN_CHECK_ONLY mode. Every
    # DOCKHAVEN_CHECK_ONLY / DOCKHAVEN_SKIP_* variable of this shell is hidden from the child, then only the asked ones are set.
    function Invoke-Check($name, $mode, $skips) {
        $safe = $name -replace '[^A-Za-z0-9_-]', '-'   # "check:appbars" is a step name, not a file name (a colon is not allowed in one)
        $report = Join-Path $logs "check-$safe-report.txt"
        if (Test-Path $report) { Remove-Item -Force $report }
        $data = Join-Path $logs "localappdata-$safe"
        if (Test-Path $data) { Remove-Item -Recurse -Force $data }
        New-Item -ItemType Directory -Force $data | Out-Null
        $saved = @{}
        foreach ($v in 'DOCKHAVEN_DATA', 'DOCKHAVEN_CHECK_ONLY', 'DOCKHAVEN_SKIP_TRANSFERS', 'DOCKHAVEN_SKIP_CLICKTHROUGH', 'DOCKHAVEN_SKIP_LENS') {
            $saved[$v] = [Environment]::GetEnvironmentVariable($v); [Environment]::SetEnvironmentVariable($v, $null)
        }
        try {
            $env:DOCKHAVEN_DATA = $data
            if ($mode) { $env:DOCKHAVEN_CHECK_ONLY = $mode }
            foreach ($k in $skips) { [Environment]::SetEnvironmentVariable("DOCKHAVEN_SKIP_$($k.ToUpperInvariant())", '1') }
            $proc = Start-Process $exe -ArgumentList "--check `"$report`"" -PassThru
            $null = $proc.Handle   # Windows PowerShell 5.1: without this the exit code reads back empty after the process ended
            if (-not $proc.WaitForExit(1200000)) { $proc.Kill(); $proc.WaitForExit() }
        } finally {
            foreach ($v in $saved.Keys) { [Environment]::SetEnvironmentVariable($v, $saved[$v]) }
        }
        $rt = if (Test-Path $report) { Get-Content -Raw $report } else { '' }
        $want = if ($mode) { "PASS all checks \(only $mode\)\." } else { 'PASS all checks \(full suite\)\.' }
        $lastLine = ($rt -split "`r?`n" | Where-Object { $_.Trim() } | Select-Object -Last 1)
        if ($proc.ExitCode -ne 0 -or $lastLine -notmatch "^$want") { Report $name 'FAIL' "$report (exit $($proc.ExitCode))"; return }
        $skipLines = @($rt -split "`r?`n" | Where-Object { $_ -match '^SKIP' })
        $names = ($skipLines | ForEach-Object { ($_ -replace '\s*\(.*$', '') }) -join '; '
        # A skip switched on by an environment variable, or any skip in a named real-window mode, means a required part did not run.
        $required = @($skipLines | Where-Object { $mode -or $_ -match 'DOCKHAVEN_SKIP_' })
        if ($skips.Count -gt 0 -or $required.Count -gt 0) { Report $name 'INCOMPLETE' "$($skipLines.Count) skipped: $names; $report" }
        else { Report $name 'PASS' $(if ($skipLines.Count) { "$($skipLines.Count) skipped (internet or devices): $names; $report" } else { $report }) }
    }

    if ($pubOk -and $dockRunning) {
        foreach ($s in 'check', 'check:appbars', 'check:clocklooks', 'check:newui', 'check:docklayout', 'perf') {
            Report $s 'INCOMPLETE' 'Dockhaven is running (single instance): close it first'
        }
    }
    if ($pubOk -and -not $dockRunning) {
        # 6 --check with an isolated data folder (never the real dock's settings): the full suite, then the real-window modes the
        # default run does not include.
        Invoke-Check 'check' $null $AllowSkip
        foreach ($mode in 'appbars', 'clocklooks', 'newui', 'docklayout') { Invoke-Check "check:$mode" $mode @() }

    }
    if ($pubOk) {
        # 8 installer and updater (both run independently of the installed dock)
        $velSetup = $null
        $bridgeSetup = $null
        $ver = ([xml](Get-Content Dockhaven.csproj -Raw)).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
        $restore = Run 'vpk restore' 'vpk-restore.log' { dotnet tool restore }
        if ($restore.Code -ne 0) {
            Report 'installer' 'INCOMPLETE' $restore.Path
            Report 'updater' 'INCOMPLETE' $restore.Path
        } else {
            $out = Join-Path $logs ('velopack-' + [Guid]::NewGuid().ToString('N'))
            $pack = Run 'installer' 'velopack-pack.log' { pwsh -NoProfile -File tools/pack-velopack.ps1 -Version $ver -PublishDirectory $pub -ReleaseDirectory $out }
            Report 'installer' $(if ($pack.Code -eq 0) { 'PASS' } else { 'FAIL' }) $pack.Path
            if ($pack.Code -eq 0) { $velSetup = Join-Path $out 'tigrisloop.Dockhaven-win-Setup.exe' }
            $u = Run 'updater' 'updater-check.txt' { pwsh -NoProfile -File tools/check-velopack-feed.ps1 -DockhavenExe $exe }
            Report 'updater' $(if ($u.Code -eq 0 -and $u.Text -match 'PASS Velopack local feed') { 'PASS' } else { 'FAIL' }) $u.Path
        }
        $iscc = @("${env:ProgramFiles(x86)}/Inno Setup 6/ISCC.exe", "$env:LOCALAPPDATA/Programs/Inno Setup 6/ISCC.exe") | Where-Object { Test-Path $_ } | Select-Object -First 1
        if (-not $iscc) { Report 'bridge' 'INCOMPLETE' 'ISCC not installed' }
        else {
            $bridge = Join-Path $logs ('bridge-' + [Guid]::NewGuid().ToString('N'))
            $i = Run 'bridge publish' 'bridge-publish.log' { dotnet publish -c Release -p:PublishProfile=WindowsInstaller -o $bridge }
            if ($i.Code -eq 0) {
                $i = Run 'bridge' 'inno-bridge.log' { & $iscc "/DAppVersion=$ver" "/DSourceDir=$bridge" "/DOutDir=$bridge" installer/Dockhaven.iss }
            }
            $setup = Join-Path $bridge "Dockhaven-Setup-$ver.exe"
            if ($i.Code -eq 0 -and (Test-Path -LiteralPath $setup)) { $bridgeSetup = $setup }
            Report 'bridge' $(if ($i.Code -eq 0 -and (Test-Path -LiteralPath $setup)) { 'PASS' } else { 'FAIL' }) $i.Path
        }
        # 9 perf budget (needs the dock closed too)
        if ($dockRunning) { }
        elseif (-not (Test-Path (Join-Path $root 'docs/baseline/budget.json'))) { Report 'perf' 'INCOMPLETE' 'no docs/baseline/budget.json yet' }
        else {
            $options = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', 'tools/perf-probe.ps1', '-Compare', '-PublishDir', $pub)
            if ($velSetup) { $options += @('-VelopackSetupPath', $velSetup) }
            if ($bridgeSetup) { $options += @('-BridgeSetupPath', $bridgeSetup) }
            $pf = Run 'perf' 'perf.log' { powershell @options }
            Report 'perf' $(if ($pf.Code -eq 0) { 'PASS' } else { 'FAIL' }) $pf.Path
        }
    } else {
        foreach ($s in 'check', 'check:appbars', 'check:clocklooks', 'check:newui', 'check:docklayout', 'updater', 'installer', 'bridge', 'perf') { Report $s 'FAIL' 'publish failed' }
    }

    # 10 clean tree
    $dirty = git status --porcelain
    Report 'clean tree' $(if ($dirty) { 'FAIL' } else { 'PASS' }) $(if ($dirty) { "$(@($dirty).Count) changed files" })
}

if ($script:failed) { Write-Output 'GATE FAIL'; exit 1 }
if ($script:incomplete) { Write-Output 'GATE INCOMPLETE: a required step did not run, or ran narrower than asked. This is not a pass.'; exit 2 }
if ($startCommit -and -not (git status --porcelain) -and "$(git rev-parse HEAD)" -eq $startCommit) { @{ commit = $startCommit } | ConvertTo-Json | Set-Content -Encoding utf8 $passFile }
Write-Output 'GATE PASS'
exit 0
