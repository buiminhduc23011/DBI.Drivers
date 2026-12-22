# Panasonic MEWTOCOL-COM

**Đã kiểm thử mô phỏng** bằng các vector ASCII và stream giả lập. Cần `DBI.Drivers.Panasonic.dll`, `DBI.Drivers.Core.dll` và .NET 8. Xem [manual theo CPU](../protocol-sources.md#panasonic).

## Bắt đầu

`dotnet run --project samples/PanasonicLoopback -c Release` tạo peer TCP tại loopback với cổng động. Dùng `DBI.Drivers.Core` và `DBI.Drivers.Panasonic`. Biến `port` lấy từ peer, `ct` do ứng dụng cung cấp.

```csharp
var connection = new PlcConnectionOptions("127.0.0.1", port);
await using var client = new MewtocolClient(
    new(connection, PanasonicCpu.Fp7Cps3Re, 1, WordOrder.LowFirst));
await client.ConnectAsync(ct);
var count = new PlcTagRequest("count", "DT100", PlcDataType.UInt32);
var write = await client.WriteAsync(count, 0x12345678u, ct);
if (write.IsSuccess)
{
    var read = await client.ReadManyAsync([count, new("hi", "DT101", PlcDataType.UInt16),
        new("edge", "RF", PlcDataType.Bool, 2)], ct);
    Console.WriteLine(read.Results[0].GetValueOrThrow());
}
```

Trên FP0R và FP-X dùng `PlcStreamOptions` với factory trả về một stream serial mới cho mỗi phiên. Cần mở đúng tốc độ, parity, bit dừng, chế độ MEWTOCOL-COM slave và trạm 01..99. Chỉ hỗ trợ chế độ CPU thông thường. FP7 có thể dùng stream hoặc LAN tích hợp TCP (server ở trạm 01, cổng theo cấu hình của ứng dụng). Không tự mở cổng, tự đổi giao thức, sử dụng trạm toàn cục hay cập nhật cấu hình PLC.

| CPU | DT tối đa trong profile | LD tối đa | Số word X/Y, R, L |
|---|---|---|---|
| FP0R C14, C32 | 12312, 32762 | 255 | 110, 256, 128 |
| FP-X C14, C30 | 12284, 32764 | 255 | 110, 256, 128 |
| FP7 CPS3RE, CPS4RE | 89999, 65535 | 16383 | 512, 2048, 1024 |

- RD/WD cho DT và LD thập phân, RCC/WCC cho WX, WY, WR, WL thập phân. Không ghi X/WX. Vị trí I/O dùng được còn tùy phân bổ thực. RCS/WCS cho một bit, RCP/WCP cho 2..8 bit X, Y, R, L. Ví dụ `X1F` là word 1 bit 15, `RF` kế tiếp là `R10`. Ba chữ số word giới hạn bit đơn ở 999F trên FP7. Chỉ ghi các điểm được nêu. Chưa hỗ trợ timer, counter, vùng đặc biệt, MEWTOCOL7-COM hoặc DAT.
- Dữ liệu hex trong word gửi byte thấp trước. Cấu hình thứ tự word theo dữ liệu. Các kiểu Bool, số nguyên 16/32/64, Float32/64, mảng và chuỗi/bytes độ dài chẵn dùng [Core](core.md). Mặc định header % trong 118 ký tự, đọc tối đa 27 word và ghi 24. `Header = MewtocolHeader.Extended` dùng dấu < trong 2048 ký tự, đọc tối đa 509, ghi 507. Trần dùng chung cả vùng dữ liệu và word relay. Chia đọc theo vùng liền kề, không gửi nhiều khung cho một lệnh ghi.
- BCC XOR bắt buộc, kết thúc CR. Kiểm tra station, mã phản hồi, chiều dài. Lỗi `!65` trả mã gốc 65h, giữ kết nối. Timeout hoặc hủy sau khi gửi ghi có thể trả `Unknown`, cần đối soát trước lần ghi sau. Phiên lỗi bị đóng, chỉ tái kết nối với stream sạch. Giới hạn kết nối và giao dịch qua options. Chưa xác nhận thiết bị, timing và firmware.
- Chạy `dotnet test tests/DBI.Drivers.Tests -c Release --filter FullyQualifiedName~Mewtocol`.
