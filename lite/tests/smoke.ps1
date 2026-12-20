param(
    [Parameter(Mandatory=$true)][string]$Exe,
    [ValidateRange(5, 600)][int]$IdleSeconds = 60,
    [ValidateRange(5, 300)][int]$InteractionTimeoutSeconds = 10
)
$ErrorActionPreference = 'Stop'
$Exe = (Resolve-Path -LiteralPath $Exe).Path
Add-Type @"
using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
public static class LiteSmoke {
    [StructLayout(LayoutKind.Sequential)]
    public struct Rect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)]
    struct BasicLimits {
        public long ProcessTime, JobTime;
        public uint Flags;
        public UIntPtr MinWorkingSet, MaxWorkingSet;
        public uint ActiveProcesses;
        public UIntPtr Affinity;
        public uint Priority, Scheduling;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct ExtendedLimits {
        public BasicLimits Basic;
        public ulong ReadOps, WriteOps, OtherOps, ReadBytes, WriteBytes, OtherBytes;
        public UIntPtr ProcessMemoryLimit, JobMemoryLimit, PeakProcessMemory, PeakJobMemory;
    }
    [DllImport("kernel32.dll", SetLastError=true)]
    static extern IntPtr CreateJobObject(IntPtr attributes, string name);
    [DllImport("kernel32.dll", SetLastError=true)]
    static extern bool SetInformationJobObject(IntPtr job, int type, ref ExtendedLimits limits, uint size);
    [DllImport("kernel32.dll", SetLastError=true)]
    static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);
    [DllImport("kernel32.dll")]
    public static extern bool CloseHandle(IntPtr handle);
    public static IntPtr LimitMemory(IntPtr process) {
        IntPtr job = CreateJobObject(IntPtr.Zero, null);
        ExtendedLimits limits = new ExtendedLimits();
        limits.Basic.Flags = 0x100 | 0x1000 | 0x2000; // Memory cap, child breakaway and cleanup.
        limits.ProcessMemoryLimit = (UIntPtr)(64u * 1024u * 1024u);
        if (job == IntPtr.Zero) throw new Win32Exception();
        if (!SetInformationJobObject(job, 9, ref limits, (uint)Marshal.SizeOf(limits))
            || !AssignProcessToJobObject(job, process)) {
            Win32Exception error = new Win32Exception();
            CloseHandle(job);
            throw error;
        }
        return job;
    }
    [DllImport("user32.dll", CharSet=CharSet.Unicode)]
    public static extern IntPtr FindWindow(string type, string title);
    [DllImport("user32.dll", EntryPoint="FindWindowW", CharSet=CharSet.Unicode)]
    public static extern IntPtr FindWindowByTitle(IntPtr type, string title);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)]
    static extern int GetWindowText(IntPtr window, System.Text.StringBuilder text, int capacity);
    public static string Text(IntPtr window) {
        System.Text.StringBuilder text = new System.Text.StringBuilder(256);
        GetWindowText(window, text, text.Capacity);
        return text.ToString();
    }
    [DllImport("user32.dll")]
    public static extern IntPtr GetDlgItem(IntPtr window, int id);
    [DllImport("user32.dll")]
    public static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")]
    public static extern bool IsIconic(IntPtr window);
    [DllImport("user32.dll")]
    public static extern bool GetWindowRect(IntPtr window, out Rect rect);
    [DllImport("user32.dll")]
    public static extern bool PostMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")]
    public static extern bool ShowWindowAsync(IntPtr window, int command);
    [DllImport("user32.dll")]
    public static extern uint GetWindowThreadProcessId(IntPtr window, out uint pid);
}
"@

function Wait-Until([scriptblock]$Condition, [string]$Failure) {
    $deadline = [DateTime]::UtcNow.AddSeconds($InteractionTimeoutSeconds)
    do {
        $value = & $Condition
        if ($value) { return $value }
        Start-Sleep -Milliseconds 30
    } while ([DateTime]::UtcNow -lt $deadline)
    throw $Failure
}

function Start-Dock {
    $start = [Diagnostics.Stopwatch]::StartNew()
    $process = Start-Process -FilePath $Exe -PassThru
    $process.ProcessorAffinity = [IntPtr]($process.ProcessorAffinity.ToInt64() -band (-$process.ProcessorAffinity.ToInt64()))
    try {
        $job = [LiteSmoke]::LimitMemory($process.Handle)
        $window = Wait-Until {
            $handle = [LiteSmoke]::FindWindow('DockhavenLiteDock', 'Dockhaven Lite')
            [uint32]$ownerPid = 0
            [void][LiteSmoke]::GetWindowThreadProcessId($handle, [ref]$ownerPid)
            if ($ownerPid -eq $process.Id -and [LiteSmoke]::IsWindowVisible($handle)) { $handle }
        } 'The dock did not open.'
        @{ Process = $process; Window = $window; Job = $job; StartupMs = $start.ElapsedMilliseconds }
    } catch {
        if ($job) { [void][LiteSmoke]::CloseHandle($job) }
        if (-not $process.HasExited) { $process.Kill() }
        throw
    }
}

function Stop-Dock($Dock) {
    [void][LiteSmoke]::PostMessage($Dock.Window, 0x10, [IntPtr]::Zero, [IntPtr]::Zero)
    if (-not $Dock.Process.WaitForExit($InteractionTimeoutSeconds * 1000) -or $Dock.Process.ExitCode -ne 0) {
        throw 'The dock did not exit cleanly.'
    }
}

$profile = Join-Path ([IO.Path]::GetTempPath()) ('dockhaven-lite-smoke-' + [guid]::NewGuid())
$previousProfile = $env:DOCKHAVEN_LITE_DATA
$env:DOCKHAVEN_LITE_DATA = $profile
$null = New-Item -ItemType Directory -Path $profile
$settingsFile = Join-Path $profile 'settings.json'
$fixtureSource = Join-Path $profile 'Fixture.cs'
$fixtureName = 'LiteSmoke' + [guid]::NewGuid().ToString('N').Substring(0, 8)
$fixtureExe = Join-Path $profile "$fixtureName.exe"
$escapedPath = $fixtureExe.Replace('\', '\\').Replace('"', '\"')
$pinsJson = '{"pins":["' + $escapedPath + '"]}'
$dock = $null
$fixture = $null
try {
    @"
using System;
using System.Windows.Forms;
public sealed class Fixture : Form {
    protected override void WndProc(ref Message message) {
        if (message.Msg == 0x8001) {
            WindowState = FormWindowState.Minimized;
            return;
        }
        base.WndProc(ref message);
    }
    [STAThread] static void Main() {
        Application.Run(new Fixture { Text = "Dockhaven Lite smoke fixture" });
    }
}
"@ | Set-Content -LiteralPath $fixtureSource
    $compiler = Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
    if (-not (Test-Path -LiteralPath $compiler)) {
        $compiler = Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v3.5/csc.exe'
    }
    & $compiler /nologo /target:winexe /reference:System.Windows.Forms.dll "/out:$fixtureExe" $fixtureSource
    if ($LASTEXITCODE -ne 0) { throw 'Could not compile the smoke fixture.' }

    [IO.File]::WriteAllText($settingsFile, $pinsJson)
    $dock = Start-Dock
    $button = [LiteSmoke]::GetDlgItem($dock.Window, 100)
    if ([LiteSmoke]::Text($button) -ne $fixtureName) { throw 'Saved pin was not shown.' }
    if ([LiteSmoke]::GetDlgItem($dock.Window, 1) -eq [IntPtr]::Zero) { throw 'Dock menu button was missing.' }

    [void][LiteSmoke]::PostMessage($button, 0x00F5, [IntPtr]::Zero, [IntPtr]::Zero) # BM_CLICK
    $fixture = Wait-Until {
        Get-Process -Name $fixtureName -ErrorAction SilentlyContinue | Where-Object { $_.MainWindowHandle -ne [IntPtr]::Zero } | Select-Object -First 1
    } 'Clicking the pin did not launch the fixture.'
    $fixtureWindow = [LiteSmoke]::FindWindowByTitle([IntPtr]::Zero, 'Dockhaven Lite smoke fixture')
    [uint32]$ownerPid = 0
    [void][LiteSmoke]::GetWindowThreadProcessId($fixtureWindow, [ref]$ownerPid)
    if ($ownerPid -ne $fixture.Id) { throw "Fixture window lookup found PID $ownerPid, expected $($fixture.Id), whose main window is `"$($fixture.MainWindowTitle)`"." }
    $null = Wait-Until {
        [LiteSmoke]::Text([LiteSmoke]::GetDlgItem($dock.Window, 100)).EndsWith([char]0x2022)
    } 'Running indicator did not appear.'
    if (-not [LiteSmoke]::PostMessage($fixtureWindow, 0x8001, [IntPtr]::Zero, [IntPtr]::Zero)) { throw "Could not request fixture minimize." }
    $null = Wait-Until { [LiteSmoke]::IsIconic($fixtureWindow) } 'Fixture did not minimize.'
    $button = [LiteSmoke]::GetDlgItem($dock.Window, 100)
    [void][LiteSmoke]::PostMessage($button, 0x00F5, [IntPtr]::Zero, [IntPtr]::Zero)
    $null = Wait-Until { -not [LiteSmoke]::IsIconic($fixtureWindow) } 'Clicking the running app did not restore it.'
    [void][LiteSmoke]::PostMessage($fixtureWindow, 0x10, [IntPtr]::Zero, [IntPtr]::Zero)
    if (-not $fixture.WaitForExit($InteractionTimeoutSeconds * 1000)) { throw 'Fixture did not close.' }
    $null = Wait-Until {
        [LiteSmoke]::Text([LiteSmoke]::GetDlgItem($dock.Window, 100)) -eq $fixtureName
    } 'Running indicator did not clear.'

    $dock.Process.Refresh()
    $startCpu = $dock.Process.TotalProcessorTime.TotalMilliseconds
    $idle = [Diagnostics.Stopwatch]::StartNew()
    $peakWorkingSet = 0L
    $peakPrivate = 0L
    do {
        $dock.Process.Refresh()
        $peakWorkingSet = [Math]::Max($peakWorkingSet, $dock.Process.WorkingSet64)
        $peakPrivate = [Math]::Max($peakPrivate, $dock.Process.PrivateMemorySize64)
        Start-Sleep -Seconds 1
    } while ($idle.Elapsed.TotalSeconds -lt $IdleSeconds)
    $dock.Process.Refresh()
    $cpu = ($dock.Process.TotalProcessorTime.TotalMilliseconds - $startCpu) / $idle.Elapsed.TotalMilliseconds * 100
    $report = @{
        WindowsBuild = [Environment]::OSVersion.Version.ToString()
        LogicalCpuLimit = 1
        ProcessCommitLimitMiB = 64
        FirstVisibleWindowMs = $dock.StartupMs
        ExeBytes = (Get-Item -LiteralPath $Exe).Length
        IdleSeconds = [Math]::Round($idle.Elapsed.TotalSeconds, 1)
        PeakSampledWorkingSetMiB = [Math]::Round($peakWorkingSet / 1MB, 2)
        PeakSampledPrivateMiB = [Math]::Round($peakPrivate / 1MB, 2)
        IdleCpuPercentOfOneLogicalCpu = [Math]::Round($cpu, 3)
    }
    Stop-Dock $dock
    [void][LiteSmoke]::CloseHandle($dock.Job)
    $dock = $null

    [IO.File]::WriteAllText($settingsFile, $pinsJson.TrimEnd("}") + ',"top":true,"auto_hide":true,"compact":true}')
    $dock = Start-Dock
    $rect = (New-Object 'LiteSmoke+Rect')
    [void][LiteSmoke]::GetWindowRect($dock.Window, [ref]$rect)
    if ($rect.Bottom - $rect.Top -gt 12) { throw 'Auto-hide did not start collapsed.' }
    [void][LiteSmoke]::PostMessage($dock.Window, 0x0200, [IntPtr]::Zero, [IntPtr]::Zero)
    $null = Wait-Until {
        [LiteSmoke]::IsWindowVisible([LiteSmoke]::GetDlgItem($dock.Window, 100))
    } 'The dock did not reveal on mouse entry.'
    Stop-Dock $dock
    $report.Passed = 'Pin display, launch, running indicator, restore, close, auto-hide reveal and clean exit'
    if (Get-Command ConvertTo-Json -ErrorAction SilentlyContinue) {
        ConvertTo-Json $report
    } else {
        $report.GetEnumerator() | ForEach-Object { "{0}={1}" -f $_.Key, $_.Value }
    }
} finally {
    if (-not $fixture) { $fixture = Get-Process -Name $fixtureName -ErrorAction SilentlyContinue | Select-Object -First 1 }
    if ($fixture -and -not $fixture.HasExited) {
        $fixture.Kill()
        $null = $fixture.WaitForExit(3000)
    }
    if ($dock) { [void][LiteSmoke]::CloseHandle($dock.Job) }
    $env:DOCKHAVEN_LITE_DATA = $previousProfile
    try {
        foreach ($file in @($settingsFile, $fixtureSource, $fixtureExe)) {
            [IO.File]::Delete($file)
        }
        [IO.Directory]::Delete($profile)
    } catch {
        Write-Warning "Could not clean the temporary smoke profile at $profile. $_"
    }
}
