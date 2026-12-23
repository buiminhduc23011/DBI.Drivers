using DBI.Drivers.Core;

namespace DBI.Drivers.Modbus.Profiles;

public enum FujiSphEthernet { Np1LEt1, Sph2000E, Sph3000E }

/// <summary>A table section explicitly implemented by the PLC application behind _C_emods2.</summary>
public sealed record FujiSphWindow(string Name, ModbusArea Table, int First, int Count, bool Writable = false);

/// <summary>MICREX-SX SPH, SX-Programmer Expert _C_emods2 slave FB. No fixed CPU memory map.</summary>
public sealed class FujiSphModbusProfile : IModbusProfile, IModbusTransportProfile
{
    readonly Dictionary<string, FujiSphWindow> _windows = new(StringComparer.OrdinalIgnoreCase);

    public FujiSphEthernet Ethernet { get; }
    public byte Station { get; }
    public WordOrder WordOrder { get; }

    public FujiSphModbusProfile(FujiSphEthernet ethernet, byte station, WordOrder wordOrder,
        params FujiSphWindow[] windows)
    {
        if (!Enum.IsDefined(ethernet)) throw new ArgumentOutOfRangeException(nameof(ethernet));
        if (wordOrder is not (WordOrder.LowFirst or WordOrder.HighFirst))
            throw new ArgumentException("Select the word order used by the SPH application.", nameof(wordOrder));
        if (windows is not { Length: >= 1 and <= 256 })
            throw new ArgumentException("Declare 1..256 application windows.", nameof(windows));

        foreach (var window in windows)
        {
            if (window == null || string.IsNullOrEmpty(window.Name) || window.Name.Length > 48 ||
                !char.IsAsciiLetter(window.Name[0]) || window.Name.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '_') ||
                !Enum.IsDefined(window.Table) || window.First is < 0 or > 65535 ||
                window.Count <= 0 || window.Count > 65536 - window.First ||
                window.Writable && window.Table is ModbusArea.InputRegister or ModbusArea.DiscreteInput)
                throw new ArgumentException("Invalid SPH table, name, access or span.", nameof(windows));
            if (_windows.Values.Any(other => other.Table == window.Table &&
                    other.First < window.First + window.Count && window.First < other.First + other.Count) ||
                !_windows.TryAdd(window.Name, window))
                throw new ArgumentException("Overlapping SPH windows or duplicate names.", nameof(windows));
        }

        Ethernet = ethernet;
        Station = station;
        WordOrder = wordOrder;
    }

    /// <summary>Expert system definition self port standard number + _C_emods2 PARA[4].</summary>
    public static int SlavePort(int selfPortBase, int slavePortNumber)
    {
        if (selfPortBase is < 0 or > 65280) throw new ArgumentOutOfRangeException(nameof(selfPortBase));
        if (slavePortNumber < 0 || slavePortNumber > 65535 - selfPortBase || selfPortBase + slavePortNumber == 0)
            throw new ArgumentOutOfRangeException(nameof(slavePortNumber));
        return selfPortBase + slavePortNumber;
    }

    void IModbusTransportProfile.ValidateTransport(byte unit, ModbusSerialMode? mode)
    {
        if (mode != null || unit != Station)
            throw new ArgumentException("Use TCP and the station configured for the SPH application.");
    }

    public ModbusPoint Resolve(PlcTagRequest tag, int units, bool write)
    {
        var text = tag.Address;
        if (string.IsNullOrEmpty(text) || text.Length > 55 || !text.EndsWith(']'))
            throw PlcException.Address("Use an SPH window name and a zero-based index.");
        int bracket = text.IndexOf('[');
        if (bracket < 1 || text.Length - bracket > 7 || !_windows.TryGetValue(text[..bracket], out var window))
            throw PlcException.Address("Unknown SPH application window.");
        int index = DeviceNotation.Number(text.AsSpan(bracket + 1, text.Length - bracket - 2));
        bool bits = window.Table is ModbusArea.Coil or ModbusArea.DiscreteInput;
        if (bits != (tag.DataType == PlcDataType.Bool) || units <= 0 || units > window.Count - index ||
            write && !window.Writable)
            throw PlcException.Address("Wrong SPH unit, denied operation or range outside the configured window.");
        return new(window.Table, window.First + index, window.Name);
    }
}
