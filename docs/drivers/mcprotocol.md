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

`McFrame.Binary1E` chọn codec riêng cho [FX3U-ENET-ADP](mitsubishi.md). Device code là ký tự ASCII D/R/X/Y/M dạng byte, mã thấp 20H được thêm trên wire. Số điểm và lệnh phụ thuộc đơn vị. 1E kiểm subheader 80H–83H, completion code và detail. 1E không mang length hoặc serial.

`McFrame.Binary4E` thêm serial 16 bit tăng theo giao dịch và kiểm tra 2 byte dự phòng. Vẫn giới hạn một request đang chờ. `McFrame.Ascii3EOctal` dùng ASCII hex viết hoa, địa chỉ 6 chữ số và X/Y bát phân. `McTransport.Udp` chỉ dùng với 3E binary, stream inject phải trả một datagram trong một lần đọc. Xem [ma trận cấu hình](mitsubishi.md).
