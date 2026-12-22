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
