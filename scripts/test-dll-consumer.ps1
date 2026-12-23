[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
. (Join-Path $PSScriptRoot 'DriverBuild.ps1')
$root = Split-Path -Parent $PSScriptRoot
$bundles = Join-Path $root 'artifacts/drivers'
$work = Join-Path $root ('artifacts/dll-consumer-' + [guid]::NewGuid().ToString('N'))
Push-Location -LiteralPath $root
try {
    Invoke-DriverDotNet @('build', 'samples/DllConsumer', '-c', 'Release', '--no-incremental',
        '-o', $work, "-p:BundleRoot=$bundles", '-warnaserror', '-v:quiet')
    $seen = @{}
    foreach ($module in 'FactoryIO', 'Mitsubishi', 'FactoryIO.Modbus') {
        $directory = Join-Path $bundles $module
        foreach ($file in Get-ChildItem -LiteralPath $directory -File -Filter '*.dll') {
            $sha = (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash
            if ($seen.ContainsKey($file.Name) -and $seen[$file.Name] -ne $sha) { throw "Conflict for $($file.Name)." }
            $seen[$file.Name] = $sha
            if ((Get-FileHash -LiteralPath (Join-Path $work $file.Name) -Algorithm SHA256).Hash -ne $sha) {
                throw "Unexpected reference $($file.Name)."
            }
        }
    }
    Invoke-DriverDotNet @((Join-Path $work 'DllConsumer.dll'), $bundles)
}
finally { Pop-Location }
