# Create isolated RID-specific Release bundles. No publish or synchronization.
[CmdletBinding()]
param(
    [string]$RuntimeIdentifier,
    [switch]$Check,
    [switch]$Test
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
. (Join-Path $PSScriptRoot 'DriverBuild.ps1')
$root = Split-Path -Parent $PSScriptRoot
Push-Location -LiteralPath $root
try {
    $context = Get-DriverBuildContext $RuntimeIdentifier
    Build-DriverSolution $context
    $tool = 'scripts/DriverBundle/bin/Release/net8.0/DriverBundle.dll'
    if ($Check -or $Test) {
        Invoke-DriverDotNet (@($tool, 'verify') + $context)
        if ($Test) { Invoke-DriverDotNet (@($tool, 'test') + $context) }
        return
    }
    $name = 'packages-' + [guid]::NewGuid().ToString('N')
    $out = Join-Path $root "artifacts/$name"
    if ((Get-Item -LiteralPath 'artifacts' -ErrorAction SilentlyContinue) -is [System.IO.FileInfo]) {
        throw 'Expected an artifacts directory.'
    }
    if ((Test-Path -LiteralPath 'artifacts') -and ((Get-Item -LiteralPath 'artifacts').Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        throw 'Refusing a link or junction as the artifacts directory.'
    }
    Invoke-DriverDotNet @('pack', 'DBI.Drivers.slnx', '-c', 'Release', '--no-build', '-m:4',
        "-p:PackageOutputPath=$out", "-p:RepositoryCommit=$($context[2])", '-v:quiet')
    Invoke-DriverDotNet (@($tool, 'bundle') + $context + @($name))
}
finally {
    Pop-Location
}
