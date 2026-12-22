# Mitsubishi · FX5U

**Đã kiểm thử mô phỏng** trên đường trực tiếp tới CPU FX5U có cổng Ethernet tích hợp, SLMP tương thích MC 3E binary TCP. Firmware chưa xác minh. Cần cấu hình cổng và giới hạn cấp phát thực tế trước FAT. Không suy rộng sang FX5-ENET.

## Chạy không cần PLC

```powershell
dotnet run --project samples/Fx5uLoopback -c Release
dotnet test tests/DBI.Drivers.Tests -c Release --filter FullyQualifiedName~Fx5u
```

[Simulator độc lập](../../samples/Fx5uLoopback/Fx5uSimulator.cs) chỉ nghe loopback tại port động, lưu D và M. [Chương trình đầy đủ](../../samples/Fx5uLoopback/Program.cs) dùng các DLL Mitsubishi, McProtocol và Core. Ví dụ rút gọn, với `port` của simulator và `ct` của caller.

```csharp
using DBI.Drivers.Core;
using DBI.Drivers.Mitsubishi;

await using var plc = new MitsubishiClient(new(new("127.0.0.1", port)));
await plc.ConnectAsync(ct);
var tag = new PlcTagRequest("counter", "D100", PlcDataType.UInt32);
var batch = await plc.ReadManyAsync([tag, new("relay", "M100", PlcDataType.Bool)], ct);
var previous = batch.Results[0].GetValueOrThrow();
var write = await plc.WriteAsync(tag, 123u, ct);
if (write.Outcome == PlcWriteOutcome.Unknown)
    throw new IOException("Cần đối soát giá trị trước khi thao tác tiếp.");
if (!write.IsSuccess) throw new PlcException(write.Error!);
var current = (await plc.ReadAsync<uint>(tag, ct)).GetValueOrThrow();
```

## Profile FX5U

| Vùng | Hệ số và giới hạn gồm hai đầu | Đơn vị gốc | Quyền của client |
| --- | --- | --- | --- |
| D | 10, 0–7999 | word | đọc, ghi |
| M, L | 10, 0–32767 | bit | đọc, ghi |
| X | 16, 0–3FF | bit | chỉ đọc |
| Y | 16, 0–3FF | bit | đọc, ghi |
| B | 16, 0–7FFF | bit | đọc, ghi |
| W | 16, 0–7FFF | word | đọc, ghi |
| R | 10, 0–32767 | word | đọc, ghi |
| ZR | ngoài bảng tương thích FX5 | — | từ chối |

Địa chỉ X/Y ở đây theo [SLMP binary](../protocol-sources.md), ví dụ `X10` là điểm thứ 16 tính từ 0. Không nhập trực tiếp ký hiệu bát phân của phần mềm lập trình. Dùng `DeviceSizes` để hạ số **điểm** khả dụng, 0 để khóa vùng. Giới hạn bảng là mức tối đa có thể khai báo, không phải cam kết CPU đã cấp phát đủ. Quyền X chỉ đọc là chính sách bảo vệ của driver.

Bool trên vùng bit dùng 0401/1401 subcommand 0001. Kiểu word trên vùng bit dùng subcommand 0000, mỗi word lấy 16 điểm tính từ địa chỉ khai báo. Ghi word thay toàn bộ 16 bit, không tự ghép với trạng thái cũ. `D100.0` bị từ chối. Mặc định little-endian, word thấp trước. Xem [kiểu, Count, giới hạn và chất lượng](core.md).

- Giới hạn một lệnh là 960 word hoặc 3584 bit. Tách đọc khi cần, ghép kết quả theo thứ tự ban đầu. Tag bao trùm phần lỗi trả Bad. Không đọc xuyên khoảng trống, không tự tách lệnh ghi. [0403 cấp thấp](mcprotocol.md) là API riêng.
- Hạn CPU trên frame bằng 0 theo manual tr. 27. Hạn giao dịch cục bộ vẫn hoạt động. `ReadRetries` mặc định 0. Sai frame, EOF hoặc hủy giữa frame làm đóng phiên. Kết nối lại bằng `ConnectAsync`. Ví dụ end code `C051` được giữ ở `Error.NativeCode`, phản hồi hợp lệ không làm hỏng phiên.
- Bằng chứng gồm test `Fx5uContract`, `Fx5uTests` và `McProtocolTests`. Không có dữ liệu thiết bị thật.
