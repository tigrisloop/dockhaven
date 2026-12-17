# Release gate. -Quick: build, tests, languages. -Full: adds warnings, publish, --check, updater, installer, perf, clean tree.
# One line per step (PASS/FAIL/SKIPPED). Full logs in artifacts/gate/. Exit 1 on any FAIL.
param([switch]$Quick, [switch]$Full)
$ErrorActionPreference = 'Continue'
if (-not ($Quick -or $Full)) { $Quick = $true }
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root
$logs = Join-Path $root 'artifacts/gate'
New-Item -ItemType Directory -Force $logs | Out-Null
$script:failed = $false

function Report($name, $state, $note = '') {
    if ($state -eq 'FAIL') { $script:failed = $true }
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

    # 5 portable publish
    $pub = Join-Path $logs 'publish'
    if (Test-Path $pub) { Remove-Item -Recurse -Force $pub }
    $p = Run 'publish' 'publish.log' { dotnet publish -c Release -p:PublishProfile=WindowsPortable -o $pub }
    $exe = Join-Path $pub 'Dockhaven.exe'
    $pubOk = ($p.Code -eq 0) -and (Test-Path $exe)
    Report 'publish' $(if ($pubOk) { 'PASS' } else { 'FAIL' }) $(if ($pubOk) { '{0:N1} MB' -f ((Get-ChildItem $pub -Recurse -File | Measure-Object Length -Sum).Sum / 1MB) } else { $p.Path })

    if ($pubOk -and $dockRunning) { foreach ($s in 'check', 'updater', 'perf') { Report $s 'SKIPPED' 'Dockhaven is running (single instance): close it first' } }
    elseif ($pubOk) {
        # 6 --check with an isolated data folder (never the real dock's settings)
        $data = Join-Path $logs 'localappdata'
        if (Test-Path $data) { Remove-Item -Recurse -Force $data }
        New-Item -ItemType Directory -Force $data | Out-Null
        $report = Join-Path $logs 'check-report.txt'
        $old = $env:LOCALAPPDATA; $env:LOCALAPPDATA = $data
        $proc = Start-Process $exe -ArgumentList "--check `"$report`"" -PassThru
        if (-not $proc.WaitForExit(1200000)) { $proc.Kill() }
        $env:LOCALAPPDATA = $old
        $rt = if (Test-Path $report) { Get-Content -Raw $report } else { '' }
        if ($rt -match 'PASS all checks') {
            $skips = ([regex]::Matches($rt, '(?m)^SKIP')).Count
            Report 'check' 'PASS' "$skips skipped (internet or devices); $report"
        } else { Report 'check' 'FAIL' $report }

        # 7 updater checks
        $ur = Join-Path $logs 'updater-check.txt'
        $u = Start-Process $exe -ArgumentList "--check-updater `"$ur`"" -PassThru -Wait
        $ut = if (Test-Path $ur) { Get-Content -Raw $ur } else { '' }
        Report 'updater' $(if ($u.ExitCode -eq 0 -and $ut -match 'PASS release updater') { 'PASS' } else { 'FAIL' }) $(if ($u.ExitCode) { $ur })

        # 8 installer
        $iscc = @("${env:ProgramFiles(x86)}/Inno Setup 6/ISCC.exe", "$env:LOCALAPPDATA/Programs/Inno Setup 6/ISCC.exe") | Where-Object { Test-Path $_ } | Select-Object -First 1
        if (-not $iscc) { Report 'installer' 'SKIPPED' 'ISCC not installed' }
        else {
            $ver = ([xml](Get-Content Dockhaven.csproj -Raw)).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
            $out = Join-Path $logs 'installer'
            # The setup ships the framework-dependent build (it installs the .NET Desktop Runtime only when missing); publish it fresh.
            $light = Join-Path $logs 'light'
            if (Test-Path $light) { Remove-Item -Recurse -Force $light }
            $lp = Run 'light publish' 'light-publish.log' { dotnet publish -c Release -p:PublishProfile=WindowsLightweight -o $light }
            $lightExe = Join-Path $light 'Dockhaven.exe'
            if ($lp.Code -ne 0 -or -not (Test-Path $lightExe)) { Report 'light publish' 'FAIL' $lp.Path }
            else {
                # It must start and stay up with the runtime found on this PC (isolated profile, so the user's settings stay untouched).
                $lightData = Join-Path $logs 'light-localappdata'
                if (Test-Path $lightData) { Remove-Item -Recurse -Force $lightData }
                New-Item -ItemType Directory -Force $lightData | Out-Null
                $oldLocal = $env:LOCALAPPDATA; $env:LOCALAPPDATA = $lightData
                $lproc = if ($dockRunning) { $null } else { Start-Process $lightExe -PassThru }
                $env:LOCALAPPDATA = $oldLocal
                if ($null -eq $lproc) { Report 'light start' 'SKIPPED' 'the dock is running (single instance)' }
                else {
                    Start-Sleep -Seconds 12
                    $alive = -not $lproc.HasExited
                    if ($alive) { $lproc.Kill() }
                    Report 'light start' $(if ($alive) { 'PASS' } else { 'FAIL' }) $(if ($alive) { '{0:N1} MB framework-dependent build' -f ((Get-ChildItem $light -Recurse -File | Measure-Object Length -Sum).Sum / 1MB) } else { 'exited early' })
                }
            }
            $i = Run 'installer' 'installer.log' { & $iscc "/DAppVersion=$ver" "/DSourceDir=$light" "/DOutDir=$out" installer/Dockhaven.iss }
            $setup = Join-Path $out "Dockhaven-Setup-$ver.exe"
            Report 'installer' $(if ($i.Code -eq 0 -and (Test-Path $setup)) { 'PASS' } else { 'FAIL' }) $(if (Test-Path $setup) { '{0:N1} MB' -f ((Get-Item $setup).Length / 1MB) } else { $i.Path })
        }

        # 9 perf budget
        if (-not (Test-Path (Join-Path $root 'docs/baseline/budget.json'))) { Report 'perf' 'SKIPPED' 'no docs/baseline/budget.json yet' }
        else {
            $pf = Run 'perf' 'perf.log' { powershell -NoProfile -ExecutionPolicy Bypass -File tools/perf-probe.ps1 -Compare -PublishDir $pub }
            Report 'perf' $(if ($pf.Code -eq 0) { 'PASS' } else { 'FAIL' }) $pf.Path
        }
    } else {
        foreach ($s in 'check', 'updater', 'installer', 'perf') { Report $s 'SKIPPED' 'publish failed' }
    }

    # 10 clean tree
    $dirty = git status --porcelain
    Report 'clean tree' $(if ($dirty) { 'FAIL' } else { 'PASS' }) $(if ($dirty) { "$(@($dirty).Count) changed files" })
}

if ($script:failed) { exit 1 } else { exit 0 }
