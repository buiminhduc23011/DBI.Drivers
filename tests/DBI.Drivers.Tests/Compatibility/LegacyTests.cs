using DBI.Drivers.Delta.PLC;
using DBI.Drivers.Modbus.Exceptions;
using DBI.Drivers.Omron;
using DBI.Drivers.Omron.DataTypes;
using DBI.Drivers.Siemens;

namespace DBI.Drivers.Tests.Compatibility;

public class LegacyTests
{
    [Theory]
    [InlineData(typeof(DeltaAddressMap))]
    [InlineData(typeof(ModbusProtocolException))]
    [InlineData(typeof(OmronAddressMap))]
    [InlineData(typeof(PlcTsap))]
    public void Public_surface_and_assembly_references_match_22c7bca(Type marker)
    {
        var assembly = marker.Assembly;
        var expected = File.ReadAllLines(Path.Combine(AppContext.BaseDirectory, "api", assembly.GetName().Name + ".txt"));
        Assert.Equal(expected, ApiSurface.Describe(assembly));
    }

    [Fact]
    public void Legacy_errors_and_defaults()
    {
        Assert.False(ModbusSessionErrors.IsSessionError(new ModbusProtocolException(3, 2)));
        Assert.True(ModbusSessionErrors.IsSessionError(new ModbusNoResponseException()));
        Assert.Equal(0x1000, DeltaAddressMap.GetDAddress(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => DeltaAddressMap.GetDAddress(5000));
        Assert.Throws<ArgumentOutOfRangeException>(() => OmronAddressMap.GetWordAreaCode(OmronMemoryArea.EM, 13));
        Assert.Throws<ArgumentException>(() => OmronAddressMap.ParseAddress("abc1"));
        Assert.Throws<FormatException>(() => PlcTsap.Parse("invalid", "TSAP"));
        Assert.Equal("1000", PlcTsap.Normalize("10.00"));
    }
}
