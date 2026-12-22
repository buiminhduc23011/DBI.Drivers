# Inovance qua Modbus

**Đã kiểm thử mô phỏng** với TCP và stream giả lập. Cài cùng [Modbus.Profiles](modbus.profiles.md), Modbus, Core và dependency tương ứng. Không có DLL Inovance riêng vì chỉ khác ánh xạ, quyền, giới hạn và thứ tự word. [Bảng nguồn](../protocol-sources.md#inovance) ghi chi tiết các phiên bản tài liệu.

## Ví dụ

`dotnet run --project samples/InovanceLoopback -c Release` tạo Modbus TCP server cục bộ với store giả. Ví dụ dùng `DBI.Drivers.Core` và `DBI.Drivers.Modbus.Profiles`, với cổng từ server và token của ứng dụng.

```csharp
var model = new InovanceModbusProfile(InovanceModel.H5U);
await using var client = new ModbusTcpClient(new("127.0.0.1", port), 1, model);
await client.ConnectAsync(ct);
var tag = new PlcTagRequest("total", "D100", PlcDataType.Int32);
var result = await client.WriteAsync(tag, -123456, ct);
if (result.IsSuccess)
{
    var batch = await client.ReadManyAsync([tag, new("out", "Y10", PlcDataType.Bool)], ct);
    Console.WriteLine(batch.Results[0].GetValueOrThrow());
}
```

## Chọn profile

| Model tham chiếu | Địa chỉ bit FC01, ghi FC05/15 nếu cho phép | Word FC03, ghi FC06/16 nếu cho phép |
|---|---|---|
| H3U, ví dụ H3U-3232MT | M0..7679, M8000..8511, SM0..1023 +2400h, S0..4095 +E000h, X/Y0..377 +F800h/FC00h, T0..511 +F000h, C0..255 +F400h | D0..8511, SD0..1023 +2400h, R0..32767 +3000h, T0..511 +F000h, C0..199 +F400h, C200..255 từ F700h |
| H5U, ví dụ H5U-1614MTD-A8S | M0..7999, B0..32767 +3000h, S0..4095 +E000h, X/Y0..1777 +F800h/FC00h | D0..7999, R0..32767 +3000h |
| AM600-CPU1608TP, AM610-CPU1608TP | %QX0.0..1023.7, số byte × 8 + bit | %MW0..65535 |

- X/Y dùng bát phân, các vùng khác thập phân. Đọc X bằng FC01, cấm ghi. T/C, SM, SD, M/D từ 8000 trên H3U chỉ đọc. C205..208 đọc 4 Int32 hoặc UInt32 từ F70Ah, tương ứng 8 thanh ghi. H3U và H5U mặc định word thấp trước. AM dùng `new InovanceModbusProfile(InovanceModel.Am600Cpu1608Tp, WordOrder.HighFirst)` nếu chương trình lưu word cao trước. Chọn đúng thứ tự theo cấu hình thực. Không bật lệnh HMI riêng cho SM/SD trên AM. Không gộp bit chung với word.
- TCP và RTU cho cả ba nhóm. H3U và H5U có lựa chọn ASCII nếu cổng được cấu hình hỗ trợ. AM chỉ cho unit 1..247 và TCP/RTU. Với H3U giới hạn chung bảo thủ đọc/ghi 255 bit hoặc 123/120 word. H5U dùng trần PDU Modbus. AM giảm giới hạn ghi về 120 word. Kiểu dữ liệu, cách cấp stream serial và `CancellationToken` theo [adapter](modbus.profiles.md). Không tự chia ghi. Kiểm tra `Outcome`, đối soát khi `Unknown`, xem `NativeCode` cho exception Modbus, ví dụ 02.
- Chạy `dotnet test tests/DBI.Drivers.Tests -c Release --filter FullyQualifiedName~Inovance`. Cần FAT trên đúng CPU, xác nhận firmware hỗ trợ server, chế độ truyền, tốc độ, vị trí I/O đã cấp và quyền ghi. Không dùng ví dụ ghi output trên máy thật.
