# Samkoon qua Modbus

**Đã kiểm thử mô phỏng**. Dùng `DBI.Drivers.Modbus.Profiles` cùng Core và Modbus. Xem [adapter và cách cấp stream](modbus.profiles.md), [nguồn kỹ thuật](../protocol-sources.md#samkoon) và [ví dụ TCP](../../samples/SamkoonXinjeLoopback).

| CPU | SamkoonModel | Kết nối | X và Y bát phân |
|---|---|---|---|
| FGs-16MR, FGs-16MT | FGs16MR, FGs16MT | RTU | 0..77 |
| FGs-32MT | FGs32MT | RTU | 0..177 |
| FAs-32MT-AC-E | FAs32MtAcE | RTU, TCP | 0..177 |

Chọn chế độ slave/server, trạm 1..127. Ví dụ đọc X10 qua RTU giả định ứng dụng đã cấp hàm mở stream, cấu hình 9600 baud khớp PLC và cấp token hủy.

```csharp
var profile = new SamkoonModbusProfile(SamkoonModel.FGs16MT);
await using var client = new ModbusSerialClient(new PlcStreamOptions(openCleanStream),
    1, profile, ModbusSerialMode.Rtu, 9600);
await client.ConnectAsync(ct);
var input = await client.ReadAsync<bool>(new("input", "X10", PlcDataType.Bool), ct);
if (input.IsGood) Console.WriteLine(input.Value);
```

## Địa chỉ

Cột offset dùng số thập phân tính từ 0. Cộng chỉ số đã đổi sang thập phân, ví dụ Y10 là coil 10008. X/Y dùng bát phân, các vùng còn lại dùng thập phân. D100 là **HR40100**. Gửi trực tiếp offset này trên đường truyền.

| Vùng | Bảng | Offset | Quyền của profile |
|---|---|---:|---|
| X | Discrete input, FC02 | 0 | Đọc |
| Y | Coil | 10000 | Đọc, ghi |
| M0..8191 | Coil | 30000 | Từ 8000 chỉ đọc |
| S0..999 | Coil | 50000 | Đọc, ghi |
| C0..255, T0..255 | Coil | 60512, 60768 | Đọc |
| AI0..31, AO0..31 | Holding register | 20000, 20512 | AI chỉ đọc, AO đọc và ghi |
| D0..8191 | Holding register | 40000 | Từ 8000 chỉ đọc |
| CV0..199, TV0..255 | Holding register | 60000, 60256 | Đọc |
| CV200..255 | Holding register | 61024 + 2 × (n − 200) | Đọc Int32 hoặc UInt32 |

Không đọc hoặc ghi xuyên ranh giới 7999/8000 của M, D hay 199/200 của CV. CV201 bắt đầu ở HR61026. Word thấp đứng trước theo ví dụ CV200 của hãng. Profile mặc định dùng cùng thứ tự cho D, cần xác nhận bằng giá trị đã biết hoặc chỉ định `WordOrder` trên tag. Chưa ánh xạ EX, EY, EAI, EAO.

Chạy `dotnet run --project samples/SamkoonXinjeLoopback -c Release` để thử D100 và M10 trên máy cục bộ. Trước khi dùng trên thiết bị, đối chiếu firmware, cổng, Unit ID, I/O thực và giới hạn khung theo [checklist FAT](../driver-roadmap.md). Chỉ ghi vùng thử đã cô lập.
