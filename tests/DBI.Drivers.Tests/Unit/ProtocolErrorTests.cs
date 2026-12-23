using DBI.Drivers.Core;

namespace DBI.Drivers.Tests.Unit;

public sealed class ProtocolErrorTests
{
    sealed record ObjectError(uint Class, uint Code) : PlcError(PlcErrorKind.Device, "Test device.", Code);

    [Fact]
    public void Typed_error_keeps_native_fields_in_results_and_exceptions()
    {
        var error = new ObjectError(1, 31);
        var item = new PlcReadResult<int>("sample", default, PlcQuality.Bad, error, DateTimeOffset.UnixEpoch);
        var failure = Assert.Throws<PlcException>(() => item.GetValueOrThrow());
        Assert.Same(error, failure.Error);
        Assert.Equal(1u, Assert.IsType<ObjectError>(failure.Error).Class);
        Assert.Equal(31u, failure.Error.NativeCode);
    }
}
