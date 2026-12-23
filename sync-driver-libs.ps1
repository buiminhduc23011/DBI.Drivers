[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidateNotNullOrEmpty()][string[]]$Destination,
    [switch]$Check,
    [string]$RuntimeIdentifier
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
. (Join-Path $PSScriptRoot 'scripts/DriverBuild.ps1')

# Interpret relative destinations from the original caller directory. Do not discover consumers.
$paths = foreach ($directory in $Destination) {
    $item = Get-Item -LiteralPath $directory -Force
    if ($item -isnot [System.IO.DirectoryInfo]) { throw "Expected an existing directory: $directory" }
    $item.FullName
}

Push-Location -LiteralPath $PSScriptRoot
try {
    $context = Get-DriverBuildContext -RuntimeIdentifier $RuntimeIdentifier -ForSync
    Build-DriverSolution $context
    $action = if ($Check) { 'check-sync' } else { 'sync' }
    Invoke-DriverDotNet (@('scripts/DriverBundle/bin/Release/net8.0/DriverBundle.dll', $action) + $context + @($paths))
}
finally { Pop-Location }
