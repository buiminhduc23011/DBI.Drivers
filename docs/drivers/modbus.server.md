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

## RTU slave

```csharp
var timing = new ModbusRtuOptions(UnitId: 1, BaudRate: 19200);
var slave = new ModbusRtuSlave(store, timing);
var receiver = slave.CreateReceiver();
receiver.Receive(Convert.FromHexString("00060001ABCD677E"), timing.InterFrame);
var reply = receiver.Flush(timing.InterFrame); // null, broadcast đã ghi HR1
```

- Địa chỉ 1..247. CRC-16 Modbus từ DLL Modbus hiện hữu, byte thấp trước. ADU tối đa 256 byte. Broadcast 0 chỉ thực thi FC05, 06, 15, 16 hợp lệ, không phản hồi cả khi lỗi. CRC sai, sai unit, frame thiếu hoặc quá dài đều bị bỏ.
- Cấp từng đoạn byte liên tục cho một receiver theo thứ tự, mỗi lần kèm độ dài khoảng lặng trước đoạn. `Receive` có thể trả lời frame trước. `Flush` nhận **tổng** khoảng lặng kể từ byte cuối cùng. Cần t3.5 trước frame đầu và sau byte cuối, khoảng lặng trong frame lớn hơn t1.5 làm hỏng frame. Tính theo 11 bit mỗi ký tự đến 19.200 baud, sau đó dùng 750 và 1.750 µs.
- Hoặc `await slave.RunAsync(stream, ct)` trên stream duplex do caller đã mở. Hàm nhận quyền sở hữu, đóng khi hủy, chờ hết frame rồi phản hồi một lần. Không tự mở COM, không ghi lại khi gửi trả lời thất bại. Hủy token và chờ tác vụ kết thúc trước khi dùng stream mới. Cần stream có Dispose đánh thức I/O đang chờ. Khi hệ điều hành gộp byte, thời điểm ReadAsync hoàn thành chỉ xấp xỉ khoảng lặng thật. Dùng receiver với timestamp của phần cứng khi cần độ chính xác cao.
- Test `dotnet test tests/DBI.Drivers.Tests -c Release --filter FullyQualifiedName~ModbusRtuSlaveTests` và ví dụ ModbusLoopback dùng stream và khoảng lặng mô phỏng. FAT kiểm tra baud, parity, stop bit, hướng RS485 và độ chính xác timer.
