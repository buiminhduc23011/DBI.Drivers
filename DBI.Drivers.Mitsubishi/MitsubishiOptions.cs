using DBI.Drivers.Core;
using DBI.Drivers.McProtocol;

namespace DBI.Drivers.Mitsubishi;

public enum MitsubishiModel { Fx5U, Fx3UEnetAdp, Q03UdvCpuQj71E71, L02CpuLj71E71, R04CpuRj71En71 }
public sealed record MitsubishiOptions(PlcConnectionOptions Connection)
{
    public MitsubishiModel Model { get; init; } = MitsubishiModel.Fx5U;
    public McFrame? Frame { get; init; }
    public McTransport Transport { get; init; }
    /// <summary>Optional lower limits from the configured CPU device allocation, in native points.</summary>
    public IReadOnlyDictionary<string, int>? DeviceSizes { get; init; }
    public McLimits Limits { get; init; } = new();
}

public sealed record MitsubishiArea(string Name, byte Code, int Radix, int Points, bool IsBit, bool Writable);
