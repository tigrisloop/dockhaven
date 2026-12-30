# Perf probe. Starts the published build with a fresh test profile, waits 2 minutes, then samples 60 s idle.
# Cold start is the quickest of 3 fresh starts (one slow start on a busy PC is not a regression).
# -Baseline writes docs/baseline/budget.json. -Compare fails if any number is >5% worse than the budget.
# Run 2 ("all features on") copies docs/baseline/all-features-settings.json into the profile. A budget entry whose run was not measured FAILS.
# Without -PublishDir the probe always publishes a fresh installer payload first (a leftover build of an older commit is never measured).
param(
    [switch]$Baseline, [switch]$Compare,
    [string]$PublishDir = (Join-Path (Split-Path -Parent $PSScriptRoot) 'artifacts/gate/publish'),
    [string]$BridgeSetupPath, [string]$VelopackSetupPath,
    [int]$WarmupSeconds = 120, [int]$SampleSeconds = 60, [int]$ColdTries = 3)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$budgetFile = Join-Path $root 'docs/baseline/budget.json'
$allOn = Join-Path $root 'docs/baseline/all-features-settings.json'
$exe = Join-Path $PublishDir 'Dockhaven.exe'
if (-not $PSBoundParameters.ContainsKey('PublishDir')) {
    Write-Host "Publishing a fresh installer payload to $PublishDir"
    if (Test-Path $PublishDir) { Remove-Item -Recurse -Force $PublishDir }
    dotnet publish "$root/Dockhaven.csproj" -c Release -p:PublishProfile=WindowsInstaller -o $PublishDir | Out-Null
    if ($LASTEXITCODE -ne 0) { throw 'publish failed' }
}
if (-not (Test-Path $exe)) { Write-Host "FAIL no Dockhaven.exe in $PublishDir"; exit 1 }
if (Get-Process Dockhaven -ErrorAction SilentlyContinue) { Write-Host 'FAIL Dockhaven is running (single instance). Close it first.'; exit 1 }
Add-Type -Namespace Probe -Name Gui -MemberDefinition '
[System.Runtime.InteropServices.DllImport("user32.dll")] public static extern uint GetGuiResources(System.IntPtr h, uint flag);
public delegate bool EnumProc(System.IntPtr h, System.IntPtr l);
[System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool EnumWindows(EnumProc p, System.IntPtr l);
[System.Runtime.InteropServices.DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(System.IntPtr h, out uint pid);
[System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool IsWindowVisible(System.IntPtr h);
public static bool HasVisibleWindow(uint pid) { bool found = false; EnumWindows((h, l) => { uint p; GetWindowThreadProcessId(h, out p); if (p == pid && IsWindowVisible(h)) { found = true; return false; } return true; }, System.IntPtr.Zero); return found; }'

function Measure-Run($label, $settingsFile) {
    $data = $null; $p = $null
    try {
        # Cold start is noisy when the PC is busy (one slow launch is not a regression): start a few times, keep the quickest.
        $coldRuns = @()
        for ($try = 1; $try -le $ColdTries; $try++) {
            $data = Join-Path ([IO.Path]::GetTempPath()) ("dockhaven-probe-" + [guid]::NewGuid().ToString('N'))
            $profileDir = Join-Path $data 'Dockhaven'
            New-Item -ItemType Directory -Force $profileDir | Out-Null
            Set-Content (Join-Path $profileDir 'settings.json') '{}'   # a returning user: the first-run question never waits in a probe
            if ($settingsFile) { Copy-Item $settingsFile (Join-Path $profileDir 'feature-settings.json') }
            $old = $env:DOCKHAVEN_DATA; $env:DOCKHAVEN_DATA = $profileDir
            $sw = [Diagnostics.Stopwatch]::StartNew()
            $p = Start-Process $exe -PassThru
            $env:DOCKHAVEN_DATA = $old
            while ($sw.Elapsed.TotalSeconds -lt 30) { if ([Probe.Gui]::HasVisibleWindow([uint32]$p.Id)) { break }; Start-Sleep -Milliseconds 25 }
            $coldRuns += [math]::Round($sw.Elapsed.TotalMilliseconds)
            if ($try -lt $ColdTries) {
                if (-not $p.HasExited) { $p.Kill(); $p.WaitForExit(5000) | Out-Null }
                Remove-Item -Recurse -Force $data -ErrorAction SilentlyContinue
                $p = $null; $data = $null
                Start-Sleep -Milliseconds 500
            }
        }
        $cold = ($coldRuns | Measure-Object -Minimum).Minimum
        Start-Sleep -Seconds $WarmupSeconds
        $cores = [Environment]::ProcessorCount
        $cpu = @(); $gpu = @(); $private = @(); $gpuFailed = 0
        $p.Refresh(); $last = $p.TotalProcessorTime; $lastAt = Get-Date
        for ($i = 1; $i -le $SampleSeconds; $i++) {
            Start-Sleep -Seconds 1
            $p.Refresh(); $now = Get-Date
            $private += $p.PrivateMemorySize64   # swings by 100 MB with graphics memory: one reading says nothing
            $cpu += ($p.TotalProcessorTime - $last).TotalSeconds / ($now - $lastAt).TotalSeconds / $cores * 100
            $last = $p.TotalProcessorTime; $lastAt = $now
            if ($i % 5 -eq 0) {
                try {
                    $s = (Get-Counter "\GPU Engine(pid_$($p.Id)*)\Utilization Percentage" -ErrorAction Stop).CounterSamples
                    $gpu += ($s | Measure-Object CookedValue -Sum).Sum
                } catch { $gpuFailed++ }   # an unreadable counter is not 0 %: it is missing
            }
        }
        $p.Refresh()
        [ordered]@{
            label = $label
            coldStartMs = $cold
            privateMB = [math]::Round(@($private | Sort-Object)[[int][math]::Floor($private.Count / 2)] / 1MB, 1)
            workingSetMB = [math]::Round($p.WorkingSet64 / 1MB, 1)
            cpuAvgPct = [math]::Round(($cpu | Measure-Object -Average).Average, 2)
            cpuPeakPct = [math]::Round(($cpu | Measure-Object -Maximum).Maximum, 2)
            gpuAvgPct = if ($gpu.Count -gt 0) { [math]::Round(($gpu | Measure-Object -Average).Average, 2) } else { $null }
            gpuPeakPct = if ($gpu.Count -gt 0) { [math]::Round(($gpu | Measure-Object -Maximum).Maximum, 2) } else { $null }
            handles = $p.HandleCount
            gdiObjects = [int][Probe.Gui]::GetGuiResources($p.Handle, 0)
            userObjects = [int][Probe.Gui]::GetGuiResources($p.Handle, 1)
            threads = $p.Threads.Count
        }
    } finally {
        if ($p -and -not $p.HasExited) { $p.Kill() }
        if ($data) { Remove-Item -Recurse -Force $data -ErrorAction SilentlyContinue }
    }
}

function Dir-MB($path) { if (Test-Path $path) { [math]::Round((Get-ChildItem $path -Recurse -File | Measure-Object Length -Sum).Sum / 1MB, 1) } else { $null } }

$runs = @(Measure-Run 'defaults' $null)
if (Test-Path $allOn) { $runs += Measure-Run 'all-features' $allOn } else { Write-Host 'SKIPPED run 2: docs/baseline/all-features-settings.json missing' }

$sizes = [ordered]@{ publishDirMB = Dir-MB $PublishDir }
$setup = if ($BridgeSetupPath) { Get-Item -LiteralPath $BridgeSetupPath } else {
    Get-ChildItem (Join-Path $root 'artifacts/gate/installer') -Filter 'Dockhaven-Setup-*.exe' -ErrorAction SilentlyContinue | Select-Object -First 1
}
$sizes.installerMB = if ($setup) { [math]::Round($setup.Length / 1MB, 1) } else { $null }
if ($VelopackSetupPath) { $sizes.velopackInstallerMB = [math]::Round((Get-Item -LiteralPath $VelopackSetupPath).Length / 1MB, 1) }
$result = [ordered]@{ pc = "$env:COMPUTERNAME, $([Environment]::ProcessorCount) logical cores"; date = (Get-Date -Format 'yyyy-MM-dd'); runs = $runs; sizes = $sizes }

New-Item -ItemType Directory -Force (Join-Path $root 'artifacts/gate') | Out-Null
$result | ConvertTo-Json -Depth 5 | Set-Content -Encoding utf8 (Join-Path $root 'artifacts/gate/perf-last.json')   # the numbers of this run, whatever the verdict
$runs | ForEach-Object { [pscustomobject]$_ } | Format-Table -AutoSize | Out-String | Write-Host
[pscustomobject]$sizes | Format-List | Out-String | Write-Host

if ($Baseline) {
    $result | ConvertTo-Json -Depth 5 | Set-Content -Encoding utf8 $budgetFile
    Write-Host "Budget written: $budgetFile"
}
elseif ($Compare) {
    if (-not (Test-Path $budgetFile)) { Write-Host 'No budget yet: run -Baseline'; exit 1 }
    $budget = Get-Content -Raw $budgetFile | ConvertFrom-Json
    # Working set, object counts and thread count follow what else runs on the PC (paging, tray icons), so a 5% limit fails at random.
    $tolerancePct = @{ workingSetMB = 25; handles = 20; gdiObjects = 25; userObjects = 25; threads = 25 }
    $bad = @()
    foreach ($r in $runs) {
        $b = $budget.runs | Where-Object { $_.label -eq $r.label }
        if (-not $b) { $bad += "$($r.label): no budget entry (run -Baseline to record one)"; continue }
        foreach ($k in $r.Keys) {
            if ($k -eq 'label' -or $null -eq $b.$k) { continue }
            if ($null -eq $r[$k]) { $bad += "$($r.label) $k could not be measured (counter unavailable) but the budget has $($b.$k)"; continue }
            $slack = if ($k -match 'Pct') { 0.5 } else { 0 }   # absolute slack for near-zero CPU/GPU
            $limit = if ($tolerancePct.ContainsKey($k)) { $tolerancePct[$k] / 100 } else { 0.05 }
            if ($r[$k] -gt $b.$k * (1 + $limit) + $slack) { $bad += "$($r.label) $k $($r[$k]) > budget $($b.$k)" }
        }
    }
    foreach ($b in $budget.runs) { if (-not ($runs | Where-Object { $_.label -eq $b.label })) { $bad += "$($b.label): the budget has this run but it was not measured" } }
    foreach ($k in $sizes.Keys) { $bv = $budget.sizes.$k; if ($bv -and $sizes[$k] -gt $bv * 1.05) { $bad += "size $k $($sizes[$k]) > budget $bv" } }
    if ($bad) { $bad | ForEach-Object { Write-Host "FAIL $_" }; exit 1 }
    Write-Host 'PASS within budget'
}
