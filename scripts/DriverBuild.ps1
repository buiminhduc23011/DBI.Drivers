# Shared preparation for the packaging and DLL verification entry points.
function Invoke-DriverDotNet {
    param([string[]]$Arguments)
    & dotnet @Arguments
    if ($LASTEXITCODE -ne 0) { throw "dotnet $($Arguments[0]) failed ($LASTEXITCODE)." }
}

function Get-DriverBuildContext {
    param([string]$RuntimeIdentifier, [switch]$ForSync)
    $sdk = (& dotnet --version)
    if ($LASTEXITCODE -ne 0) { throw 'Cannot identify the .NET SDK.' }
    if (-not $RuntimeIdentifier) {
        $RuntimeIdentifier = (& dotnet msbuild DBI.Drivers.Core/DBI.Drivers.Core.csproj -nologo -getProperty:NETCoreSdkRuntimeIdentifier)
        if ($LASTEXITCODE -ne 0) { throw 'Cannot determine the SDK runtime identifier.' }
    }
    if ($RuntimeIdentifier -notmatch '^(win-(x86|x64|arm64)|linux(-musl)?-(arm|arm64|x64)|osx-(arm64|x64))$') {
        throw "Unsupported runtime identifier: $RuntimeIdentifier"
    }
    if ($ForSync) { return @([string]$RuntimeIdentifier, [string]$sdk) }
    $commit = (& git rev-parse --verify HEAD)
    if ($LASTEXITCODE -ne 0) { throw 'A Git checkout is required for source provenance.' }
    $changes = @(& git status --porcelain --untracked-files=normal)
    if ($LASTEXITCODE -ne 0) { throw 'Cannot read Git working tree state.' }
    return @([string]$RuntimeIdentifier, [string]$sdk, [string]$commit, [string]($changes.Count -ne 0))
}

function Build-DriverSolution {
    param([string[]]$Context)
    $rid = $Context[0]
    Invoke-DriverDotNet @('restore', 'DBI.Drivers.slnx', "-p:RuntimeIdentifiers=$rid", '-m:4', '-v:quiet')
    Invoke-DriverDotNet @('build', 'DBI.Drivers.slnx', '-c', 'Release', '--no-restore', '-m:4', '-v:quiet')
    Invoke-DriverDotNet @('build', 'scripts/DriverBundle', '-c', 'Release', '-m:4', '-v:quiet')
}
