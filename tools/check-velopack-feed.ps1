param([Parameter(Mandatory)][string]$DockhavenExe)
$ErrorActionPreference = 'Stop'
$root = [IO.Directory]::CreateTempSubdirectory('Dockhaven-velopack-check-').FullName
$DockhavenExe = (Resolve-Path -LiteralPath $DockhavenExe).Path
$payload = Join-Path $root 'payload'
$feed = Join-Path $root 'feed'
$installed = Join-Path $root 'installed'
$profile = Join-Path $root 'Dockhaven'
$settings = Join-Path $profile 'settings.json'
$report = Join-Path $root 'updater.txt'
$registry = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\tigrisloop.Dockhaven.UpdaterTest'
if (Test-Path -LiteralPath $registry) { throw 'An existing Velopack fixture is registered. Resolve it before running this test.' }

New-Item -ItemType Directory -Path $payload,$profile | Out-Null
'{"ReplaceTaskbar":true,"AdvancedDock":true,"UpdateNotify":false}' | Set-Content -LiteralPath $settings -Encoding utf8
$before = (Get-FileHash -LiteralPath $settings).Hash
$source = Join-Path $root 'Fixture.cs'
'internal static class Fixture { private static int Main() { return 0; } }' | Set-Content -LiteralPath $source -Encoding ascii
$compiler = Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
& $compiler /nologo /target:winexe "/out:$payload/DockhavenFixture.exe" $source
if ($LASTEXITCODE) { throw 'Could not build the disposable fixture.' }

$previous = $env:DOCKHAVEN_VELOPACK_TEST
try {
    foreach ($version in '1.0.0','1.0.1') {
        Set-Content -LiteralPath (Join-Path $payload 'fixture-version.txt') -Value $version -Encoding ascii
        dotnet tool run vpk pack -u tigrisloop.Dockhaven.UpdaterTest -v $version -p $payload -e DockhavenFixture.exe `
            --runtime win-x64 --packTitle 'Dockhaven Updater Test' --shortcuts StartMenuRoot --noPortable --skipVeloAppCheck -o $feed
        if ($LASTEXITCODE) { throw "Could not pack fixture version $version." }
        if ($version -eq '1.0.0') {
            $setup = Join-Path $feed 'tigrisloop.Dockhaven.UpdaterTest-win-Setup.exe'
            $process = Start-Process -FilePath $setup -ArgumentList "--silent --installto `"$installed`"" -PassThru -Wait
            if ($process.ExitCode -ne 0 -or !(Test-Path -LiteralPath $registry)) { throw 'Fixture install failed.' }
            if ((Get-ItemProperty -LiteralPath $registry).DisplayVersion -ne '1.0.0') { throw 'The uninstall record has the wrong version.' }
        }
    }
    $env:DOCKHAVEN_VELOPACK_TEST = $root
    $process = Start-Process -FilePath $DockhavenExe -ArgumentList "--check-updater `"$report`"" -PassThru -Wait
    Get-Content -LiteralPath $report
    if ($process.ExitCode -ne 0 -or !(Select-String -LiteralPath $report -SimpleMatch 'PASS Velopack local feed' -Quiet)) {
        throw "Local update verification failed. Report: $report"
    }
    for ($attempt = 0; $attempt -lt 20; $attempt++) {
        if ((Get-ItemProperty -LiteralPath $registry).DisplayVersion -eq '1.0.1') { break }
        Start-Sleep -Milliseconds 250
    }
    if ((Get-ItemProperty -LiteralPath $registry).DisplayVersion -ne '1.0.1') { throw 'Update did not refresh the uninstall registration.' }
} finally {
    $env:DOCKHAVEN_VELOPACK_TEST = $previous
    $updater = Join-Path $installed 'Update.exe'
    if (Test-Path -LiteralPath $updater) {
        $uninstall = Start-Process -FilePath $updater -ArgumentList '--uninstall --silent' -PassThru -Wait
        if ($uninstall.ExitCode -ne 0 -or (Test-Path -LiteralPath $registry)) { throw 'Fixture uninstall failed.' }
    }
    if ((Get-FileHash -LiteralPath $settings).Hash -ne $before) { throw 'Fixture settings changed during install, update or uninstall.' }
}
"PASS fixture install, update registration, uninstall, and settings SHA-256. Report: $report"
