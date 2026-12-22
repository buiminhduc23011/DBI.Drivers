using System.Buffers.Binary;
using DBI.Drivers.Modbus.RTU;

namespace DBI.Drivers.Modbus.Server;

public sealed record ModbusRtuOptions(byte UnitId, int BaudRate)
{
    public TimeSpan WriteTimeout { get; init; } = TimeSpan.FromSeconds(1);
    public TimeProvider Clock { get; init; } = TimeProvider.System;

    internal void Validate()
    {
        if (UnitId is 0 or > 247) throw new ArgumentOutOfRangeException(nameof(UnitId));
        if (BaudRate is < 300 or > 12000000) throw new ArgumentOutOfRangeException(nameof(BaudRate));
        if (WriteTimeout < TimeSpan.FromMilliseconds(1) || WriteTimeout > TimeSpan.FromMinutes(1))
            throw new ArgumentOutOfRangeException(nameof(WriteTimeout));
        ArgumentNullException.ThrowIfNull(Clock);
    }

    // RTU characters are 11 bits, including parity or the second stop bit.
    public TimeSpan InterCharacter => BaudRate > 19200 ? TimeSpan.FromTicks(7500) :
        TimeSpan.FromTicks((165000000L + BaudRate - 1) / BaudRate);
    public TimeSpan InterFrame => BaudRate > 19200 ? TimeSpan.FromTicks(17500) :
        TimeSpan.FromTicks((385000000L + BaudRate - 1) / BaudRate);
}

/// <summary>One RTU station. Use CreateReceiver with measured serial gaps or run the owned stream adapter.</summary>
public sealed class ModbusRtuSlave
{
    readonly ModbusRequestProcessor _processor;
    readonly ModbusRtuOptions _options;
    int _running;

    public ModbusRtuSlave(IModbusStore store, ModbusRtuOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        options.Validate();
        _options = options;
        _processor = new(store);
    }

    public ModbusRtuReceiver CreateReceiver() => new(_processor, _options);
    public bool IsRunning => Volatile.Read(ref _running) != 0;

    /// <summary>Runs until EOF, cancellation or transport failure. Owns and closes stream including on cancellation.</summary>
    public async Task RunAsync(Stream stream, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(stream);
        if (!stream.CanRead || !stream.CanWrite) throw new ArgumentException("A duplex stream is required.");
        if (Interlocked.CompareExchange(ref _running, 1, 0) != 0)
            throw new InvalidOperationException("RTU slave already running.");
        try
        {
            using (stream)
            using (cancellationToken.Register(Abort, stream))
                await ServeAsync(stream, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception error) when (cancellationToken.IsCancellationRequested &&
            error is IOException or OperationCanceledException or ObjectDisposedException)
        { throw new OperationCanceledException("RTU slave stopped.", error, cancellationToken); }
        finally { Volatile.Write(ref _running, 0); }
    }

    static void Abort(object? state)
    {
        try { ((Stream)state!).Dispose(); }
        catch (IOException) { }
    }

    async Task ServeAsync(Stream stream, CancellationToken ct)
    {
        var receiver = CreateReceiver();
        var clock = _options.Clock;
        var input = new byte[257];
        long previous = clock.GetTimestamp();
        Task<int>? pending = null;
        try
        {
            while (true)
            {
                ct.ThrowIfCancellationRequested();
                pending ??= stream.ReadAsync(input, ct).AsTask();
                if (receiver.HasPendingFrame && !pending.IsCompleted)
                {
                    var left = _options.InterFrame - clock.GetElapsedTime(previous);
                    if (left > TimeSpan.Zero)
                    {
                        // A timer must not abandon a ReadAsync and then start another read into the same buffer.
                        using var timer = CancellationTokenSource.CreateLinkedTokenSource(ct);
                        var delay = Task.Delay(TimeSpan.FromMilliseconds(Math.Ceiling(left.TotalMilliseconds)), clock, timer.Token);
                        await Task.WhenAny(pending, delay).ConfigureAwait(false);
                        await timer.CancelAsync().ConfigureAwait(false);
                    }
                    ct.ThrowIfCancellationRequested();
                    if (!pending.IsCompleted)
                    {
                        var response = receiver.Flush(clock.GetElapsedTime(previous));
                        if (response != null) await ReplyAsync(stream, response, ct).ConfigureAwait(false);
                        continue;
                    }
                }
                int count = await pending.ConfigureAwait(false);
                pending = null;
                ct.ThrowIfCancellationRequested();
                if (count == 0) return; // EOF is not proof of the end-of-frame silence.
                long now = clock.GetTimestamp();
                var reply = receiver.Receive(input.AsSpan(0, count), clock.GetElapsedTime(previous, now));
                previous = now;
                if (reply != null) await ReplyAsync(stream, reply, ct).ConfigureAwait(false);
            }
        }
        finally
        {
            if (pending != null)
            {
                Abort(stream);
                try { await pending.ConfigureAwait(false); }
                catch (Exception e) when (e is IOException or ObjectDisposedException or OperationCanceledException) { }
            }
        }
    }

    async Task ReplyAsync(Stream stream, byte[] response, CancellationToken ct)
    {
        using var deadline = new CancellationTokenSource(_options.WriteTimeout, _options.Clock);
        using var abort = deadline.Token.Register(Abort, stream);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, deadline.Token);
        try
        {
            await stream.WriteAsync(response, linked.Token).ConfigureAwait(false);
            await stream.FlushAsync(linked.Token).ConfigureAwait(false);
        }
        catch (Exception ex) when (deadline.IsCancellationRequested && !ct.IsCancellationRequested)
        { throw new TimeoutException("Timed out sending RTU response.", ex); }
    }
}

/// <summary>Single-consumer RTU framing. Each input chunk is continuous. Supply actual silence between chunks.</summary>
public sealed class ModbusRtuReceiver
{
    readonly ModbusRequestProcessor _processor;
    readonly ModbusRtuOptions _options;
    readonly byte[] _frame = new byte[256];
    int _length;
    bool _discard;

    internal ModbusRtuReceiver(ModbusRequestProcessor processor, ModbusRtuOptions options) => (_processor, _options) = (processor, options);
    public bool HasPendingFrame => _length > 0 || _discard;
    public long InvalidFrames { get; private set; }
    public long BroadcastWrites { get; private set; }

    /// <summary>Returns the reply to the preceding frame if this gap completes it.</summary>
    public byte[]? Receive(ReadOnlySpan<byte> chunk, TimeSpan silenceBefore)
    {
        if (silenceBefore < TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(silenceBefore));
        if (chunk.IsEmpty) return Flush(silenceBefore);
        bool boundary = silenceBefore >= _options.InterFrame;
        byte[]? reply = boundary ? Flush(silenceBefore) : null;
        if (!boundary && (_length == 0 || silenceBefore > _options.InterCharacter)) _discard = true;
        if (chunk.Length > _frame.Length - _length) _discard = true;
        if (!_discard)
        {
            chunk.CopyTo(_frame.AsSpan(_length));
            _length += chunk.Length;
        }
        return reply;
    }

    /// <summary>Pass total silence since the last byte. Broadcast and invalid frames never produce a reply.</summary>
    public byte[]? Flush(TimeSpan silence)
    {
        if (silence < TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(silence));
        if (!HasPendingFrame || silence < _options.InterFrame) return null;
        bool invalid = _discard || _length < 4;
        int count = _length;
        _length = 0;
        _discard = false;
        if (invalid || BinaryPrimitives.ReadUInt16LittleEndian(_frame.AsSpan(count - 2)) != ModbusRTUMessage.ComputeCrc(_frame, count - 2))
        {
            InvalidFrames++;
            return null;
        }
        byte unit = _frame[0];
        if (unit != 0 && unit != _options.UnitId) return null;
        if (unit == 0 && _frame[1] is not (5 or 6 or 15 or 16)) return null;
        var pdu = _processor.Process(_frame.AsSpan(1, count - 3));
        if (unit == 0)
        {
            if ((pdu[0] & 0x80) == 0) BroadcastWrites++;
            return null;
        }
        byte[] reply = [unit, .. pdu, 0, 0];
        var crc = ModbusRTUMessage.ComputeCrc(reply, reply.Length - 2);
        BinaryPrimitives.WriteUInt16LittleEndian(reply.AsSpan(reply.Length - 2), crc);
        return reply;
    }

}
