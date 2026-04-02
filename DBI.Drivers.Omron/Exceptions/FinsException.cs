namespace DBI.Drivers.Omron.Exceptions;

/// <summary>
/// Base exception for all FINS protocol errors.
/// </summary>
public class FinsException : Exception
{
    public FinsException() { }
    public FinsException(string message) : base(message) { }
    public FinsException(string message, Exception innerException) : base(message, innerException) { }
}
