# Only synthetic test folders created under this checkout's artifacts/ are used as destinations.
[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
. (Join-Path $PSScriptRoot 'DriverBuild.ps1')
$root = Split-Path -Parent $PSScriptRoot
Push-Location -LiteralPath $root
try {
    $context = Get-DriverBuildContext -ForSync
    Build-DriverSolution $context
    $log = @(Invoke-DriverDotNet (@('scripts/DriverBundle/bin/Release/net8.0/DriverBundle.dll', 'test-sync') + $context))
    $log | Select-Object -Last 4
    $work = Get-Item -LiteralPath $log[-1]
    $artifacts = Get-Item -LiteralPath (Join-Path $root 'artifacts')
    if ($work.Parent.FullName -ne $artifacts.FullName -or $work.Name -notmatch '^sync-test-[a-f0-9]{32}$' -or
        ($work.Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw 'Unexpected test location.' }

    $legacy = Join-Path $work.FullName 'legacy set'
    $modern = Join-Path $work.FullName 'mixed drivers'
    $broken = Join-Path $work.FullName 'mc'
    $file = Join-Path $modern 'DBI.Drivers.FactoryIO.dll'
    [IO.File]::WriteAllText($file, 'intentionally outdated')
    $hash = (Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash
    $script = Join-Path $root 'sync-driver-libs.ps1'
    $failed = $false
    try { & $script -Destination $modern,$legacy -Check }
    catch { $failed = $true }
    if (-not $failed -or (Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash -ne $hash) {
        throw 'Check modified the target or accepted outdated data.'
    }
    $failed = $false
    try { & $script -Destination $modern,$broken }
    catch { $failed = $true }
    if (-not $failed -or (Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash -ne $hash) {
        throw 'Missing dependency detection did not precede all writes.'
    }
    & $script -Destination $modern,$legacy
    if ((Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash -eq $hash) { throw 'Driver was not updated.' }
    Push-Location -LiteralPath $work.FullName
    try { & $script -Destination 'mixed drivers','legacy set' -Check }
    finally { Pop-Location }
    Write-Output 'Sync command-line checks passed on isolated test directories.'
}
finally { Pop-Location }
