using System.Net;
using System.Net.Sockets;

namespace DBI.Drivers.Tests.Loopback;

/// <summary>Scripted peers are independent of all production encoders and decoders.</summary>
internal sealed class TcpPeer : IAsyncDisposable
{
    readonly TcpListener _server = new(IPAddress.Loopback, 0);
    readonly CancellationTokenSource _stop = new(TimeSpan.FromSeconds(15));
    readonly Task _run;
    public int Port => ((IPEndPoint)_server.LocalEndpoint).Port;
    public bool Pending => _server.Pending();

    public TcpPeer(params Func<NetworkStream, CancellationToken, Task>[] sessions)
    {
        _server.Start();
        _run = RunAsync(sessions, _stop.Token);
    }

    async Task RunAsync(Func<NetworkStream, CancellationToken, Task>[] sessions, CancellationToken ct)
    {
        foreach (var script in sessions)
        {
            using var client = await _server.AcceptTcpClientAsync(ct);
            client.NoDelay = true;
            await script(client.GetStream(), ct);
        }
    }

    public static byte[] Hex(string hex) => Convert.FromHexString(hex.Replace(" ", ""));
    public static async Task ExpectAsync(NetworkStream stream, string hex, CancellationToken ct)
    {
        byte[] expected = Hex(hex);
        var got = new byte[expected.Length];
        await stream.ReadExactlyAsync(got, ct);
        Assert.Equal(expected, got);
    }

    public static Func<NetworkStream, CancellationToken, Task> Script(params (string request, string response)[] pairs)
        => async (stream, ct) =>
        {
            foreach (var (request, response) in pairs)
            {
                await ExpectAsync(stream, request, ct);
                await stream.WriteAsync(Hex(response), ct);
            }
        };

    public async ValueTask DisposeAsync()
    {
        try { await _run.WaitAsync(TimeSpan.FromSeconds(4)); }
        finally
        {
            _stop.Cancel();
            _server.Stop();
            _stop.Dispose();
        }
    }
}
