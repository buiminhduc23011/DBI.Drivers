using System.Threading.Channels;
using DBI.Drivers.Core.Transport;

namespace DBI.Drivers.Core.Registers;

public abstract class WireRegisterClient : RegisterClient
{
    protected WireSession Session { get; }

    protected WireRegisterClient(RegisterCodec codec, PlcConnectionOptions connection, PlcSessionServices? services)
        : base(codec, services?.Clock ?? TimeProvider.System)
        => Session = new(connection, services);

    public override PlcConnectionState State => Session.State;
    public override ChannelReader<PlcTraffic>? Traffic => Session.Traffic;
    public override Task ConnectAsync(CancellationToken cancellationToken = default) => Session.ConnectAsync(cancellationToken);
    public override Task DisconnectAsync(CancellationToken cancellationToken = default) => Session.DisconnectAsync(cancellationToken);
    public override ValueTask DisposeAsync() => Session.DisposeAsync();
}
