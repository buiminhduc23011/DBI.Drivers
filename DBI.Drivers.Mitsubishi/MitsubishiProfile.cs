using DBI.Drivers.Core;
using DBI.Drivers.Core.Registers;
using DBI.Drivers.McProtocol;

namespace DBI.Drivers.Mitsubishi;

internal sealed class MitsubishiProfile
{
    // FX5 CPU: SLMP JY997D56001K pp. 66–67 and Application JY997D55401AD p. 82.
    static readonly MitsubishiArea[] Fx5U =
    [
        new("D", 0xA8, 10, 8000, false, true),
        new("M", 0x90, 10, 32768, true, true),
        new("X", 0x9C, 16, 1024, true, false),
        new("Y", 0x9D, 16, 1024, true, true),
        new("W", 0xB4, 16, 32768, false, true),
        new("B", 0xA0, 16, 32768, true, true),
        new("R", 0xAF, 10, 32768, false, true),
        new("L", 0x92, 10, 32768, true, true)
    ];

    static readonly MitsubishiArea[] Fx3U =
    [
        new("D", (byte)'D', 10, 8000, false, true),
        new("M", (byte)'M', 10, 7680, true, true),
        new("X", (byte)'X', 8, 256, true, false),
        new("Y", (byte)'Y', 8, 256, true, true),
        new("R", (byte)'R', 10, 32768, false, true)
    ];

    // Q/L compatible commands, default allocations without optional SRAM. No automatic file block switching.
    static MitsubishiArea[] Modular(int io, int m, int d, int zr) =>
    [
        new("D", 0xA8, 10, d, false, true),
        new("M", 0x90, 10, m, true, true),
        new("X", 0x9C, 16, io, true, false),
        new("Y", 0x9D, 16, io, true, true),
        new("W", 0xB4, 16, 8192, false, true),
        new("B", 0xA0, 16, 8192, true, true),
        new("R", 0xAF, 10, zr > 0 ? 32768 : 0, false, true),
        new("ZR", 0xB0, 16, zr, false, true),
        new("L", 0x92, 10, 8192, true, true)
    ];

    readonly Dictionary<string, MitsubishiArea> _areas;
    internal bool OneE { get; }
    internal IReadOnlyCollection<MitsubishiArea> Areas => _areas.Values;
    internal MitsubishiArea this[string area] => _areas[area];

    internal MitsubishiProfile(MitsubishiOptions options)
    {
        OneE = options.Model == MitsubishiModel.Fx3UEnetAdp;
        var areas = options.Model switch
        {
            MitsubishiModel.Fx5U => Fx5U,
            MitsubishiModel.Fx3UEnetAdp => Fx3U,
            MitsubishiModel.Q03UdvCpuQj71E71 => Modular(8192, 9216, 13312, 98304),
            MitsubishiModel.L02CpuLj71E71 => Modular(8192, 8192, 12288, 65536),
            MitsubishiModel.R04CpuRj71En71 => Modular(12288, 12288, 18432, 0),
            _ => throw new ArgumentOutOfRangeException(nameof(options.Model))
        };
        _areas = areas.ToDictionary(x => x.Name, StringComparer.Ordinal);
        if (options.Frame == McFrame.Ascii3EOctal)
        {
            foreach (string name in new[] { "X", "Y" }) _areas[name] = _areas[name] with { Radix = 8 };
        }
        if (options.DeviceSizes is null) return;
        foreach (var (name, count) in options.DeviceSizes)
        {
            if (!_areas.TryGetValue(name, out var area) || count < 0 || count > area.Points)
                throw new ArgumentException("Device allocation exceeds the CPU profile.", nameof(options.DeviceSizes));
            _areas[name] = area with { Points = count };
        }
    }

    internal RegisterLocation Resolve(PlcTagRequest tag, int units, bool write)
    {
        var address = tag.Address.ToUpperInvariant();
        string prefix = address.StartsWith("ZR", StringComparison.Ordinal) ? "ZR" : address[..1];
        if (!_areas.TryGetValue(prefix, out var area) || address.Length <= prefix.Length || area.Points == 0)
            throw PlcException.Address("Unknown or disabled Mitsubishi device.");
        if (write && !area.Writable) throw PlcException.Unsupported("Device is read-only.");
        int number = 0;
        foreach (char c in address.AsSpan(prefix.Length))
        {
            int digit = c is >= '0' and <= '9' ? c - '0' : c is >= 'A' and <= 'F' ? c - 'A' + 10 : 16;
            if (digit >= area.Radix || (number = number * area.Radix + digit) >= area.Points)
                throw PlcException.Address("Invalid device number or radix.");
        }
        bool bits = tag.DataType == PlcDataType.Bool;
        if (bits && !area.IsBit) throw PlcException.Unsupported("Use a word type for word devices.");
        int stride = area.IsBit && !bits ? 16 : 1;
        if (OneE && stride == 16 && number % 16 != 0) throw PlcException.Address("1E word access requires 16-point alignment.");
        if ((long)number + (long)units * stride > area.Points) throw PlcException.Address("Device span is out of range.");
        return new(area.Name, number, bits, stride);
    }
}
