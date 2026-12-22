using System.Threading.Channels;
using DBI.Drivers.Core;
using DBI.Drivers.Core.Registers;
using DBI.Drivers.McProtocol;

namespace DBI.Drivers.Mitsubishi;

public sealed class MitsubishiClient : RegisterClient
{
    readonly MitsubishiProfile _profile;
    readonly McProtocolClient _mc;

    public MitsubishiClient(MitsubishiOptions options, PlcSessionServices? services = null)
        : base(new(ByteOrder.LittleEndian, WordOrder.LowFirst), services?.Clock ?? TimeProvider.System)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(options.Limits);
        _profile = new(options);
        var frame = options.Frame ?? (_profile.OneE ? McFrame.Binary1E : McFrame.Binary3E);
        if ((frame == McFrame.Binary1E) != _profile.OneE ||
            (frame == McFrame.Ascii3EOctal || options.Transport == McTransport.Udp) && options.Model != MitsubishiModel.Fx5U ||
            options.Model == MitsubishiModel.Fx5U && frame is not (McFrame.Binary3E or McFrame.Ascii3EOctal))
            throw new ArgumentException("Frame is unavailable on this profile.");
        if (options.Model == MitsubishiModel.Fx5U && options.Limits.Bits > 3584)
            throw new ArgumentOutOfRangeException(nameof(options.Limits));
        _mc = new(new McOptions(options.Connection)
        {
            Limits = options.Limits,
            Frame = frame,
            Transport = options.Transport,
            MonitoringTimer = options.Model == MitsubishiModel.Fx5U ? (ushort)0 : (ushort)10
        }, services);
    }

    public IReadOnlyCollection<MitsubishiArea> Areas => _profile.Areas;
    public override PlcConnectionState State => _mc.State;
    public override ChannelReader<PlcTraffic>? Traffic => _mc.Traffic;
    public override Task ConnectAsync(CancellationToken cancellationToken = default) => _mc.ConnectAsync(cancellationToken);
    public override Task DisconnectAsync(CancellationToken cancellationToken = default) => _mc.DisconnectAsync(cancellationToken);
    public override ValueTask DisposeAsync() => _mc.DisposeAsync();

    protected override RegisterLocation Resolve(PlcTagRequest tag, int units, bool write) => _profile.Resolve(tag, units, write);
    protected override int MaxRead(RegisterLocation location) => Limit(location, false);
    protected override int MaxWrite(RegisterLocation location) => Limit(location, true);

    int Limit(RegisterLocation location, bool write)
    {
        int configured = location.Bits ? _mc.Limits.Bits : _mc.Limits.Words;
        if (!_profile.OneE) return configured;
        int max = location.Bits ? (write ? 160 : 256) : location.Stride == 16 ? (write ? 10 : 32) : 64;
        return Math.Min(configured, max);
    }

    McDevice Device(RegisterLocation location) => new(_profile[location.Area].Code, location.Start);

    protected override Task<ushort[]> ReadBlockAsync(RegisterLocation location, int units, CancellationToken ct)
        => _mc.ReadAsync(Device(location), location.Bits, units, ct);

    protected override Task WriteBlockAsync(RegisterLocation location, ushort[] values, CancellationToken ct)
        => _mc.WriteAsync(Device(location), location.Bits, values, ct);
}
