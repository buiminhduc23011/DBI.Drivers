# DBI.Drivers.Modbus.Server

Module .NET 8 tùy chọn dùng chung DLL Modbus cũ và các dependency của nó. **Đã kiểm thử mô phỏng**. Dùng `dotnet run --project samples/ModbusLoopback -c Release` để kết nối master cũ vào server cục bộ, ghi coil và đọc lại thanh ghi. Test bằng `dotnet test tests/DBI.Drivers.Tests -c Release --filter "FullyQualifiedName~ModbusServerTests|FullyQualifiedName~ModbusProcessorTests"`.

## TCP server

```csharp
var store = new ModbusStore(1024, 1024, 1024, 1024);
store.TryWrite(ModbusTable.DiscreteInputs, 0, [1]);
await using var server = new ModbusTcpServer(store, new() { UnitId = 1 });
await server.StartAsync(ct);
using var master = new ModbusTCPMaster("127.0.0.1", server.LocalEndpoint!.Port);
master.Connect();
master.WriteSingleCoil(1, 5, master.ReadDiscreteInputs(1, 0, 1)[0]);
var snapshot = store.Snapshot();
master.Disconnect();
await server.StopAsync(ct);
```

- Chỉ bind khi Start, mặc định loopback, port động, tối đa 16 kết nối, chờ byte đầu 60 s và toàn frame tiếp theo tối đa 3 s. Mỗi kết nối xử lý theo thứ tự, trả đúng transaction và unit. Chỉ phục vụ UnitId đã cấu hình, bỏ trọn frame của unit khác. TCP unit 0 chỉ có ý nghĩa nếu được chọn rõ. Không chuyển tiếp gateway. MBAP sai protocol hoặc length ngoài 2..254 sẽ đóng kết nối. Stop hủy I/O và đợi kết nối thoát. Start lại dùng cùng store. Theo dõi `Completion` và `ClientFaults`.
- Địa chỉ PDU zero-based 0..65535. FC01 coils, FC02 discrete inputs, FC03 holding và FC04 input registers, đọc tối đa 2000 bit hoặc 125 word. FC05/06 ghi đơn, FC15/16 ghi nhiều tối đa 1968 bit hoặc 123 word. Bit thấp trước, word big endian. Padding FC15 phải bằng 0. Exception 01 sai function, 02 ngoài vùng, 03 sai số lượng hoặc giá trị, 04 lỗi store.
- Dùng `IModbusStore` để thay image. Mỗi thao tác phải nhanh, đồng bộ, kiểm tra cả dải trước khi cập nhật. `ModbusStore` mặc định 1024 địa chỉ mỗi bảng, giá trị bit là 0 hoặc 1. Chủ ứng dụng có thể cập nhật cả hai bảng input. `Snapshot()` sao chép bốn bảng trong cùng khóa. Không cam kết nguyên tử giữa các request độc lập. Khi client mất xác nhận, server có thể đã cập nhật, cần đối soát.
- Chỉ dùng trên mạng thử đã tách biệt. Không có chức năng xác thực hoặc mã hóa Modbus Security. Xem [nguồn](../protocol-sources.md) và [FAT](../driver-roadmap.md).
