namespace DBI.Drivers.Modbus.Comm;

public sealed class ModbusTrafficEventArgs(bool isTransmit, byte[] data, DateTimeOffset timestamp, TimeSpan elapsed, Exception? error) : EventArgs
{
    public bool IsTransmit { get; } = isTransmit;
    public byte[] Data { get; } = (byte[])data.Clone();
    public DateTimeOffset Timestamp { get; } = timestamp;
    public TimeSpan Elapsed { get; } = elapsed;
    public Exception? Error { get; } = error;
}
