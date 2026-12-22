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

## FX3U + FX3U-ENET-ADP

**Đã kiểm thử mô phỏng** với MC A-compatible binary 1E TCP. Chọn `new MitsubishiOptions(new("127.0.0.1", port)) { Model = MitsubishiModel.Fx3UEnetAdp }` với peer 1E, xem `Fx3uContract` và `Fx3uTests`. Dùng cùng API đọc/ghi và hủy bên trên. Không áp dụng cho FX3U có module khác.

| Vùng | Cú pháp | Truy cập |
| --- | --- | --- |
| X, Y | 000–377 bát phân | bit hoặc word từ đầu nhóm 16 điểm, X chỉ đọc |
| M | 0–7679 thập phân | bit hoặc word căn 16, đọc ghi |
| D, R | 0–7999 và 0–32767 thập phân | word đọc ghi |
| B, W, L, ZR | từ chối | chưa có trong profile này |

Lệnh 00/02 đọc tối đa 256 bit (đếm 00) và ghi 160 bit. 01/03 cho phép đọc 32 word, ghi 10 word trên relay, đọc/ghi 64 word trên D/R. Timer 10 × 250 ms. Mã 5B có hai byte bổ sung, giữ gộp mã phụ như 0x5B12. Không kích hoạt 0403, remote control hay vùng đặc biệt. Chạy `dotnet test tests/DBI.Drivers.Tests -c Release --filter FullyQualifiedName~Fx3u`.

## Các CPU module rời

Dùng `Model` trong bảng và `Frame = McFrame.Binary3E` hoặc `McFrame.Binary4E`. Cổng TCP trên module rời, route trực tiếp và timer 10. Chọn 3E mặc định. Các cột là **số điểm** tính từ 0 theo [bảng hãng](../protocol-sources.md). R block hiện tại, ZR theo địa chỉ tuyến tính hệ 16. Mã X/Y/B/W dùng hệ 16, D/M/L/R hệ 10. Đơn vị và quyền như FX5U, ZR là word đọc ghi khi được cấp phát.

| Model | CPU và module | X/Y | M | D | B/L/W | R | ZR |
| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Q03UdvCpuQj71E71 | Q03UDVCPU + QJ71E71-100 | 8192 | 9216 | 13312 | 8192 | 32768 | 98304 |
| L02CpuLj71E71 | L02CPU + LJ71E71-100 | 8192 | 8192 | 12288 | 8192 | 32768 | 65536 |
| R04CpuRj71En71 | R04CPU + RJ71EN71 | 12288 | 12288 | 18432 | 8192 | 0 | 0 |

Đã kiểm thử mô phỏng 0401/1401 với `ModularMcTests`. 4E kiểm cả serial và dự phòng. Hạn mặc định thận trọng 960 word, 3584 bit. Dùng cấu hình thu hẹp khi cần. Chưa triển khai extension, địa chỉ dài hoặc tự đổi block. Phạm vi hiện tại không gồm cổng built-in của các CPU này.

## Hai cấu hình FX5U khác

- `Frame = McFrame.Ascii3EOctal` trên TCP. Chọn ASCII X/Y OCT trên CPU, X/Y nhập bát phân, tối đa 1777. Các vùng còn lại cùng radix như bảng FX5U. Giới hạn thực tế tối đa 480 word, 1792 bit với 0401/1401. Không tự đổi sang chế độ X/Y HEX (cần firmware từ 1.040 theo phụ lục 4 của SLMP).
- `Transport = McTransport.Udp` trên binary 3E, 0401/1401. UDP không có bắt tay. Dùng cổng nguồn tạm mới khi gửi yêu cầu kế tiếp. Socket UDP connected lọc peer, chỉ nhận đúng một datagram đủ kích thước. Không sử dụng nếu NAT hoặc peer yêu cầu cố định cổng nguồn. 3E thiếu serial nên không bảo đảm chống phản hồi cũ khi mạng hoặc OS tái sử dụng cùng cặp cổng sau này.

Cả hai đã kiểm thử mô phỏng bằng `Fx5uAsciiContract` và `McTransportTests`. Không tự đổi frame/transport khi có lỗi.
