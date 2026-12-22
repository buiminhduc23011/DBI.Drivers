using DBI.Drivers.Modbus.Server;
using static DBI.Drivers.Tests.Loopback.TcpPeer;

namespace DBI.Drivers.Tests.Unit;

public class ModbusProcessorTests
{
    static ushort[] Bits(int n, params byte[] bytes) => Enumerable.Range(0, n)
        .Select(i => (ushort)((bytes[i / 8] >> (i % 8)) & 1)).ToArray();

    [Fact]
    public void Application_protocol_specification_read_and_write_examples()
    {
        var store = new ModbusStore();
        var processor = new ModbusRequestProcessor(store);
        void Exchange(string request, string response) => Assert.Equal(Hex(response), processor.Process(Hex(request)));
        Assert.True(store.TryWrite(ModbusTable.Coils, 19, Bits(19, 0xcd, 0x6b, 0x05)));
        Assert.True(store.TryWrite(ModbusTable.DiscreteInputs, 196, Bits(22, 0xac, 0xdb, 0x35)));
        Assert.True(store.TryWrite(ModbusTable.HoldingRegisters, 107, [0x022b, 0, 100]));
        Assert.True(store.TryWrite(ModbusTable.InputRegisters, 8, [10]));
        Exchange("01 00130013", "01 03CD6B05");
        Exchange("02 00C40016", "02 03ACDB35");
        Exchange("03 006B0003", "03 06022B00000064");
        Exchange("04 00080001", "04 02000A");
        Exchange("05 00ACFF00", "05 00ACFF00");
        Exchange("06 00010003", "06 00010003");
        Assert.Equal(1, store.Snapshot().Coils[172]);
        Assert.Equal(3, store.Snapshot().HoldingRegisters[1]);
        Exchange("0F 0013000A02CD01", "0F 0013000A");
        Exchange("10 0001000204000A0102", "10 00010002");
        var snapshot = store.Snapshot();
        Assert.Equal(Bits(10, 0xcd, 1), snapshot.Coils[19..29]);
        Assert.Equal(new ushort[] { 10, 258 }, snapshot.HoldingRegisters[1..3]);
        snapshot.HoldingRegisters[1] = 0;
        Exchange("03 00010002", "03 04000A0102");
    }

    [Theory]
    [InlineData("07", "8701")]
    [InlineData("03 0000", "8303")]
    [InlineData("01 00000000", "8103")]
    [InlineData("01 000007D1", "8103")]
    [InlineData("02 FFFF0002", "8202")]
    [InlineData("03 0000007E", "8303")]
    [InlineData("04 03FF0002", "8402")]
    [InlineData("05 00000001", "8503")]
    [InlineData("06 0001000100", "8603")]
    [InlineData("06 FFFF0001", "8602")]
    [InlineData("0F 0000000101F1", "8F03")]
    [InlineData("0F 000000080201", "8F03")]
    [InlineData("0F 000007B100", "8F03")]
    [InlineData("10 0000000204000AFF", "9003")]
    [InlineData("10 0000007C00", "9003")]
    [InlineData("10 03FF000204000A0102", "9002")]
    public void Invalid_pdu_does_not_modify_storage(string request, string response)
    {
        var store = new ModbusStore();
        var processor = new ModbusRequestProcessor(store);
        Assert.Equal(Hex(response), processor.Process(Hex(request)));
        var copy = store.Snapshot();
        Assert.DoesNotContain(copy.Coils, v => v != 0);
        Assert.DoesNotContain(copy.HoldingRegisters, v => v != 0);
    }

    [Fact]
    public void Maximum_lengths_and_last_address_are_accepted()
    {
        var store = new ModbusStore(65536, 65536, 65536, 65536);
        var processor = new ModbusRequestProcessor(store);
        Assert.Equal(252, processor.Process(Hex("01000007D0")).Length);
        Assert.Equal(252, processor.Process(Hex("040000007D")).Length);
        Assert.Equal(Hex("060000FF00"), processor.Process(Hex("060000FF00")));
        Assert.Equal(Hex("06FFFFFFFE"), processor.Process(Hex("06FFFFFFFE")));
        Assert.Equal(Hex("0302FFFE"), processor.Process(Hex("03FFFF0001")));
        Assert.Equal(Hex("0F000007B0"), processor.Process([.. Hex("0F000007B0F6"), .. new byte[246]]));
        Assert.Equal(Hex("100000007B"), processor.Process([.. Hex("100000007BF6"), .. new byte[246]]));
        Assert.Throws<ArgumentOutOfRangeException>(() => processor.Process([]));
        Assert.Throws<ArgumentOutOfRangeException>(() => processor.Process(new byte[254]));
        Assert.False(store.TryWrite(ModbusTable.Coils, 0, [0, 1, 2]));
        Assert.False(store.TryRead(ModbusTable.InputRegisters, 65535, new ushort[2]));
    }

    sealed class Broken : IModbusStore
    {
        public bool TryRead(ModbusTable table, ushort start, Span<ushort> destination) => throw new IOException();
        public bool TryWrite(ModbusTable table, ushort start, ReadOnlySpan<ushort> values) => throw new IOException();
    }

    [Fact]
    public void Injected_store_failures_return_device_failure()
    {
        var processor = new ModbusRequestProcessor(new Broken());
        Assert.Equal(Hex("8304"), processor.Process(Hex("0300000001")));
        Assert.Equal(Hex("8604"), processor.Process(Hex("0600000001")));
    }
}
