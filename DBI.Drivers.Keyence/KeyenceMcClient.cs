using System.Threading.Channels;
using DBI.Drivers.Core;
using DBI.Drivers.Core.Registers;
using DBI.Drivers.McProtocol;

namespace DBI.Drivers.Keyence;

/// <summary>Explicit project mapping. First and Count use word indices for memory, linear bit indices for relays.</summary>
public sealed record KeyenceMcWindow(string Area, int First, int Count, McDevice Target, bool AllowWrite = false);

/// <summary>Only for endpoints with a separately verified Q-compatible 3E map. No implicit KV-to-MC aliases.</summary>
public sealed class KeyenceMcClient : RegisterClient
{
    readonly KeyenceModel _model;
    readonly McProtocolClient _client;
    readonly Dictionary<string, KeyenceMcWindow> _map = new(StringComparer.Ordinal);

    public KeyenceMcClient(KeyenceModel model, McOptions options, IReadOnlyList<KeyenceMcWindow> mapping,
        PlcSessionServices? services = null)
        : base(new(ByteOrder.LittleEndian, WordOrder.LowFirst), services?.Clock ?? TimeProvider.System)
    {
        if (!Enum.IsDefined(model)) throw new ArgumentOutOfRangeException(nameof(model));
        ArgumentNullException.ThrowIfNull(mapping);
        if (options.Frame != McFrame.Binary3E || options.Transport != McTransport.Tcp)
            throw new ArgumentException("Only binary MC 3E TCP is supported.");
        if (mapping.Count is < 1 or > 7) throw new ArgumentException("Provide one verified window per enabled area.");
        foreach (var entry in mapping)
        {
            int points = KeyenceAddress.PointCount(model, entry.Area);
            if (entry.First < 0 || entry.Count <= 0 || entry.First + (long)entry.Count > points ||
                entry.Target.Number < 0 || entry.Target.Number + (long)entry.Count > 0x1000000 ||
                entry.AllowWrite && entry.Area is "R" or "CR")
                throw new ArgumentException("Invalid KV or MC address window.");
            if (_map.Values.Any(other => other.Target.Code == entry.Target.Code &&
                other.Target.Number < entry.Target.Number + entry.Count && entry.Target.Number < other.Target.Number + other.Count))
                throw new ArgumentException("MC windows overlap.");
            if (!_map.TryAdd(entry.Area, entry)) throw new ArgumentException("Duplicate KV area.");
        }
        _model = model;
        _client = new(options, services);
    }

    public override PlcConnectionState State => _client.State;
    public override DriverCapabilities Capabilities => _map.Values.Any(m => m.AllowWrite)
        ? base.Capabilities : base.Capabilities & ~DriverCapabilities.Write;
    public override ChannelReader<PlcTraffic>? Traffic => _client.Traffic;
    public override Task ConnectAsync(CancellationToken cancellationToken = default) => _client.ConnectAsync(cancellationToken);
    public override Task DisconnectAsync(CancellationToken cancellationToken = default) => _client.DisconnectAsync(cancellationToken);
    public override ValueTask DisposeAsync() => _client.DisposeAsync();

    protected override RegisterLocation Resolve(PlcTagRequest tag, int units, bool write)
    {
        var loc = KeyenceAddress.Parse(_model, tag, write);
        if (!_map.TryGetValue(loc.Area, out var entry) || loc.Start < entry.First || loc.Start + units > entry.First + entry.Count)
            throw PlcException.Address("No verified MC mapping for this KV span.");
        if (write && !entry.AllowWrite) throw PlcException.Unsupported("Read-only MC window.");
        return loc with { Start = entry.Target.Number + (loc.Start - entry.First) };
    }

    protected override int MaxRead(RegisterLocation location) => location.Bits ? _client.Limits.Bits : _client.Limits.Words;
    protected override int MaxWrite(RegisterLocation location) => MaxRead(location);
    McDevice Target(RegisterLocation location) => new(_map[location.Area].Target.Code, location.Start);

    protected override Task<ushort[]> ReadBlockAsync(RegisterLocation location, int units, CancellationToken ct)
        => _client.ReadAsync(Target(location), location.Bits, units, ct);

    protected override Task WriteBlockAsync(RegisterLocation location, ushort[] values, CancellationToken ct)
        => _client.WriteAsync(Target(location), location.Bits, values, ct);
}
