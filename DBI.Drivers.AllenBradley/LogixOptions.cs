using DBI.Drivers.Core;

namespace DBI.Drivers.AllenBradley;

public enum LogixController { CompactLogix5069, ControlLogix1756 }

public sealed record LogixOptions(PlcConnectionOptions Connection, LogixController Controller)
{
    /// <summary>Direct for CompactLogix by default. Specify the CPU slot for ControlLogix via a bridge.</summary>
    public byte? BackplaneSlot { get; init; }
    public int MaxCipBytes { get; init; } = 500;
    public bool EnableProgramTags { get; init; }
    /// <summary>Verified STRING (LEN DINT, DATA SINT[82], 88 bytes) template handle for each allowed symbolic path.</summary>
    public IReadOnlyDictionary<string, ushort> StringHandles { get; init; } = new Dictionary<string, ushort>();
}

public sealed record LogixFragmentWriteResult(PlcWriteResult Result, int ConfirmedBytes, int TotalBytes);
