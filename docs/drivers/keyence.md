# KEYENCE KV · Host Link và MC

`DBI.Drivers.Keyence.dll` phụ thuộc Core và McProtocol. Chạy `dotnet run --project samples/KeyenceLoopback -c Release` để ghi rồi đọc hai DM trên peer loopback hoặc `dotnet test tests/DBI.Drivers.Tests -c Release --filter FullyQualifiedName~Keyence`.

## Host Link TCP

Đã kiểm thử mô phỏng. [Nguồn và giới hạn bằng chứng](../protocol-sources.md). Chọn đúng model, không tự chuyển sang MC. Dùng port từ cấu hình module, ví dụ này dùng port động của peer.

```csharp
await using var kv = new KeyenceHostLinkClient(KeyenceModel.Kv8000BuiltIn, new("127.0.0.1", port));
await kv.ConnectAsync(ct);
var write = await kv.WriteAsync(new("pair", "DM10", PlcDataType.UInt16, 2),
    new ushort[] { 3, 4 }, ct);
if (!write.IsSuccess) throw new IOException(write.Outcome.ToString());
var batch = await kv.ReadManyAsync([new("a", "DM10", PlcDataType.UInt16),
    new("b", "DM11", PlcDataType.UInt16)], ct);
```

| Profile | Module | R | MR | LR | CR |
| --- | --- | ---: | ---: | ---: | ---: |
| Kv3000Le20V | KV-3000 + KV-LE20V | 99915 | 99915 | 99915 | 3915 |
| Kv5000BuiltIn | KV-5000 Ethernet CPU | 99915 | 99915 | 99915 | 3915 |
| Kv7500BuiltIn | KV-7500 Ethernet CPU | 99915 | 399915 | 99915 | 7915 |
| Kv8000BuiltIn | KV-8000 Ethernet CPU | 199915 | 399915 | 99915 | 7915 |

Các cột là địa chỉ relay lớn nhất trong profile, bắt đầu từ 0. KV-7500 giới hạn R theo CPU function ≤ 2.2 cho đến khi xác nhận phiên bản cao hơn. Với KV-7000 mới kiểm tra cấu hình KV-7500. Không dùng bảng này cho KV-7300 hoặc các module mở rộng khác.

- DM và EM từ 0 đến 65534, FM bank hiện thời 0 đến 32767. Word 16 bit thập phân, đọc ghi. Không đổi bank. Chỉ định WordOrder rõ ràng cho số nhiều word và ByteOrder cho byte/chuỗi. Không suy diễn từ kiểu tag.
- Relay dùng Bool. Hai chữ số cuối chỉ bit 00–15. `MR00115` và `MR1.15` chỉ cùng điểm 31, tiếp theo là `MR200`. Từ chối `MR116`, `MR1.16`, `DM10.0`, số âm, thiếu prefix và alias không xác định. MR và LR cho phép ghi. R dùng chung với I/O và CR chứa relay hệ thống nên client chỉ đọc.
- ASCII RD/WR cho một điểm và RDS/WRS cho nhiều điểm. Không dùng ST/RS ép trạng thái. Request kết thúc CR, response CRLF. Dùng `.U` 5 chữ số mỗi word, bit 0/1. Giới hạn phần mềm mặc định 16 điểm, cho chọn 1–32, hạ tiếp nếu module cần. Giới hạn này không đại diện cực đại hãng. Không tự tách ghi. Đọc lỗi `En` giữ số n ở NativeCode, ví dụ E0 địa chỉ, E1 lệnh. Ghi mất phản hồi trả Unknown. Xem [cách hủy và phục hồi](core.md).

## MC 3E binary TCP

`KeyenceMcClient` dùng `McProtocolClient` với danh sách `KeyenceMcWindow` do bên tích hợp xác nhận cho từng vùng. Mỗi vùng chỉ nhận một khoảng liên tục, tính theo số word hoặc bit tuyến tính. Đối chiếu cả code, điểm đầu, độ dài, quyền ghi và giới hạn riêng trong `McOptions`. Mặc định chỉ đọc. Từ chối thiếu bảng, vùng chồng trên cùng mã, khoảng không được khai báo hoặc địa chỉ vượt biên. Không suy DM = D. Không fallback khi ghi lỗi.

Đã kiểm thử mô phỏng **chỉ với bảng nhân tạo** trong `KeyenceMcContract`. Bảng MC mặc định cho từng model **bị chặn** do thiếu tài liệu module xác nhận mã MC, offset, số điểm và quyền. Không dùng vector giả để cấu hình thiết bị.
