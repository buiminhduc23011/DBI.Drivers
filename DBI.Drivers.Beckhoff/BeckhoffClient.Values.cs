using DBI.Drivers.Core;
using DBI.Drivers.Core.Registers;
using TwinCAT.Ads;
using static System.Buffers.Binary.BinaryPrimitives;

namespace DBI.Drivers.Beckhoff;

public sealed partial class BeckhoffClient
{
    public async Task<PlcReadResult<T>> ReadAsync<T>(PlcTagRequest tag, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(tag);
        try
        {
            var symbol = new AdsTag(tag);
            if (RegisterCodec.ValueType(tag) != typeof(T) && typeof(T) != typeof(object))
                throw PlcException.Conversion("Wrong result type for ADS tag.");
            var value = await RunAsync(true, async (client, ct) =>
            {
                var handle = await HandleAsync(client, symbol, false, ct).ConfigureAwait(false);
                var result = await client.ReadAsync(handle, symbol.Size, ct).ConfigureAwait(false);
                var bytes = CheckData(result, symbol.Size, ct);
                RequireUsable(client);
                return (T)symbol.Decode(bytes.Span);
            }, cancellationToken).ConfigureAwait(false);
            return new(tag.Id, value, PlcQuality.Good, null, Now);
        }
        catch (PlcException e) { return new(tag.Id, default, PlcQuality.Bad, e.Error, Now); }
    }

    static ReadOnlyMemory<byte> CheckData(ResultReadBytes data, int expected, CancellationToken ct)
    {
        Validate(data.ErrorCode, ct);
        if (data.ReadBytes != expected || data.Data.Length != expected)
            throw PlcException.Frame("Incorrect ADS byte count.");
        return data.Data;
    }

    public async Task<PlcWriteResult> WriteAsync<T>(PlcTagRequest tag, T value, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(tag);
        bool dispatched = false;
        try
        {
            var symbol = new AdsTag(tag);
            var bytes = symbol.Encode(value);
            await RunAsync(false, async (client, ct) =>
            {
                var handle = await HandleAsync(client, symbol, true, ct).ConfigureAwait(false);
                dispatched = true;
                var result = await client.WriteAsync(handle, bytes, ct).ConfigureAwait(false);
                Validate(result.ErrorCode, ct);
                return true;
            }, cancellationToken).ConfigureAwait(false);
            return new(tag.Id, PlcWriteOutcome.Confirmed, null, Now);
        }
        catch (PlcException e)
        {
            var outcome = !dispatched ? PlcWriteOutcome.NotSent :
                e.Error.Kind == PlcErrorKind.Device ? PlcWriteOutcome.Rejected : PlcWriteOutcome.Unknown;
            return new(tag.Id, outcome, e.Error, Now);
        }
    }

    sealed record ReadSlot(uint Handle, int Size)
    {
        public List<(int Index, AdsTag Symbol)> Requests { get; } = [];
    }

    public async Task<BatchReadResult> ReadManyAsync(IReadOnlyList<PlcTagRequest> tags,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(tags);
        if (tags.Count > 256) throw PlcException.Capacity("At most 256 ADS tags per batch.");
        var output = new PlcReadResult<object>[tags.Count];
        var input = new List<(int Index, AdsTag Symbol)>();
        int total = 0;
        for (int i = 0; i < output.Length; i++)
        {
            var tag = tags[i];
            ArgumentNullException.ThrowIfNull(tag);
            try
            {
                var symbol = new AdsTag(tag);
                total += symbol.Size;
                input.Add((i, symbol));
            }
            catch (PlcException e) { output[i] = new(tag.Id, null, PlcQuality.Bad, e.Error, Now); }
        }
        if (total > 256 * 1024) throw PlcException.Capacity("ADS batch exceeds 256 KiB.");
        if (input.Count == 0) return new(output);

        try
        {
            await RunAsync(true, async (client, ct) =>
            {
                // Retry only unfinished slots. No handle survives a new ADS connection.
                var plan = new Dictionary<uint, ReadSlot>();
                foreach (var item in input)
                {
                    if (output[item.Index] != null) continue;
                    try
                    {
                        var handle = await HandleAsync(client, item.Symbol, false, ct).ConfigureAwait(false);
                        if (!plan.TryGetValue(handle, out var slot))
                        {
                            slot = new(handle, item.Symbol.Size);
                            plan.Add(handle, slot);
                        }
                        slot.Requests.Add(item);
                    }
                    catch (PlcException e) when (IsLocal(e.Error))
                    {
                        output[item.Index] = new(item.Symbol.Tag.Id, null, PlcQuality.Bad, e.Error, Now);
                    }
                }
                var chunk = new List<ReadSlot>();
                int length = 0;
                foreach (var slot in plan.Values)
                {
                    if (chunk.Count > 0 && (chunk.Count >= _options.MaxSumCommands || length + slot.Size + 4 > 65536))
                    {
                        await ReadGroupAsync(client, chunk, length, output, ct).ConfigureAwait(false);
                        chunk.Clear();
                        length = 0;
                    }
                    length += slot.Size + 4;
                    chunk.Add(slot);
                }
                if (chunk.Count != 0) await ReadGroupAsync(client, chunk, length, output, ct).ConfigureAwait(false);
                return true;
            }, cancellationToken).ConfigureAwait(false);
        }
        catch (PlcException e)
        {
            foreach (var (i, symbol) in input)
                output[i] ??= new(symbol.Tag.Id, null, PlcQuality.Bad, e.Error, Now);
        }
        return new(output);
    }

    async Task ReadGroupAsync(AdsClient client, List<ReadSlot> slots, int length,
        PlcReadResult<object>[] output, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        RequireUsable(client);
        ReadOnlyMemory<byte> data;
        int cursor = 0;
        if (slots.Count == 1)
        {
            var slot = slots[0];
            var response = await client.ReadAsync(slot.Handle, slot.Size, ct).ConfigureAwait(false);
            if (response.Failed && IsLocal(Error(response.ErrorCode)))
            {
                Deliver(slot, default, Error(response.ErrorCode), output);
                return;
            }
            data = CheckData(response, slot.Size, ct);
        }
        else
        {
            var request = new byte[slots.Count * 12];
            for (int i = 0; i < slots.Count; i++)
            {
                WriteUInt32LittleEndian(request.AsSpan(i * 12), (uint)AdsReservedIndexGroup.SymbolValueByHandle);
                WriteUInt32LittleEndian(request.AsSpan(i * 12 + 4), slots[i].Handle);
                WriteInt32LittleEndian(request.AsSpan(i * 12 + 8), slots[i].Size);
            }
            var response = await client.ReadWriteAsync((uint)AdsReservedIndexGroup.SumCommandRead,
                (uint)slots.Count, length, request, ct).ConfigureAwait(false);
            data = CheckData(response, length, ct);
            cursor = slots.Count * 4;
        }
        RequireUsable(client);
        for (int i = 0; i < slots.Count; i++)
        {
            var slot = slots[i];
            var status = slots.Count == 1 ? AdsErrorCode.NoError : (AdsErrorCode)ReadUInt32LittleEndian(data.Span[(i * 4)..]);
            var error = status == AdsErrorCode.NoError ? null : Error(status);
            if (error != null && !IsLocal(error)) throw new PlcException(error);
            Deliver(slot, data.Slice(cursor, slot.Size), error, output);
            cursor += slot.Size;
        }
    }

    void Deliver(ReadSlot slot, ReadOnlyMemory<byte> bytes, PlcError? error, PlcReadResult<object>[] output)
    {
        var timestamp = Now;
        foreach (var (i, symbol) in slot.Requests)
        {
            try
            {
                output[i] = error != null ? new(symbol.Tag.Id, null, PlcQuality.Bad, error, timestamp) :
                    new(symbol.Tag.Id, symbol.Decode(bytes.Span), PlcQuality.Good, null, timestamp);
            }
            catch (PlcException e) when (IsLocal(e.Error))
            {
                output[i] = new(symbol.Tag.Id, null, PlcQuality.Bad, e.Error, timestamp);
            }
        }
    }
}
