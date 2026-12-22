using DBI.Drivers.Core;
using DBI.Drivers.McProtocol;

namespace DBI.Drivers.Mitsubishi;

public enum MitsubishiModel { Fx5U, Fx3UEnetAdp }
public sealed record MitsubishiOptions(PlcConnectionOptions Connection)
{
    public MitsubishiModel Model { get; init; } = MitsubishiModel.Fx5U;
    /// <summary>Optional lower limits from the configured CPU device allocation, in native points.</summary>
    public IReadOnlyDictionary<string, int>? DeviceSizes { get; init; }
    public McLimits Limits { get; init; } = new();
}

public sealed record MitsubishiArea(string Name, byte Code, int Radix, int Points, bool IsBit, bool Writable);
