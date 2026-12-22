# DBI.Drivers.Omron.Fins

Bổ sung tùy chọn cho .NET 8. Tham chiếu DLL Omron hiện hữu và Core. **Đã kiểm thử mô phỏng**. `OmronClient` trong DLL cũ vẫn chỉ kết nối FINS/TCP và đọc số 32 bit qua DM. Dùng client sau cho biến thể mới.

## FINS/UDP

`dotnet run --project samples/OmronLoopback -c Release` dùng peer UDP trên loopback, ghi 0x12345678 và đọc lại trên WR5..6. Test bằng `dotnet test tests/DBI.Drivers.Tests -c Release --filter FullyQualifiedName~FinsUdpTests`.

```csharp
await using var client = new FinsUdpClient(new(new("127.0.0.1", port), DestinationNode: 2, SourceNode: 5));
await client.ConnectAsync(ct);
var tag = new PlcTagRequest("value", "WR5", PlcDataType.UInt32);
var sent = await client.WriteAsync(tag, 0x12345678u, ct);
var value = await client.ReadAsync<uint>(tag, ct);
```

Chỉ unicast local network đến CPU CS/CJ qua CS1W-ETN21 hoặc CJ1W-ETN21, node 1..254 khác nhau, unit 00, port cấu hình (mặc định thiết bị 9600). Cần chế độ trả về đúng cổng nguồn, không áp dụng ETN11-compatible hoặc mapping UDP cố định. Đổi cổng nguồn từng lệnh, kết nối socket tới đúng peer, so SID tăng modulo 256 và route đảo chiều. Bỏ tối đa 16 SID cũ trong cùng hạn. Độ dài tối đa 2.012 byte, đọc 999 word hoặc 1.998 bit, ghi 997 word hoặc 1.994 bit. Gói UDP lớn có thể phân mảnh IP.

## Lệnh bộ nhớ 0101 và 0102

| Ký hiệu thập phân | Word, bit trên wire (hex) | Phạm vi profile |
| --- | --- | --- |
| CIO | B0, 30 | 0..6143 |
| WR / W, HR / H | B1, 31 và B2, 32 | 0..511 |
| AR / A | B3, 33 | 0..447 chỉ đọc, 448..959 đọc ghi, không ghép qua biên |
| DM | 82, 02 | 0..32767 |
| EM0:10 / E0:10 | A0 + bank, 20 + bank | 0..32767, khai báo số bank thực bằng EmBanks, mặc định 0, tối đa 13 |
| TIM / T, CNT / C | 89, 09 | 0..4095, CNT cộng 8000h, chỉ đọc UInt16 PV thô hoặc Bool completion flag |

Chọn đúng dung lượng CPU, phần bộ nhớ được cấu hình và quyền thực tế trước khi truy cập. Dùng `CIO10.13` cho bit 13, 0..15, mỗi bit dùng một byte 00/01. Word truyền big endian, số nhiều word mặc định low word ở địa chỉ thấp để tương thích converter cũ. INT/UINT 16–64, REAL/LREAL, byte[] và chuỗi cố định theo [Core](core.md). Không tự hiểu BCD hoặc đơn vị thời gian. `ReadManyAsync` gộp liền kề, tách theo giới hạn, giữ thứ tự và overlap. Ghi một lệnh duy nhất.

Truyền token cho các lệnh. Thời hạn, retry đọc và traffic theo Core. Khi bị hủy hoặc mất xác nhận sau gửi, kiểm tra `Unknown` và đối soát, không tự phát lại. `NativeCode` giữ end code, ví dụ 1103h ngoài dải, 2101h chỉ đọc. Cờ cảnh báo CPU 0040h có thể đi cùng lệnh thành công nên kết quả ghi chưa rõ và không dùng dữ liệu đọc như Good. Xem [nguồn](../protocol-sources.md) và [FAT](../driver-roadmap.md).

## FINS Host Link trực tiếp

`OmronHostLinkClient` dùng chung bảng trên, mã FA theo W342 §3-5-3. Chỉ CPU kết nối trực tiếp, không relay, không dùng C-mode RD/WD. Unit 00..31 biểu diễn bằng hai chữ số, ResponseWait10Ms 0..15 (một chữ số hex), ICF 00/40, DA2, SA2 và SID bằng 00. FCS là XOR từ @ đến hết data rồi hai ký tự hex và `*\r`. Tối đa 538 byte dữ liệu đọc và 534 byte dữ liệu ghi, tương đương 269/267 word.

```csharp
// openStream trả về một stream duplex mới thuộc quyền sở hữu của session.
var transport = new PlcStreamOptions(openStream) { TransactionTimeout = TimeSpan.FromSeconds(2) };
await using var serial = new OmronHostLinkClient(new(transport, 12));
await serial.ConnectAsync(ct);
var value = await serial.ReadAsync<ushort>(new("d", "DM10", PlcDataType.UInt16), ct);
```

Thiết lập cổng trùng cấu hình PLC và loại bỏ phản hồi trễ trước khi cấp stream mới. Khi ngắt giữa frame, hủy stream cũ. Test truyền qua stream loopback bằng `dotnet test tests/DBI.Drivers.Tests -c Release --filter FullyQualifiedName~OmronHostLink`, không mở COM. Xem factory mẫu trong `OmronHostLinkContract`.
