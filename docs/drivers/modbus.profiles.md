# DBI.Drivers.Modbus.Profiles

Adapter TCP tùy chọn cho .NET 8, dùng Core và DLL Modbus hiện hữu để tạo ADU và cấp transaction ID. Các profile chỉ định ánh xạ và thứ tự word, dùng chung transport bất đồng bộ. **Đã kiểm thử mô phỏng**. Xem [server](modbus.server.md) và [nguồn](../protocol-sources.md).

```csharp
await using var client = new ModbusTcpClient(new("127.0.0.1", port), 1,
    new ModbusPduProfile(WordOrder.HighFirst));
await client.ConnectAsync(ct);
var pressure = new PlcTagRequest("pressure", "HR10", PlcDataType.Float32);
var result = await client.WriteAsync(pressure, 12.5f, ct);
var read = await client.ReadManyAsync([pressure, new("word", "HR10", PlcDataType.UInt16)], ct);
```

- `ModbusPduProfile` nhận CO (coil), DI, HR và IR kèm địa chỉ thập phân **zero-based**, 0..65535. HR0 là thanh ghi đầu, HR40001 là offset 40001. DI và IR chỉ đọc. Dùng Bool cho CO/DI, số, byte[] hoặc chuỗi độ dài chẵn cho HR/IR. Byte big endian, bắt buộc chọn thứ tự word theo thiết bị. Giới hạn FC01/02 là 2000 bit, FC03/04 là 125 word, FC05/06 là một phần tử và FC15/16 là 1968 bit hoặc 123 word. Tách đọc theo giới hạn và cửa sổ profile. Ghi vượt giới hạn trả NotSent.
- Một unit mỗi client. Kiểm tra MBAP, function, byte count, padding và echo. Exception hợp lệ giữ mã ở NativeCode. Token, batch, giới hạn, retry đọc và thời hạn theo [Core](core.md). Sau mất xác nhận ghi, kiểm tra Unknown và đối soát. Với master đồng bộ và raw PDU hiện có, dùng trực tiếp DLL Modbus cũ.
- `dotnet run --project samples/ModbusProfileLoopback -c Release` đọc lại 12.5 trên server loopback. Test `dotnet test tests/DBI.Drivers.Tests -c Release --filter FullyQualifiedName~ModbusProfile`.

## Adapter serial

`ModbusSerialClient` dùng cùng profile và builder PDU với TCP, kiểm tra CRC của RTU hoặc LRC và CR LF của ASCII. Đọc đúng độ dài suy từ hàm, kiểm tra echo và địa chỉ unit 1..247. Không gửi broadcast. Khi tạo stream cần bảo đảm đường truyền độc quyền, không echo và đã xả dữ liệu cũ sau khi mở lại. Các thanh ghi vẫn đánh số từ 0.

```csharp
await using var serial = new ModbusSerialClient(new PlcStreamOptions(openCleanStream), 1,
    new ModbusPduProfile(WordOrder.LowFirst), ModbusSerialMode.Rtu, 9600);
await serial.ConnectAsync(ct);
var reply = await serial.ReadAsync<ushort>(new("d", "HR4096", PlcDataType.UInt16), ct);
```

`openCleanStream` nhận token và trả `ValueTask<Stream>` mới có thể đọc và ghi, hỗ trợ đóng để hủy. Chính caller đặt baud và thông số phần cứng. Tham số baud ở client dùng cho t3.5 RTU trước mỗi lệnh, làm tròn lên theo ms với 11 bit/ký tự, từ trên 19.200 baud dùng 2 ms. Timeout áp dụng cho cả khoảng chờ này và giao dịch. Stream đã gom byte không cho phép kết luận về t1.5 trên dây. Không có mã giao dịch trên serial, cần đủ thời gian loại bỏ phản hồi muộn trước khi mở lại và bật retry đọc. Không ghép hai master trên cùng đường truyền.

Test `ModbusRtuContract`, `ModbusAsciiContract` và `ModbusSerialTests` dùng stream giả qua loopback, không mở COM. Cần FAT kiểm tra timing thực và adapter serial.

Profile có thể hạ trần số điểm bằng `IModbusProfile.Limits`. [DeltaModbusProfile](delta.plc.md) có mapping riêng theo CPU EH, AS và AH. Không tự chuyển giữa các dòng.

Xem [profile Inovance H3U, H5U và AM](inovance.md) trong cùng DLL. Profile kiểm tra địa chỉ và quyền truy cập trước khi gọi adapter.

Với [Samkoon FGs và FAs-32MT-AC-E](samkoon.md) hoặc [Xinje XD3, XD5, XD3E và XD5E](xinje.md), chọn đúng model. Cùng địa chỉ D100 ứng với HR40100 trên Samkoon và HR100 trên Xinje. Chạy `dotnet run --project samples/SamkoonXinjeLoopback -c Release` để xem cả hai trên server cục bộ.

Xem [Schneider Modicon](schneider.md) để chọn CPU, địa chỉ IEC hoặc tham chiếu 0x/4x trong cùng DLL.

Xem [Fuji MICREX-SX SPH](fuji.md) để khai báo các vùng ứng dụng cho FB _C_emods2 qua TCP.
