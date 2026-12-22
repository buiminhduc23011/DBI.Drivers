# DBI.Drivers.FactoryIO.Modbus

Hai cách dùng Factory I/O qua Modbus TCP, **đã kiểm thử mô phỏng**. Có thể dùng với Modbus & OPC Edition hoặc Ultimate Edition. Đây là module mapping tùy chọn dùng Core, Modbus, Modbus.Profiles và Modbus.Server cùng các dependency đi kèm. [Web API](factoryio.md) độc lập và không cần DLL Modbus.

## Chạy nhanh

`dotnet run --project samples/FactoryIOModbusLoopback -c Release` minh họa cả hai vai trò bằng hai peer .NET trên cổng loopback động. Test bằng `dotnet test tests/DBI.Drivers.Tests -c Release --filter FullyQualifiedName~FactoryIOModbusTests`.

```csharp
var map = new FactoryIOMapping(
    new(ModbusArea.DiscreteInput, 10, 8), new(ModbusArea.Coil, 20, 8),
    new(ModbusArea.InputRegister, 30, 4), new(ModbusArea.HoldingRegister, 40, 4),
    Scale: 100, SignedRegisters: true);
await using var plc = new ModbusTcpClient(new("127.0.0.1", port), 1, new FactoryIOModbusProfile(map));
await plc.ConnectAsync(ct);
var read = await plc.ReadManyAsync([new("eye", "DI0", PlcDataType.Bool),
    new("level", "AI0", PlcDataType.UInt16)], ct);
var level = map.DecodeReal((ushort)read.Results[1].GetValueOrThrow());
var write = await plc.WriteAsync(new("speed", "AO0", PlcDataType.UInt16), map.EncodeReal(2.5m), ct);
```

## Ghép đúng chiều

| Thiết lập trong Factory I/O | Cảm biến DI, AI | Cơ cấu DO, AO | Phía ứng dụng |
| --- | --- | --- | --- |
| Modbus TCP/IP Server | Scene ghi discrete inputs/coils và input/holding registers | Scene đọc coils/inputs và holding/input registers | `FactoryIOModbusProfile` với `ModbusTcpClient`. Chỉ ghi output ở coils và holding registers |
| Modbus TCP/IP Client | Scene chỉ ghi coils và holding registers | Scene đọc discrete inputs/coils và input/holding registers | `FactoryIOProcessImage` với `ModbusTcpServer`. Đặt output bằng SetDigitalOutput, SetRegisterOutput, đọc sensor qua Snapshot |

Với scene làm client, dùng `new FactoryIOProcessImage(map with { DigitalInputs = new(ModbusArea.Coil, 10, 8), RegisterInputs = new(ModbusArea.HoldingRegister, 30, 4) })` và truyền image vào server. Chỉ gọi StartAsync khi muốn lắng nghe. Các sensor chưa nhận là null. Snapshot không tự đo độ mới. Gọi InvalidateInputs khi mất kết nối hoặc quá hạn theo tiêu chí của ứng dụng. Giá trị output khởi tạo bằng 0.

## Cấu hình và giới hạn

- Khớp host, port (mặc định của Factory I/O là 502), Slave ID, bốn bảng, offset, số điểm và scale với scene. Ví dụ chỉ dùng cổng động. Địa chỉ channel bắt đầu bằng 0, cộng offset đúng một lần. Tối đa 256 digital và 64 register mỗi chiều. Không cho phép phủ cùng địa chỉ input và output trong một bảng. Nhóm đọc không gộp qua ranh giới hai cửa sổ.
- DI/DO dùng Bool. AI/AO dùng Int16 hoặc UInt16 thô, một word mỗi kênh. Không truyền trực tiếp Float32 qua hai thanh ghi. `EncodeReal` nhân scale, `DecodeReal` chia scale, ví dụ 3.14 với 100 thành 314. SignedRegisters là lựa chọn của profile theo scene. Chỉ nhân chia số thực, không tự scale giá trị nguyên. Kiểm tra dấu và bước lượng tử trong FAT, từ chối tràn hoặc số cần làm tròn.
- Truyền token, đối soát khi ghi Unknown, không tự retry ghi. Mã lỗi, deadline và giới hạn batch theo [adapter](modbus.profiles.md) và [server](modbus.server.md). Xem [nguồn](../protocol-sources.md). Chưa chạy ứng dụng Factory I/O thực.
