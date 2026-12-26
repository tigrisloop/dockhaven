<#
Signs files with a signing command, one call for each file, the way `vpk pack --signTemplate` runs it:
{{file}} in the command becomes the quoted path. A file with a valid signature is left alone.
The command can hold a secret, so it is never printed.
#>
param(
    [Parameter(Mandatory)][string[]]$Path,
    [string]$SignTemplate,
    [switch]$RequireSignature
)
$ErrorActionPreference = 'Stop'
if (!$SignTemplate) {
    if ($RequireSignature) { throw 'Code signing is required, but no signing command is set.' }
    Write-Warning "No signing command: these files stay unsigned: $(($Path | Split-Path -Leaf) -join ', ')."
    return
}
if (!$SignTemplate.Contains('{{file}}')) { throw 'The signing command must contain {{file}}.' }
foreach ($file in $Path) {
    $full = (Resolve-Path -LiteralPath $file).ProviderPath
    if ((Get-AuthenticodeSignature -LiteralPath $full).Status -eq 'Valid') { continue }
    $name = Split-Path -Leaf $full
    $command = $SignTemplate.Replace('{{file}}', "`"$full`"")
    $start = [Diagnostics.ProcessStartInfo]::new($env:ComSpec, "/d /s /c `"$command`"")
    $start.UseShellExecute = $false
    $start.WorkingDirectory = (Get-Location).ProviderPath
    $process = [Diagnostics.Process]::Start($start)
    $process.WaitForExit()
    if ($process.ExitCode) { throw "The signing command failed for $name (exit code $($process.ExitCode))." }
    if ($RequireSignature -and (Get-AuthenticodeSignature -LiteralPath $full).Status -ne 'Valid') {
        throw "$name has no valid signature after signing."
    }
}
