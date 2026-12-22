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

**?? ki?m th? m? ph?ng** v?i MC A-compatible binary 1E TCP. Ch?n `new MitsubishiOptions(new("127.0.0.1", port)) { Model = MitsubishiModel.Fx3UEnetAdp }` v?i peer 1E, xem `Fx3uContract` v? `Fx3uTests`. D?ng c?ng API ??c/ghi v? h?y b?n tr?n. Kh?ng ch?n c?u h?nh n?y cho FX3U c? module kh?c.

| V?ng | C? ph?p | Truy c?p |
| --- | --- | --- |
| X, Y | 000?377 b?t ph?n | bit ho?c word t? ??u nh?m 16 ?i?m, X ch? ??c |
| M | 0?7679 th?p ph?n | bit ho?c word c?n 16, ??c ghi |
| D, R | 0?7999 v? 0?32767 th?p ph?n | word ??c ghi |
| B, W, L, ZR | t? ch?i | ch?a c? trong profile n?y |

L?nh 00/02 ??c t?i ?a 256 bit (??m 00) v? ghi 160 bit. 01/03 cho ph?p ??c 32 word, ghi 10 word tr?n relay, ??c/ghi 64 word tr?n D/R. Timer 10 ? 250 ms. M? 5B c? hai byte b? sung, gi? g?p m? ph? nh? 0x5B12. Kh?ng k?ch ho?t 0403, remote control hay v?ng ??c bi?t. Ki?m tra b?ng `dotnet test tests/DBI.Drivers.Tests -c Release --filter FullyQualifiedName~Fx3u`.


## C?c CPU module r?i

D?ng `Model` trong b?ng v? `Frame = McFrame.Binary3E` ho?c `McFrame.Binary4E`. C?ng TCP tr?n module r?i, route tr?c ti?p v? timer 10. Ch?n 3E m?c ??nh. C?c c?t l? **s? ?i?m** t?nh t? 0 theo [b?ng h?ng](../protocol-sources.md). R block hi?n t?i, ZR theo ??a ch? tuy?n t?nh h? 16. M? X/Y/B/W d?ng h? 16, D/M/L/R h? 10. ??n v? v? quy?n nh? FX5U, ZR l? word ??c ghi khi ???c c?p ph?t.

| Model | CPU v? module | X/Y | M | D | B/L/W | R | ZR |
| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Q03UdvCpuQj71E71 | Q03UDVCPU + QJ71E71-100 | 8192 | 9216 | 13312 | 8192 | 32768 | 98304 |
| L02CpuLj71E71 | L02CPU + LJ71E71-100 | 8192 | 8192 | 12288 | 8192 | 32768 | 65536 |
| R04CpuRj71En71 | R04CPU + RJ71EN71 | 12288 | 12288 | 18432 | 8192 | 0 | 0 |

?? ki?m th? m? ph?ng 0401/1401 v?i `ModularMcTests`. 4E ki?m c? serial v? d? ph?ng. H?n m?c ??nh th?n tr?ng 960 word, 3584 bit. D?ng c?u h?nh thu h?p khi c?n. Ch?a tri?n khai extension, ??a ch? d?i ho?c t? ??i block, kh?ng coi c?ng built-in l? module r?i.


## Hai c?u h?nh FX5U kh?c

- `Frame = McFrame.Ascii3EOctal` tr?n TCP. Ch?n ASCII X/Y OCT tr?n CPU, X/Y nh?p b?t ph?n, t?i ?a 1777. C?c v?ng c?n l?i c?ng radix nh? b?ng FX5U. Gi?i h?n th?c t? t?i ?a 480 word, 1792 bit v?i 0401/1401. Kh?ng t? ??i sang ch? ?? X/Y HEX (c?n firmware t? 1.040 theo ph? l?c 4 c?a SLMP).
- `Transport = McTransport.Udp` tr?n binary 3E, 0401/1401. UDP kh?ng c? b?t tay. S? d?ng c?ng ngu?n t?m m?i khi g?i y?u c?u k? ti?p, peer ph?i cho ph?p. Socket UDP connected l?c peer, ch? nh?n ??ng m?t datagram ?? k?ch th??c. Kh?ng s? d?ng n?u NAT ho?c c?u h?nh b?n kia y?u c?u c? ??nh c?ng ngu?n. Kh?ng c? serial tr?n 3E n?n v?n kh?ng th? b?o ??m ch?ng ph?n h?i c? n?u m?ng ho?c OS t?i s? d?ng l?i c?ng c?p c?ng sau n?y.

C? hai ?? ki?m th? m? ph?ng b?ng `Fx5uAsciiContract` v? `McTransportTests`. Kh?ng t? ??i frame/transport khi c? l?i.
