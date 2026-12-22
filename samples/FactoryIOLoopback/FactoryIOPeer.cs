using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Samples;

/// <summary>Independent, single-scene HTTP peer. Responds to a fixed number of requests over loopback.</summary>
internal sealed class FactoryIOPeer : IAsyncDisposable
{
    readonly TcpListener _server = new(IPAddress.Loopback, 0);
    readonly CancellationTokenSource _stop = new(TimeSpan.FromSeconds(15));
    readonly Task _worker;
    public int Port => ((IPEndPoint)_server.LocalEndpoint).Port;
    public int Requests { get; private set; }
    public int Writes { get; private set; }
    public bool Motor { get; private set; }

    public FactoryIOPeer(int requests)
    {
        _server.Start();
        _worker = ServeAsync(requests, _stop.Token);
    }

    async Task ServeAsync(int count, CancellationToken ct)
    {
        while (Requests < count)
        {
            using var connection = await _server.AcceptTcpClientAsync(ct);
            using var stream = connection.GetStream();
            using var reader = new StreamReader(stream, Encoding.ASCII, false, 1024, true);
            string line = await reader.ReadLineAsync(ct) ?? throw new EndOfStreamException();
            int length = 0;
            while (await reader.ReadLineAsync(ct) is { Length: > 0 } header)
                if (header.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase))
                    length = int.Parse(header[15..]);
            if (length is < 0 or > 4096) throw new InvalidDataException("Body length.");
            var body = new char[length];
            if (length > 0 && await reader.ReadBlockAsync(body, ct) != length) throw new EndOfStreamException();
            string result = (line, new string(body)) switch
            {
                ("GET /api/tags HTTP/1.1", "") => Catalog,
                ("GET /api/tag/values HTTP/1.1", "[\"in\",\"out\"]") =>
                    "[{\"id\":\"out\",\"value\":" + (Motor ? "true" : "false") + "},{\"id\":\"in\",\"value\":true}]",
                ("PUT /api/tag/values HTTP/1.1", "[{\"id\":\"out\",\"value\":true}]") => StartMotor(),
                _ => throw new InvalidDataException("Unexpected Factory I/O HTTP request.")
            };
            Requests++;
            var bytes = Encoding.ASCII.GetBytes(result);
            var headers = Encoding.ASCII.GetBytes($"HTTP/1.0 200 OK\r\nContent-Type: application/json; charset=utf-8\r\nContent-Length: {bytes.Length}\r\n\r\n");
            await stream.WriteAsync(headers, ct);
            await stream.WriteAsync(bytes.AsMemory(0, 1), ct);
            await stream.WriteAsync(bytes.AsMemory(1), ct);
        }
    }

    string StartMotor()
    {
        Motor = true;
        Writes++;
        return "[]";
    }

    internal const string Catalog = """
        [
        {"id":"out","name":"Conveyor","address":5,"type":"Bit","kind":"Output","value":false,
         "openCircuit":false,"shortCircuit":false,"isForced":false,"forcedValue":false},
        {"id":"in","name":"Conveyor","address":5,"type":"Bit","kind":"Input","value":true,
         "openCircuit":false,"shortCircuit":false,"isForced":false,"forcedValue":false},
        {"id":"speed","name":"Speed","address":6,"type":"Float","kind":"Output","value":0.5,
         "openCircuit":false,"shortCircuit":false,"isForced":false,"forcedValue":0.0},
        {"id":"pieces","name":"Pieces","address":7,"type":"Int","kind":"Output","value":2,
         "openCircuit":true,"shortCircuit":false,"isForced":true,"forcedValue":42}
        ]
        """;

    public async ValueTask DisposeAsync()
    {
        try { await _worker.WaitAsync(TimeSpan.FromSeconds(3)); }
        finally
        {
            await _stop.CancelAsync();
            _server.Stop();
            _stop.Dispose();
        }
    }
}
