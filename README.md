# DBI.Drivers

Standalone public repository for DBI industrial driver libraries.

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
