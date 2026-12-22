# DBI.Drivers.Siemens

Thư viện giao tiếp PLC Siemens S7 dùng **Sharp7** cho .NET 8, được đóng gói từ driver S7 của dự án SCADA furnace34.

## Tính năng

- **S7-200 / CP243-1** qua kết nối TSAP (Local/Remote TSAP hex)
- **S7-200 SMART** đọc trực tiếp vùng Counter/Timer (compat layer dùng reflection trên Sharp7)
- **S7-300 / S7-400 / S7-1200 / S7-1500** qua Rack/Slot
- **Địa chỉ S7**: `DB1.DBX0.0`, `DB1.DBB0`, `DB1.DBW0`, `DB1.DBD0`, `M0.0`, `MB0`, `MW0`, `MD0`, `I0.0`, `IW0`, `Q0.0`, `QW0`
- **Địa chỉ S7-200**: `V100.0`, `VB100`, `VW100`, `VD100`, `C20`, `T55`
- **Block read**: gom tag cùng vùng, giới hạn 120 byte/block cho PDU S7-200
- **Chuyển đổi dữ liệu**: big-endian cho Bool/Int16/UInt16/Int32/UInt32/Float/Double/String
- **Hỗ trợ TSAP**: `1000`, `0200`, `0x0200`, `10.00`

## Sử dụng nhanh

```csharp
using DBI.Drivers.Siemens;

var config = new PlcConfig
{
    Ip = "192.168.1.200",
    UseTsapConnection = true,
    LocalTsap = "0200",
    RemoteTsap = "0200"
};

using var client = new SiemensS7Client(config);
client.Connect();

var value = client.ReadValue(new PlcTag
{
    Name = "Setpoint",
    Address = "VD100",
    DataType = "float"
});

client.WriteValue(new PlcTag
{
    Name = "Run",
    Address = "V30.0",
    DataType = "bool"
}, true);
```

## Ghi chú

- `UseTsapConnection = false` sẽ dùng `ConnectTo(ip, rack, slot)`.
- Các hàm chuyển đổi `PlcConverters`, `PlcTypeConverter`, `PlcTsap`, `PlcTagNumericScaling` được giữ tương thích với driver gốc trong dự án SCADA.
