using System.Reflection;
using Sharp7;

namespace DBI.Drivers.Siemens;

internal static class Sharp7S7200SmartCompat
{
    internal const int CounterArea200 = 0x1E;
    internal const int TimerArea200 = 0x1F;
    internal const int CounterWordLen200 = 0x1E;
    internal const int TimerWordLen200 = 0x1F;

    private const int HeaderSize = 31;
    private const int ElementSizeBytes = 2;
    private const int ReadSuccessCode = 0xFF;
    private const int MinimumReadResponseLength = 25;

    private static readonly BindingFlags InstanceFlags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private static readonly FieldInfo LastErrorField = ResolveField("_LastError");
    private static readonly FieldInfo PduField = ResolveField("PDU");
    private static readonly FieldInfo PduLengthField = ResolveField("_PDULength");
    private static readonly MethodInfo SendPacketMethod = ResolveMethod("SendPacket", typeof(byte[]), typeof(int));
    private static readonly MethodInfo ReceiveIsoPacketMethod = ResolveMethod("RecvIsoPacket");
    private static readonly MethodInfo CpuErrorMethod = ResolveMethod("CpuError", typeof(ushort));

    private static readonly byte[] ReadRequestTemplate =
    {
        0x03, 0x00,
        0x00, 0x1f,
        0x02, 0xf0, 0x80,
        0x32,
        0x01,
        0x00, 0x00,
        0x05, 0x00,
        0x00, 0x0e,
        0x00, 0x00,
        0x04,
        0x01,
        0x12,
        0x0a,
        0x10,
        0x02,
        0x00, 0x00,
        0x00, 0x00,
        0x84,
        0x00, 0x00, 0x00
    };

    internal static byte[] ReadCounterOrTimer(S7Client client, PlcAreaType areaType, int start, int length)
    {
        if (areaType is not (PlcAreaType.Counter or PlcAreaType.Timer))
        {
            throw new ArgumentOutOfRangeException(nameof(areaType), areaType, "Only counter and timer areas are supported.");
        }

        if (length <= 0 || length % ElementSizeBytes != 0)
        {
            throw new ArgumentOutOfRangeException(nameof(length), length, "Counter and timer reads must request full 2-byte elements.");
        }

        int amount = length / ElementSizeBytes;
        int negotiatedPduLength = GetNegotiatedPduLength(client);
        if (negotiatedPduLength > 0 && (amount * ElementSizeBytes) > negotiatedPduLength - 18)
        {
            throw new InvalidOperationException(
                $"S7-200 SMART direct {areaType} read exceeds negotiated PDU ({negotiatedPduLength} bytes) for start {start}, amount {amount}.");
        }

        byte[] request = BuildReadRequest(areaType, start, amount);
        InvokeSendPacket(client, request);

        int packetLength = InvokeReceiveIsoPacket(client);
        if (packetLength < MinimumReadResponseLength)
        {
            throw new SiemensS7Exception(
                $"S7-200 SMART direct {areaType} read returned short packet ({packetLength} bytes) for start {start}, amount {amount}.",
                S7Consts.errIsoInvalidDataSize);
        }

        byte[] pdu = GetPduBuffer(client);
        if (pdu[21] != ReadSuccessCode)
        {
            int cpuError = InvokeCpuError(client, pdu[21]);
            throw new InvalidOperationException(
                $"S7-200 SMART direct {areaType} read returned CPU error 0x{pdu[21]:X2}: {client.ErrorText(cpuError)} (code {cpuError}) for start {start}, amount {amount}.");
        }

        int expectedBytes = amount * ElementSizeBytes;
        ValidateReadReply(client, expectedBytes, packetLength);

        byte[] buffer = new byte[expectedBytes];
        Array.Copy(pdu, 25, buffer, 0, expectedBytes);
        return buffer;
    }

    // Sharp7 1.1.84 reuses a buffer larger than the current packet. ReadArea can report
    // success for a short item, so check each PDU while it is still in that buffer.
    internal static void ValidateReadReply(S7Client client, int expectedBytes, int? received = null)
    {
        var pdu = GetPduBuffer(client);
        if (pdu[7] != 0x32 || pdu[8] != 3 || pdu[13] != 0 || pdu[14] != 2 ||
            pdu[17] != 0 || pdu[18] != 0 || pdu[19] != 4 || pdu[20] != 1)
            throw new SiemensS7Exception("Unexpected S7 Read Var reply.", S7Consts.errCliInvalidPlcAnswer);
        int packetLength = pdu[2] * 256 + pdu[3];
        int dataLength = pdu[15] * 256 + pdu[16];
        int itemLength = pdu[23] * 256 + pdu[24];
        bool bytes = pdu[22] is 0x09 or 0x07;
        if (received.HasValue && received.Value != packetLength ||
            packetLength != MinimumReadResponseLength + expectedBytes ||
            packetLength > pdu.Length || dataLength != 4 + expectedBytes ||
            itemLength != (bytes ? expectedBytes : expectedBytes * 8))
            throw new SiemensS7Exception("S7 read item length does not match the requested range.",
                S7Consts.errIsoInvalidDataSize);
    }

    internal static byte[] BuildReadRequest(PlcAreaType areaType, int start, int amount)
    {
        if (areaType is not (PlcAreaType.Counter or PlcAreaType.Timer))
        {
            throw new ArgumentOutOfRangeException(nameof(areaType), areaType, "Only counter and timer areas are supported.");
        }

        if (start < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(start), start, "Start offset must be non-negative.");
        }

        if (amount <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(amount), amount, "Amount must be positive.");
        }

        int wordLen = areaType == PlcAreaType.Counter ? CounterWordLen200 : TimerWordLen200;
        int area = areaType == PlcAreaType.Counter ? CounterArea200 : TimerArea200;

        byte[] request = (byte[])ReadRequestTemplate.Clone();
        request[22] = (byte)wordLen;
        SetWordAt(request, 23, (ushort)amount);
        request[27] = (byte)area;
        SetAddress(request, start);
        return request;
    }

    private static void SetWordAt(byte[] buffer, int index, ushort value)
    {
        buffer[index] = (byte)(value >> 8);
        buffer[index + 1] = (byte)value;
    }

    private static void SetAddress(byte[] buffer, int address)
    {
        buffer[30] = (byte)(address & 0xFF);
        buffer[29] = (byte)((address >> 8) & 0xFF);
        buffer[28] = (byte)((address >> 16) & 0xFF);
    }

    private static void InvokeSendPacket(S7Client client, byte[] request)
    {
        SendPacketMethod.Invoke(client, new object[] { request, HeaderSize });
        EnsureLastErrorIsZero(client, "send");
    }

    private static int InvokeReceiveIsoPacket(S7Client client)
    {
        int packetLength = (int)(ReceiveIsoPacketMethod.Invoke(client, null) ?? 0);
        EnsureLastErrorIsZero(client, "receive");
        return packetLength;
    }

    private static int InvokeCpuError(S7Client client, byte rawError)
    {
        return (int)(CpuErrorMethod.Invoke(client, new object[] { (ushort)rawError }) ?? 0);
    }

    private static void EnsureLastErrorIsZero(S7Client client, string phase)
    {
        int lastError = GetLastError(client);
        if (lastError != 0)
        {
            throw new SiemensS7Exception(
                $"S7-200 SMART direct read {phase} failed: {client.ErrorText(lastError)} (code {lastError}).", lastError);
        }
    }

    private static int GetLastError(S7Client client)
    {
        return (int)(LastErrorField.GetValue(client) ?? 0);
    }

    private static int GetNegotiatedPduLength(S7Client client)
    {
        return (int)(PduLengthField.GetValue(client) ?? 0);
    }

    private static byte[] GetPduBuffer(S7Client client)
    {
        return (byte[])(PduField.GetValue(client) ?? Array.Empty<byte>());
    }

    private static FieldInfo ResolveField(string name)
    {
        return typeof(S7Client).GetField(name, InstanceFlags)
            ?? throw new MissingFieldException(typeof(S7Client).FullName, name);
    }

    private static MethodInfo ResolveMethod(string name, params Type[] parameterTypes)
    {
        return typeof(S7Client).GetMethod(name, InstanceFlags, null, parameterTypes, null)
            ?? throw new MissingMethodException(typeof(S7Client).FullName, name);
    }
}
