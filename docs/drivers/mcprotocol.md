# McProtocol · giao tiếp MC cấp thấp

Dùng `DBI.Drivers.McProtocol.dll` cùng `DBI.Drivers.Core.dll`. Khởi tạo bằng host loopback và port động do simulator cung cấp.

```csharp
using DBI.Drivers.McProtocol;

static async Task ReadDemo(int port, CancellationToken ct)
{
    await using var mc = new McProtocolClient(new(new("127.0.0.1", port)));
    await mc.ConnectAsync(ct);
    var words = await mc.ReadAsync(new(0xA8, 100), false, 2, ct);
    await mc.WriteAsync(new(0x90, 100), true, [1, 0, 1], ct);
}
```

3E binary TCP mặc định route 00/FF/03FF/00, timer 0. `McOptions` cấu hình route và timer 250 ms theo module. Giới hạn mặc định của CPU FX5U tích hợp là 960 word, 3584 bit, 192 điểm 0403. Cấu hình giảm bằng `McLimits`. Kiểm tra profile trước khi chọn thông số khác. Header 3E không chứa serial. Mỗi lần chỉ gửi một yêu cầu. Dữ liệu word little-endian, hai bit trong một byte theo nibble cao trước, nibble đệm bằng 0.

- `McDevice` dùng code byte và số thiết bị 24 bit đã chuyển radix. Cấp này không biết dự án PLC cấp phát vùng nào. Dùng [Mitsubishi](mitsubishi.md) cho kiểm tra địa chỉ theo CPU.
- 0401/1401 đọc/ghi một block. `ReadRandomAsync` (0403) nhận hai danh sách word/double word và trả riêng hai mảng, không tự sắp lại thứ tự. Không tự ghép theo khoảng trống.
- `PlcException.Error.NativeCode` giữ end code. Chấp nhận lỗi chỉ có end code hoặc kèm đủ route và lệnh tương ứng. Sai cấu trúc làm mất phiên. `WriteMayHaveExecuted` yêu cầu đối soát thủ công. [Hạn, hủy và chẩn đoán](core.md).
- Chạy `dotnet test tests/DBI.Drivers.Tests -c Release --filter FullyQualifiedName~McProtocolTests`. Vector xem [nguồn](../protocol-sources.md). Đã kiểm thử mô phỏng, chưa chạy phần cứng.


`McFrame.Binary1E` ch?n codec ri?ng cho [FX3U-ENET-ADP](mitsubishi.md). Device code l? k? t? ASCII D/R/X/Y/M d?ng byte, m? th?p 20H ???c th?m tr?n wire. S? ?i?m v? l?nh ph? thu?c ??n v?. 1E ki?m subheader 80H?83H, completion code v? detail. 1E kh?ng mang length ho?c serial.


`McFrame.Binary4E` th?m serial 16 bit t?ng theo giao d?ch v? ki?m tra 2 byte d? ph?ng. V?n gi?i h?n m?t request ?ang ch?. `McFrame.Ascii3EOctal` d?ng ASCII hex vi?t hoa, ??a ch? 6 ch? s? v? X/Y b?t ph?n. `McTransport.Udp` ch? d?ng v?i 3E binary, stream inject ph?i tr? m?t datagram trong m?t l?n ??c. Xem [ma tr?n c?u h?nh](mitsubishi.md).
