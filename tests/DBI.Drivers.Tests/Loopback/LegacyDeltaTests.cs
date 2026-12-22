using System.IO.Ports;
using System.Reflection;
using System.Text;
using DBI.Drivers.Delta.PLC;
using DBI.Drivers.Modbus.ASCII;
using DBI.Drivers.Modbus.Comm;
using DBI.Drivers.Modbus.Exceptions;
using DBI.Drivers.Modbus.RTU;
using DBI.Drivers.Modbus.Server;

namespace DBI.Drivers.Tests.Loopback;

public class LegacyDeltaTests
{
    [Theory]
    [InlineData(DeltaConnectionType.TcpDVP, 0x0400, 0x0500, 0x1000, 0xb000, 0x0600, 0x0e00)]
    [InlineData(DeltaConnectionType.TcpAS, 0x6000, 0xa000, 0, 1536, 0xe000, 0xf000)]
    public async Task Tcp_uses_linear_indices_low_word_first_and_distinct_status_tables(
        DeltaConnectionType model, int x, int y, int d, int m1536, int t, int c)
    {
        var store = new ModbusStore(65536, 65536, 65536);
        Assert.True(store.TryWrite(ModbusTable.DiscreteInputs, (ushort)(x + 8), [1, 0, 0]));
        Assert.True(store.TryWrite(ModbusTable.HoldingRegisters, (ushort)t, [23]));
        Assert.True(store.TryWrite(ModbusTable.HoldingRegisters, (ushort)c, [47]));
        Assert.True(store.TryWrite(ModbusTable.Coils, (ushort)c, [1]));
        await using var server = new ModbusTcpServer(store);
        await server.StartAsync();
        using var client = new DeltaClient("127.0.0.1", server.LocalEndpoint!.Port, model);
        Assert.False(client.IsConnected);
        client.Connect();
        Assert.True(client.ReadX(8, 1)[0]);
        Assert.False(Assert.IsType<bool[]>(client.Read("X10"))[0]);
        Assert.Equal((short)23, client.ReadT(0, 1)[0]);
        Assert.Equal((short)47, client.ReadC(0, 1)[0]);
        Assert.False(client.ReadTStatus(0, 1)[0]);
        Assert.True(client.ReadCStatus(0, 1)[0]);
        client.WriteDInt(0, 0x12345678);
        client.WriteY(8, [true, false]);
        client.WriteM(1536, [true]);
        client.WriteFloat(2, -1.25f);
        var image = store.Snapshot();
        Assert.Equal(new ushort[] { 0x5678, 0x1234, 0, 0xbfa0 }, image.HoldingRegisters[d..(d + 4)]);
        Assert.Equal(1, image.Coils[y + 8]);
        Assert.Equal(1, image.Coils[m1536]);
        Assert.True(client.ReadM(1536, 1)[0]);
        Assert.True(client.ReadY(8, 1)[0]);
        Assert.Equal(0x12345678, client.ReadDInt(0));
        Assert.Equal(-1.25f, client.ReadFloat(2));
        Assert.Throws<ArgumentOutOfRangeException>(() => client.ReadDIntArray(0, 63));
        client.Disconnect();
        Assert.False(client.IsConnected);
    }

    [Fact]
    public void Legacy_tables_remain_compatible_even_where_the_model_manual_differs()
    {
        Assert.Equal(0x2000, DeltaAddressMap.GetDAddress(4096));
        Assert.Equal(0x0dff, DeltaAddressMap.GetMAddress(1535));
        Assert.Equal(0xb000, DeltaAddressMap.GetMAddress(1536));
        Assert.Equal(0x0408, DeltaAddressMap.GetXAddress(8, DeltaConnectionType.Rtu));
        Assert.Equal(0x0508, DeltaAddressMap.GetYAddress(8, DeltaConnectionType.Ascii));
        Assert.Equal(0x63ff, DeltaAddressMap.GetXAddress(1023, DeltaConnectionType.TcpAS));
        Assert.Equal(0xe200, DeltaAddressMap.GetTAddress(512, DeltaConnectionType.TcpAS));
        Assert.Throws<ArgumentOutOfRangeException>(() => DeltaAddressMap.GetSAddress(1024, DeltaConnectionType.TcpAS));
        Assert.Throws<ArgumentOutOfRangeException>(() => DeltaAddressMap.GetXAddress(256));
    }

    // A SerialPort object only supplies the default encoding and newline. Connect/Open is never called.
    sealed class SerialPeer() : ModbusSerialPortAdapter(new SerialPort())
    {
        public Queue<string> Responses { get; } = new();
        public List<byte[]> Frames { get; } = [];
        public override void Write(byte[] data, int offset, int size) => Frames.Add(data.AsSpan(offset, size).ToArray());
        public override string ReadLine() => Responses.Dequeue() + "\r";
        public override byte[] ReadDelimitedRtu(int timeoutMs) => Convert.FromHexString(Responses.Dequeue());
    }

    [Fact]
    public void Ascii_master_drives_typed_delta_calls_without_opening_any_port()
    {
        using var delta = new DeltaClient("simulated", 9600, DeltaConnectionType.Ascii);
        // Injection is confined to tests so existing callers need no new constructor or dependency.
        var field = typeof(DeltaClient).GetField("_master", BindingFlags.Instance | BindingFlags.NonPublic)!;
        Assert.IsType<ModbusASCIIMaster>(field.GetValue(delta)).Dispose();
        var peer = new SerialPeer();
        var master = new ModbusASCIIMaster(peer, new());
        field.SetValue(delta, master);
        foreach (string line in new[] { ":01020101FB", ":01030456781234E4", ":011010000002DD",
                     ":010F05080002E1", ":0183027A", ":01030456781234E4" })
            peer.Responses.Enqueue(line);
        Assert.True(delta.ReadX(8, 1)[0]);
        Assert.Equal(0x12345678, delta.ReadDInt(0));
        delta.WriteDInt(0, 0x12345678);
        delta.WriteY(8, [true, false]);
        Assert.Equal(2, Assert.Throws<ModbusProtocolException>(() => delta.ReadDInt(0)).ExceptionCode);
        Assert.Equal(Convert.FromHexString("030456781234"), master.TransactPdu(1, [3, 16, 0, 0, 2]));
        Assert.Equal(new[] { ":010204080001F0\r\n", ":010310000002EA\r\n", ":0110100000020456781234C5\r\n",
            ":010F050800020101DF\r\n", ":010310000002EA\r\n", ":010310000002EA\r\n" },
            peer.Frames.Select(bytes => Encoding.ASCII.GetString(bytes)));
        Assert.False(peer.IsOpen);
    }

    [Fact]
    public void Rtu_generates_delta_requests_and_checks_crc_for_raw_transactions()
    {
        var codec = new ModbusRTUMessage();
        const DeltaConnectionType model = DeltaConnectionType.Rtu;
        var peer = new SerialPeer();
        using var master = new ModbusRTUMaster(peer, new() { InterFrameDelayMs = 0 });
        void Check(byte[] adu, string request, string response)
        {
            Assert.Equal(request, Convert.ToHexString(adu));
            peer.Responses.Enqueue(response);
            Assert.Equal(Convert.FromHexString(response[2..^4]), master.TransactPdu(1, adu[1..^2]));
            Assert.Equal(adu, peer.Frames[^1]);
        }
        ushort d = DeltaAddressMap.GetDAddress(0, model);
        Check(codec.ReadDiscreteInputs(1, DeltaAddressMap.GetXAddress(8, model), 1), "0102040800013938", "010201016048");
        Check(codec.ReadHoldingRegisters(1, d, 2), "010310000002C0CB", "0103045678123466D5");
        Check(codec.WriteMultipleRegisters(1, d, [0x5678, 0x1234]), "0110100000020456781234A289", "0110100000024508");
        Check(codec.WriteMultipleCoils(1, DeltaAddressMap.GetYAddress(8, model), [true, false]),
            "010F050800020101FEC3", "010F050800025504");
        peer.Responses.Enqueue("018302C0F1");
        Assert.Equal(2, Assert.Throws<ModbusProtocolException>(() => master.TransactPdu(1, [3, 16, 0, 0, 2])).ExceptionCode);
        Assert.False(peer.IsOpen);
    }

    [Theory]
    [InlineData("0103045678123466D4", ":01030456781234E5")]
    [InlineData("0203045678123455D5", ":02030456781234E3")]
    [InlineData("010304", ":010304")]
    public void Invalid_serial_replies(string rtu, string ascii)
    {
        Assert.Throws<ModbusInvalidResponseException>(() => ModbusRTUMaster.ValidateResponse(
            Convert.FromHexString("010310000002C0CB"), Convert.FromHexString(rtu)));
        Assert.Throws<ModbusInvalidResponseException>(() => ModbusASCIIMaster.DecodeResponse(":010310000002EA", ascii));
    }
}
