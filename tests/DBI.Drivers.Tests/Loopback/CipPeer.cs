using System.Net.Sockets;
using static DBI.Drivers.Tests.Loopback.TcpPeer;

namespace DBI.Drivers.Tests.Loopback;

/// <summary>Independent explicit message script. Uses literal CPF/session fields and a fixed handle.</summary>
internal sealed class CipPeer(NetworkStream stream, CancellationToken ct, int firstContext = 1)
{
    int _context = firstContext;
    static string Le(int n) => $"{n & 255:X2}{n >> 8:X2}";
    static string Context(int n) => Le(n) + "000000000000";
    internal const string Handle = "78563412";
    public const string Hello = "65000400 00000000 00000000 0100000000000000 00000000 01000000";
    public const string Welcome = "65000400 78563412 00000000 0100000000000000 00000000 01000000";

    public async Task StartAsync()
    {
        var context = Context(_context++);
        await TcpPeer.ExpectAsync(stream, $"65000400 00000000 00000000 {context} 00000000 01000000", ct);
        var bytes = Hex($"65000400 {Handle} 00000000 {context} 00000000 01000000");
        await stream.WriteAsync(bytes.AsMemory(0, 5), ct);
        await stream.WriteAsync(bytes.AsMemory(5), ct);
    }

    public static string Data(int context, string cip)
    {
        int n = Hex(cip).Length;
        return $"6F00{Le(n + 16)} {Handle} 00000000 {Context(context)} 00000000 " +
               $"00000000 0000 0200 00000000 B200 {Le(n)} {cip}";
    }

    public Task ExpectAsync(string request) => TcpPeer.ExpectAsync(stream, Data(_context++, request), ct);
    public async Task ExchangeAsync(string request, string response)
    {
        await ExpectAsync(request);
        var bytes = Hex(Data(_context - 1, response));
        await stream.WriteAsync(bytes.AsMemory(0, 23), ct);
        await stream.WriteAsync(bytes.AsMemory(23), ct);
    }

    public Task StopAsync() =>
        TcpPeer.ExpectAsync(stream, $"66000000 {Handle} 00000000 {Context(_context++)} 00000000", ct);

    public static Func<NetworkStream, CancellationToken, Task> Conversation(
        Func<CipPeer, Task> script, bool unregister = true, int first = 1) =>
        async (s, ct) =>
        {
            var peer = new CipPeer(s, ct, first);
            await peer.StartAsync();
            await script(peer);
            if (unregister) await peer.StopAsync();
        };
}
