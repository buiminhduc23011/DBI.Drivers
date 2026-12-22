using System.IO.Ports;

namespace DBI.Drivers.Modbus.Comm;

public sealed class ModbusConnectionOptions
{
    public int ConnectTimeoutMs { get; set; } = 5000;
    public int ResponseTimeoutMs { get; set; } = 2000;
    public int InterFrameDelayMs { get; set; } = 5;
    public bool RtsEnable { get; set; }
    public bool ToggleRtsOnWrite { get; set; }
    public bool KeepAlive { get; set; }
    public bool RemoveEcho { get; set; }
    public int RtsPreDelayMs { get; set; }
    public int RtsPostDelayMs { get; set; }
    public bool DtrEnable { get; set; }
    public Handshake Handshake { get; set; } = Handshake.None;

    internal void Validate()
    {
        if (ConnectTimeoutMs <= 0 || ResponseTimeoutMs <= 0 || InterFrameDelayMs < 0 || RtsPreDelayMs < 0 || RtsPostDelayMs < 0)
            throw new ArgumentOutOfRangeException(nameof(ResponseTimeoutMs));
    }

    internal void Apply(SerialPort port)
    {
        Validate();
        port.ReadTimeout = port.WriteTimeout = ResponseTimeoutMs;
        port.Handshake = Handshake;
        port.DtrEnable = DtrEnable;
        if (Handshake is not (Handshake.RequestToSend or Handshake.RequestToSendXOnXOff)) port.RtsEnable = RtsEnable && !ToggleRtsOnWrite;
    }
}
