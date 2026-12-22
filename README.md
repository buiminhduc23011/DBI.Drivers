# DBI.Drivers

Standalone public repository for DBI industrial driver libraries.

This repository is the single source for PLC driver DLLs. Applications keep
Release DLLs in their own library directories and reference them with
MSBuild HintPath. Make protocol changes here, then refresh the DLLs and
run each application's tests.

## Refresh application DLLs

Run from this directory in PowerShell. Supply one or more existing library
directories. The script updates only the driver DLLs already present.

~~~powershell
.\sync-driver-libs.ps1 -Destination ..\DBI\libs, ..\DBI.Studio\libs\drivers
.\sync-driver-libs.ps1 -Destination ..\DBI\libs -Check
~~~

For a new consumer, copy the selected DLLs from each project's
bin/Release/net8.0 directory first. Delta also requires the Modbus DLL.
Keep System.IO.Ports for serial drivers and Sharp7 for Siemens in the
application's package references. Rebuild any gateway adapters before
distributing them with the updated DLLs.

## Projects

- DBI.Drivers.Modbus
- DBI.Drivers.Delta.PLC
- DBI.Drivers.Omron
- DBI.Drivers.Siemens

## Build

dotnet build DBI.Drivers.Modbus/DBI.Drivers.Modbus.csproj -c Release
dotnet build DBI.Drivers.Delta.PLC/DBI.Drivers.Delta.PLC.csproj -c Release
dotnet build DBI.Drivers.Omron/DBI.Drivers.Omron.csproj -c Release
dotnet build DBI.Drivers.Siemens/DBI.Drivers.Siemens.csproj -c Release

## Pack

dotnet pack DBI.Drivers.Modbus/DBI.Drivers.Modbus.csproj -c Release -o artifacts
dotnet pack DBI.Drivers.Delta.PLC/DBI.Drivers.Delta.PLC.csproj -c Release -o artifacts
dotnet pack DBI.Drivers.Omron/DBI.Drivers.Omron.csproj -c Release -o artifacts
dotnet pack DBI.Drivers.Siemens/DBI.Drivers.Siemens.csproj -c Release -o artifacts
