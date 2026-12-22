param(
    [Parameter(Mandatory)][string[]]$Destination,
    [switch]$Check
)
$ErrorActionPreference = 'Stop'
dotnet build (Join-Path $PSScriptRoot 'DBI.Drivers.slnx') -c Release --nologo
if ($LASTEXITCODE) { throw 'Driver build failed.' }

$sources = @{}
foreach ($protocol in 'Modbus','Delta.PLC','Omron','Siemens') {
    $name = "DBI.Drivers.$protocol"
    $file = Get-Item -LiteralPath (Join-Path $PSScriptRoot "$name\bin\Release\net8.0\$name.dll")
    $sources[$file.Name] = Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256
}

$targets = foreach ($directory in $Destination) {
    $files = @(Get-ChildItem -LiteralPath $directory -File | Where-Object { $sources.ContainsKey($_.Name) })
    if (!$files.Count) { throw "No DBI driver DLLs in $directory" }
    if ($files.Name -contains 'DBI.Drivers.Delta.PLC.dll' -and $files.Name -notcontains 'DBI.Drivers.Modbus.dll') {
        throw "Delta requires DBI.Drivers.Modbus.dll in $directory"
    }
    $files
}
foreach ($file in $targets) {
    $source = $sources[$file.Name]
    if ((Get-FileHash -LiteralPath $file.FullName).Hash -eq $source.Hash) { continue }
    if ($Check) { throw "Outdated DLL at $($file.FullName)" }
    Copy-Item -LiteralPath $source.Path -Destination $file.FullName -Force
    if ((Get-FileHash -LiteralPath $file.FullName).Hash -ne $source.Hash) {
        throw "Copy verification failed for $($file.FullName)"
    }
    Write-Host "Updated $($file.FullName)"
}
Write-Host "Verified $(@($targets).Count) DLLs."
