using DBI.Drivers.Siemens;

// Simulated DB1. No connection or CPU configuration changes.
var db = new byte[120];
var tags = new[]
{
    new PlcTag { Address = "VD100", DataType = "Real" },
    new PlcTag { Address = "DB1.DBW104", DataType = "Word" }
};
PlcTypeConverter.SingleToBytes(12.5f).CopyTo(db, 100);
PlcTypeConverter.UInt16ToBytes(42).CopyTo(db, 104);
var block = SiemensS7Client.BuildReadBlocks(tags).Single();
var data = db.AsSpan(block.StartAddress, block.Length).ToArray();
foreach (var tag in tags)
{
    PlcConverters.ParseAddress(tag.Address, tag.DataType, out var area, out _, out var offset, out var bit);
    var value = SiemensS7ValueCodec.ParseValueFromBuffer(data, offset - block.StartAddress, bit, tag.DataType, tag.Length, area);
    Console.WriteLine($"{PlcConverters.ResolveAddress(tag.Address)} = {value ?? throw new InvalidDataException()}");
}
