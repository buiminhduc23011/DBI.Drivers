using System.Net;
using System.Net.Sockets;
using System.Text;
using static System.Buffers.Binary.BinaryPrimitives;

namespace Samples.Beckhoff;

/// <summary>A tiny loopback AMS router plus a simulated target. Never loads an ADS server SDK.</summary>
internal sealed class AdsPeer : IAsyncDisposable
{
    readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    readonly CancellationTokenSource _stop = new();
    readonly Task _pump;
    readonly Dictionary<string, Field> _fields = new(StringComparer.OrdinalIgnoreCase)
    {
        ["MAIN.Count"] = new(3, "DINT", [42, 0, 0, 0]),
        ["MAIN.Enabled"] = new(33, "BOOL", [1]),
        ["MAIN.Serial"] = new(18, "UINT", [0x34, 0x12], true),
        ["MAIN.Name"] = new(30, "STRING(5)", [65, 66, 67, 0, 0, 0]),
        ["MAIN.Data"] = new(65, "ARRAY [0..2] OF BYTE", [1, 2, 3]),
        ["MAIN.X[0]"] = new(4, "REAL", [0, 0, 0x80, 0x3f]),
    };
    internal sealed record Field(int TypeId, string Type, byte[] Data, bool ReadOnly = false);

    public AdsPeer()
    {
        _listener.Start();
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _pump = AcceptAsync(_stop.Token);
    }

    public int Port { get; }
    public volatile int Sessions, Created, Released, Metadata, Reads, Sums, Writes, Added, Removed;
    public bool DropRead { get; set; }
    public bool DropWrite { get; set; }
    public bool StallWrite { get; set; }
    public bool StallRead { get; set; }
    public bool RejectWrite { get; set; }
    public bool ShortRead { get; set; }
    public bool ShortSum { get; set; }
    public bool BadBool { get; set; }
    public bool StaleRead { get; set; }
    public bool VersionChange { get; set; }
    public string? FailSumPath { get; set; }
    public TaskCompletionSource Writing { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public TaskCompletionSource Reading { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public static readonly DateTimeOffset DeviceTime = new(2025, 4, 3, 2, 1, 0, TimeSpan.Zero);

    async Task AcceptAsync(CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                using var socket = await _listener.AcceptTcpClientAsync(ct);
                socket.NoDelay = true;
                Sessions++;
                try { await SessionAsync(socket.GetStream(), ct); }
                catch (IOException) { }
            }
        }
        catch (Exception) when (ct.IsCancellationRequested) { }
    }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        try { await _pump; }
        finally
        {
            _listener.Stop();
            _stop.Dispose();
        }
    }

    static void Check(bool valid, string reason)
    {
        if (!valid) throw new InvalidOperationException(reason);
    }

    static int Number(byte[] bytes, int offset) => ReadInt32LittleEndian(bytes.AsSpan(offset));
    static void Put(byte[] bytes, int offset, int value) => WriteInt32LittleEndian(bytes.AsSpan(offset), value);
    static byte[] Number(int value)
    {
        var data = new byte[4];
        Put(data, 0, value);
        return data;
    }

    static byte[] Meta(string name, Field field)
    {
        // ADS symbol entry header, then name, type and empty comment, each NUL terminated.
        var data = new byte[30 + name.Length + field.Type.Length + 3];
        Put(data, 0, data.Length);
        Put(data, 4, 0x4020);
        Put(data, 8, 16);
        Put(data, 12, field.Data.Length);
        Put(data, 16, field.TypeId);
        Put(data, 20, field.ReadOnly ? 32 : 0);
        data[24] = (byte)name.Length;
        data[26] = (byte)field.Type.Length;
        Encoding.ASCII.GetBytes(name).CopyTo(data, 30);
        Encoding.ASCII.GetBytes(field.Type).CopyTo(data, 31 + name.Length);
        return data;
    }

    static byte[] Result(byte[] data) => [0, 0, 0, 0, .. Number(data.Length), .. data];

    static byte[] Header(byte[] request, byte[] value)
    {
        var response = new byte[32 + value.Length];
        request[8..16].CopyTo(response, 0);
        request[..8].CopyTo(response, 8);
        request[16..32].CopyTo(response, 16);
        response[18] |= 1;
        Put(response, 20, value.Length);
        value.CopyTo(response, 32);
        return response;
    }

    static async Task ReplyAsync(NetworkStream stream, int type, byte[] body, CancellationToken ct)
    {
        var prefix = new byte[6];
        WriteUInt16LittleEndian(prefix, (ushort)type);
        Put(prefix, 2, body.Length);
        await stream.WriteAsync(prefix, ct);
        await stream.WriteAsync(body, ct);
    }

    static async Task NotifyAsync(NetworkStream stream, byte[] req, int handle, byte[] data, CancellationToken ct)
    {
        var sample = new byte[28 + data.Length];
        Put(sample, 0, sample.Length - 4);
        Put(sample, 4, 1);
        WriteInt64LittleEndian(sample.AsSpan(8), DeviceTime.ToFileTime());
        Put(sample, 16, 1);
        Put(sample, 20, handle);
        Put(sample, 24, data.Length);
        data.CopyTo(sample, 28);
        var response = Header(req, sample);
        response[16] = 8;
        response[18] = 4;
        Put(response, 28, 0);
        await ReplyAsync(stream, 0, response, ct);
    }

    async Task SessionAsync(NetworkStream stream, CancellationToken ct)
    {
        var handles = new Dictionary<int, string>();
        var notifications = new Dictionary<int, int>();
        int next = Sessions * 1000;
        while (!ct.IsCancellationRequested)
        {
            byte[] prefix = new byte[6];
            await stream.ReadExactlyAsync(prefix, ct);
            int type = ReadUInt16LittleEndian(prefix);
            int size = Number(prefix, 2);
            Check(size is >= 0 and <= 8192, "AMS/TCP length");
            var req = new byte[size];
            if (size > 0) await stream.ReadExactlyAsync(req, ct);
            if (type == 1) return;
            if (type == 0x1000)
            {
                Check(size == 2, "Router port registration");
                await ReplyAsync(stream, type, Convert.FromHexString("7F00000101011180"), ct);
                continue;
            }
            Check(type == 0 && size >= 32 && Number(req, 20) == size - 32, "AMS command length");
            Check(Convert.ToHexString(req, 0, 16) == "7F000001010253037F00000101011180", "AMS addresses");
            Check(ReadUInt16LittleEndian(req.AsSpan(18)) == 4 && Number(req, 24) == 0 && Number(req, 28) != 0,
                "AMS flags, status or invoke ID");
            var cmd = ReadUInt16LittleEndian(req.AsSpan(16));
            var p = req[32..];
            int group = p.Length >= 4 ? Number(p, 0) : 0;
            int offset = p.Length >= 8 ? Number(p, 4) : 0;
            int length = p.Length >= 12 ? Number(p, 8) : 0;
            int changed = 0;
            byte[] value;
            switch (cmd)
            {
                case 4:
                    Check(p.Length == 0, "Read state");
                    value = Convert.FromHexString("0000000005000000");
                    break;
                case 6:
                    Check(p.Length == 24 && Number(p, 12) == 4, "ADS on-change request");
                    if (group == 0xF008)
                    {
                        Check(offset == 0 && length == 1, "Symbol version monitor");
                        value = [0, 0, 0, 0, 37, 0, 0, 0];
                    }
                    else
                    {
                        Check(group == 0xF005 && _fields[handles[offset]].Data.Length == length &&
                            Number(p, 20) >= 10000, "Symbol notification");
                        notifications.Add(++next, offset);
                        Added++;
                        value = [0, 0, 0, 0, .. Number(next)];
                    }
                    break;
                case 7:
                    if (group != 37)
                    {
                        if (!notifications.Remove(group))
                        {
                            value = Number(0x714);
                            break;
                        }
                        Removed++;
                    }
                    value = Number(0);
                    break;
                case 9 when group is 0xF009 or 0xF003:
                    Check(offset == 0 && p.Length == 16 + Number(p, 12) && p[^1] == 0, "Symbol lookup");
                    var path = Encoding.ASCII.GetString(p, 16, p.Length - 17);
                    if (group == 0xF009) Metadata++;
                    if (!_fields.TryGetValue(path, out var field))
                    {
                        value = [.. Number(0x710), .. Number(0)];
                    }
                    else if (group == 0xF009)
                    {
                        value = Result(Meta(path, field));
                    }
                    else
                    {
                        Check(length == 4, "Symbol handle size");
                        handles.Add(++next, path);
                        Created++;
                        value = Result(Number(next));
                    }
                    break;
                case 9 when group == 0xF081:
                    Check(offset > 0 && length == offset * 4 && p.Length == 16 + 16 * offset &&
                        Number(p, 12) == 16 * offset, "Sum release handles");
                    for (int i = 0; i < offset; i++)
                    {
                        int handle = Number(p, 16 + 12 * offset + 4 * i);
                        Check(Number(p, 16 + i * 12) == 0xF006 && Number(p, 24 + i * 12) == 4 &&
                            Number(p, 20 + i * 12) == handle, "Release descriptor");
                        if (handles.Remove(handle)) Released++;
                    }
                    value = Result(new byte[length]);
                    break;
                case 9 when group == 0xF086:
                    Check(offset > 0 && length == offset * 4 && p.Length == 16 + length &&
                        Number(p, 12) == length, "Sum delete notifications");
                    for (int i = 0; i < offset; i++)
                    {
                        int notification = Number(p, 16 + i * 4);
                        if (notification != 37 && notifications.Remove(notification)) Removed++;
                    }
                    value = Result(new byte[length]);
                    break;
                case 9 when group == 0xF080:
                    Check(offset is >= 2 and <= 256 && p.Length == 16 + 12 * offset && Number(p, 12) == 12 * offset,
                        "Sum read descriptor count");
                    var data = new byte[length];
                    int cursor = 4 * offset;
                    for (int i = 0; i < offset; i++)
                    {
                        string name = handles[Number(p, 20 + 12 * i)];
                        var part = _fields[name].Data;
                        Check(Number(p, 16 + 12 * i) == 0xF005 && Number(p, 24 + 12 * i) == part.Length, "Sum request");
                        if (name == FailSumPath) Put(data, 4 * i, 0x704);
                        else part.CopyTo(data, cursor);
                        cursor += part.Length;
                    }
                    Check(length == cursor, "Sum read size");
                    Sums++;
                    value = Result(ShortSum ? data[..^1] : data);
                    break;
                case 2:
                    Check(p.Length == 12 && group == 0xF005, "Handle read");
                    Reads++;
                    Reading.TrySetResult();
                    if (DropRead) { DropRead = false; return; }
                    if (StallRead) { await stream.ReadAsync(new byte[1], ct); return; }
                    if (StaleRead || !handles.TryGetValue(offset, out var symbol))
                    {
                        StaleRead = false;
                        value = [.. Number(0x711), .. Number(0)];
                        break;
                    }
                    var content = _fields[symbol].Data;
                    Check(length == content.Length, "Read length");
                    value = Result(ShortRead ? content[..^1] : BadBool && symbol == "MAIN.Enabled" ? [2] : content);
                    break;
                case 3 when group == 0xF006:
                    Check(length == 4 && p.Length == 16 && handles.Remove(Number(p, 12)), "Release handle");
                    Released++;
                    value = Number(0);
                    break;
                case 3 when group == 0xF005:
                    var target = _fields[handles[offset]];
                    Check(!target.ReadOnly && length == target.Data.Length && p.Length == length + 12, "Write length/rights");
                    Writes++;
                    Writing.TrySetResult();
                    if (RejectWrite) { value = Number(0x704); break; }
                    p[12..].CopyTo(target.Data, 0);
                    if (DropWrite) return;
                    if (StallWrite) { await stream.ReadAsync(new byte[1], ct); return; }
                    changed = offset;
                    value = Number(0);
                    break;
                default: throw new InvalidOperationException("Unexpected AMS command " + Convert.ToHexString(req));
            }
            await ReplyAsync(stream, 0, Header(req, value), ct);
            if (changed != 0)
                foreach (var pair in notifications.Where(n => n.Value == changed))
                    await NotifyAsync(stream, req, pair.Key, _fields[handles[changed]].Data, ct);
            if (VersionChange && cmd == 2)
            {
                VersionChange = false;
                await NotifyAsync(stream, req, 37, [1], ct);
                await NotifyAsync(stream, req, 37, [2], ct);
            }
        }
    }
}
