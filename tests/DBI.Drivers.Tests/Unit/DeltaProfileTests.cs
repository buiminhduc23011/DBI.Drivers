using DBI.Drivers.Core;
using DBI.Drivers.Modbus.Profiles;
using static DBI.Drivers.Modbus.Profiles.DeltaModel;
using static DBI.Drivers.Modbus.Profiles.ModbusArea;

namespace DBI.Drivers.Tests.Unit;

public class DeltaProfileTests
{
    [Theory]
    [InlineData(DvpEh, "x010", DiscreteInput, 0x0408)]
    [InlineData(DvpEh, "Y377", Coil, 0x05ff)]
    [InlineData(DvpEh, "M1535", Coil, 0x0dff)]
    [InlineData(DvpEh, "M1536", Coil, 0xb000)]
    [InlineData(DvpEh, "M4095", Coil, 0xb9ff)]
    [InlineData(DvpEh, "D4095", HoldingRegister, 0x1fff)]
    [InlineData(DvpEh, "D4096", HoldingRegister, 0x9000)]
    [InlineData(DvpEh, "D9999", HoldingRegister, 0xa70f)]
    [InlineData(DvpEh, "C255", Coil, 0x0eff)]
    [InlineData(DvpEh, "C199", HoldingRegister, 0x0ec7)]
    [InlineData(DvpEh, "T255", HoldingRegister, 0x06ff)]
    [InlineData(As228TA, "X63.15", DiscreteInput, 0x63ff)]
    [InlineData(As228TA, "Y00.08", Coil, 0xa008)]
    [InlineData(As228TA, "Y1", HoldingRegister, 0xa001)]
    [InlineData(As228TA, "T511", HoldingRegister, 0xe1ff)]
    [InlineData(As228TA, "C511", Coil, 0xf1ff)]
    [InlineData(As228TA, "D29999", HoldingRegister, 0x752f)]
    [InlineData(As228TA, "S2047", Coil, 0x57ff)]
    [InlineData(As228TA, "SM4095", Coil, 0x4fff)]
    [InlineData(As228TA, "SR2047", HoldingRegister, 0xc7ff)]
    [InlineData(AhCpu500En, "X63", InputRegister, 0x803f)]
    [InlineData(AhCpu500En, "D16383", HoldingRegister, 0x3fff)]
    [InlineData(AhCpu510En, "X127.15", DiscreteInput, 0x67ff)]
    [InlineData(AhCpu520En, "Y255.15", Coil, 0xafff)]
    [InlineData(AhCpu530En, "Y511.15", Coil, 0xbfff)]
    [InlineData(AhCpu530En, "X511.15", DiscreteInput, 0x7fff)]
    [InlineData(AhCpu530En, "D32767", HoldingRegister, 0x7fff)]
    [InlineData(AhCpu530En, "HC63", Coil, 0xfc3f)]
    [InlineData(AhCpu530En, "C2047", HoldingRegister, 0xf7ff)]
    [InlineData(AhCpu530En, "E31", HoldingRegister, 0xfe1f)]
    public void Model_address_vectors(DeltaModel model, string address, ModbusArea area, int offset)
    {
        var type = area is Coil or DiscreteInput ? PlcDataType.Bool : PlcDataType.UInt16;
        var point = new DeltaModbusProfile(model).Resolve(new("p", address, type), 1, false);
        Assert.Equal(area, point.Area);
        Assert.Equal(offset, point.Address);
    }

    [Theory]
    [InlineData(DvpEh, "X08", true)]
    [InlineData(DvpEh, "Y400", true)]
    [InlineData(DvpEh, "X10", false)]
    [InlineData(DvpEh, "M1535", true, 2)]
    [InlineData(DvpEh, "D4095", false, 2)]
    [InlineData(DvpEh, "D999", false, 2)]
    [InlineData(DvpEh, "M1500", true, 1, true)]
    [InlineData(DvpEh, "D1100", false, 1, true)]
    [InlineData(DvpEh, "C200", false)]
    [InlineData(As228TA, "Y1", true)]
    [InlineData(As228TA, "Y1.0", false)]
    [InlineData(As228TA, "Y1.16", true)]
    [InlineData(As228TA, "X0.1", true, 1, true)]
    [InlineData(As228TA, "X1.0.0", true)]
    [InlineData(As228TA, "D1.1", true)]
    [InlineData(As228TA, "Y63.15", true, 2)]
    [InlineData(As228TA, "D29999", false, 2)]
    [InlineData(As228TA, "T512", false)]
    [InlineData(As228TA, "E10", false)]
    [InlineData(AhCpu500En, "D16384", false)]
    [InlineData(AhCpu500En, "Y64.0", true)]
    [InlineData(AhCpu510En, "X128", false)]
    [InlineData(AhCpu520En, "X256.0", true)]
    [InlineData(AhCpu530En, "X512.0", true)]
    [InlineData(AhCpu530En, "D32768", false)]
    [InlineData(AhCpu530En, "SM2048", true)]
    [InlineData(AhCpu530En, "SR10", false, 1, true)]
    [InlineData(AhCpu530En, "HC0", false)]
    [InlineData(AhCpu530En, "D-1", false)]
    [InlineData(AhCpu530En, "D9999999999999", false)]
    public void Reject_outside_model_or_ambiguous_address(DeltaModel model, string address, bool bit,
        int units = 1, bool write = false)
    {
        var profile = new DeltaModbusProfile(model);
        var error = Assert.Throws<PlcException>(() => profile.Resolve(
            new("p", address, bit ? PlcDataType.Bool : PlcDataType.UInt16), units, write));
        Assert.Equal(PlcErrorKind.Address, error.Error.Kind);
    }
}
