namespace DBI.Drivers.Omron.Exceptions;

/// <summary>
/// Exception for transport-level errors (TCP connect failure, socket errors, timeout).
/// </summary>
public class FinsNetworkException : FinsException
{
    public FinsNetworkException() { }
    public FinsNetworkException(string message) : base(message) { }
    public FinsNetworkException(string message, Exception innerException) : base(message, innerException) { }
}
