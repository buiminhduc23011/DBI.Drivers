# DBI.Drivers.Modbus

Master đồng bộ .NET 8 cho TCP, RTU và ASCII. DLL cần System.IO.Ports 9.0.8 đúng runtime. Đã kiểm thử qua loopback, dữ liệu khung độc lập và adapter giả. Chưa xác minh serial vật lý. Không cần Core với API cũ.

## Chạy thử

Chạy `dotnet run --project samples/ModbusLoopback -c Release` từ gốc repo. Ví dụ sử dụng thêm DBI.Drivers.Modbus.Server để tạo peer trong bộ nhớ, bind loopback cổng động.

```csharp
using DBI.Drivers.Modbus.Server;
using DBI.Drivers.Modbus.TCP;

await using var server = new ModbusTcpServer(new ModbusStore());
await server.StartAsync();
using var master = new ModbusTCPMaster("127.0.0.1", server.LocalEndpoint!.Port);
master.Connect();
master.WriteMultipleRegisters(1, 1, [10, 258]);
ushort[] words = master.ReadHoldingRegisters(1, 1, 2);
Console.WriteLine(words[1]);
master.Disconnect();
```

## API đồng bộ

| Thao tác | Phương thức |
| --- | --- |
| Vòng đời | Connect, Disconnect, Dispose |
| FC01..04 | ReadCoils, ReadDiscreteInputs, ReadHoldingRegisters, ReadInputRegisters |
| FC05, 06, 15, 16 | WriteSingleCoil, WriteSingleRegister, WriteMultipleCoils, WriteMultipleRegisters |
| PDU do ứng dụng kiểm soát | TransactPdu |

Dùng địa chỉ PDU từ 0, cùng Unit ID trong một giao dịch. Trần đọc 2000 bit hoặc 125 word, ghi 1968 bit hoặc 123 word, tùy thiết bị. Word truyền byte cao trước, kiểm tra quy tắc ghép word theo model. Kiểm tra `ModbusProtocolException.ExceptionCode` khi slave trả lỗi. Hết hạn hoặc khung sai cần đối soát kết quả ghi, đóng phiên lỗi và kết nối lại.

Với RTU, ASCII chọn đúng cấu hình serial, CRC hoặc LRC. Các test mặc định chỉ dùng khung mô phỏng. API đồng bộ không nhận CancellationToken. Khi cần đọc nhóm bất đồng bộ hoặc profile model, dùng thêm DBI.Drivers.Modbus.Profiles và Core.

[Hướng dẫn và giới hạn từng model](https://github.com/buiminhduc23011/DBI.Drivers/blob/main/docs/drivers/modbus.md) · [Tương thích DLL](https://github.com/buiminhduc23011/DBI.Drivers/blob/main/docs/compatibility.md) · MIT
