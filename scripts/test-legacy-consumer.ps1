# Run from a full checkout with the reference commit available. All outputs stay under artifacts.
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$root = Split-Path -Parent $PSScriptRoot
$baseline = '22c7bcaa27f979c445a34241776026c06589a790'
$work = Join-Path $root ('artifacts/compat-' + [guid]::NewGuid().ToString('N'))
$source = Join-Path $work 'source'
$originals = Join-Path $work 'originals'
$consumer = Join-Path $work 'consumer'
$modules = 'Modbus', 'Delta.PLC', 'Omron', 'Siemens'

function Invoke-DriverCompatibilityStep {
    param([string]$Executable, [string[]]$Arguments)
    & $Executable @Arguments
    if ($LASTEXITCODE -ne 0) { throw "$Executable failed with exit code $LASTEXITCODE" }
}

Push-Location -LiteralPath $root
try {
    Invoke-DriverCompatibilityStep git @('cat-file', '-e', $baseline)
    New-Item -ItemType Directory -Path $work, $originals | Out-Null
    $zip = Join-Path $work 'baseline.zip'
    Invoke-DriverCompatibilityStep git @('archive', '--format=zip', "-o", $zip, $baseline,
        'DBI.Drivers.slnx', 'DBI.Drivers.Modbus', 'DBI.Drivers.Omron', 'DBI.Drivers.Delta.PLC', 'DBI.Drivers.Siemens')
    Expand-Archive -LiteralPath $zip -DestinationPath $source
    Invoke-DriverCompatibilityStep dotnet @('build', (Join-Path $source 'DBI.Drivers.slnx'), '-c', 'Release', '-m:4')
    foreach ($module in $modules) {
        $name = "DBI.Drivers.$module"
        Copy-Item -LiteralPath (Join-Path $source "$name/bin/Release/net8.0/$name.dll") -Destination $originals
    }
    Invoke-DriverCompatibilityStep dotnet @('build', 'samples/LegacyConsumer', '-c', 'Release',
        "-p:DriverDirectory=$originals", '-o', $consumer, '--no-incremental')
    $binary = Join-Path $consumer 'LegacyConsumer.dll'
    $hash = (Get-FileHash -LiteralPath $binary -Algorithm SHA256).Hash
    foreach ($module in $modules) {
        $name = "DBI.Drivers.$module.dll"
        if ((Get-FileHash -LiteralPath (Join-Path $consumer $name)).Hash -ne
            (Get-FileHash -LiteralPath (Join-Path $originals $name)).Hash) { throw "Baseline binding failed for $name" }
    }
    Invoke-DriverCompatibilityStep dotnet @($binary)
    Invoke-DriverCompatibilityStep dotnet @('build', 'DBI.Drivers.slnx', '-c', 'Release', '-m:4')
    foreach ($module in $modules) {
        $name = "DBI.Drivers.$module"
        $release = Join-Path $root "$name/bin/Release/net8.0/$name.dll"
        Copy-Item -LiteralPath $release -Destination $consumer -Force
        if ((Get-FileHash -LiteralPath (Join-Path $consumer "$name.dll")).Hash -ne
            (Get-FileHash -LiteralPath $release).Hash) { throw "Release binding failed for $name" }
    }
    if ($hash -ne (Get-FileHash -LiteralPath $binary).Hash) { throw 'Consumer was rebuilt.' }
    Invoke-DriverCompatibilityStep dotnet @($binary)
    Write-Output "Same consumer ran with both sets of drivers. SHA256 $hash"
}
finally {
    Pop-Location
}
