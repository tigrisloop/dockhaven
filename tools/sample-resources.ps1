[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidateRange(1, 86400)][int] $Seconds,
    [Parameter(Mandatory)][ValidateNotNullOrEmpty()][string] $Scenario,
    [Parameter(Mandatory)][ValidateNotNullOrEmpty()][string] $OutFile,
    [int] $DockhavenProcessId
)

$ErrorActionPreference = 'Stop'
if (!$DockhavenProcessId) {
    $running = @(Get-Process -Name Dockhaven -ErrorAction SilentlyContinue)
    if ($running.Count -ne 1) { throw 'Specify DockhavenProcessId when there is not exactly one Dockhaven process.' }
    $DockhavenProcessId = $running[0].Id
}
$root = Get-Process -Id $DockhavenProcessId
if ($root.ProcessName -ne 'Dockhaven') { throw 'The selected process must be Dockhaven.' }
$rootStarted = $root.StartTime
$outputPath = [IO.Path]::GetFullPath($OutFile)
if (Test-Path -LiteralPath $outputPath) { throw "Output already exists: $outputPath" }
$null = New-Item -ItemType Directory -Path ([IO.Path]::GetDirectoryName($outputPath)) -Force

$gpuPath = '\GPU Engine(*)\Utilization Percentage'
$elapsed = [Diagnostics.Stopwatch]::StartNew()
do {
    $startedSample = $elapsed.Elapsed.TotalSeconds
    $process = Get-Process -Id $DockhavenProcessId -ErrorAction SilentlyContinue
    if (!$process -or $process.StartTime -ne $rootStarted) { throw 'The selected Dockhaven instance exited. Partial samples were retained.' }

    $webViews = @(Get-CimInstance Win32_Process -Filter "Name='msedgewebview2.exe'")
    $tracked = @{ $DockhavenProcessId = $rootStarted }
    do {
        $before = $tracked.Count
        foreach ($child in $webViews) {
            $parent = [int]$child.ParentProcessId
            if ($tracked.ContainsKey($parent) -and $child.CreationDate -ge $tracked[$parent]) {
                $tracked[[int]$child.ProcessId] = $child.CreationDate
            }
        }
    } while ($tracked.Count -gt $before)

    $gpu = @{}
    $hasGpuCounters = $false
    try {
        $sample = Get-Counter -Counter $gpuPath
        $hasGpuCounters = $true
        foreach ($counter in $sample.CounterSamples) {
            if ($counter.Status -ne 0 -or $counter.InstanceName -notmatch '^pid_(\d+)_') { continue }
            $owner = [int]$Matches[1]
            if (!$tracked.ContainsKey($owner)) { continue }
            if (!$gpu.ContainsKey($owner)) { $gpu[$owner] = @(0.0, 0.0) }
            $gpu[$owner][0] = [Math]::Max($gpu[$owner][0], $counter.CookedValue)
            if ($counter.InstanceName -match '_engtype_videodecode$') {
                $gpu[$owner][1] = [Math]::Max($gpu[$owner][1], $counter.CookedValue)
            }
        }
    } catch {
        # Leave GPU fields blank when Windows does not expose the counters.
    }

    $timestamp = [DateTimeOffset]::UtcNow.ToString('o')
    $rows = foreach ($process in @(Get-Process -Id @($tracked.Keys) -ErrorAction SilentlyContinue)) {
        try {
            $started = $process.StartTime
            if ([Math]::Abs(($started - $tracked[$process.Id]).TotalSeconds) -gt 1) { continue }
            $perProcessGpu = if ($gpu.ContainsKey($process.Id)) { $gpu[$process.Id] } else { @(0.0, 0.0) }
            [pscustomobject]@{
                timestamp = $timestamp
                scenario = $Scenario
                process = $process.ProcessName
                pid = $process.Id
                process_started = $started.ToUniversalTime().ToString('o')
                cpu_ms = $process.TotalProcessorTime.TotalMilliseconds
                working_set = $process.WorkingSet64
                private_bytes = $process.PrivateMemorySize64
                handles = $process.HandleCount
                gpu_pct = if ($hasGpuCounters) { $perProcessGpu[0] }
                gpu_video_decode_pct = if ($hasGpuCounters) { $perProcessGpu[1] }
            }
        } catch [InvalidOperationException] {
            # A short-lived browser process can disappear between enumeration and sampling.
        }
    }
    $rows | Export-Csv -LiteralPath $outputPath -NoTypeInformation -Append
    $remaining = $Seconds - $elapsed.Elapsed.TotalSeconds
    if ($remaining -gt 0) {
        $delay = [Math]::Min($remaining, [Math]::Max(0, 5 - ($elapsed.Elapsed.TotalSeconds - $startedSample)))
        Start-Sleep -Milliseconds ([int]($delay * 1000))
    }
} while ($startedSample -lt $Seconds -and $remaining -gt 0)

$outputPath
