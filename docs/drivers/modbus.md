# DBI.Drivers.Modbus

Master đồng bộ tương thích. Chọn `DBI.Drivers.Modbus.TCP.ModbusTCPMaster`, `DBI.Drivers.Modbus.RTU.ModbusRTUMaster` hoặc `DBI.Drivers.Modbus.ASCII.ModbusASCIIMaster`. Dùng `DBI.Drivers.Modbus.dll` và System.IO.Ports 9.0.8 đúng runtime. Core là tùy chọn qua [adapter](modbus.profiles.md). [Server/Slave](modbus.server.md) là DLL riêng.

## Chạy thử

`dotnet run --project samples/ModbusLoopback -c Release` tự tạo server loopback cổng động, kiểm tra FC01, 02, 03, 05, 16 và broadcast RTU. Đoạn sau dùng cổng của server vừa Start.

```csharp
using var master = new ModbusTCPMaster("127.0.0.1", server.LocalEndpoint!.Port);
master.Connect();
master.WriteMultipleRegisters(1, 1, [10, 258]);
ushort[] words = master.ReadHoldingRegisters(1, 1, 2);
byte[] pdu = master.TransactPdu(1, [3, 0, 1, 0, 2]);
master.Disconnect();
```

- Địa chỉ PDU từ 0, tách bảng coil, discrete input, holding và input register. Ví dụ 40001 theo quy ước 5 chữ số tương ứng HR tại offset 0. Xác nhận bảng tài liệu của model trước khi dịch. Word truyền byte cao trước, thứ tự word 32/64 bit theo từng thiết bị. Đọc block liên tục trong cùng bảng, giới hạn Modbus 2.000 bit hoặc 125 word. Ghi tối đa 1.968 bit hoặc 123 word. Áp dụng thêm giới hạn thiết bị.
- `ModbusConnectionOptions` đặt hạn kết nối, chờ phản hồi và tham số adapter tương ứng. Hai đầu serial phải khớp baud, data, parity, stop, chế độ echo và hướng RTS. RTU dùng CRC thấp trước và khoảng lặng, ASCII dùng LRC và CR LF. Chỉ chọn một master đang giao dịch trên đường truyền. API raw dành cho caller tự xác định PDU và quyền. Không dùng raw để vượt giới hạn thiết bị. Event Traffic cũ chứa frame, chỉ bật trong môi trường kiểm thử, không chặn callback.
- `ModbusProtocolException.ExceptionCode` giữ mã slave, ví dụ 02 cho địa chỉ không hợp lệ. `ModbusInvalidResponseException` và `ModbusNoResponseException` cần kiểm tra lại phiên. Đóng phiên lỗi trước khi mở lại. DLL cũ không nhận CancellationToken và không có kết quả từng tag. Sau khi đã gửi ghi mà không có xác nhận, đối soát giá trị trước khi quyết định tiếp. Không tự phát lại.
- `dotnet test tests/DBI.Drivers.Tests -c Release --filter "FullyQualifiedName~LegacyDelta|FullyQualifiedName~Modbus"` kiểm tra MBAP qua loopback, raw RTU, typed và raw ASCII qua adapter giả. `ReadRtuResponse` đồng bộ cũ đọc trực tiếp từ SerialPort nên chỉ kiểm tra builder, parser và raw qua adapter. Chưa kiểm tra UART, timing hoặc thiết bị thật.
