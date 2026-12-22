# LS ELECTRIC XGT dedicated

**Đã kiểm thử mô phỏng** với .NET 8, `DBI.Drivers.LS.dll` và `DBI.Drivers.Core.dll`. Chưa xác minh firmware hoặc phần cứng. [Căn cứ và sai khác giữa manual](../protocol-sources.md#ls-electric).

## FEnet TCP

Chạy `dotnet run --project samples/LsLoopback -c Release`. Peer tại loopback cấp cổng động, lưu 4 byte và kiểm tra yêu cầu. Ví dụ dùng `using DBI.Drivers.Core` và `using DBI.Drivers.LS`, với `port` của peer và `ct` từ caller.

```csharp
await using var client = new FEnetClient(new(
    new("127.0.0.1", port), LsCpu.XgkCpuH, WordOrder.LowFirst));
await client.ConnectAsync(ct);
var tag = new PlcTagRequest("qty", "D100", PlcDataType.UInt32);
var written = await client.WriteAsync(tag, 0x12345678u, ct);
if (!written.IsSuccess) throw new InvalidDataException(written.Outcome.ToString());
var batch = await client.ReadManyAsync([tag, new("hi", "D101", PlcDataType.UInt16)], ct);
Console.WriteLine(batch.Results[0].GetValueOrThrow());
```

XGT server dùng TCP 2004 theo manual. Chọn `CpuEncoding` đúng với module, mặc định `CpuFamily` theo bảng v3.2. Riêng XBL-EMTA v1.2 có thể chọn `XblEmtaV12` để dùng A0 cho XGB. Chọn `Checksum` là `HeaderSum` mặc định hoặc `ReservedZero` khi header dùng byte dự trữ bằng 0. Client so sánh cả chiều về, không thử lại bằng biến thể khác. `ExpectedModuleLocation` tùy chọn, nibble cao là base, thấp là slot. `InitialInvokeId` mặc định 0 rồi tăng theo yêu cầu, quay về 0 sau 65535. `LastPlcInfo` là hai byte thô ở lần thành công gần nhất, có thể đã cũ nếu mất liên lạc.

| Profile | Module FEnet tham chiếu | Ký hiệu thập phân và biên theo word |
|---|---|---|
| XGK-CPUH / CPUS (A0) | XGL-EFMTB | D0..32767 / 0..19999, M/P/K/F0..2047 |
| XGI-CPUH (A4) | XGL-EFMTB | %MW0..131071, %RW0..32767, %WW0..65535, %IW và %QW từ 0.0.0 tới 127.15.3 |
| XGB XBC-DxxxH (B0) | XBL-EMTA | D0..10239, M/P/F0..1023, K0..4095 |
| XGB XEC-DxxxH (B4) | XBL-EMTA | %MW0..8191, %WW0..10239, %IW và %QW từ 0.0.0 tới 15.15.3 |

- Trên XGK và XBC, `D100` viết gọn cho `%DW100`, `M0` là word. Trên XGI và XEC phải dùng cú pháp có %. Địa chỉ I/O là rack.slot.word, không gộp qua slot. F và I chỉ cho đọc. Kiểm tra phân bổ P và quyền ghi thực tế trước FAT.
- Truy cập Bool dùng bit tuyến tính như `%MX2764` cho bit 12 của M172. Chỉ mở X với M/P/K/F theo vùng của model. Không ghi theo kiểu đọc sửa word. Hỗ trợ số nguyên 16/32/64 có dấu và không dấu, Float32/64, mảng, chuỗi và bytes chẵn theo [Core](core.md). Word nhị phân little endian, thứ tự nhiều word do người gọi khai báo.
- 54/55 đọc, 58/59 ghi. Tới 16 biến cùng kiểu bit hoặc word, cơ chế liên tục 14h dùng byte cho M/P/D/K/F. `ReadBytesAsync("%DB201", 3, ct)` hoặc `WriteBytesAsync` dùng offset byte, có thể lệch word. Tối đa 1400 byte trên XGT, chọn 224 byte cho XBL-EMTA để chừa chỗ trong body 256 byte. Tự chia **đọc** theo trần và vùng, không ghép xuyên lỗ, không chia ghi.
- Một request đang chờ. Có thể hủy bằng token. NAK hợp lệ giữ kết nối và trả mã thấp của lỗi, ví dụ 04h. Header sai hoặc frame cụt làm đóng phiên. Kiểm tra `IsGood`, `Outcome` hoặc `PlcException.WriteMayHaveExecuted` cho API byte. Nếu `Unknown` hãy đối soát, không tự gửi lại. Chưa triển khai UDP, timer hay counter đặc thù.

Kiểm tra bằng `dotnet test tests/DBI.Drivers.Tests -c Release --filter FullyQualifiedName~FEnet`.

## Cnet serial

`dotnet run --project samples/CnetLoopback -c Release` dùng stream giả lập, station 01, ghi M230 = 255 rồi đọc lại. Profile XGL-C22B/C42B theo manual XGT và cổng Cnet XGB H tích hợp hoặc XBL-C21A/C41A theo manual XGB. Trước khi dùng cần chọn XGT server, xác nhận station 0..31, loại cổng, tốc độ, khung ký tự và khả năng hủy của stream. Cấu hình `PlcStreamOptions` nhận factory trả về stream mới thuộc sở hữu client mỗi lần mở. Không tái sử dụng stream cũ sau lỗi, bảo đảm sạch dữ liệu trễ trước khi cấp lại cổng.

```csharp
await using var client = new CnetClient(new(transport,
    LsCpu.XgbXbcH, WordOrder.LowFirst, Station: 1));
await client.ConnectAsync(ct);
var tag = new PlcTagRequest("value", "M230", PlcDataType.UInt16);
var result = await client.WriteAsync(tag, (ushort)255, ct);
if (result.IsSuccess) Console.WriteLine((await client.ReadAsync<ushort>(tag, ct)).GetValueOrThrow());
```

- Chữ thường r/w kèm BCC cộng từ đầu tới hết EOT hoặc ETX, chữ hoa R/W nếu đặt `UseBcc = false`. Địa chỉ theo bảng trên, riêng D tối đa 19999 với XGK. Bit M/P/K/F trên XGK, XBC chỉ mở vị trí 0..9 do chưa đủ bằng chứng cách ghi hậu tố bit cao. XGI và XEC dùng %MX theo đơn vị bit. Dữ liệu word dạng bốn ký tự hex theo giá trị số. Không bật monitor tự động.
- SS cho bit và word riêng, SB cho nhiều word liền. ACK SB mặc định có 01 trước số byte theo XGB tr. 7-11 và bảng XGT tr. 7-13. Chọn `BlockReply = CnetBlockReply.ByteCountOnly` nếu thiết bị theo ví dụ XGT tr. 7-14. SS tối đa 16 biến, SB đọc 60 word, ghi 57 word để khung không vượt 256 byte. Batch, hủy và xử lý `Unknown` giống FEnet. NAK giữ mã 4 ký tự hex, ví dụ 0011h. Sai BCC, trạm hoặc độ dài đóng phiên.
- Chạy `dotnet test tests/DBI.Drivers.Tests -c Release --filter FullyQualifiedName~Cnet`. Chưa đo timing trên cổng thật.
