using Sharp7;

namespace DBI.Drivers.Siemens;

public sealed class SiemensS7Exception : Exception
{
    public int Code { get; }

    public SiemensS7Exception(string message, int code, Exception? innerException = null)
        : base(message, innerException)
    {
        Code = code;
    }

    /// <summary>
    /// Transport/session failures should trigger a reconnect in the gateway engine.
    /// PLC item/address errors stay soft and are reported per tag.
    /// </summary>
    public bool IsTransportError => Code switch
    {
        S7Consts.errTCPSocketCreation => true,
        S7Consts.errTCPConnectionTimeout => true,
        S7Consts.errTCPConnectionFailed => true,
        S7Consts.errTCPReceiveTimeout => true,
        S7Consts.errTCPDataReceive => true,
        S7Consts.errTCPSendTimeout => true,
        S7Consts.errTCPDataSend => true,
        S7Consts.errTCPConnectionReset => true,
        S7Consts.errTCPNotConnected => true,
        S7Consts.errTCPUnreachableHost => true,
        S7Consts.errIsoConnect => true,
        S7Consts.errIsoInvalidPDU => true,
        S7Consts.errIsoInvalidDataSize => true,
        S7Consts.errCliNegotiatingPDU => true,
        S7Consts.errCliJobPending => true,
        S7Consts.errCliInvalidPlcAnswer => true,
        S7Consts.errCliInvalidDataSizeRecvd => true,
        S7Consts.errCliJobTimeout => true,
        S7Consts.errCliDestroying => true,
        _ => false
    };
}
