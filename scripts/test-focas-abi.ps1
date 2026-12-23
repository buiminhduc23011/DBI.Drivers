# Optional, Windows only. Compiles our own test DLLs. Does not search for or invoke an installed SDK.
[CmdletBinding()]
param([ValidateSet('x86', 'x64')][string[]]$Architecture = @('x64', 'x86'))

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$root = Split-Path -Parent $PSScriptRoot
$work = Join-Path $root ('artifacts/focas-abi-' + [guid]::NewGuid().ToString('N'))
$tools = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio/Installer/vswhere.exe'
$vs = & $tools -latest -products '*' -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
if (-not $vs) { throw 'MSVC x86/x64 tools required for the optional native fixture.' }
$vc = Get-ChildItem -LiteralPath (Join-Path $vs 'VC/Tools/MSVC') -Directory |
    Sort-Object { [version]$_.Name } -Descending | Select-Object -First 1
$lib = Get-ChildItem -LiteralPath (Join-Path ${env:ProgramFiles(x86)} 'Windows Kits/10/Lib') -Directory |
    Sort-Object { [version]$_.Name } -Descending | Select-Object -First 1

foreach ($cpu in $Architecture) {
    $compiler = Join-Path $vc.FullName "bin/Hostx64/$cpu/cl.exe"
    $kernel = Join-Path $lib.FullName "um/$cpu/kernel32.lib"
    $out = Join-Path $work $cpu
    $fixture = Join-Path $out 'test-only'
    New-Item -ItemType Directory -Path $fixture | Out-Null
    $file = if ($cpu -eq 'x86') { 'Fwlib32.dll' } else { 'Fwlib64.dll' }
    Push-Location -LiteralPath $fixture
    try {
        & $compiler /nologo /W4 /WX /GS- /Zl /LD (Join-Path $root 'tests/FocasInterop/FakeFocas.c') /link /NODEFAULTLIB /NOENTRY $kernel "/OUT:$file"
        if ($LASTEXITCODE -ne 0) { throw "Failed to build the $cpu fixture." }
    }
    finally { Pop-Location }
    & dotnet build (Join-Path $root 'tests/FocasInterop') -c Release -r "win-$cpu" --self-contained true -o $out -m:4
    if ($LASTEXITCODE -ne 0) { throw "Failed to build the $cpu test." }
    & (Join-Path $out 'FocasInterop.exe') $cpu.ToUpperInvariant()
    if ($LASTEXITCODE -ne 0) { throw "FOCAS ABI test failed on $cpu." }
}
