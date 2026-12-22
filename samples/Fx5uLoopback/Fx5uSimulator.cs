using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;

namespace Samples;

/// <summary>A small independent peer for the direct CPU route. No driver assemblies are used in this file.</summary>
internal sealed class Fx5uSimulator : IAsyncDisposable
{
    readonly TcpListener _server = new(IPAddress.Loopback, 0);
    readonly CancellationTokenSource _stop = new();
    readonly Task _worker;
    readonly ushort[] _d = new ushort[8000];
    readonly bool[] _m = new bool[32768];
    public int Port => ((IPEndPoint)_server.LocalEndpoint).Port;
    public ConcurrentQueue<byte[]> Requests { get; } = new();

    public Fx5uSimulator()
    {
        _d[100] = 0x1995;
        _d[101] = 0x1202;
        _d[103] = 0x3F40;
        _m[100] = true;
        _server.Start();
        _worker = ServeAsync(_stop.Token);
    }

    async Task ServeAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            using var socket = await _server.AcceptTcpClientAsync(ct);
            using var stream = socket.GetStream();
            while (!ct.IsCancellationRequested)
            {
                var head = new byte[9];
                int n = await stream.ReadAsync(head, ct);
                if (n == 0) break;
                await stream.ReadExactlyAsync(head.AsMemory(n), ct);
                if (!head.AsSpan(0, 7).SequenceEqual(Convert.FromHexString("500000FFFF0300")))
                    throw new InvalidDataException("Unexpected 3E direct header.");
                int size = Word(head, 7);
                if (size is < 12 or > 1932) throw new InvalidDataException("Bad length.");
                var body = new byte[size];
                await stream.ReadExactlyAsync(body, ct);
                Requests.Enqueue([.. head, .. body]);
                byte[] reply = Execute(body);
                byte[] response = [0xd0, 0, 0, 0xff, 0xff, 3, 0, (byte)reply.Length, (byte)(reply.Length >> 8), .. reply];
                await stream.WriteAsync(response, ct);
            }
        }
    }

    static int Word(byte[] bytes, int i) => bytes[i] + bytes[i + 1] * 256;

    byte[] Execute(byte[] body)
    {
        int cmd = Word(body, 2), sub = Word(body, 4), start = Word(body, 6) + (body[8] << 16);
        int area = body[9], count = Word(body, 10);
        bool write = cmd == 0x1401, bits = sub == 1;
        int length = bits ? (count + 1) / 2 : count * 2;
        if (Word(body, 0) != 0 || cmd is not (0x401 or 0x1401) || sub > 1 ||
            count < 1 || count > (bits ? 3584 : 960) || body.Length != 12 + (write ? length : 0))
            throw new InvalidDataException("Bad CPU command or span.");
        if (area == 0xa8 && (bits || start + count > _d.Length) ||
            area == 0x90 && start + count * (bits ? 1 : 16) > _m.Length || area is not (0xa8 or 0x90))
            return [0x51, 0xc0, 0, 0xff, 0xff, 3, 0, .. body[2..6]];

        var result = new byte[write ? 2 : 2 + length];
        for (int i = 0; i < count; i++)
        {
            if (bits)
            {
                int mask = i % 2 == 0 ? 0x10 : 1;
                if (write) _m[start + i] = (body[12 + i / 2] & mask) != 0;
                else if (_m[start + i]) result[2 + i / 2] |= (byte)mask;
                continue;
            }
            int word = write ? Word(body, 12 + 2 * i) : 0;
            if (area == 0xa8)
            {
                if (write) _d[start + i] = (ushort)word;
                else word = _d[start + i];
            }
            else
            {
                for (int bit = 0; bit < 16; bit++)
                {
                    int address = start + 16 * i + bit;
                    if (write) _m[address] = (word & (1 << bit)) != 0;
                    else if (_m[address]) word |= 1 << bit;
                }
            }
            if (write) continue;
            result[2 + 2 * i] = (byte)word;
            result[3 + 2 * i] = (byte)(word >> 8);
        }
        return result;
    }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        // AcceptTcpClientAsync observes the token. Stop only after the worker has left Accept.
        try { await _worker; }
        catch (OperationCanceledException) when (_stop.IsCancellationRequested) { }
        catch (SocketException e) when (_stop.IsCancellationRequested && e.SocketErrorCode == SocketError.OperationAborted) { }
        finally
        {
            _server.Stop();
            _stop.Dispose();
        }
    }
}
