# Xinje XD qua Modbus

**Đã kiểm thử mô phỏng**. Dùng `DBI.Drivers.Modbus.Profiles` cùng Core và Modbus. Xem [adapter và cách cấp stream](modbus.profiles.md), [nguồn kỹ thuật](../protocol-sources.md#xinje) và [ví dụ TCP](../../samples/SamkoonXinjeLoopback).

- `XinjeModel.XD3` và `XD5` dùng RTU hoặc ASCII. `XD3E` và `XD5E` có thêm TCP. Dùng trạm 1..247. Với RTU, client chờ ít nhất 10 ms và giữ khoảng nghỉ chuẩn nếu tốc độ thấp yêu cầu lâu hơn.
- Dùng cổng đang cấu hình Modbus slave/server. Ví dụ đọc D100/D101 trên XD3E với địa chỉ IP và token hủy của ứng dụng.

```csharp
var profile = new XinjeModbusProfile(XinjeModel.XD3E);
await using var client = new ModbusTcpClient(new(ip, 502), 1, profile);
await client.ConnectAsync(ct);
var value = await client.ReadAsync<int>(new("total", "D100", PlcDataType.Int32), ct);
if (value.IsGood) Console.WriteLine(value.Value);
```

## Địa chỉ

Bit dùng coil FC01, kể cả X. Word dùng holding register FC03. Offset PDU tính từ 0. X/Y dùng bát phân, ví dụ X10 là 0x5008. Các chỉ số còn lại dùng thập phân. D100 là **HR100**, D101 chứa word cao của giá trị 32 bit bắt đầu ở D100. Nên chọn chỉ số chẵn cho số 32 bit.

| Vùng | XD3, XD3E | XD5, XD5E | Offset PDU | Quyền của profile |
|---|---|---|---|---|
| M, D | 0..7999 | 0..20479 | 0 | Đọc, ghi |
| X, Y trên CPU | 0..77 | 0..77 | 0x5000, 0x6000 | X chỉ đọc, Y đọc và ghi |
| ID, QD trên CPU | 0..99 | 0..99 | 0x5000, 0x6000 | ID chỉ đọc, QD đọc và ghi |
| S | 0..1023 | 0..7999 | 0x7000 | Đọc, ghi |
| SM, SD | 0..2047 | 0..4095 | 0x9000, 0x7000 | Đọc |
| T, C | 0..575 | 0..4095 | 0xA000, 0xB000 | Đọc |
| TD, CD | 0..575 | 0..4095 | 0x8000, 0x9000 | Đọc |
| HM | 0..959 | 0..6143 | 0xC100 | Đọc, ghi |
| HD | 0..999 | 0..6143 | 0xA080 | Đọc, ghi |
| HSD | 0..499 | 0..1023 | 0xB880 | Đọc |
| FD | 0..5119 | 0..8191 | 0xC4C0 | Đọc |

Module mở rộng 1 bắt đầu ở X10000/Y10000 và ID10000/QD10000, offset 0x5100 cho đầu vào và 0x6100 cho đầu ra. Mỗi module có cửa sổ riêng 64 bit hoặc 100 word. Ví dụ X10100 là 0x5140 còn ID10100 là 0x5164. Tối đa 10 module theo bảng XD3/XD3E và 16 theo bảng XD5/XD5E. Chưa ánh xạ board BD/ED. Không yêu cầu một mảng đi qua hai module.

Chạy `dotnet run --project samples/SamkoonXinjeLoopback -c Release` để thử D100 và M10 trên máy cục bộ. Đối chiếu firmware, I/O đã lắp và chế độ truyền theo [checklist FAT](../driver-roadmap.md) trước khi dùng với PLC. Chỉ ghi vùng thử đã cô lập.
